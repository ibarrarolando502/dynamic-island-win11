using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Island.Core;
using Island.Core.Dock;
using Island.Core.Keys;
using Island.Interop;
using Island.Rendering;
using Island.Services;
using Island.Settings;
using Island.Shell;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Island.Dock;

/// <summary>
/// Своя панель задач вместо панели Windows: по одной на каждом экране, где была та. Создаётся, когда её включают, и пока она есть, панель Windows не видна.
/// Меню «Пуск» остаётся от самой Windows и открывается над ней, как и раньше.
/// </summary>
sealed class DockHost : IDisposable
{
    const double Never = double.PositiveInfinity;
    /// <summary>Экраны переключаются в несколько шагов, и собирать панели заново стоит после последнего.</summary>
    const double ScreensDelay = 0.4;
    /// <summary>Столько секунд ещё верно то, что узнали для карточки звука и сети: курсор пробегает над значками то и дело.</summary>
    const double FreshTime = 3;
    /// <summary>Через столько секунд после панели готовят «Пуск»: сразу при входе в Windows компьютеру и так есть чем заняться.</summary>
    const double StartDelay = 6;
    /// <summary>Столько живут прежние панели: у их пружин должен пройти хотя бы кадр, см. Animations.</summary>
    const double RetiredTime = 2;

    readonly MessageLoop _loop;
    readonly MessageLoop.Alarm _refresh, _arrange, _forget, _prepareStart;
    readonly Action<IslandAction> _run;
    readonly AppSettings _settings = new();
    readonly List<DockBar> _bars = [];
    object? _retired;
    bool _isStale, _hadLitter;
    double _preparedAt = double.NegativeInfinity;
    nint _foreground;
    HWND _start;
    readonly HWINEVENTHOOK _cloaks;
    static DockHost? s_instance; // системный обработчик не принимает свой параметр
    (Rectangle Panel, Rectangle Icons) _corners; // то, что о панели уже сказано программам

    /// <param name="run">Просит остров сделать то, что он умеет: открыть календарь, поменять громкость.</param>
    public DockHost(MessageLoop loop, Painter painter, IslandServices island, DockServices services, Action<IslandAction> run)
    {
        (_loop, Painter, Island, Services, _run) = (loop, painter, island, services, run);
        _refresh = loop.CreateAlarm(Refresh);
        _arrange = loop.CreateAlarm(_ => Arrange());
        _forget = loop.CreateAlarm(_ => _retired = null);
        _prepareStart = loop.CreateAlarm(_ =>
        {
            Services.Keys.Renew(); // при входе в Windows компьютеру бывает не до нас, и ловушку она могла снять
            _bars.Find(bar => bar.IsMain)?.PrepareStart();
        });
        IsTransparent = WindowsLook.IsTransparent;
        Choice = new(_settings.QuickLayout, _settings.QuickItems);
        services.Apps.Changed += Refresh;
        services.Apps.Renamed += OnRenamed;
        services.Tray.Changed += OnTrayChanged;
        services.Network.Changed += Refresh;
        services.Language.Changed += Refresh;
        services.Radios.Changed += OnRadiosChanged;
        services.Wifi.Changed += Refresh;
        services.Bluetooth.Changed += Refresh;
        services.Quiet.Changed += Refresh;
        services.Switches.Changed += Refresh;
        services.Mixer.Changed += Refresh;
        services.Spatial.Changed += Refresh;
        services.Search.Changed += Refresh;
        services.Start.Changed += Refresh;
        services.Keys.Pressed += OnWinKey;
        ReadSettings();
        island.Microphone.Changed += Refresh;
        island.Volume.Changed += Refresh;
        island.Volume.DeviceChanged += Refresh;
        island.Power.Changed += Refresh;
        island.Devices.Changed += OnOutputsChanged;
        DockWindow.ScreensChanged += OnScreensChanged;
        s_instance = this;
        _cloaks = HookCloaks();
        Arrange();
    }

