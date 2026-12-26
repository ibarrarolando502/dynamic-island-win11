using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Island.Core;
using Island.Shell;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.System.Variant;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Island.Interop;

/// <summary>
/// Окно браузера глазами специальных возможностей: вкладки и адресная строка. У всех, кто сделан из Chromium, они устроены одинаково.
/// Спрашивает по-старому, через IAccessible: в ответ на новый UI Automation браузер начинает описывать все открытые страницы, а это и его память, и чужие сообщения.
/// К тому же так видны вкладки и у свёрнутого окна. В саму страницу остров не заходит.
/// Живёт только в помощнике, поэтому за собой и не убирает.
/// </summary>
sealed unsafe class BrowserWindow
{
    /// <summary>Что ищут в браузере.</summary>
    /// <param name="Chat">Адрес чата, если он известен. Версий и учётных записей у сайта бывает несколько, и вкладка тогда нужна та, где этот чат есть.</param>
    /// <param name="Talks">С кем на этом сайте переписываются: вкладка бывает названа именем открытого чата.</param>
    public sealed record Target(string Site, string Chat, string[] Talks)
    {
        public int Likeness(nint tab) => SiteTab.Likeness(NameOf(tab), Site, Talks);
    }

    const string ClassName = "Chrome_WidgetWin_1";
    // Роли и состояния частей окна, ROLE_SYSTEM_… и STATE_SYSTEM_….
    const int Client = 10, Pane = 16, Grouping = 20, Toolbar = 22, Tab = 37, Text = 42, Button = 43, TabList = 60;
    const int Selected = 2, Focused = 4, ReadOnly = 0x40;
    const int TakeFocus = 1; // SELFLAG_TAKEFOCUS
    const uint ClientObject = unchecked((uint)-4); // OBJID_CLIENT

    /// <summary>Частей в окне бывает много: это и закладки, и значки расширений.</summary>
    const int MaxParts = 3000, MaxDepth = 24;
    /// <summary>Вкладки, похожие только названием, открывают по одной, и человек это видит. Больше стольких — уже мельтешение.</summary>
    const int MaxGuesses = 3;
    /// <summary>За столько миллисекунд браузер успевает ответить на щелчок.</summary>
    const int AnswerTime = 1500;
    /// <summary>Из них столько страница вправе выходить вперёд сама: в каком она из окон, знает только браузер.</summary>
    const int OwnTime = 600;
    /// <summary>А за столько — на перемену в самом окне. Обычно хватает и двадцати, но компьютер бывает занят.</summary>
    const int ReplyTime = 1500;

    /// <summary>Так в имени окна отмечено, что оно приватное. Уведомлений в таких не бывает.</summary>
    static readonly string[] s_private = ["(инкогнито)", "(Incognito)", "(InPrivate)"];
    static readonly VIRTUAL_KEY[] s_modifiers = [VIRTUAL_KEY.VK_SHIFT, VIRTUAL_KEY.VK_CONTROL, VIRTUAL_KEY.VK_MENU, VIRTUAL_KEY.VK_LWIN, VIRTUAL_KEY.VK_RWIN];
    /// <summary>«Сам этот предмет», а не одна из его частей.</summary>
    static readonly VARIANT s_self = Whole();

    readonly HWND _window;
    readonly List<nint> _tabs = [];
    // Каким окно было, когда его прочли.
    readonly string _shown = "";
    readonly bool _isPrivate, _isWhole;
    IAccessible* _address;
    int _partsLeft = MaxParts;

    BrowserWindow(HWND window)
    {
        _window = window;
        try
        {
            var type = IAccessible.IID_Guid;
            void* whole;
            if (PInvoke.AccessibleObjectFromWindow(window, ClientObject, &type, &whole).Failed) return;
            string name = Read(((IAccessible*)whole)->get_accName(s_self));
            _isPrivate = Array.Exists(s_private, mark => name.EndsWith(mark, StringComparison.OrdinalIgnoreCase));
            if (_isPrivate) return;
            Walk((IAccessible*)whole, 0);
            _shown = Shown;
            _isWhole = _partsLeft > 0;
        }
        catch (Exception e) { Log.Write("щелчок", $"окно прочитано не до конца: {Log.Code(e)}"); } // оно как раз перестраивается
    }

    // ---- Поиск ----

