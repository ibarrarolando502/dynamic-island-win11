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
    /// <summary>Столько секунд второй щелчок по значку ничего не запускает: программа, которую только что запустили, ещё не показала окна, а щелкнуть дважды рука привыкла.</summary>
    const double LaunchTime = 1.5;
    /// <summary>Сразу после входа Windows отдаёт не все значки. Первый раз переспросить через столько секунд, а потом каждый раз вдвое позже.</summary>
    const double FirstPatience = 2;
    const string Start = "shell:AppsFolder";

    static DockApps? s_instance;

    readonly MessageLoop _loop;
    readonly ShellMessages _shell;
    readonly MessageLoop.Alarm _look, _again;
    double _patience = FirstPatience;
    readonly PinsWatcher _watcher = new();
    readonly HWINEVENTHOOK _cloaks, _foreground;
    readonly DockRow _row = new();
    readonly Dictionary<nint, AppInfo> _owners = [];
    readonly Dictionary<(uint Process, string App), AppInfo> _known = []; // у окон одной программы хозяин один, и второй раз о нём не спрашивают
    readonly Dictionary<nint, double> _calmAt = [], _askAt = []; // когда погасить просьбу внимания; когда спросить об окне ещё раз
    readonly Dictionary<nint, int> _numbers = [];
    readonly List<nint> _recent = []; // с какими окнами работали, последнее первым. Порядок окон на экране не годится: окно «поверх всех» стоит в нём первым всегда
    readonly HashSet<nint> _asked = [], _calling = [];
    readonly HashSet<nint> _ended = []; // их программу завершают: на панели им уже не место
    readonly int _iconSize = (int)MathF.Ceiling(2 * DockLayout.IconSize * PInvoke.GetDpiForSystem() / 96f);
    readonly AppSettings _settings = new();
    readonly TaskbarPins _own;
    readonly Dictionary<string, AppInfo> _drawn = new(StringComparer.OrdinalIgnoreCase); // закреплённые вместе со значками
    AppInfo[]? _pins; // null, пока их не прочитали
    (string App, double At) _launched = ("", double.NegativeInfinity);
    bool _isDisposed, _readsTitles;
    int _lastNumber, _pinsAsked;

    public DockApps(MessageLoop loop, ShellMessages shell)
    {
        s_instance = this;
        (_loop, _shell) = (loop, shell);
        _look = loop.CreateAlarm(Look);
        _again = loop.CreateAlarm(_ => LoadPins());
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
        // Сразу после входа Windows знает ещё не все программы. То, чего она не назвала, человек не откреплял: сверяются с ней, когда она соберётся.
        double rest = Setup.SignIn.CalmIn;
        if (rest > 0) _again.Due = Clock.Now + rest;
        if (windows is not null && (rest == 0 || _own.Seen is null) && _own.Meet([.. windows.Select(app => new TaskbarPin(app.Id, app.Name, app.Launch, app.File))]))
        {
            Rename();
            SortPins(); // в Windows закрепили открытую: на панели она уже стоит, и место у неё остаётся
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
        Log.Write("панель", $"закреплено программ: {_own.Items.Count}");
        Publish(Shown());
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
            _row.Rename(shown, app.Id); // место за ней то же
            isNew = true;
        }
        if (!isNew) return;
        SortPins();
        _settings.TaskbarPins = _own.Lines;
        ListPins();
        DrawPins(); // значок могли как раз рисовать под прежним именем
    }

    /// <summary>Чем программу запустить. Ярлык, который завела панель Windows, та удаляет, когда программу в ней открепляют, а в «Пуске» программа остаётся.</summary>
    static string LaunchOf(AppInfo app) => Path.IsPathFullyQualified(app.Launch) && !SearchPrograms.IsFar(app.Launch) && !File.Exists(app.Launch) ? app.File.Length > 0 ? app.File : $@"{Start}\{app.Id}" : app.Launch;

    /// <summary>Рисует значки тем, кого закрепили здесь: в списке Windows их нет, и вместе с ним они не приходят.</summary>
    async void DrawPins()
    {
        AppInfo[] blank = [.. (_pins ?? []).Where(pin => pin.Icon is null)];
        if (blank.Length == 0) return;
        var answers = await AppHelper.ProgramsAsync([.. blank.Select(pin => LaunchOf(pin) is var launch && launch.StartsWith(Start + '\\', StringComparison.OrdinalIgnoreCase) ? launch[(Start.Length + 1)..] : launch)], _iconSize);
        if (_isDisposed) return;
        bool isNew = false;
        foreach (var (pin, answer) in blank.Zip(answers ?? []))
        {
            if (answer.Icon is null || !_drawn.TryGetValue(pin.Id, out var now) || now.Icon is not null) continue;
            _drawn[pin.Id] = pin with { Icon = answer.Icon };
            isNew = true;
        }
        if (isNew) ShowPins();
        if (Setup.SignIn.CalmIn == 0 || _pins!.All(pin => pin.Icon is not null)) return;
        _again.Due = Math.Min(_again.Due, Clock.Now + _patience); // Windows ещё собирает себя, и значок просто опоздал
        _patience *= 2;
    }

    // ---- Окна ----

    void Look(double now)
    {
        var windows = Shown();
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
            else if (_known.TryGetValue(KeyOf(window), out var app))
            {
                _owners[window] = app;
                AskWhenCalm(window);
            }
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
            _ended.Remove(gone);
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
            else AskWhenCalm(window);
            if (!isFirst && answer is null) continue;
            var app = answer ?? AppHelper.Guess(window); // помощник не справился, а без значка окно пропало бы из виду совсем
            if (_owners.Values.FirstOrDefault(known => known.Id == app.Id && (known.Icon, app.Icon) is ({ } a, { } b) && a.IsSame(b)) is { } same) app = app with { Icon = same.Icon } is var one && one == same ? same : one; // две одинаковые картинки не нужны, а файл программа иной раз называет только со второго раза, и по нему узнают закреплённую
            _owners[window] = app;
            if (answer is not null) _known[KeyOf(window)] = app;
        }
        LookSoon();
    }

    /// <summary>Сразу после входа Windows знает ещё не все программы, и окно могло достаться не той. Когда она соберётся, о нём спросят ещё раз.</summary>
    void AskWhenCalm(nint window)
    {
        if (Setup.SignIn.CalmIn is > 0 and var rest) _askAt[window] = Clock.Now + rest;
    }

    /// <summary>Окна, которым место на панели, сверху вниз. Правила те же, что у панели Windows.</summary>
    /// <param name="withHidden">Вместе с теми, что на других рабочих столах.</param>
    static List<nint> Tasks(bool withHidden = false)
    {
        var tasks = new List<nint>();
        foreach (var window in WindowOwner.All())
        {
            if (!IsTask(window, withHidden)) continue;
            nint its = WindowOwner.RealOf(window);
            if (!tasks.Contains(its)) tasks.Add(its);
        }
        return tasks;
    }

    /// <summary>То же, но без тех, кого как раз завершают.</summary>
    List<nint> Shown()
    {
        var tasks = Tasks();
        if (_ended.Count > 0) tasks.RemoveAll(_ended.Contains);
        return tasks;
    }

    /// <summary>Обычное окно программы: такому место на панели, а меню и подсказкам нет.</summary>
    /// <param name="withHidden">Считать и то, которое Windows сейчас скрывает: оно на другом рабочем столе.</param>
    internal static unsafe bool IsTask(HWND window, bool withHidden = false)
    {
        if (!PInvoke.IsWindowVisible(window)) return false;
        var style = StyleOf(window);
        if (!style.HasFlag(WINDOW_EX_STYLE.WS_EX_APPWINDOW) && ((style & (WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE)) != 0 || !PInvoke.GetWindow(window, GET_WINDOW_CMD.GW_OWNER).IsNull)) return false;
        if (style.HasFlag(WINDOW_EX_STYLE.WS_EX_TOOLWINDOW)) return false;
        fixed (char* deleted = "ITaskList_Deleted") if (!PInvoke.GetProp(window, deleted).IsNull) return false; // программа сама попросила убрать его с панели: ITaskbarList.DeleteTab
        uint cloaked = 0;
        if (!withHidden && PInvoke.DwmGetWindowAttribute(window, DWMWINDOWATTRIBUTE.DWMWA_CLOAKED, &cloaked, sizeof(uint)).Succeeded && cloaked != 0) return false;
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
        return WindowOwner.RealOf(IsTask(window) ? window : PInvoke.GetAncestor(window, GET_ANCESTOR_FLAGS.GA_ROOTOWNER));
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
        if (!app.IsRunning) Launch(app);
        else if (!app.Windows.Any(window => window.Handle == active)) Activate(app.Windows[0].Handle);
        else if (app.Windows.Count == 1) Order(active, PInvoke.SC_MINIMIZE);
        else Activate(app.Windows.Last(window => window.Handle != active).Handle); // то, с которым не работали дольше всех: так щелчками обходятся все
    }

    /// <summary>Запускает программу, у которой окон ещё нет.</summary>
    void Launch(DockApp app)
    {
        if (app.Id == _launched.App && Clock.Now - _launched.At < LaunchTime) return;
        _launched = (app.Id, Clock.Now);
        OpenNew(app);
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
        var window = WindowOwner.ShownOf((HWND)handle);
        // Окном программы с правами администратора управлять впрямую нельзя, а попросить развернуться можно.
        if (PInvoke.IsIconic(window) && !PInvoke.ShowWindowAsync(window, SHOW_WINDOW_CMD.SW_RESTORE)) Order(window, PInvoke.SC_RESTORE);
        PInvoke.SetForegroundWindow(Front(window));
    }

    public void Close(nint window) => Order(window, PInvoke.SC_CLOSE);

    public async void End(DockApp app)
    {
        if (!app.IsRunning) return;
        // Окна на других рабочих столах на панели не видны, но они есть: своим тоже нужно дать закрыться самим, а чужие говорят, что процесс не только её.
        var all = Tasks(withHidden: true);
        var keys = app.Windows.Select(window => KeyOf(window.Handle)).ToHashSet();
        nint[] windows = [.. app.Windows.Select(window => window.Handle).Union(all.Where(window => keys.Contains(KeyOf(window))))], others = [.. all.Except(windows)];
        _ended.UnionWith(windows); // закончит она чуть погодя, а с панели пропадает сразу
        Publish(Shown());
        await Task.Run(() => TaskEnd.Run(windows, app.Id, app.Info.File, others));
        if (_isDisposed) return;
        _ended.ExceptWith(windows); // если какое-то закрыть не вышло, оно вернётся
        LookSoon();
        Changed?.Invoke(); // на панели всё то же, но окон теперь нет на самом деле, и поиску пора запомнить, что программу закрыли
    }

    public void Move(DockApp app, int place)
    {
        if (!_row.Move(app.Id, place)) return;
        if (SortPins())
        {
            _settings.TaskbarPins = _own.Lines;
            ListPins();
        }
        Publish(Shown());
    }

    /// <summary>Закреплённые стоят теперь так, как на панели: таким их порядок и запомнится. Пока их там ещё нет, судить по ней нельзя: сохранённый порядок пропал бы.</summary>
    /// <returns>true, если он стал другим.</returns>
    bool SortPins() => _row.KnowsPins && _own.Arrange(_row.Order);

    /// <summary>Просит окно сделать то же, что и его собственные кнопки. Зависшему передаёт это Windows: просят того, кого она показывает вместо него.</summary>
    static void Order(nint window, uint command) => PInvoke.PostMessage(WindowOwner.ShownOf((HWND)window), PInvoke.WM_SYSCOMMAND, command, 0);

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
        SortPins(); // открытая уже стоит на панели, и место у неё остаётся
        _settings.TaskbarPins = _own.Lines;
        ShowPins();
        DrawPins();
    }

    public void Renew(IReadOnlyCollection<Found> programs, IReadOnlySet<string> before)
    {
        if (!_own.Renew(programs, before, pin => pin.Launch.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && Path.IsPathFullyQualified(pin.Launch) && (SearchPrograms.IsFar(pin.Launch) || File.Exists(pin.Launch)))) return;
        Rename();
        SortPins(); // открытая могла уже стоять и отдельно, под новым именем
        _settings.TaskbarPins = _own.Lines;
        ShowPins();
        DrawPins();
    }

    /// <summary>Обновившиеся закреплённые зовутся теперь иначе, см. <see cref="TaskbarPins.Renewed"/>. Место и значок у них прежние, и окна прежней версии, пока она ещё открыта, стоят под ним же.</summary>
    void Rename()
    {
        foreach (var (was, now) in _own.Renewed)
        {
            _row.Rename(was, now);
            if (_drawn.Remove(was, out var drawn) && _own.Items.FirstOrDefault(pin => pin.Shown == now) is { } pin) _drawn[now] = new(now, pin.Name, pin.Launch, drawn.Icon, pin.File);
            foreach (var old in _owners.Values.Where(its => its.Id.Equals(was, StringComparison.OrdinalIgnoreCase)).Distinct(ReferenceEqualityComparer.Instance).Cast<AppInfo>().ToArray())
            {
                var its = old with { Id = now };
                foreach (nint window in _owners.Where(pair => ReferenceEquals(pair.Value, old)).Select(pair => pair.Key).ToArray()) _owners[window] = its;
                foreach (var key in _known.Where(pair => ReferenceEquals(pair.Value, old)).Select(pair => pair.Key).ToArray()) _known[key] = its;
            }
        }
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
        _loop.Remove(_again);
        _shell.Received -= OnMessage;
        PInvoke.UnhookWinEvent(_cloaks);
        PInvoke.UnhookWinEvent(_foreground);
        _watcher.Dispose();
    }
}
