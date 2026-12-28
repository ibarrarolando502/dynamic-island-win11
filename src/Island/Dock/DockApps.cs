using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Island.Core;
using Island.Core.Dock;
using Island.Interop;
using Island.Services;
using Island.Settings;
using Island.Shell;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Island.Dock;

/// <summary>
/// Программы на панели: закреплённые, см. <see cref="TaskbarPins"/>, и те, у кого есть окна. Об окнах рассказывают сообщения оболочки, а каждое из них — только повод посмотреть заново: порядок и полнота у них не гарантированы.
/// Чьи это окна и как программа выглядит, узнаёт помощник, см. <see cref="AppHelper"/>.
/// </summary>
sealed class DockApps : IDockApps, IDisposable
{
    /// <summary>События приходят пачками: запуск программы — это десяток сообщений.</summary>
    const double Coalesce = 0.03;
    /// <summary>Иные программы называют себя и ставят свой значок уже после того, как окно появилось: через столько секунд о новом окне стоит спросить ещё раз.</summary>
    const double SecondLook = 1.5;
    /// <summary>Мигая, окно то просит внимания, то нет. Если за столько секунд новой просьбы не было, программа её отозвала.</summary>
    const double FlashTime = 1.2;
    const string Start = "shell:AppsFolder";

    static DockApps? s_instance;

    readonly MessageLoop _loop;
    readonly ShellMessages _shell;
    readonly MessageLoop.Alarm _look;
    readonly PinsWatcher _watcher = new();
    readonly HWINEVENTHOOK _cloaks, _foreground;
    readonly DockRow _row = new();
    readonly Dictionary<nint, AppInfo> _owners = [];
    readonly Dictionary<(uint Process, string App), AppInfo> _known = []; // у окон одной программы хозяин один, и второй раз о нём не спрашивают
    readonly Dictionary<nint, double> _calmAt = [], _askAt = []; // когда погасить просьбу внимания; когда спросить об окне ещё раз
    readonly Dictionary<nint, int> _numbers = [];
    readonly List<nint> _recent = []; // с какими окнами работали, последнее первым. Порядок окон на экране не годится: окно «поверх всех» стоит в нём первым всегда
    readonly HashSet<nint> _asked = [], _calling = [];
    readonly int _iconSize = (int)MathF.Ceiling(2 * DockLayout.IconSize * PInvoke.GetDpiForSystem() / 96f);
    readonly AppSettings _settings = new();
    readonly TaskbarPins _own;
    readonly Dictionary<string, AppInfo> _drawn = new(StringComparer.OrdinalIgnoreCase); // закреплённые вместе со значками
    AppInfo[] _pins = [];
    bool _isDisposed, _readsTitles;
    int _lastNumber, _pinsAsked;

    public DockApps(MessageLoop loop, ShellMessages shell)
    {
        s_instance = this;
        (_loop, _shell) = (loop, shell);
        _look = loop.CreateAlarm(Look);
        _shell.Received += OnMessage;
        // Окна на другом рабочем столе и уснувшие программы Windows не закрывает, а только скрывает, и сообщений оболочки об этом нет.
        _cloaks = Hook(PInvoke.EVENT_OBJECT_CLOAKED, PInvoke.EVENT_OBJECT_UNCLOAKED);
        _foreground = Hook(PInvoke.EVENT_SYSTEM_FOREGROUND, PInvoke.EVENT_SYSTEM_FOREGROUND);
        _own = new(_settings.TaskbarPins, _settings.TaskbarSeen);
        _watcher.Changed += LoadPins;
        LoadPins();
        LookSoon();
    }

    public IReadOnlyList<DockApp> Items { get; private set; } = [];
    public event Action? Changed, Renamed;

    public bool ReadsTitles
    {
        set
        {
            if (value && !_readsTitles) LookSoon();
            _readsTitles = value;
        }
    }

    static unsafe HWINEVENTHOOK Hook(uint first, uint last) => PInvoke.SetWinEventHook(first, last, default(HMODULE), &OnWinEvent, 0, 0, PInvoke.WINEVENT_OUTOFCONTEXT | PInvoke.WINEVENT_SKIPOWNPROCESS);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static void OnWinEvent(HWINEVENTHOOK hook, uint type, HWND window, int objectId, int childId, uint thread, uint time)
    {
        if (objectId == (int)OBJECT_IDENTIFIER.OBJID_WINDOW) s_instance?.LookSoon();
    }