    /// <summary>Окна браузера, верхнее первым.</summary>
    /// <param name="program">Файл браузера.</param>
    /// <param name="profile">Профиль: в чужом человек вошёл на сайт под другим именем.</param>
    public static List<BrowserWindow> All(string program, string profile) =>
        [.. Windows(program).Where(window => PInvoke.IsWindowVisible(window) && PInvoke.GetWindowTextLength(window) > 0 && !PInvoke.IsHungAppWindow(window) && BrowserToast.IsOf(WindowOwner.AppOf(window), profile))
            .Select(window => new BrowserWindow(window)).Where(window => !window._isPrivate)];

    /// <summary>Процесс, которому принадлежат окна браузера.</summary>
    /// <returns>0, если браузер не запущен.</returns>
    public static uint ProcessOf(string program)
    {
        uint id = 0;
        if (Windows(program) is [var window, ..]) PInvoke.GetWindowThreadProcessId(window, &id);
        return id;
    }

    /// <summary>Файл программы, у которой есть окно с этим именем для Windows.</summary>
    /// <returns>null, если такого окна среди браузерных нет.</returns>
    public static string? ProgramOf(string app) =>
        Windows(null).Where(window => PInvoke.IsWindowVisible(window) && WindowOwner.AppOf(window) is { Length: > 0 } its && (its == app || its.StartsWith(app + "."))).Select(WindowOwner.PathOf).Select(Path.GetFileName).FirstOrDefault(name => name is not null);

    /// <summary>Сначала весь список, а читать окна потом: пока читаешь, они меняются местами.</summary>
    /// <param name="program">Файл программы; null — любая.</param>
    static HWND[] Windows(string? program)
    {
        var all = new List<HWND>();
        var list = GCHandle.Alloc(all);
        PInvoke.EnumWindows(&Add, GCHandle.ToIntPtr(list));
        list.Free();
        return [.. all.Where(window => ClassOf(window) == ClassName && (program is null || WindowOwner.PathOf(window) is { } path && Path.GetFileName(path).Equals(program, StringComparison.OrdinalIgnoreCase)))];

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        static BOOL Add(HWND window, LPARAM list)
        {
            ((List<HWND>)GCHandle.FromIntPtr(list).Target!).Add(window);
            return true;
        }

        static string ClassOf(HWND window)
        {
            const int length = 100;
            char* name = stackalloc char[length];
            return new(name, 0, PInvoke.GetClassName(window, name, length));
        }
    }

    /// <summary>Находит вкладку сайта, открывает её и выводит окно вперёд.</summary>
    /// <returns>null, если такой вкладки нет.</returns>
    public static BrowserWindow? Show(List<BrowserWindow> all, Target target)
    {
        var tried = new HashSet<nint>();
        var its = Pick(all, target, tried);
        // Сайт мог как раз сменить название на число непрочитанных: они чередуются раз в секунду. У Telegram оно узнаётся и так.
        for (int i = 0; i < 11 && its is null && target.Chat.Length == 0 && all.Exists(window => window._tabs.Count > 0); i++)
        {
            Thread.Sleep(100);
            its = Pick(all, target, tried);
        }
        its?.Bring();
        return its;
    }

    /// <summary>
    /// Щелчок браузеру уже передан: дожидается, пока сайт окажется впереди, а если сам не выйдет, выводит его. Страница, которая показала уведомление, могла с тех пор перезагрузиться,
    /// и щелчка она уже не ждёт. Браузер тогда открывает сайт ещё раз, с самого начала; такую вкладку остров закрывает и возвращается к прежней.
    /// </summary>
    /// <param name="before">Каким браузер был до щелчка.</param>
    /// <param name="isPage">Уведомление показала сама страница. Служебный поток сайта новую вкладку открывает нарочно, и она нужная.</param>
    /// <returns>false, если на щелчок так ничего и не ответило.</returns>
    public static bool Await(List<BrowserWindow> before, string program, string profile, Target target, bool isPage)
    {
        bool isShown = false;
        for (long start = Environment.TickCount64; Environment.TickCount64 - start < AnswerTime; Thread.Sleep(50))
        {
            var all = All(program, profile);
            var shown = all.FindAll(window => SiteTab.IsAt(window.Shown, target.Site));
            if (shown.Count == 0)
            {
                if (all.Exists(window => window.HasMore(before))) return true; // ответил по-своему: открыл другую страницу
                continue;
            }
            foreach (var window in shown)
            {
                nint copy = isPage ? window.CopyOf(before, target) : 0;
                if (copy == 0) continue;
                Log.Write("щелчок", $"браузер открыл сайт ещё раз");
                GiveWay(copy, all, target);
                return true;
            }
            if (isShown) continue; // лишняя вкладка может быть ещё впереди
            var its = shown.Find(window => window.IsInFront);
            if (its is null && Environment.TickCount64 - start > OwnTime) its = shown.Find(window => window.Past(before) is not { } old || !SiteTab.IsAt(old._shown, target.Site)) ?? shown[0];
            if (its is null) continue;
            if (!its.IsInFront) its.Bring();
            if (!isPage) return true;
            (isShown, start) = (true, Environment.TickCount64);
        }
        return isShown;
    }

