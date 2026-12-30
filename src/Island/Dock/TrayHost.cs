using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Island.Core;
using Island.Core.Dock;
using Island.Interop;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.System.DataExchange;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Island.Dock;

/// <summary>
/// Значки программ у часов. Программы рассказывают о них окну класса Shell_TrayWnd, которое найдут первым, а первым находится то, что выше других.
/// Поэтому над панелью Windows стоит такое же невидимое окно острова. Всё услышанное оно пересказывает настоящей панели: ей показывать окошки программ сейчас и сами значки потом.
/// Окно это принадлежит самой панели, и Windows всегда держит его прямо над ней. Иначе, пока открыт «Пуск», панель поднималась бы в слой, куда чужим окнам хода нет, и сказанное в эти минуты шло бы мимо острова.
/// Живёт окно в своём потоке: проводник бывает зависшим, и ждать его может только программа, которая с ним говорит.
/// </summary>
sealed unsafe class TrayHost : ITrayIcons, IDisposable
{
    const string ClassName = "Shell_TrayWnd", IconsClass = "TrayNotifyWnd", WatchClass = Program.Name + ".TrayWatch", TaskBand = "TaskbandHWND";
    /// <summary>С этим wParam приходит TaskbarCreated, которое разослал сам остров. У проводника там ноль, а программы туда не смотрят.</summary>
    const nuint Announcement = 0x49534C44;
    /// <summary>Столько миллисекунд проводник может думать над ответом. Дольше программа не ждёт, хотя сам значок остров уже показал.</summary>
    const uint Patience = 2000;
    /// <summary>Живой проводник отвечает за доли миллисекунды.</summary>
    const uint Glance = 30;
    /// <summary>Раз в столько миллисекунд проверять, не появилась ли панель и не ожила ли. В остальное время опроса нет: о переменах говорят события, а на всякий случай остров проверяет место сам, см. <see cref="Check"/>.</summary>
    const uint CheckInterval = 5000;
    /// <summary>То же, пока проводник собирает свою панель.</summary>
    const uint BuildInterval = 500;
    /// <summary>
    /// Столько секунд новый проводник запускается сам, и чужое окно вместо своей панели ему в это время лучше не находить. Программы из автозагрузки он начинает открывать позже.
    /// Если панели на экране нет и через полминуты, её прячет другая программа.
    /// </summary>
    const double Building = 5, Built = 30;

    // Окна и ловушки зовут обработчик в своём потоке, а поток у каждого экземпляра свой.
    [ThreadStatic] static TrayHost? s_instance;

    readonly SynchronizationContext _ui = SynchronizationContext.Current!;
    readonly TrayList _list = new(); // им пользуются два потока, поэтому только под замком
    readonly uint _taskbarCreated = PInvoke.RegisterWindowMessage("TaskbarCreated");
    volatile TrayItem[] _items = [];
    volatile bool _isDisposed;
    int _isTelling;
    HWND _watch, _real;
    volatile nint _window;
    HWND _icons;
    HWINEVENTHOOK _hook;
    bool _isSilent, _hasMissed; // панель Windows молчит; пропустила что-нибудь с прошлого Announce
    HWND _announced; // об этой панели проводник уже объявил
    bool _isEarly; // панель есть, но проводник её ещё собирает
    long _until; // до какого времени ждёт самая первая из вложенных друг в друга просьб; 0 — не ждёт никто
    // Ставятся разом, а читаются из другого потока.
    volatile Tuple<Rectangle, Rectangle>? _place;
    volatile Tuple<TrayKey, Point>? _pressed;

    public TrayHost() => new Thread(Run) { IsBackground = true, Name = "Tray" }.Start();

    public IReadOnlyList<TrayItem> Items => _items;
    public event Action? Changed;

    /// <summary>Это TaskbarCreated разослал остров, чтобы программы рассказали о себе заново. Проводник не перезапускался, и своё восстанавливать не нужно.</summary>
    public static bool IsAnnouncement(WPARAM w) => w.Value == Announcement;

    /// <summary>Настоящая панель Windows. FindWindow, пока значки собирает остров, находит не её.</summary>
    public static HWND FindReal()
    {
        HWND window = default;
        while (true)
        {
            window = PInvoke.FindWindowEx(default, window, ClassName, null);
            if (window.IsNull || !IsOwn(window)) return window;
        }
    }