    void OnMessage(uint what, nint window)
    {
        switch (what)
        {
            case ShellMessages.Flash when window != Active():
                _calling.Add(window);
                _calmAt.Remove(window);
                break;
            case ShellMessages.Redraw when _calling.Contains(window): // с этим же кодом приходит и новый заголовок
                _calmAt.TryAdd(window, Clock.Now + FlashTime);
                _look.Due = Math.Min(_look.Due, _calmAt[window]);
                return;
            case ShellMessages.Redraw when !_readsTitles: return;
        }
        LookSoon();
    }

    void LookSoon() => _look.Due = Math.Min(_look.Due, Clock.Now + Coalesce);

    async void LoadPins()
    {
        int asked = ++_pinsAsked;
        var windows = await AppHelper.PinsAsync(_iconSize);
        if (_isDisposed || asked != _pinsAsked) return; // спросили ещё раз, и этот ответ уже старый
        if (windows is not null && _own.Meet([.. windows.Select(app => new TaskbarPin(app.Id, app.Name, app.Launch, app.File))]))
        {
            _settings.TaskbarSeen = _own.Seen;
            _settings.TaskbarPins = _own.Lines;
        }
        foreach (var pin in _own.Items)
            if (windows?.FirstOrDefault(app => pin.IsCalled(app.Id)) is { } known) _drawn.TryAdd(pin.Shown, known with { Id = pin.Shown }); // помощник не ответил — остаётся то, что было
        ShowPins();
        DrawPins();
    }

    void ShowPins()
    {
        ListPins();
        Log.Write("панель", $"закреплено программ: {_pins.Length}");
        Publish(Tasks());
    }

    void ListPins()
    {
        foreach (var pin in _own.Items) _drawn.TryAdd(pin.Shown, new(pin.Shown, pin.Name, pin.Launch, null, pin.File));
        _pins = [.. _own.Items.Select(pin => _drawn[pin.Shown])];
        foreach (string id in _drawn.Keys.Except(_own.Items.Select(pin => pin.Shown), StringComparer.OrdinalIgnoreCase).ToArray()) _drawn.Remove(id);
    }

    /// <summary>Среди открытого могла появиться закреплённая программа, чьи окна зовут её по-своему, см. <see cref="TaskbarPins.Learn"/>.</summary>
    void Recognize(AppInfo[] running)
    {
        bool isNew = false;
        foreach (var app in running)
        {
            if (_own.Learn(app.Id, app.File, running.Select(its => its.Id)) is not { } shown) continue;
            if (_drawn.Remove(shown, out var drawn)) _drawn[app.Id] = drawn with { Id = app.Id };
            isNew = true;
        }
        if (!isNew) return;
        _settings.TaskbarPins = _own.Lines;
        ListPins();
        DrawPins(); // значок могли как раз рисовать под прежним именем
    }

    /// <summary>Чем программу запустить. Ярлык, который завела панель Windows, та удаляет, когда программу в ней открепляют, а в «Пуске» программа остаётся.</summary>
    static string LaunchOf(AppInfo app) => Path.IsPathFullyQualified(app.Launch) && !SearchPrograms.IsFar(app.Launch) && !File.Exists(app.Launch) ? app.File.Length > 0 ? app.File : $@"{Start}\{app.Id}" : app.Launch;

    /// <summary>Рисует значки тем, кого закрепили здесь: в списке Windows их нет, и вместе с ним они не приходят.</summary>
    async void DrawPins()
    {
        AppInfo[] blank = [.. _pins.Where(pin => pin.Icon is null)];
        if (blank.Length == 0) return;
        var answers = await AppHelper.ProgramsAsync([.. blank.Select(pin => LaunchOf(pin) is var launch && launch.StartsWith(Start + '\\', StringComparison.OrdinalIgnoreCase) ? launch[(Start.Length + 1)..] : launch)], _iconSize);
        if (_isDisposed || answers is null) return;
        bool isNew = false;
        foreach (var (pin, answer) in blank.Zip(answers))
        {
            if (answer.Icon is null || !_drawn.TryGetValue(pin.Id, out var now) || now.Icon is not null) continue;
            _drawn[pin.Id] = pin with { Icon = answer.Icon };
            isNew = true;
        }
        if (isNew) ShowPins();
    }

