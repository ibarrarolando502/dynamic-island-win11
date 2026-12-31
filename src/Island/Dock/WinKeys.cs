using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Island.Core;
using Island.Core.Dock;
using Island.Interop;
using Island.Shell;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Island.Dock;

/// <summary>
/// Win открывает свой «Пуск», Win+S — свой поиск. Обычным сочетанием их не занять: и то и другое Windows оставляет себе, поэтому о нажатиях узнаёт ловушка клавиатуры.
/// Саму Win она не задерживает: в нужный миг вставляет ничего не значащую клавишу, и Windows считает, что было сочетание. А занято это сочетание невидимым окном панели, и вместе с ним приходит право стать активной.
/// Набранного ловушка не помнит и не записывает: её занимают только Win и S. Стоит она и в играх, поэтому её поток важнее всех обычных: игра, занявшая все ядра, не должна ждать ответа на каждую клавишу.
/// Но пока впереди программа с правами администратора, а с ними работает и не одна игра, Windows о клавишах не рассказывает и открывает своё меню. Помешать ей нельзя, зато меню можно сменить своим раньше, чем его увидят, см. <see cref="Appear"/> и <see cref="Go"/>.
/// </summary>
sealed unsafe class WinKeys : IWinKeys, IDisposable
{
    /// <summary>Номер сочетания для «Пуска»; у поиска следующий.</summary>
    public const int HotkeyId = 0x3E8;
    /// <summary>Пометка на том, что нажато отсюда.</summary>
    const nuint Tag = 0x49534C44;
    const uint Again = PInvoke.WM_APP + 1, Look = PInvoke.WM_APP + 2;
    /// <summary>Клавиш с такими номерами не бывает. Сочетание с какой-нибудь из них может держать и другая программа: тогда берётся следующая. 0xE8 последняя: её вместе с Win нажимает AutoHotkey, и от чужих сочетаний открывался бы «Пуск».</summary>
    static ReadOnlySpan<byte> Unreal => [0x97, 0x98, 0x99, 0x9A, 0x9B, 0x9C, 0x9D, 0x9E, 0x9F, 0xE8];

    static WinTap s_tap;
    static HWND s_shell;
    static VIRTUAL_KEY s_startMask, s_searchMask;

    readonly ShellMessages _shell;
    Thread? _thread;
    uint _threadId;
    bool _isOn, _hasCome;
    (nint, nint) _watched;

    public WinKeys(ShellMessages shell)
    {
        _shell = shell;
        shell.HotkeyPressed += OnHotkey;
        shell.HotkeyDue += OnHotkeyDue;
        shell.Taken += OnTaken;
    }

    public event Action<WinWish>? Pressed;

    public bool IsOn
    {
        set
        {
            _isOn = value;
            Arrange();
        }
    }

    void OnHotkey(int id)
    {
        if (_thread is null || id is not (HotkeyId or HotkeyId + 1)) return;
        _hasCome = true;
        Pressed?.Invoke(id == HotkeyId ? WinWish.Start : WinWish.Search);
    }

    /// <summary>
    /// Нажатое ловушкой сочетание приходит раньше этого сообщения. Если его нет, впереди игра, которая попросила Windows не слушать чужих сочетаний. Не действует её просьба только на саму Win: пусть откроется «Пуск» Windows, а его тут же сменит то, о чём просили.
    /// </summary>
    void OnHotkeyDue(int id)
    {
        if (_thread is not null && !_hasCome)
        {
            Log.Write("клавиши", $"сочетание не пришло, открываем через «Пуск» Windows");
            (s_instead, s_insteadUntil) = (id == HotkeyId ? WinWish.Start : WinWish.Search, Clock.Now + Patience);
            Send(isAlone: true, (VIRTUAL_KEY.VK_LWIN, false), (VIRTUAL_KEY.VK_LWIN, true));
        }
        _hasCome = false;
    }

    /// <summary>Меню Windows уступило место, и клавиатура уже у невидимого окна острова. Себе оно её не оставляет: своё меню этим нажатием могли и закрыть.</summary>
    void OnTaken(WinWish wish, nint about)
    {
        DockWindow.Lender = s_lender;
        if (_thread is not null) Pressed?.Invoke(wish);
        if (PInvoke.GetForegroundWindow() == (HWND)_shell.Hwnd) DockWindow.GiveUp();
        DockWindow.Lender = default;
        Log.Write("клавиши", $"{wish} вместо меню Windows: оно уступило за {about & 0xFFFF} мс, просили раз: {about >> 17}, ловушка нажатие {((about & 1 << 16) != 0 ? "слышала" : "не слышала")}");
    }