    /// <summary>Где на экране панель острова и её карточка значков или кнопка, которая эту карточку открывает: программы ставят рядом свои окошки.</summary>
    public void Place(Rectangle panel, Rectangle icons)
    {
        _place = Tuple.Create(panel, icons);
        if (_window != 0) Check();
    }

    public void Press(TrayItem item, TrayPress press, Point at)
    {
        var window = new HWND(item.Key.Window);
        if (press is not (TrayPress.Enter or TrayPress.Leave))
        {
            // Без этого разрешения программа не сможет стать активной, и её меню не закроется щелчком мимо него. А иные без него меню и не покажут.
            uint process;
            bool isAllowed = PInvoke.GetWindowThreadProcessId(window, &process) != 0 && PInvoke.AllowSetForegroundWindow(process);
            Log.Write("панель", $"щелчок по значку {Path.GetFileName(WindowOwner.PathOf(window))}: {press}, версия {item.Version}, выйти вперёд ей можно: {isAllowed}");
        }
        _pressed = Tuple.Create(item.Key, at);
        if (item.Callback == 0) return;
        foreach (var (w, l) in TrayMessages.For(item, press, at)) PInvoke.SendNotifyMessage(window, item.Callback, w, l);
    }

    /// <summary>Убирает значки программ, которые оборвали. Windows о них не сообщает, поэтому зовут это в затишье и перед показом карточки.</summary>
    public void Sweep()
    {
        lock (_list)
        {
            if (!_list.Sweep(window => PInvoke.IsWindow(new(window)))) return;
            _items = _list.Visible;
        }
        Tell();
    }

    /// <summary>Окно исчезнет чуть позже, когда поток договорит с проводником. Ждать этого незачем: проводник всё знает, и программы перейдут к нему сами.</summary>
    public void Dispose()
    {
        _isDisposed = true;
        if (!_watch.IsNull) PInvoke.PostMessage(_watch, PInvoke.WM_CLOSE, default, default);
    }

    /// <summary>Проверить, стоит ли своё окно выше панели Windows. Зовут это, когда сменилось активное окно и в затишье.</summary>
    public void Check()
    {
        if (!_watch.IsNull) PInvoke.PostMessage(_watch, PInvoke.WM_TIMER, default, default);
    }

    void Run()
    {
        s_instance = this;
        _watch = Create(WatchClass, WINDOW_STYLE.WS_POPUP, default); // обычное окно, а не «только для сообщений»: иначе не придёт TaskbarCreated
        if (!_isDisposed) Look();
        MSG message;
        while (!_isDisposed && PInvoke.GetMessage(&message, default, 0, 0).Value > 0) PInvoke.DispatchMessage(&message);
        Lower();
        PInvoke.DestroyWindow(_watch);
        s_instance = null;
    }

    /// <param name="parent">Для дочернего окна — в чём оно лежит, для обычного — кому принадлежит.</param>
    static HWND Create(string name, WINDOW_STYLE style, HWND parent)
    {
        var instance = PInvoke.GetModuleHandle(default(PCWSTR));
        fixed (char* text = name)
        {
            var windowClass = new WNDCLASSEXW { cbSize = (uint)sizeof(WNDCLASSEXW), lpfnWndProc = &WindowProcedure, hInstance = instance, lpszClassName = text };
            PInvoke.RegisterClassEx(&windowClass);
            return PInvoke.CreateWindowEx(WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE, text, null, style, 0, 0, 0, 0, parent, default, instance, null);
        }
    }

    /// <summary>
    /// Окно острова есть, только пока есть и настоящая панель: новый проводник, который увидел бы чужую, мог бы решить, что своя не нужна.
    /// Заодно окно возвращается на своё место: панель Windows время от времени поднимает себя сама.
    /// </summary>
    void Look()
    {
        Compare();
        Wait();
    }

    /// <summary>Посреди чужой просьбы своё окно не убирают: ответить на неё стало бы нечем.</summary>
    void LookSafely()
    {
        if (_until == 0) Look();
        else Check();
    }

    /// <summary>Опрос нужен, только пока чего-то ждут: новой панели или чтобы ответила зависшая.</summary>
    void Wait()
    {
        if (_real.IsNull || _hasMissed) PInvoke.SetTimer(_watch, 1, _isEarly ? BuildInterval : CheckInterval, null);
        else PInvoke.KillTimer(_watch, 1);
    }