    bool IsInFront => PInvoke.GetForegroundWindow() == _window;

    /// <summary>Это же окно до щелчка; null, если его тогда не было.</summary>
    BrowserWindow? Past(List<BrowserWindow> before) => before.Find(old => old._window == _window);

    /// <summary>Прибавилось ли в окне вкладок. Окно, прочитанное не до конца, не считается.</summary>
    bool HasMore(List<BrowserWindow> before) => _isWhole && Past(before) is var old && old?._isWhole != false && _tabs.Count > (old?._tabs.Count ?? 0);

    /// <summary>
    /// Вкладка, в которой браузер открыл сайт ещё раз. Закрыть вместо неё живую нельзя ни в каком случае, поэтому сходиться должно всё: вкладок в этом самом окне стало ровно на одну больше,
    /// похожих на сайт — тоже, прибавилась именно эта, и сейчас она открыта на первой странице сайта.
    /// </summary>
    /// <returns>0, если такой нет.</returns>
    nint CopyOf(List<BrowserWindow> before, Target target)
    {
        if (!HasMore(before)) return 0;
        var old = Past(before);
        if (_tabs.Count != (old?._tabs.Count ?? 0) + 1 || Alike(target) != (old?.Alike(target) ?? 0) + 1) return 0;
        nint copy = _tabs.Find(IsSelected);
        // Указатель на вкладку каждый раз новый, и прежнюю по нему не узнать. Но прежние указатели живы: не открыта ни одна из тех вкладок — значит, открыта новая.
        // Спрашивать нужно в этом порядке: человек мог как раз сейчас вернуться на прежнюю сам.
        return copy != 0 && old?._tabs.Exists(IsSelected) != true && IsSelected(copy) && SiteTab.IsAtStart(Shown, target.Site) ? copy : 0;
    }

    /// <summary>Закрывает лишнюю вкладку, но только если нашлась прежняя с тем же сайтом. Иначе эта и есть нужная.</summary>
    /// <param name="all">Все окна, прочитанные заодно с этим.</param>
    static void GiveWay(nint copy, List<BrowserWindow> all, Target target)
    {
        foreach (var (window, tab, _) in Guesses(all, target).Where(guess => guess.Tab != copy && guess.Likeness > SiteTab.Vague).Take(MaxGuesses).ToArray())
        {
            nint past = window._tabs.Find(IsSelected);
            if (!Select(tab) || !Wait(150, () => SiteTab.IsAt(window.Shown, target.Site)))
            {
                if (past != 0) Select(past);
                continue;
            }
            if (!Close(copy)) // у узкой вкладки крестик есть, только пока она открыта
            {
                Select(copy);
                Close(copy);
                Select(tab);
            }
            window.Bring();
            return;
        }
        Select(copy);
    }

    /// <summary>Открывает подходящую вкладку. Если названия обманули, возвращает всё, как было.</summary>
    /// <param name="tried">Вкладки, которые уже открывали зря.</param>
    static BrowserWindow? Pick(List<BrowserWindow> windows, Target target, HashSet<nint> tried)
    {
        var (site, chat, _) = target;
        if (windows.Find(window => window.Fits(chat)) is { } ready) return ready; // адрес открытой вкладки виден и так
        var spare = windows.Find(window => SiteTab.IsAt(window.Shown, site));
        nint spareTab = 0;
        if (spare is not null && chat.Length == 0) return spare;

        foreach (var (window, tab, likeness) in Guesses(windows, target).Where(guess => !tried.Contains(guess.Tab) && !guess.Window.IsKnown(guess.Tab)).Take(MaxGuesses - tried.Count).ToArray())
        {
            tried.Add(tab);
            nint before = window._tabs.Find(IsSelected);
            if (!Select(tab)) continue;
            bool isSite = Wait(150, () => SiteTab.IsAt(window.Shown, site)); // адрес меняется вместе с вкладкой
            Log.Write("щелчок", $"вкладка по названию: {(isSite ? "та самая" : "другой сайт")}");
            if (isSite && (chat.Length == 0 || window.Fits(chat))) return window;
            // Адрес могли начать исправлять и бросить: тогда его не прочесть, и верить остаётся названию.
            if ((isSite || likeness == SiteTab.Exact && !SiteTab.IsAddress(window.Shown)) && spare is null) (spare, spareTab) = (window, tab);
            if (before != 0) Select(before);
        }
        if (spareTab != 0) Select(spareTab);
        return spare;
    }