    // ---- Окна ----

    void Look(double now)
    {
        var windows = Tasks();
        Forget();
        foreach (var (window, at) in _calmAt.ToArray())
        {
            if (now < at) continue;
            _calmAt.Remove(window);
            _calling.Remove(window);
        }
        for (int i = windows.Count - 1; i >= 0; i--) if (_numbers.TryAdd(windows[i], _lastNumber + 1)) _lastNumber++; // нижнее, скорее всего, открыли раньше

        List<nint> unknown = [], again = [];
        foreach (nint window in windows)
        {
            if (_asked.Contains(window)) continue;
            if (_owners.TryGetValue(window, out var owner))
            {
                if (!_askAt.TryGetValue(window, out double at) || now < at) continue;
                _askAt.Remove(window);
                if (!owner.Launch.StartsWith(Start) || !_known.ContainsKey(KeyOf(window))) again.Add(window); // программе из «Пуска», которая с тех пор имени не сменила, добавить нечего
            }
            else if (_known.TryGetValue(KeyOf(window), out var app)) _owners[window] = app;
            else unknown.Add(window);
        }
        if (unknown.Count > 0) Ask(unknown, isFirst: true);
        if (again.Count > 0) Ask(again, isFirst: false);
        // Окно, которое успело спрятаться, переспросят, когда оно выйдет снова: иначе его прошедший срок будил бы остров без конца.
        foreach (double at in _calmAt.Values.Concat(_askAt.Where(its => windows.Contains(its.Key)).Select(its => its.Value))) _look.Due = Math.Min(_look.Due, at);
        Publish(windows);
    }

    /// <summary>Закрытые окна помнить незачем, а с ними и картинки программ, которых больше нет.</summary>
    void Forget()
    {
        static bool IsGone(nint window) => !PInvoke.IsWindow((HWND)window);
        foreach (nint gone in _numbers.Keys.Where(IsGone).ToArray())
        {
            _numbers.Remove(gone);
            _owners.Remove(gone);
            _calmAt.Remove(gone);
            _askAt.Remove(gone);
            _asked.Remove(gone);
            _calling.Remove(gone);
            _recent.Remove(gone);
        }
        if (_known.Count <= _owners.Count) return;
        var needed = _owners.Values.ToHashSet(ReferenceEqualityComparer.Instance);
        foreach (var key in _known.Where(its => !needed.Contains(its.Value)).Select(its => its.Key).ToArray()) _known.Remove(key);
    }

    static (uint, string) KeyOf(nint window) => (WindowOwner.ProcessOf((HWND)window), WindowOwner.AppOf((HWND)window));

    async void Ask(List<nint> windows, bool isFirst)
    {
        _asked.UnionWith(windows);
        var answers = await AppHelper.OwnersAsync(windows, _iconSize);
        if (_isDisposed) return;
        for (int i = 0; i < windows.Count; i++)
        {
            nint window = windows[i];
            _asked.Remove(window);
            if (!PInvoke.IsWindow((HWND)window)) continue;
            var answer = answers?.ElementAtOrDefault(i);
            if (isFirst) _askAt[window] = Clock.Now + SecondLook;
            else if (answer is null) continue;
            // Помощник не справился. Без значка окно пропало бы из виду совсем, поэтому программа называется по своему файлу.
            var app = answer ?? (WindowOwner.PathOf((HWND)window) is { } path ? new(path, Path.GetFileNameWithoutExtension(path), path, null) : new($"{window}", TitleOf((HWND)window), "", null));
            if (_owners.Values.FirstOrDefault(known => known.Id == app.Id && (known.Icon, app.Icon) is ({ } a, { } b) && a.IsSame(b)) is { } same) app = same; // две одинаковые картинки не нужны
            _owners[window] = app;
            if (answer is not null) _known[KeyOf(window)] = app;
        }
        LookSoon();
    }

    /// <summary>Окна, которым место на панели, сверху вниз. Правила те же, что у панели Windows.</summary>
    static List<nint> Tasks()
    {
        var tasks = new List<nint>();
        foreach (var window in WindowOwner.All())
            if (IsTask(window)) tasks.Add(window);
        return tasks;
    }