    void Arrange()
    {
        if (_isOn == _thread is not null) return;
        if (!_isOn)
        {
            Stop();
            return;
        }
        (s_shell, s_startMask, s_searchMask) = ((HWND)_shell.Hwnd, Take(HotkeyId), Take(HotkeyId + 1));
        if (s_startMask == 0 || s_searchMask == 0)
        {
            Log.Write("клавиши", $"сочетание занято: {Marshal.GetLastPInvokeError()}");
            Free();
            return; // без него свой «Пуск» не стал бы активным: пока открывается тот, что у Windows, а позже остров попробует снова
        }
        using var ready = new ManualResetEventSlim();
        _thread = new(() => Run(ready), 128 * 1024) { IsBackground = true, Name = "WinKeys" };
        _thread.Start();
        ready.Wait();
        Log.Write("клавиши", $"Win и Win+S открывают свои меню");
    }

    /// <returns>Клавиша, сочетание с которой теперь записано за панелью; 0, если не вышло ни с одной.</returns>
    VIRTUAL_KEY Take(int id)
    {
        foreach (byte key in Unreal)
            if (PInvoke.RegisterHotKey((HWND)_shell.Hwnd, id, HOT_KEY_MODIFIERS.MOD_WIN | HOT_KEY_MODIFIERS.MOD_NOREPEAT, key)) return (VIRTUAL_KEY)key;
        return 0;
    }

    void Free()
    {
        PInvoke.UnregisterHotKey((HWND)_shell.Hwnd, HotkeyId);
        PInvoke.UnregisterHotKey((HWND)_shell.Hwnd, HotkeyId + 1);
    }

    void Stop()
    {
        PInvoke.PostThreadMessage(_threadId, PInvoke.WM_QUIT, 0, 0);
        _thread!.Join(1000);
        _thread = null;
        Free();
        var rivals = s_rivals;
        (s_rivals, _watched, _hasCome) = ([], default, false);
        foreach (var rival in rivals) rival.Veil.Return();
        foreach (var rival in rivals) rival.Veil.Wait(150);
        Log.Write("клавиши", $"Win снова у Windows");
    }

    /// <summary>Ставит ловушку заново. Windows снимает её молча, стоит ей опоздать с ответом одиннадцать раз за всё время, пока она стоит: компьютер надолго задумался, засыпал, просыпался.</summary>
    public void Renew()
    {
        if (_thread is not null) PInvoke.PostThreadMessage(_threadId, Again, 0, 0);
        else Arrange(); // в прошлый раз сочетания были заняты
    }

    // ---- Поток ловушки ----