    static unsafe HWINEVENTHOOK HookCloaks() => PInvoke.SetWinEventHook(PInvoke.EVENT_OBJECT_CLOAKED, PInvoke.EVENT_OBJECT_UNCLOAKED, default(HMODULE), &OnCloak, 0, 0, PInvoke.WINEVENT_OUTOFCONTEXT | PInvoke.WINEVENT_SKIPOWNPROCESS);

    public Painter Painter { get; }
    public IslandServices Island { get; }
    public DockServices Services { get; }
    public bool IsTransparent { get; private set; }
    /// <summary>Любое своё окно: от его имени кладут в буфер обмена.</summary>
    public nint Window => _bars.Count > 0 ? _bars[0].Hwnd : 0;

    /// <summary>Экран, на котором открыты «Пуск», поиск, быстрые настройки или центр уведомлений; 0, если ничего не открыто. Панель на нём должна быть видна.</summary>
    public nint FlyoutMonitor { get; private set; }
    public bool IsStartOpen { get; private set; }

    /// <summary>Панель поработала, и за ней стоит прибрать, когда всё утихнет.</summary>
    public required Action Worked { get; init; }
    /// <summary>Открывает настройки самой панели.</summary>
    public required Action OpenSettings { get; init; }
    /// <summary>Вернуть панель Windows.</summary>
    public required Action TurnOff { get; init; }

    public void OpenCalendar() => _run(IslandAction.Calendar);

    public void ChangeVolume(int steps)
    {
        for (int i = 0; i < Math.Abs(steps); i++) _run(steps > 0 ? IslandAction.VolumeUp : IslandAction.VolumeDown);
    }

    /// <summary>Что оставлено на карточке звука и сети и в каком порядке; у панелей всех экранов это одно и то же.</summary>
    public QuickChoice Choice { get; }

    public void Choose(QuickItem item, bool isShown)
    {
        Choice[item] = isShown;
        Remember();
    }

    /// <summary>Переставляет плитку на место другой.</summary>
    public void Move(QuickItem tile, QuickItem place)
    {
        if (Choice.Move(tile, place)) Remember();
    }

    public void ResetChoice()
    {
        Choice.Reset();
        Remember();
    }

    void Remember()
    {
        if (!Services.IsDemo) (_settings.QuickLayout, _settings.QuickItems) = (Choice.Lines, Choice.OlderLines);
        Refresh();
    }

    /// <summary>Щёлкнули там, откуда панели об этом не узнать: по острову или по панели другого экрана.</summary>
    /// <param name="except">Панель, по которой щёлкнули: со своим меню она разберётся сама.</param>
    public void CloseMenus(DockBar? except = null)
    {
        foreach (var bar in _bars) if (bar != except) bar.CloseMenu();
    }

    // Что видно на карточке над панелью, то показывать ещё и острову незачем.
    public bool ShowsVolume => _bars.Exists(bar => bar.ShowsVolume);
    public bool ShowsBrightness => _bars.Exists(bar => bar.ShowsBrightness);

    /// <summary>Карточку звука и сети вот-вот откроют: пора узнать то, о чём в остальное время не спрашивают. Отвечают на это не сразу, а к щелчку ответ уже будет.</summary>
    public void PrepareQuick()
    {
        double now = Clock.Now;
        if (now - _preparedAt < FreshTime) return;
        _preparedAt = now;
        Island.Devices.Load();
        Services.Radios.Load();
        LoadGadgets();
        Services.Quiet.Load();
        Services.Switches.Load(Choice.Tiles);
        Services.Network.Refresh();
    }

    /// <summary>Карточку начали править: пора узнать, что ещё на неё можно поставить.</summary>
    public void PrepareCatalog() => Services.Switches.Load(Enum.GetValues<QuickItem>());

    /// <summary>Устройства спрашивают, только если Bluetooth включён: иначе о них и сказать нечего, а память на них ушла бы.</summary>
    void LoadGadgets()
    {
        if (IsOn(RadioKind.Bluetooth)) Services.Bluetooth.Load();
    }

    bool IsOn(RadioKind kind) => Services.Radios.StatusOf(kind) is { IsOn: true, IsBusy: false };