    /// <summary>Обычное окно программы: такому место на панели, а меню и подсказкам нет.</summary>
    internal static unsafe bool IsTask(HWND window)
    {
        if (!PInvoke.IsWindowVisible(window)) return false;
        var style = StyleOf(window);
        if (!style.HasFlag(WINDOW_EX_STYLE.WS_EX_APPWINDOW) && ((style & (WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE)) != 0 || !PInvoke.GetWindow(window, GET_WINDOW_CMD.GW_OWNER).IsNull)) return false;
        if (style.HasFlag(WINDOW_EX_STYLE.WS_EX_TOOLWINDOW)) return false;
        fixed (char* deleted = "ITaskList_Deleted") if (!PInvoke.GetProp(window, deleted).IsNull) return false; // программа сама попросила убрать его с панели: ITaskbarList.DeleteTab
        uint cloaked = 0;
        if (PInvoke.DwmGetWindowAttribute(window, DWMWINDOWATTRIBUTE.DWMWA_CLOAKED, &cloaked, sizeof(uint)).Succeeded && cloaked != 0) return false;
        const int length = 40;
        char* name = stackalloc char[length];
        return new ReadOnlySpan<char>(name, PInvoke.GetClassName(window, name, length)) is not ("Windows.UI.Core.CoreWindow" or "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd");
    }

    static WINDOW_EX_STYLE StyleOf(HWND window) => (WINDOW_EX_STYLE)PInvoke.GetWindowLong(window, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);

    static unsafe string TitleOf(HWND window)
    {
        const int length = 256;
        char* title = stackalloc char[length];
        return new(title, 0, PInvoke.GetWindowText(window, title, length));
    }

    /// <summary>На экране ли окно: не закрыто, не свёрнуто и не скрыто самой Windows.</summary>
    internal static bool IsOpen(HWND window) => PInvoke.IsWindowVisible(window) && !PInvoke.IsIconic(window) && ToastWindow.IsShown(window);

    /// <summary>Окно, с которым работают: у диалога это то окно, из которого его открыли. Когда активное окно меняют, его на миг нет вовсе, и до тех пор это прежнее.</summary>
    nint Active()
    {
        var window = DockWindow.Foreground;
        if (window.IsNull) return _recent.Count > 0 && IsOpen((HWND)_recent[0]) ? _recent[0] : 0;
        return IsTask(window) ? window : PInvoke.GetAncestor(window, GET_ANCESTOR_FLAGS.GA_ROOTOWNER);
    }

    /// <summary>С чем в этом окне сейчас работают: у него может быть открыт диалог, и само оно тогда не отвечает.</summary>
    internal static HWND Front(HWND window) => PInvoke.GetLastActivePopup(window) is var popup && PInvoke.IsWindowVisible(popup) ? popup : window;

    /// <summary>С чем работали позже всего из того, что сейчас на экране; 0, если открытых окон нет.</summary>
    internal static nint Latest => s_instance is { } its ? Tasks().Where(window => IsOpen((HWND)window)).OrderBy(its.Rank).FirstOrDefault() : 0;

    /// <summary>Место окна среди тех, с которыми работали, последнее первым. С иным ещё не работали: такие идут следом, и раньше обычные, чем «поверх всех».</summary>
    int Rank(nint window) => _recent.IndexOf(window) is >= 0 and var at ? at : int.MaxValue - (StyleOf((HWND)window).HasFlag(WINDOW_EX_STYLE.WS_EX_TOPMOST) ? 0 : 1);

    void Publish(List<nint> tasks)
    {
        nint active = Active();
        if (_calling.Remove(active)) _calmAt.Remove(active);
        if (tasks.Contains(active) && (_recent.Count == 0 || _recent[0] != active))
        {
            _recent.Remove(active);
            _recent.Insert(0, active);
        }
        var windows = tasks.Where(_owners.ContainsKey).OrderBy(Rank).Select(window => (_owners[window], new AppWindow(window, TitleOf((HWND)window), _numbers.GetValueOrDefault(window)))).ToList();
        Recognize([.. windows.Select(its => its.Item1).Distinct()]);
        for (int i = 0; i < windows.Count; i++)
            if (_own.ShownOf(windows[i].Item1.Id) is { } shown && _drawn.TryGetValue(shown, out var pin)) windows[i] = (pin, windows[i].Item2); // сразу после запуска закреплённых ещё не нарисовали
        var items = _row.Arrange(_pins, windows, active, _calling);
        bool isSame = items.Count == Items.Count && items.Zip(Items).All(pair => IsSame(pair.First, pair.Second)), isRenamed = !isSame || items.Zip(Items).Any(pair => !pair.First.Windows.SequenceEqual(pair.Second.Windows));
        if (isSame && !isRenamed) return;
        Items = items;
        (isSame ? Renamed : Changed)?.Invoke();

        static bool IsSame(DockApp a, DockApp b) => ReferenceEquals(a.Info, b.Info) && (a.IsPinned, a.IsActive, a.IsCalling) == (b.IsPinned, b.IsActive, b.IsCalling) && a.Windows.Select(window => window.Handle).SequenceEqual(b.Windows.Select(window => window.Handle));
    }