    /// <summary>Вкладки, названием похожие на сайт; самые похожие первыми.</summary>
    static IEnumerable<(BrowserWindow Window, nint Tab, int Likeness)> Guesses(List<BrowserWindow> windows, Target target) =>
        windows.SelectMany(window => window._tabs.Select(tab => (window, tab, Likeness: target.Likeness(tab)))).Where(guess => guess.Likeness > 0).OrderByDescending(guess => guess.Likeness);

    int Alike(Target target) => _tabs.Count(tab => target.Likeness(tab) > SiteTab.Vague);

    /// <summary>Вкладка на виду, и по адресу ясно, что она не та. На разделённом экране открыты две, а адрес виден у одной.</summary>
    bool IsKnown(nint tab) => IsSelected(tab) && _tabs.Count(IsSelected) == 1 && SiteTab.IsAddress(Shown);

    /// <summary>Окно о себе молчит: у Vivaldi и вкладки, и адрес нарисованы страницей.</summary>
    public bool IsSilent => _isWhole && _tabs.Count == 0 && _address is null;

    // ---- Действия ----

    /// <summary>
    /// Windows пускает вперёд, только пока человек после щелчка не взялся за другое. Добиваться своего нельзя: он уже печатает, и конец его фразы достался бы чужому чату.
    /// Кнопка браузера на панели задач тогда просто мигнёт.
    /// </summary>
    void Bring()
    {
        if (PInvoke.IsIconic(_window)) PInvoke.ShowWindow(_window, SHOW_WINDOW_CMD.SW_RESTORE);
        if (!PInvoke.SetForegroundWindow(_window)) Log.Write("щелчок", $"вперёд Windows не пустила");
    }

    /// <summary>Переходит к чату в открытой вкладке. В адресе меняется только то, что после «#», поэтому страница не загружается заново: и черновик, и звонок остаются целы.</summary>
    /// <returns>false, если перейти нельзя или небезопасно. Вкладка тогда просто остаётся на виду.</returns>
    public bool Go(string chat)
    {
        // С Ctrl или Alt адрес открылся бы в новой вкладке. А браузер может считать их нажатыми и зря: нажимали их при нём, а отпустили уже над островом. Присоединение это сбрасывает.
        if (!Wait(1000, () => !Array.Exists(s_modifiers, Keyboard.IsHeld))) return Stop("нажата клавиша");
        uint self = PInvoke.GetCurrentThreadId(), owner = PInvoke.GetWindowThreadProcessId(_window, null);
        if (PInvoke.AttachThreadInput(self, owner, true)) PInvoke.AttachThreadInput(self, owner, false);

        string shown = Shown;
        if (SiteTab.IsOpen(shown, chat)) return true;
        if (SiteTab.Jump(shown, chat) is not { } address) return Stop("другой сайт или другая учётная запись");
        if (IsFixed) return Stop("адрес этого окна не меняется");
        // Фокус обязан стоять в адресной строке: иначе Enter достался бы странице, а в ней, может быть, недописанное сообщение.
        _address->accSelect(TakeFocus, s_self);
        if (!Wait(ReplyTime, () => HasFocus)) return Stop("адресная строка не берёт фокус");
        if (SiteTab.Jump(Shown, chat) != address) return Stop("вкладку успели сменить"); // строка у всех вкладок одна
        string text = address + " "; // пробел в конце не даёт браузеру дописать адрес до похожего из истории
        SetText(text);
        if (!Wait(ReplyTime, () => Shown == text) || !HasFocus)
        {
            SetText(shown);
            return Stop("адрес не принят");
        }
        // Нажатие адресовано окну, а не тому, кто сейчас впереди.
        PInvoke.PostMessage(_window, PInvoke.WM_KEYDOWN, (nuint)VIRTUAL_KEY.VK_RETURN, 0x1C0001);
        PInvoke.PostMessage(_window, PInvoke.WM_KEYUP, (nuint)VIRTUAL_KEY.VK_RETURN, unchecked((nint)0xC01C0001));
        return Wait(ReplyTime, () => Shown != text) || Stop("страница не ответила");

        static bool Stop(string why)
        {
            Log.Write("щелчок", $"к чату не перейти: {why}");
            return false;
        }
    }