    void OnRadiosChanged()
    {
        if (Clock.Now - _preparedAt < FreshTime) LoadGadgets(); // курсор уже у значка, а о том, что Bluetooth включён, узнали только теперь
        if (Services.Switches[QuickItem.Airplane] is not null) Services.Switches.Load([QuickItem.Airplane]); // стоит включить один из передатчиков, и режим полёта кончился
        Refresh();
    }

    void OnOutputsChanged()
    {
        if (_bars.Exists(bar => bar.IsQuickOpen)) Services.Spatial.Load(Island.Devices.Current?.Id ?? ""); // у каждого выхода он свой
        Refresh();
    }

    /// <summary>Карточку открыли: пространственный звук понадобится на соседней странице.</summary>
    public void OnQuickOpened() => Services.Spatial.Load(Island.Devices.Current?.Id ?? "");

    // ---- Экраны ----

    /// <summary>Приходит и от самих панелей, и от острова: его окно есть всегда, даже если на миг не осталось ни одного экрана и ни одной панели.</summary>
    public void OnScreensChanged() => _arrange.Due = Clock.Now + ScreensDelay;

    /// <summary>В настройках что-то поменяли: видно это должно быть сразу.</summary>
    public void ReadSettings()
    {
        Services.Keys.IsOn = _settings.CatchesWin;
        _buttons = [.. Enum.GetValues<DockButton>().Where(button => _settings.HasButton(button) && (button != DockButton.Widgets || Widgets.AreHere))];
        Refresh();
    }

    DockButton[] _buttons = [];
    /// <summary>Видна ли на панелях эта кнопка.</summary>
    public bool Shows(DockButton button) => _buttons.Contains(button);

    /// <summary>Собирает панели заново: сменился язык, а надписи на них уже нарисованы.</summary>
    public void Rebuild()
    {
        _isStale = true;
        Arrange();
    }

    /// <summary>Ставит по панели на каждый экран. Если экраны прежние, ничего не меняется.</summary>
    void Arrange()
    {
        var monitors = Monitors();
        if (monitors.Count == 0)
        {
            _arrange.Due = Clock.Now + 1; // экраны как раз переключаются: прежние панели пусть подождут
            return;
        }
        if (!_isStale && _bars.Count == monitors.Count && _bars.TrueForAll(bar => monitors.Contains(bar.Place)))
        {
            Refresh();
            return;
        }
        var before = _bars.ToArray();
        _retired = (_retired, before);
        _forget.Due = Clock.Now + RetiredTime;
        // Игру со своим разрешением «Пуск» сворачивает, и экран меняется уже под ним: тогда он открывается снова, на новой панели.
        bool? opened = Array.Find(before, bar => bar.IsMain)?.Opened;
        if (opened is null) foreach (var bar in before) bar.Dispose();
        _bars.Clear();
        _isStale = false;
        foreach (var (monitor, _, _) in monitors) _bars.Add(new(this, monitor));
        if (opened is { } isStart)
        {
            var main = _bars.Find(bar => bar.IsMain);
            main?.TakeFocus(); // от прежней прямо к новой: чужому окну Windows её потом не отдала бы обратно
            foreach (var bar in before) bar.Dispose();
            main?.Toggle(isStart);
        }
        _prepareStart.Due = Clock.Now + Math.Max(StartDelay, Setup.SignIn.CalmIn);
        Log.Write("панель", $"экранов: {_bars.Count}");
        Refresh();
    }