    // ---- Действия ----

    public void Open(DockApp app)
    {
        // Активного окна всё нет — значит, программа, по которой щёлкнули перед этим, ещё думает. Щелчок по прежней тогда просит её вернуться, а не свернуться.
        nint active = Keyboard.WaitForActive().IsNull ? 0 : Active();
        if (!app.IsRunning) OpenNew(app);
        else if (!app.Windows.Any(window => window.Handle == active)) Activate(app.Windows[0].Handle);
        else if (app.Windows.Count == 1) Order(active, PInvoke.SC_MINIMIZE);
        else Activate(app.Windows.Last(window => window.Handle != active).Handle); // то, с которым не работали дольше всех: так щелчками обходятся все
    }

    public void OpenNew(DockApp app)
    {
        if (app.Info.Launch.Length == 0) return;
        PInvoke.AllowSetForegroundWindow(uint.MaxValue); // иначе окно новой программы откроется позади остальных
        string launch = LaunchOf(app.Info);
        Explorer.Run(launch, null, launch.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(launch) : null);
    }

    public void Activate(nint handle)
    {
        var window = (HWND)handle;
        // Окном программы с правами администратора управлять впрямую нельзя, а попросить развернуться можно.
        if (PInvoke.IsIconic(window) && !PInvoke.ShowWindowAsync(window, SHOW_WINDOW_CMD.SW_RESTORE)) Order(handle, PInvoke.SC_RESTORE);
        PInvoke.SetForegroundWindow(Front(window));
    }

    public void Close(nint window) => Order(window, PInvoke.SC_CLOSE);

    static void Order(nint window, uint command) => PInvoke.PostMessage((HWND)window, PInvoke.WM_SYSCOMMAND, command, 0);

    /// <summary>Закрепляет на своей панели: в список самой Windows другим программам хода нет.</summary>
    public async void Pin(DockApp app, bool isPinned, string file = "")
    {
        if (isPinned && file.Length > 0) app = app with { Info = app.Info with { File = file } };
        if (isPinned && !app.IsRunning && Path.IsPathFullyQualified(app.Info.Launch) && await AppHelper.ProgramsAsync([app.Info.Launch], _iconSize) is [{ } known])
        {
            if (_isDisposed) return;
            app = new(app.Info with { Id = known.Id, Icon = known.Icon, File = known.File.Length > 0 ? known.File : app.Info.File }, false, []); // известен только файл, а окна программы соберутся под именем, которое назовёт оболочка
        }
        if (!(isPinned ? _own.Add(new(app.Id, app.Info.Name, app.Info.Launch, app.Info.File)) : _own.Remove(app.Id))) return;
        if (isPinned && app.Info.Icon is not null) _drawn[app.Id] = app.Info;
        _settings.TaskbarPins = _own.Lines;
        ShowPins();
        DrawPins();
    }

    public async Task<IReadOnlyList<AppTask>> TasksOf(DockApp app) => await AppHelper.TasksAsync(app.Id) ?? [];

    public void Run(AppTask task)
    {
        PInvoke.AllowSetForegroundWindow(uint.MaxValue);
        Explorer.Run(task.File, task.Arguments.Length > 0 ? task.Arguments : null, task.Folder.Length > 0 ? task.Folder : null);
    }

    public void Dispose()
    {
        (_isDisposed, s_instance) = (true, null);
        _loop.Remove(_look);
        _shell.Received -= OnMessage;
        PInvoke.UnhookWinEvent(_cloaks);
        PInvoke.UnhookWinEvent(_foreground);
        _watcher.Dispose();
    }
}