    void Compare()
    {
        var real = FindReal();
        _isEarly = real != _real && !real.IsNull && !IsBuilt(real);
        if (_isEarly) real = default;
        if (real != _real || real.IsNull)
        {
            Lower();
            _real = real;
            if (!real.IsNull) Raise();
            return;
        }
        // Не дождавшись ответа, Windows отзывает сообщение, и проводник о нём уже не узнает. Когда он оживёт, программы повторят всё сами.
        if (_hasMissed && Ask(PInvoke.WM_NULL, default, default, Glance) is not null)
        {
            _isSilent = _hasMissed = false;
            Announce();
        }
        // Место на экране: программы ставят свои окошки, спросив размер панели у FindWindow и GetWindowRect.
        RECT panel, icons = default;
        PInvoke.GetWindowRect(real, &panel);
        var realIcons = PInvoke.FindWindowEx(real, default, IconsClass, null);
        if (!realIcons.IsNull) PInvoke.GetWindowRect(realIcons, &icons);
        if (_place is var (ownPanel, ownIcons)) (panel, icons) = (ownPanel, ownIcons);
        // Через это окно ITaskbarList передаёт проводнику значки поверх кнопок и ход загрузки. Ищет его каждая программа у первой попавшейся панели.
        var band = PInvoke.GetProp(real, TaskBand);
        if (PInvoke.GetProp(Window, TaskBand) != band) PInvoke.SetProp(Window, TaskBand, band);

        RECT now;
        PInvoke.GetWindowRect(Window, &now);
        bool isFirst = PInvoke.FindWindow(ClassName, null) == Window;
        if (isFirst && ((Rectangle)now).Equals((Rectangle)panel)) return;
        PInvoke.SetWindowPos(Window, HWND.HWND_TOPMOST, panel.left, panel.top, panel.right - panel.left, panel.bottom - panel.top, SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOOWNERZORDER);
        PInvoke.SetWindowPos(_icons, default, icons.left - panel.left, icons.top - panel.top, icons.right - icons.left, icons.bottom - icons.top, SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_NOZORDER);
        if (!isFirst) Log.Write("панель", $"место над панелью Windows возвращено: {PInvoke.FindWindow(ClassName, null) == Window}");
    }

    /// <summary>Готова ли панель принимать значки: проводник либо объявил об этом, либо уже показал её.</summary>
    bool IsBuilt(HWND real) => WindowOwner.AgeOf(real) is var age && (age > Built || age > Building && (real == _announced || PInvoke.IsWindowVisible(real)));

    HWND Window => new(_window);

    void Raise()
    {
        var window = Create(ClassName, WINDOW_STYLE.WS_POPUP, _real);
        bool isOwned = !window.IsNull;
        if (!isOwned) window = Create(ClassName, WINDOW_STYLE.WS_POPUP, default); // тогда за местом следит только Compare
        _icons = Create(IconsClass, WINDOW_STYLE.WS_CHILD, window);
        // Программам с меньшими правами, чем у острова, Windows иначе не даст ничего ему сказать.
        foreach (uint message in (uint[])[PInvoke.WM_COPYDATA, PInvoke.WM_COMMAND]) PInvoke.ChangeWindowMessageFilterEx(window, message, WINDOW_MESSAGE_FILTER_ACTION.MSGFLT_ALLOW, null);
        _window = window;
        uint process, thread = PInvoke.GetWindowThreadProcessId(_real, &process);
        _hook = PInvoke.SetWinEventHook(PInvoke.EVENT_OBJECT_DESTROY, PInvoke.EVENT_OBJECT_LOCATIONCHANGE, default(HMODULE), &OnEvent, process, thread, PInvoke.WINEVENT_OUTOFCONTEXT);
        Compare();
        Log.Write("панель", $"значки программ собирает остров, первым найдено его окно: {PInvoke.FindWindow(ClassName, null) == Window}, при панели Windows: {isOwned}");
        Announce();
    }

    void Lower()
    {
        if (!_hook.IsNull) PInvoke.UnhookWinEvent(_hook);
        _hook = default;
        if (_window == 0) return;
        PInvoke.RemoveProp(Window, TaskBand);
        PInvoke.DestroyWindow(Window);
        _window = 0;
    }