    /// <summary>Где Windows держала бы свою панель: на всех экранах или только на основном, смотря по её параметрам.</summary>
    static unsafe List<(nint, Rectangle, float)> Monitors()
    {
        var all = new List<(nint, Rectangle, float)>();
        var list = GCHandle.Alloc(all);
        PInvoke.EnumDisplayMonitors(default, null, &Add, GCHandle.ToIntPtr(list));
        list.Free();
        return all;

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        static BOOL Add(HMONITOR monitor, HDC context, RECT* place, LPARAM list)
        {
            const uint primary = 1;
            var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
            if (!PInvoke.GetMonitorInfo(monitor, ref info) || (info.dwFlags & primary) == 0 && !WindowsLook.HasTaskbarOnEveryScreen) return true;
            PInvoke.GetDpiForMonitor(monitor, Windows.Win32.UI.HiDpi.MONITOR_DPI_TYPE.MDT_EFFECTIVE_DPI, out uint dpi, out _);
            var area = info.rcMonitor;
            ((List<(nint, Rectangle, float)>)GCHandle.FromIntPtr(list).Target!).Add(((nint)monitor.Value, Rectangle.FromLTRB(area.left, area.top, area.right, area.bottom), dpi / 96f));
            return true;
        }
    }

    // ---- События ----

    public void Refresh() => Refresh(Clock.Now);

    void Refresh(double now)
    {
        double next = Never;
        foreach (var bar in _bars) next = Math.Min(next, bar.Update(now));
        _refresh.Due = next;
        Services.Apps.ReadsTitles = _bars.Exists(bar => bar.ShowsWindows);
        Services.Mixer.Watch(_bars.Exists(bar => bar.NeedsMixer));
        bool isWifi = IsOn(RadioKind.Wifi), isBluetooth = IsOn(RadioKind.Bluetooth);
        Services.Wifi.Watch(isWifi && _bars.Exists(bar => bar.NeedsNetworks));
        Services.Wifi.Search(isWifi && _bars.Exists(bar => bar.ShowsNetworks));
        Services.Bluetooth.Watch(isBluetooth && _bars.Exists(bar => bar.IsQuickOpen));
        Services.Bluetooth.Search(isBluetooth && _bars.Exists(bar => bar.ShowsSearch));
        bool hasLitter = _bars.Exists(bar => bar.HasLitter);
        if (hasLitter && !_hadLitter) Worked();
        _hadLitter = hasLitter;
        // Программы ставят свои окошки у значка или у панели, а спрашивают о них Windows: пусть она называет нашу.
        if (Services.Tray is not TrayHost tray || _bars.Find(bar => bar.IsMain) is not { } main || main.Corners == _corners) return;
        _corners = main.Corners;
        tray.Place(_corners.Panel, _corners.Icons);
    }

    // Значки у часов и заголовки окон меняются часто, а видны только в открытой карточке.
    void OnTrayChanged()
    {
        if (_bars.Exists(bar => bar.ShowsTray)) Refresh();
    }

    void OnRenamed()
    {
        if (_bars.Exists(bar => bar.ShowsWindows)) Refresh();
    }

    /// <summary>Нажали Win или Win+S. Как и у Windows, открывается на основном экране.</summary>
    void OnWinKey(WinWish wish)
    {
        if ((_bars.Find(bar => bar.IsMain) ?? _bars.FirstOrDefault()) is not { } main) return;
        CloseMenus(except: main);
        main.Toggle(isStart: wish == WinWish.Start);
    }