    // ---- Части окна ----

    void Walk(IAccessible* whole, int depth)
    {
        foreach (nint its in PartsOf(whole))
        {
            if (_partsLeft-- <= 0) return;
            var part = (IAccessible*)its;
            switch (RoleOf(part))
            {
                case Tab: _tabs.Add(its); break;
                case Text: if (_address is null) _address = part; break; // полей бывает и больше, но это всегда первое
                // Внутрь кнопок заходить незачем, а внутрь страницы нельзя.
                case Client or Pane or Grouping or Toolbar or TabList when depth < MaxDepth: Walk(part, depth + 1); break;
            }
        }
    }

    static nint[] PartsOf(IAccessible* whole)
    {
        int count = whole->accChildCount, found = 0;
        if (count <= 0) return [];
        var all = new VARIANT[count];
        fixed (VARIANT* its = all) PInvoke.AccessibleChildren(whole, 0, count, its, &found).ThrowOnFailure();
        return [.. all.Take(found).Select(AsPart).Where(part => part != 0)];

        static nint AsPart(VARIANT its)
        {
            if (its.Anonymous.Anonymous.vt != VARENUM.VT_DISPATCH) return 0;
            var type = IAccessible.IID_Guid;
            void* part;
            return its.Anonymous.Anonymous.Anonymous.pdispVal->QueryInterface(&type, &part).Succeeded ? (nint)part : 0;
        }
    }

    /// <summary>Можно ли перейти к чату прямо в открытой вкладке.</summary>
    bool Fits(string chat) => chat.Length > 0 && SiteTab.Jump(Shown, chat) is not null && !IsFixed;

    /// <summary>Сайт установлен как программа: адрес своего окна он держит при себе и менять не даёт.</summary>
    bool IsFixed => _address is null || (StateOf(_address) & ReadOnly) != 0;

    /// <summary>То, что стоит в адресной строке; пусто, если её нет.</summary>
    string Shown => _address is null ? "" : Read(_address->get_accValue(s_self));

    bool HasFocus => (StateOf(_address) & Focused) != 0;

    static string NameOf(nint tab) => Read(((IAccessible*)tab)->get_accName(s_self));

    static bool IsSelected(nint tab) => (StateOf((IAccessible*)tab) & Selected) != 0;

    static bool Select(nint tab)
    {
        ((IAccessible*)tab)->accDoDefaultAction(s_self); // и уже открытую: на разделённом экране это переходит на её половину
        return Wait(ReplyTime, () => IsSelected(tab));
    }

    /// <returns>false, если крестика у вкладки сейчас нет.</returns>
    static bool Close(nint tab)
    {
        nint cross = Array.FindLast(PartsOf((IAccessible*)tab), part => RoleOf((IAccessible*)part) == Button); // перед ним бывает кнопка звука
        if (cross == 0) return false;
        ((IAccessible*)cross)->accDoDefaultAction(s_self);
        return true;
    }

    void SetText(string text)
    {
        var its = (BSTR)Marshal.StringToBSTR(text);
        _address->put_accValue(s_self, its);
        Marshal.FreeBSTR((nint)its.Value);
    }

    static int RoleOf(IAccessible* part) => Number(part->get_accRole(s_self));
    static int StateOf(IAccessible* part) => Number(part->get_accState(s_self));
    static int Number(VARIANT its) => its.Anonymous.Anonymous.vt == VARENUM.VT_I4 ? its.Anonymous.Anonymous.Anonymous.lVal : 0;

    static VARIANT Whole()
    {
        VARIANT its = default;
        its.Anonymous.Anonymous.vt = VARENUM.VT_I4; // CHILDID_SELF — ноль
        return its;
    }

    static string Read(BSTR text)
    {
        string its = text.ToString() ?? "";
        Marshal.FreeBSTR((nint)text.Value);
        return its;
    }

    /// <summary>О своих переменах браузер не докладывает, поэтому их ждут, поглядывая.</summary>
    static bool Wait(int milliseconds, Func<bool> isDone)
    {
        for (long end = Environment.TickCount64 + milliseconds; ;)
        {
            if (isDone()) return true;
            if (Environment.TickCount64 >= end) return false;
            Thread.Sleep(5);
        }
    }
}