    void Run(ManualResetEventSlim ready)
    {
        MSG message;
        PInvoke.PeekMessage(&message, default, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_NOREMOVE); // заводит очередь потока
        _threadId = PInvoke.GetCurrentThreadId();
        PInvoke.SetThreadPriority(PInvoke.GetCurrentThread(), THREAD_PRIORITY.THREAD_PRIORITY_TIME_CRITICAL);
        (s_tap, s_open, s_wish) = (default, null, WinWish.None);
        Array.Fill(s_times, double.NegativeInfinity);
        var hook = Set();
        var cloaks = PInvoke.SetWinEventHook(PInvoke.EVENT_OBJECT_CLOAKED, PInvoke.EVENT_OBJECT_UNCLOAKED, default(HMODULE), &OnCloak, 0, 0, PInvoke.WINEVENT_OUTOFCONTEXT | PInvoke.WINEVENT_SKIPOWNPROCESS);
        HANDLE timer = PInvoke.CreateWaitableTimerEx(null, default(PCWSTR), PInvoke.CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, 0x1F0003 /* TIMER_ALL_ACCESS */);
        ready.Set();
        for (bool isRunning = true; isRunning;)
        {
            // Пока меню Windows не меняют, поток спит.
            bool isBusy = s_open is not null || s_wish != WinWish.None;
            if (isBusy)
            {
                long wait = (long)(-1e7 * (s_wish != WinWish.None ? QuickStep : Step)); // отрицательное — «через столько», в сотнях наносекунд
                PInvoke.SetWaitableTimer(timer, &wait, 0, null, null, false);
            }
            PInvoke.MsgWaitForMultipleObjectsEx(isBusy ? 1u : 0, &timer, uint.MaxValue, QUEUE_STATUS_FLAGS.QS_ALLINPUT, MSG_WAIT_FOR_MULTIPLE_OBJECTS_EX_FLAGS.MWMO_INPUTAVAILABLE);
            while (PInvoke.PeekMessage(&message, default, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_REMOVE))
                switch (message.message)
                {
                    case PInvoke.WM_QUIT: isRunning = false; break;
                    case Again when Set() is { IsNull: false } next: // раньше, чем снять прежнюю: ни одно нажатие не пройдёт мимо. И дважды не придёт: пока поток занят этим, он не отвечает ни той ни другой
                        PInvoke.UnhookWindowsHookEx(hook);
                        hook = next;
                        break;
                    case Look:
                        foreach (var rival in s_rivals)
                            if (WindowsMenus.IsOpen(rival.Veil.Window)) Appear(rival);
                        break;
                }
            if (isBusy) Go();
        }
        PInvoke.UnhookWindowsHookEx(hook);
        PInvoke.UnhookWinEvent(cloaks);
        PInvoke.CloseHandle(timer);
    }

    static HHOOK Set()
    {
        var hook = PInvoke.SetWindowsHookEx(WINDOWS_HOOK_ID.WH_KEYBOARD_LL, &OnKey, PInvoke.GetModuleHandle(default(PCWSTR)), 0);
        if (hook.IsNull) Log.Write("клавиши", $"ловушка не встала: {Marshal.GetLastPInvokeError()}");
        return hook;
    }

    /// <summary>Вызывается на каждое нажатие во всей Windows, поэтому для чужих клавиш здесь нет ничего, кроме пары сравнений.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static LRESULT OnKey(int code, WPARAM w, LPARAM l)
    {
        var key = (KBDLLHOOKSTRUCT*)l.Value;
        if (code != 0 || key->dwExtraInfo == Tag) return PInvoke.CallNextHookEx(default, code, w, l);
        int its = (int)key->vkCode;
        bool isUp = key->flags.HasFlag(KBDLLHOOKSTRUCT_FLAGS.LLKHF_UP), isWin = WinTap.IsWin(its);
        if (its == WinTap.S)
        {
            var (wish, isEaten) = s_tap.TakeS(isUp, key->time, IsDown(WinTap.LeftWin) || IsDown(WinTap.RightWin), HasOthers);
            if (wish != WinWish.None) Press(wish);
            if (isEaten) return new(1);
        }
        if (isWin) s_heardAt = Clock.Now;
        bool hasOthers = isWin && HasOthers;
        var answer = PInvoke.CallNextHookEx(default, code, w, l);
        if (answer.Value != 0) return answer; // клавишу забрала себе другая программа, например виртуальная машина, и Windows о ней не узнает
        // Ждать ловушку дольше срока Windows не станет. Если Win для неё уже отпущена, соседи думали слишком долго, и меню она открывает сама: его сменит Appear.
        if (s_tap.Take(its, isUp, hasOthers) != WinWish.None && (IsDown(WinTap.LeftWin) || IsDown(WinTap.RightWin))) Press(WinWish.Start);
        return answer; // отпускание Win всегда идёт дальше: залипнуть ей не от чего
    }

    static bool IsDown(int key) => PInvoke.GetAsyncKeyState(key) < 0;
    static bool HasOthers => IsDown((int)VIRTUAL_KEY.VK_SHIFT) || IsDown((int)VIRTUAL_KEY.VK_CONTROL) || IsDown((int)VIRTUAL_KEY.VK_MENU);
    static VIRTUAL_KEY MaskOf(WinWish wish) => wish == WinWish.Start ? s_startMask : s_searchMask;