    /// <summary>Сменилось активное окно. Приходит от каждой панели, но считается один раз.</summary>
    public void OnForegroundChanged()
    {
        foreach (var bar in _bars) bar.OnForegroundChanged();
        Refresh();
        var window = PInvoke.GetForegroundWindow();
        if (window == _foreground) return;
        _foreground = window;
        (Services.Tray as TrayHost)?.Check();
        LookAtFlyouts();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static void OnCloak(HWINEVENTHOOK hook, uint type, HWND window, int objectId, int childId, uint thread, uint time)
    {
        if (objectId == (int)OBJECT_IDENTIFIER.OBJID_WINDOW) s_instance?.LookAtFlyouts();
    }

    /// <summary>
    /// Что из окошек Windows открыто и где. «Пуск» открывается вместе с поиском, и активным становится поиск, поэтому «Пуск» узнаётся по своему окну: закрытое, оно никуда не девается, а только скрыто самой системой.
    /// </summary>
    unsafe void LookAtFlyouts()
    {
        var window = StartWindow;
        bool isStart = !window.IsNull && PInvoke.IsWindowVisible(window) && ToastWindow.IsShown(window);
        if (!isStart) window = PInvoke.GetForegroundWindow();
        nint monitor = isStart || ToastWindow.IsShown(window) && IsFlyout(window) ? (nint)PInvoke.MonitorFromWindow(window, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST).Value : 0;
        if (monitor == FlyoutMonitor && isStart == IsStartOpen) return;
        (FlyoutMonitor, IsStartOpen) = (monitor, isStart);
        if (monitor != 0) Services.Keys.Renew(); // «Пуск» или поиск Windows: клавиши должны были открыть свои
        Refresh();
    }

    /// <summary>Поиск, быстрые настройки, центр уведомлений. Рисуют их особые процессы Windows, а класс у окон тот же, что у приложений из магазина.</summary>
    static unsafe bool IsFlyout(HWND window)
    {
        const int length = 48;
        var name = stackalloc char[length];
        return new ReadOnlySpan<char>(name, PInvoke.GetClassName(window, name, length)) is CoreWindow or "ControlCenterWindow" && Path.GetFileName(WindowOwner.PathOf(window))?.ToLowerInvariant() is "searchhost.exe" or "shellexperiencehost.exe" or "shellhost.exe";
    }

    const string CoreWindow = "Windows.UI.Core.CoreWindow";

    /// <summary>Окно меню «Пуск»; пустое, если его процесс ещё не запущен.</summary>
    HWND StartWindow
    {
        get
        {
            if (!_start.IsNull && PInvoke.IsWindow(_start)) return _start;
            _start = default;
            for (HWND window = default; _start.IsNull && !(window = PInvoke.FindWindowEx(default, window, CoreWindow, null)).IsNull;)
                if (Path.GetFileName(WindowOwner.PathOf(window))?.Equals("StartMenuExperienceHost.exe", StringComparison.OrdinalIgnoreCase) == true) _start = window;
            return _start;
        }
    }

    /// <summary>В параметрах Windows что-то поменяли: формат времени, цвет, прозрачность.</summary>
    public void OnSettingsChanged()
    {
        IsTransparent = WindowsLook.IsTransparent;
        foreach (var bar in _bars) bar.SetTransparent(IsTransparent);
        Arrange();
    }

    /// <summary>Затишье: можно убрать за собой и проверить то, о чём Windows не сообщает.</summary>
    public void CleanUp()
    {
        foreach (var bar in _bars) bar.CleanUp();
        Services.CleanUp();
    }

    public void Dispose()
    {
        s_instance = null;
        PInvoke.UnhookWinEvent(_cloaks);
        DockWindow.ScreensChanged -= OnScreensChanged;
        Services.Apps.Changed -= Refresh;
        Services.Apps.Renamed -= OnRenamed;
        Services.Tray.Changed -= OnTrayChanged;
        Services.Network.Changed -= Refresh;
        Services.Language.Changed -= Refresh;
        Services.Radios.Changed -= OnRadiosChanged;
        Services.Wifi.Changed -= Refresh;
        Services.Bluetooth.Changed -= Refresh;
        Services.Quiet.Changed -= Refresh;
        Services.Switches.Changed -= Refresh;
        Services.Mixer.Changed -= Refresh;
        Services.Spatial.Changed -= Refresh;
        Services.Search.Changed -= Refresh;
        Services.Start.Changed -= Refresh;
        Services.Keys.Pressed -= OnWinKey;
        Island.Microphone.Changed -= Refresh;
        Island.Volume.Changed -= Refresh;
        Island.Volume.DeviceChanged -= Refresh;
        Island.Power.Changed -= Refresh;
        Island.Devices.Changed -= OnOutputsChanged;
        _loop.Remove(_refresh, _arrange, _forget, _prepareStart);
        foreach (var bar in _bars) bar.Dispose();
        _retired = (_retired, _bars.ToArray()); // пока остров держит нас самих, у их пружин пройдёт хотя бы кадр
        _bars.Clear();
        Services.Dispose();
    }
}