    /// <returns>Ответ программе.</returns>
    LRESULT Hear(uint message, WPARAM w, LPARAM l)
    {
        if (message != PInvoke.WM_COPYDATA) return Pass(message, w, l, default);
        var data = (COPYDATASTRUCT*)l.Value;
        var body = data is null || data->lpData is null ? default : new ReadOnlySpan<byte>(data->lpData, (int)data->cbData);
        if (data is not null && data->dwData == 3 && Locate(body) is { } place) return place;
        if (data is null || data->dwData != 1 || TrayNote.Read(body) is not { } note) return Pass(message, w, l, default);

        // Фокус просят вернуть значкам после меню, закрытого с клавиатуры. Настоящая панель получила бы его, невидимая.
        if (note.Command == TrayCommand.SetFocus) return new(1);
        bool isKnown = false, isOwn = IsOwn(new(note.Key.Window));
        // Сейчас, а не потом: программа вправе уничтожить значок, едва получит ответ.
        var icon = note.CarriesIcon && !isOwn ? Draw(new(note.Icon)) : null;
        if (!isOwn)
        {
            bool isChanged;
            lock (_list)
            {
                isKnown = _list.Apply(note, icon, out isChanged);
                if (isChanged) _items = _list.Visible;
            }
            if (isChanged) Tell();
        }
        // Проводник о значке уже знает, если программа добавляет его по просьбе острова, и отвечает отказом. Программа приняла бы его за неудачу.
        var answer = Pass(message, w, l, new(isKnown ? 1 : 0));
        if (!isOwn && !isKnown && answer.Value != 0) Adopt(note, icon);
        return note.Command == TrayCommand.Add && isKnown ? new(1) : answer;
    }

    /// <summary>Проводник такой значок знает, а остров о нём ещё не слышал: программа добавила его раньше и по просьбе не повторила.</summary>
    void Adopt(TrayNote note, Picture? icon)
    {
        lock (_list)
        {
            if (!_list.Adopt(note, icon)) return;
            _items = _list.Visible;
        }
        Tell();
        PInvoke.SendNotifyMessage(new(note.Key.Window), _taskbarCreated, Announcement, default); // пусть назовёт и версию: от неё зависит, как говорить ей о мыши
    }

    /// <summary>
    /// Пересказывает настоящей панели. Пока она думает, окно продолжает отвечать: оно принадлежит ей, и, переставляя себя, она ждала бы его, а оно её. Просьбы других программ при этом вкладываются одна в другую,
    /// поэтому срок у них общий. Замолчавшую панель ждёт только первая программа, следующие лишь проверяют, не ожила ли она.
    /// </summary>
    LRESULT Pass(uint message, WPARAM w, LPARAM l, LRESULT otherwise)
    {
        if (!PInvoke.InSendMessage())
        {
            PInvoke.PostMessage(_real, message, w, l);
            return default;
        }
        if (Ask(message, w, l, _isSilent ? Glance : Patience) is { } answer)
        {
            _isSilent = false;
            return answer;
        }
        if (!_isSilent) Log.Write("панель", $"панель Windows не ответила на сообщение {message:x}");
        _isSilent = _hasMissed = true;
        Wait();
        return otherwise;
    }

    LRESULT? Ask(uint message, WPARAM w, LPARAM l, uint patience)
    {
        nuint answer;
        long now = Environment.TickCount64;
        bool isFirst = _until == 0;
        if (isFirst) _until = now + patience;
        else patience = (uint)Math.Clamp(_until - now, 1, patience);
        bool isAnswered = PInvoke.SendMessageTimeout(_real, message, w, l, SEND_MESSAGE_TIMEOUT_FLAGS.SMTO_ABORTIFHUNG, patience, &answer).Value != 0;
        if (isFirst) _until = 0;
        return isAnswered ? new((nint)answer) : null;
    }

    /// <summary>Уже стоящие значки Windows не отдаёт. Но после перезапуска проводника программы добавляют их заново, и узнают они о нём из этого сообщения.</summary>
    void Announce() => PInvoke.SendNotifyMessage(HWND.HWND_BROADCAST, _taskbarCreated, Announcement, default);

    /// <summary>Где значок: настоящая панель назвала бы место, которого на экране нет. Тот, по которому щёлкнули, стоит под курсором, остальные — в своей карточке.</summary>
    LRESULT? Locate(ReadOnlySpan<byte> body)
    {
        if (TrayQuestion.Read(body) is not { } question) return null;
        lock (_list) if (_list[question.Key] is null) return null;
        Rectangle place;
        if (_pressed is var (key, at) && (key.Guid != default ? key.Guid == question.Key.Guid : key == question.Key)) place = new(at.X - 8, at.Y - 8, 16, 16);
        else if (_place is var (_, icons)) place = icons;
        else return null;
        return new((nint)(question.IsAboutSize ? TrayMessages.Pack(place.Width, place.Height) : TrayMessages.Pack(place.Left, place.Top)));
    }