    /// <summary>Нажимает сочетание, записанное за панелью: саму Win в это время держит человек. А если активно меню или окошко Windows, сначала оно должно уступить место.</summary>
    static void Press(WinWish wish)
    {
        var mask = MaskOf(wish);
        if (!IsFlyoutActive)
        {
            Send(isAlone: false, (mask, false), (mask, true)); // не дошло — откроется меню Windows, и его сменит своё
            PInvoke.PostMessage(s_shell, ShellMessages.Due, (nuint)(wish == WinWish.Start ? HotkeyId : HotkeyId + 1), 0);
            return;
        }
        Send(isAlone: false, (mask, true)); // и одного отпускания довольно, чтобы сама Windows на эту Win уже не ответила
        if (s_wish == WinWish.None) Ask(wish);
        else s_wish = wish;
    }

    /// <summary>Клавиши, с которыми сочетание было бы уже другим.</summary>
    static ReadOnlySpan<byte> Modifiers => [0xA0, 0xA1, 0xA2, 0xA3, 0xA4, 0xA5, WinTap.LeftWin, WinTap.RightWin];

    /// <param name="isAlone">Сначала отпустить Ctrl, Shift, Alt и Win, если их держат.</param>
    /// <param name="keys">Клавиша и отпустить ли её.</param>
    static void Send(bool isAlone, params ReadOnlySpan<(VIRTUAL_KEY Key, bool IsUp)> keys)
    {
        var inputs = stackalloc INPUT[1 + Modifiers.Length + keys.Length];
        uint count = 0;
        if (isAlone)
        {
            if (IsDown(WinTap.LeftWin) || IsDown(WinTap.RightWin)) Add(s_startMask, true); // иначе на отпущенную отсюда Win Windows ответила бы своим «Пуском»
            foreach (byte key in Modifiers)
                if (IsDown(key)) Add((VIRTUAL_KEY)key, true);
        }
        foreach (var (key, isUp) in keys) Add(key, isUp);
        PInvoke.SendInput(count, inputs, sizeof(INPUT));

        void Add(VIRTUAL_KEY key, bool isUp)
        {
            inputs[count] = new() { type = INPUT_TYPE.INPUT_KEYBOARD };
            inputs[count++].Anonymous.ki = new() { wVk = key, dwFlags = isUp ? KEYBD_EVENT_FLAGS.KEYEVENTF_KEYUP : 0, dwExtraInfo = Tag };
        }
    }

    // ---- Меню самой Windows ----

    /// <summary>Меню Windows и то, чем его сменить.</summary>
    sealed record Rival(WinWish Wish, Veil Veil);

    /// <summary>Как часто, в секундах, смотреть на меню Windows: пока оно погашено и пока вот-вот уступит место. Клавиатура в тот миг вернётся игре, и чем раньше её забрать, тем меньше шансов, что следующую Win опять услышит одна Windows.</summary>
    const double Step = 0.015, QuickStep = 0.001;
    /// <summary>Через столько просят уступить ещё раз, через столько оставляют всё как есть и столько не показывают уже закрытое: его последний кадр ещё может быть на экране.</summary>
    const double Insist = 0.15, Patience = 1, Rest = 0.1;
    /// <summary>Нажатое так недавно ещё в пути, и повторять его рано.</summary>
    const double WayTime = 0.05;
    /// <summary>Столько пробуют забрать клавиатуру, если Windows сразу её не отдала, и столько из них ждут, чтобы узнать, у кого она: ему её потом и возвращать.</summary>
    const double TakeTime = 0.05, NameTime = 0.003;
    /// <summary>Не позже чем через столько после самой Win открывается «Пуск» Windows.</summary>
    const double AnswerTime = 0.3;
    /// <summary>Столько раз подряд за столько секунд меню меняют, а дальше ждут: столько раз человек Win нажать не успел бы, и что-то пошло не так.</summary>
    const int Limit = 4;
    const double LimitTime = 0.6;

    static volatile Rival[] s_rivals = [];
    static WinWish s_instead; // чем сменить «Пуск» Windows, который позвал сам остров, и до какого времени это верно
    static double s_insteadUntil;
    static HWND s_lender; // у кого остров забрал клавиатуру
    // Остальное — только для потока ловушки.
    static Rival? s_open; // погашено, и прозрачность ему ещё не вернули
    static bool s_isClosed;
    static double s_openAt, s_closedAt, s_heardAt;
    static WinWish s_wish; // что открыть, когда меню Windows уступит место; None — ничего не ждут
    static double s_wantedAt, s_askedAt, s_sentAt, s_leftAt; // когда захотели, когда просили, когда при этом что-то нажали и когда место уступили
    static int s_tries;
    static readonly double[] s_times = new double[Limit];
    static int s_turn;

    /// <summary>Активно ли меню или окошко самой Windows. А второе — «Пуск» ли это или поиск.</summary>
    static bool IsFlyoutActive => WindowsMenus.Is(PInvoke.GetForegroundWindow());
    static bool IsMenuActive => WindowsMenus.IsMenu(PInvoke.GetForegroundWindow());

    /// <summary>Окна «Пуска» и поиска Windows. Прозрачность чужое окно принимает только с особым стилем, поэтому дают его заранее.</summary>
    public void Watch(nint start, nint search)
    {
        if (_thread is null || _watched == (start, search)) return;
        _watched = (start, search);
        var before = s_rivals;
        s_rivals = [.. new[] { (Wish: WinWish.Start, Window: start), (Wish: WinWish.Search, Window: search) }.Where(its => its.Window != 0).Select(its => Array.Find(before, known => (nint)known.Veil.Window.Value == its.Window) ?? new(its.Wish, new((HWND)its.Window)))];
        foreach (var rival in s_rivals)
            if (!before.Contains(rival)) rival.Veil.Prepare();
        PInvoke.PostThreadMessage(_threadId, Look, 0, 0); // Win могли нажать раньше, чем появилась панель
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static void OnCloak(HWINEVENTHOOK hook, uint type, HWND window, int objectId, int childId, uint thread, uint time)
    {
        if (objectId != (int)OBJECT_IDENTIFIER.OBJID_WINDOW) return;
        foreach (var rival in s_rivals)
        {
            if (rival.Veil.Window != window) continue;
            if (type == PInvoke.EVENT_OBJECT_UNCLOAKED) Appear(rival);
            else if (rival == s_open) (s_isClosed, s_closedAt) = (true, Clock.Now);
            else if (s_open is null) rival.Veil.Prepare(); // а иначе прозрачность вернёт Finish
        }
    }

    /// <summary>
    /// Меню Windows выходит на экран, хотя клавиши отданы своей панели. Первая его точка видна не раньше чем через десять миллисекунд после этого события, и погасить окно успевают всегда: на экране не меняется ни один кадр (замерено 31.12.2026).
    /// </summary>
    static void Appear(Rival rival)
    {
        double now = Clock.Now;
        bool isKnown = rival == s_open && !s_isClosed || rival.Wish == WinWish.Search && IsOpen(WinWish.Start); // второе — строка поиска в самом «Пуске»
        if (!isKnown)
        {
            if (s_wish == WinWish.None && now - s_times[s_turn] < LimitTime) return;
            foreach (var its in s_rivals) // вместе с «Пуском» мгновением позже откроется и строка поиска
            {
                its.Veil.Dim();
                if (its.Veil.IsInvisible) continue;
                its.Veil.Prepare(); // окно новое, или прежний вид ему вернул кто-то другой
                its.Veil.Dim();
            }
            (s_open, s_openAt, s_isClosed) = (rival, now, false);
        }
        if (s_wish == WinWish.None) Go();
        else if (now - s_sentAt >= WayTime) Dismiss(isAnew: true); // просили раньше, чем оно открылось, и просьба прошла впустую
    }

    static bool IsOpen(WinWish which) => Array.Exists(s_rivals, which == WinWish.Start ? its => its.Wish == WinWish.Start && WindowsMenus.IsOpen(its.Veil.Window) : its => its.Wish == WinWish.Search && WindowsMenus.IsOpen(its.Veil.Window));

    /// <summary>
    /// Один шаг замены. Пока активно меню самой Windows, стать активным не может никто, даже с правом от сочетания: так она устроена. Поэтому сначала меню закрывают, а клавиатуру остров забирает в ту же миллисекунду, когда оно её отдаст.
    /// Делает это поток ловушки: основной бывает занят, а игра и вовсе может занять все ядра.
    /// Закрываясь, «Пуск» ещё полторы десятых секунды числится открытым, и если Win нажмут снова, события об этом не будет. Видно это по тому, что активным он стал ещё раз.
    /// </summary>
    static void Go()
    {
        double now = Clock.Now;
        if (s_wish != WinWish.None)
        {
            if (!IsFlyoutActive) TakeOver(now);
            else if (now - s_wantedAt >= Patience) s_wish = WinWish.None;
            else if (s_leftAt <= now) Dismiss(isAnew: true); // место уже уступали, но Win тем временем нажали снова
            else if (now - s_askedAt >= Insist) Dismiss();
        }
        else if (s_open is not null && !s_isClosed && IsMenuActive)
        {
            var wish = s_open.Wish == WinWish.Start && now < s_insteadUntil ? s_instead : s_open.Wish;
            s_insteadUntil = 0;
            Ask(wish);
        }
        if (s_open is not null && (s_isClosed ? now - s_closedAt >= Rest : now - s_openAt >= Patience)) Finish();
    }

    /// <summary>Просит меню или окошко Windows уступить место.</summary>
    static void Ask(WinWish wish)
    {
        double now = Clock.Now;
        if (now - s_times[s_turn] < LimitTime) return;
        s_openAt = s_wantedAt = s_times[s_turn] = now;
        s_turn = (s_turn + 1) % Limit;
        (s_wish, s_sentAt) = (wish, double.NegativeInfinity);
        if (IsDown(WinTap.S)) // Win+S ещё держат: повторы S печатались бы уже в своём поиске
        {
            Send(isAlone: false, ((VIRTUAL_KEY)WinTap.S, true));
            s_tap.HideS((uint)Environment.TickCount);
        }
        Dismiss(isAnew: true);
    }

    /// <summary>
    /// «Пуск» закрывает та же клавиша, что и открыла, и клавиатуру он отдаёт сразу. Остальное закрывает Escape, но сначала доигрывает свою анимацию. Не помогло — в следующий раз пробуют другую.
    /// Бывает, что активно меню, которое не открыто: либо откроется вот-вот, и тогда его ждут, либо Win нажимали слишком часто, и «Пуск» застрял на полпути. Тогда его сначала открывают, а закроет его <see cref="Appear"/>.
    /// </summary>
    static void Dismiss(bool isAnew = false)
    {
        if (isAnew) s_tries = 0;
        bool isFirst = s_tries++ % 2 == 0, isStart = IsOpen(WinWish.Start), isStuck = !isStart && !IsOpen(WinWish.Search) && IsMenuActive;
        (s_askedAt, s_leftAt) = (Clock.Now, double.PositiveInfinity);
        if (isStuck && s_tries == 1) return;
        var key = (isStuck ? !isFirst : isStart && isFirst) ? VIRTUAL_KEY.VK_LWIN : VIRTUAL_KEY.VK_ESCAPE;
        s_sentAt = s_askedAt;
        Send(isAlone: true, (key, false), (key, true));
    }

    /// <summary>Забирает клавиатуру невидимому окну острова: дальше основной поток успеет всё в своё время, а нажатия слышит уже ловушка.</summary>
    static void TakeOver(double now)
    {
        s_leftAt = Math.Min(s_leftAt, now);
        var active = PInvoke.GetForegroundWindow();
        if (active.IsNull && now - s_leftAt < NameTime || !PInvoke.SetForegroundWindow(s_shell) && now - s_leftAt < TakeTime) return; // через миллисекунду ещё раз
        s_lender = active;
        nint about = Math.Min((int)((now - s_wantedAt) * 1000), 0xFFFF) | (s_wantedAt - s_heardAt < AnswerTime ? 1 << 16 : 0) | s_tries << 17;
        PInvoke.PostMessage(s_shell, ShellMessages.TakenOver, (nuint)s_wish, about);
        s_wish = WinWish.None;
    }

    /// <summary>Закрылось. А если своё так и не вышло, пусть будет видно чужое: совсем без меню человек остаться не должен.</summary>
    static void Finish()
    {
        foreach (var rival in s_rivals) rival.Veil.Prepare();
        s_open = null;
    }

    /// <summary>Последнее, что остров делает перед падением: меню Windows могли как раз погасить.</summary>
    public static void Restore()
    {
        foreach (var rival in s_rivals) rival.Veil.Return();
    }

    public void Dispose()
    {
        if (_thread is not null) Stop();
        _shell.HotkeyPressed -= OnHotkey;
        _shell.HotkeyDue -= OnHotkeyDue;
        _shell.Taken -= OnTaken;
    }
}