    /// <summary>Сколько бы изменений ни случилось, пока поток интерфейса занят, событие будет одно.</summary>
    void Tell()
    {
        if (Interlocked.Exchange(ref _isTelling, 1) == 1) return;
        _ui.Post(_ =>
        {
            Volatile.Write(ref _isTelling, 0);
            if (!_isDisposed) Changed?.Invoke();
        }, null);
    }

    static bool IsOwn(HWND window)
    {
        uint process;
        return PInvoke.GetWindowThreadProcessId(window, &process) != 0 && process == (uint)Environment.ProcessId;
    }

    static Picture? Draw(HICON icon)
    {
        ICONINFO parts;
        if (icon.IsNull || !PInvoke.GetIconInfo(icon, &parts)) return null;
        var mask = Read(parts.hbmMask, out int width, out int height);
        byte[]? color = null;
        if (parts.hbmColor.IsNull) height /= 2;
        else color = Read(parts.hbmColor, out width, out height);
        PInvoke.DeleteObject(parts.hbmMask);
        if (!parts.hbmColor.IsNull) PInvoke.DeleteObject(parts.hbmColor);
        return TrayPicture.Compose(color, mask, width, height);
    }

    static byte[] Read(HBITMAP bitmap, out int width, out int height)
    {
        BITMAP shape;
        PInvoke.GetObject(bitmap, sizeof(BITMAP), &shape);
        (width, height) = (shape.bmWidth, shape.bmHeight);
        var pixels = new byte[4 * width * height];
        var info = new BITMAPINFO();
        info.bmiHeader.biSize = (uint)sizeof(BITMAPINFOHEADER);
        (info.bmiHeader.biWidth, info.bmiHeader.biHeight) = (width, -height); // минус: строки сверху вниз
        (info.bmiHeader.biPlanes, info.bmiHeader.biBitCount) = (1, 32);
        var screen = PInvoke.GetDC(default);
        fixed (byte* bits = pixels) PInvoke.GetDIBits(screen, bitmap, 0, (uint)height, bits, &info, DIB_USAGE.DIB_RGB_COLORS);
        PInvoke.ReleaseDC(default, screen);
        return pixels;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static void OnEvent(HWINEVENTHOOK hook, uint kind, HWND window, int target, int child, uint thread, uint time)
    {
        // О перемене порядка Windows говорит от имени рабочего стола, об остальном — от имени самой панели.
        if (s_instance is { } host && (kind == PInvoke.EVENT_OBJECT_REORDER || window == host._real && target == (int)OBJECT_IDENTIFIER.OBJID_WINDOW)) host.LookSafely();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static LRESULT WindowProcedure(HWND window, uint message, WPARAM w, LPARAM l)
    {
        if (s_instance is not { } host) return PInvoke.DefWindowProc(window, message, w, l);
        if (window == host._watch)
        {
            if (message == PInvoke.WM_CLOSE) return default; // цикл уже знает, что пора
            if (message == PInvoke.WM_TIMER) host.Look();
            else if (message == host._taskbarCreated && !IsAnnouncement(w))
            {
                host._announced = FindReal();
                host.LookSafely();
            }
        }
        else if (window == host.Window && host._window != 0)
        {
            // Панель Windows прячут и показывают и другие программы, а находят они эту. Невидимой она остаётся всегда.
            if (message == PInvoke.WM_WINDOWPOSCHANGING) ((WINDOWPOS*)l.Value)->flags &= ~SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW;
            // WM_CLOSE панель Windows понимает как просьбу выключить компьютер, а острову его шлют, когда просят закрыться все его окна (taskkill): дальше оно не идёт.
            else if (message == PInvoke.WM_CLOSE) return default;
            // Сообщения с именами рассылают всем окнам сразу, и настоящая панель их уже получила.
            else if (message is PInvoke.WM_COPYDATA or PInvoke.WM_COMMAND or PInvoke.WM_SYSCOMMAND or PInvoke.WM_HOTKEY or (>= PInvoke.WM_USER and < 0xC000)) return host.Hear(message, w, l);
        }
        return PInvoke.DefWindowProc(window, message, w, l);
    }
}
