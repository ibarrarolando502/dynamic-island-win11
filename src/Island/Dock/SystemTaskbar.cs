using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Island.Core;
using Island.Interop;
using Island.Settings;
using Island.Shell;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.DataExchange;
using Windows.Win32.System.Threading;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Island.Dock;

/// <summary>
/// Прячет панель задач Windows и возвращает её. Скрытое окно проводник показал бы снова, поэтому панель остаётся на месте, но под вуалью: невидимая
/// и прозрачная для мыши. «Пуск», быстрые настройки и уведомления Windows продолжают работать. Чтобы панель не отнимала место у окон, ей включают автоскрытие.
/// Вуаль на чужом окне переживает того, кто её надел. Поэтому рядом с островом ждёт сторож — эта же программа: если остров оборвут, панель вернёт он.
/// </summary>
sealed unsafe class SystemTaskbar : IDisposable
{
    public const string GuardArgument = "--taskbar-guard";
    /// <summary>Перед номером процесса: запустить сторожа и сразу выйти.</summary>
    const char Middleman = '+';
    const string Main = "Shell_TrayWnd", Secondary = "Shell_SecondaryTrayWnd";
    const nint Transparent = (nint)WINDOW_EX_STYLE.WS_EX_TRANSPARENT, Dress = (nint)WINDOW_EX_STYLE.WS_EX_LAYERED | Transparent;
    /// <summary>Как часто искать панель, пока её нет, и как долго, в секундах.</summary>
    const double SearchStep = 0.015, SearchTime = 60;
    /// <summary>Через столько секунд ещё раз попросить проводник, который не ответил, вернуть всё как было.</summary>
    const double RetryStep = 1;

    // Обработчик событий не принимает своего параметра, а при падении панель возвращают, не зная, кто её прятал.
    static SystemTaskbar? s_instance;
    static volatile bool s_isCrashing;
    static Veil[] s_returning = []; // там, где самого острова нет: у сторожа и при удалении

    readonly SynchronizationContext _ui = SynchronizationContext.Current!;
    readonly MessageLoop.Alarm _search;
    double _searchUntil;
    bool? _isHiding; // null, пока не сказали: тогда неизвестно, что делать со следами прошлого сеанса
    bool _isRecorded; // прежнее состояние записано, и панель можно прятать
    volatile Veil[] _veils = [];
    ProcessEnd? _explorer;
    uint _thread;
    HWINEVENTHOOK _born, _moved;

    Task _told = Task.CompletedTask;
    // Сторожа касаются только дела из очереди _told.
    ProcessEnd? _guard;
    double _guardedAt;

    public SystemTaskbar(MessageLoop loop)
    {
        s_instance = this;
        _search = loop.CreateAlarm(Look);
    }

    /// <summary>Сказать нужно при каждом запуске, даже если панель прятать не надо: false убирает следы сеанса, который оборвался вместе с компьютером.</summary>
    public bool IsHiding
    {
        get => _isHiding == true;
        set
        {
            if (value == _isHiding) return;
            _isHiding = value;
            _isRecorded = false;
            if (value)
            {
                Search();
                return;
            }
            _search.Due = double.PositiveInfinity;
            Watch(default);
            GiveBack();
        }
    }

    /// <summary>Возвращает панель. Проводник бывает занят, а бывает, что как раз перезапускается: тогда остров пробует снова, пока не выйдет, а если за это время закроется, доделает сторож.</summary>
    void GiveBack() => Tell(() =>
    {
        if (!Release(null))
        {
            _ui.Post(_ => { if (_isHiding == false) _search.Due = Clock.Now + RetryStep; }, null);
            return;
        }
        _guard?.Kill();
        _guard?.Dispose();
        _guard = null;
    });

    /// <summary>Все ли панели спрятаны. Чужих процессов не ждёт.</summary>
    public void Check()
    {
        if (!_isRecorded || s_isCrashing) return;
        var windows = Find();
        if (!windows.SequenceEqual(_veils.Select(veil => veil.Window)))
        {
            _veils = [.. windows.Select(VeilOf)];
            Log.Write("панель", $"панелей Windows: {_veils.Length}");
        }
        if (windows.Count > 0) Watch(windows[0]);
        foreach (var veil in _veils) Cover(veil);
    }

    public void OnExplorerRestarted()
    {
        if (IsHiding) Search();
    }

    static void Cover(Veil veil)
    {
        if (!veil.IsInvisible || (Style(veil.Window) & Transparent) == 0) veil.Hide();
    }

    // ---- Проводник ----

    void Search() => (_search.Due, _searchUntil) = (Clock.Now, Clock.Now + SearchTime);

    void Look(double now)
    {
        if (!IsHiding)
        {
            GiveBack();
            return;
        }
        if (Find() is [var main, ..] && IsMain(main))
        {
            Check(); // после перезапуска проводника всё уже записано, и ждать нечего
            Tell(Take);
        }
        else SearchOn();
    }

    void SearchOn()
    {
        if (IsHiding && Clock.Now < _searchUntil) _search.Due = Clock.Now + SearchStep;
    }

    /// <summary>Следит за проводником, которому принадлежит эта панель; пустое окно снимает слежку.</summary>
    void Watch(HWND main)
    {
        uint process = 0, thread = main.IsNull ? 0 : PInvoke.GetWindowThreadProcessId(main, &process);
        if (process != (_explorer?.Id ?? 0))
        {
            _explorer?.Dispose();
            // TaskbarCreated приходит, когда новая панель уже на экране, а о конце прежнего проводника Windows говорит сразу.
            _explorer = process == 0 ? null : new(process, its => _ui.Post(_ => OnExplorerEnded(its), null));
        }
        if (thread == _thread) return;
        if (_thread != 0)
        {
            PInvoke.UnhookWinEvent(_born);
            PInvoke.UnhookWinEvent(_moved);
        }
        _thread = thread;
        if (thread == 0) return;
        // Панели всех экранов живут в одном потоке. О смене стиля Windows не сообщает, но снятую вуаль видно, как только панель шевельнётся.
        _born = Hook(PInvoke.EVENT_OBJECT_CREATE, PInvoke.EVENT_OBJECT_SHOW, thread);
        _moved = Hook(PInvoke.EVENT_OBJECT_LOCATIONCHANGE, PInvoke.EVENT_OBJECT_LOCATIONCHANGE, thread);
    }

    static HWINEVENTHOOK Hook(uint first, uint last, uint thread) =>
        PInvoke.SetWinEventHook(first, last, default(HMODULE), &OnWinEvent, 0, thread, PInvoke.WINEVENT_OUTOFCONTEXT | PInvoke.WINEVENT_SKIPOWNPROCESS);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static void OnWinEvent(HWINEVENTHOOK hook, uint type, HWND window, int objectId, int childId, uint thread, uint time)
    {
        if (s_instance is not { _isRecorded: true } self || s_isCrashing || objectId != (int)OBJECT_IDENTIFIER.OBJID_WINDOW || childId != 0 || type == PInvoke.EVENT_OBJECT_DESTROY) return;
        if (Array.Find(self._veils, veil => veil.Window == window) is { } known) Cover(known);
        else if (type != PInvoke.EVENT_OBJECT_LOCATIONCHANGE && (IsMain(window) || ClassName(window) == Secondary)) self.Check();
    }

    void OnExplorerEnded(ProcessEnd its)
    {
        if (its != _explorer) return;
        Log.Write("панель", $"проводник закрылся");
        Watch(default);
        Search();
    }

    // ---- Дела, которые ждут проводника: по очереди и не в потоке интерфейса ----

    void Tell(Action action) => _told = _told.ContinueWith(_ => action(), TaskScheduler.Default);

    /// <summary>Записывает, какой панель была, ставит сторожа и только потом даёт её прятать: оборваться остров может в любую минуту.</summary>
    void Take()
    {
        if (!InTurn(Record))
        {
            _ui.Post(_ => SearchOn(), null);
            return;
        }
        // Посредник уже запущен и поставит сторожа, даже если остров сейчас оборвут, поэтому панель прячется, не дожидаясь его.
        var middleman = _guard is null ? Launch($"{Middleman}{Environment.ProcessId}", out uint _) : default;
        _ui.Post(_ =>
        {
            if (!IsHiding) return;
            _isRecorded = true;
            Check();
        }, null);
        if (!middleman.IsNull) Adopt(middleman);
    }

    static bool Record()
    {
        if (s_isCrashing || Find() is not [var main, ..] || !IsMain(main) || Ask(main, PInvoke.ABM_GETSTATE) is not { } now) return false;
        var settings = new AppSettings();
        // Если следы есть, нынешнее автоскрытие включил прошлый остров.
        var mine = ((uint)Environment.ProcessId, State: settings.HiddenTaskbar?.State ?? now);
        if (settings.HiddenTaskbar != mine) settings.HiddenTaskbar = mine;
        if (settings.HiddenTaskbar != mine) return false; // без записи панель было бы не вернуть
        if ((now & PInvoke.ABS_AUTOHIDE) == 0) Ask(main, PInvoke.ABM_SETSTATE, now | PInvoke.ABS_AUTOHIDE);
        Log.Write("панель", $"автоскрытие было {mine.State}, сейчас {now}");
        return true;
    }

    /// <summary>Возвращает панели вид, а автоскрытию — прежнее состояние. Не дольше секунды, даже если проводник завис.</summary>
    /// <param name="owner">Чью работу отменить; null — чью угодно.</param>
    /// <returns>false, если вернулось не всё; тогда остаётся и запись.</returns>
    static bool Release(uint? owner) => InTurn(() =>
    {
        var settings = new AppSettings();
        if (settings.HiddenTaskbar is not { } trace || owner is not null && trace.Owner != owner) return true;
        var windows = Find();
        // Через те же вуали: иначе та, что ещё ждёт проводника, спрятала бы панель следом.
        Veil[] veils = [.. windows.Select(VeilOf)];
        if (s_instance is null) s_returning = veils;
        foreach (var veil in veils) veil.Return();
        double until = Clock.Now + 0.35;
        foreach (var veil in veils) veil.Wait((int)Math.Max(0, (until - Clock.Now) * 1000));
        bool isBack = windows.TrueForAll(window => (Style(window) & Dress) == 0)
            && ((trace.State & PInvoke.ABS_AUTOHIDE) != 0 || windows is [var main, ..] && IsMain(main) && Ask(main, PInvoke.ABM_SETSTATE, trace.State) is not null);
        if (isBack) settings.HiddenTaskbar = null;
        Log.Write("панель", $"вернулась: {isBack}, окон {windows.Count}");
        return isBack;
    });

    /// <summary>Остров и сторож прежнего острова могут взяться за панель одновременно.</summary>
    static bool InTurn(Func<bool> action)
    {
        using var turn = new Mutex(false, Program.Name + ".Taskbar");
        try { if (!turn.WaitOne(300)) return false; }
        catch (AbandonedMutexException) { }
        try { return action(); }
        finally { turn.ReleaseMutex(); }
    }

    /// <summary>
    /// То же, что SHAppBarMessage, но с известным адресатом и сроком. Та отдаёт просьбу первому окну с классом панели, а такое есть и у самого острова,
    /// и ждёт ответа столько, сколько проводник висит.
    /// </summary>
    /// <returns>null, если ответа нет.</returns>
    static uint? Ask(HWND main, uint message, uint state = 0)
    {
        var question = new AppBarQuestion { Size = 40, State = state, Message = message, Process = (uint)Environment.ProcessId };
        var data = new COPYDATASTRUCT { cbData = (uint)sizeof(AppBarQuestion), lpData = &question };
        nuint answer;
        return PInvoke.SendMessageTimeout(main, PInvoke.WM_COPYDATA, default, (nint)(&data), SEND_MESSAGE_TIMEOUT_FLAGS.SMTO_ABORTIFHUNG, 300, &answer).Value != 0 ? (uint)answer : null;
    }

    /// <summary>Так SHAppBarMessage пересылает проводнику APPBARDATA. Раскладка одна для 32- и 64-разрядных программ и поэтому не меняется.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 64)]
    struct AppBarQuestion
    {
        [FieldOffset(0)] public uint Size;
        [FieldOffset(32)] public ulong State;
        [FieldOffset(40)] public uint Message;
        [FieldOffset(56)] public uint Process;
    }

    // ---- Окна панели ----

    /// <summary>Панели проводника, главная первой. Окно с таким же классом заводят и другие программы, в том числе сам остров.</summary>
    static List<HWND> Find()
    {
        var all = new List<HWND>();
        foreach (string name in (ReadOnlySpan<string>)[Main, Secondary])
            for (HWND window = default; !(window = PInvoke.FindWindowEx(default, window, name, null)).IsNull;)
                if (!all.Contains(window) && Path.GetFileName(WindowOwner.PathOf(window) ?? "").Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)) all.Add(window);
        return all;
    }

    static bool IsMain(HWND window) => ClassName(window) == Main;

    static string ClassName(HWND window)
    {
        const int length = 64;
        char* name = stackalloc char[length];
        return new(name, 0, PInvoke.GetClassName(window, name, length));
    }

    static nint Style(HWND window) => PInvoke.GetWindowLongPtr(window, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);

    /// <summary>Те же вуали и во второй раз: пока проводник висит, его ждёт по одной задаче на окно, сколько бы раз панель ни возвращали.</summary>
    static Veil VeilOf(HWND window) => Array.Find(s_instance?._veils ?? s_returning, veil => veil.Window == window) ?? new(window);

    // ---- Возвращение ----

    /// <summary>Последнее, что делает программа перед падением. Если что-то не выйдет, доделает сторож.</summary>
    public static void Restore()
    {
        s_isCrashing = true;
        Release(null);
    }

    public void Dispose()
    {
        if (IsHiding) IsHiding = false;
        _told.Wait(1000);
        _guard?.Dispose();
        if (s_instance == this) s_instance = null;
    }

    // ---- Сторож ----

    /// <summary>
    /// Сторожа ставит посредник, который тут же выходит. Будь сторож прямым потомком острова, диспетчер задач показывал бы их одной строкой
    /// и по «Снять задачу» обрывал вместе — ровно тогда, когда сторож и нужен.
    /// </summary>
    void Adopt(HANDLE middleman)
    {
        uint id = 0;
        if (PInvoke.WaitForSingleObject(middleman, 5000) == WAIT_EVENT.WAIT_OBJECT_0) PInvoke.GetExitCodeProcess(middleman, &id);
        PInvoke.CloseHandle(middleman);
        Log.Write("панель", $"сторож {(id == 0 ? "не запустился" : "на месте")}");
        if (id == 0) return;
        _guardedAt = Clock.Now;
        _guard = new(id, its => _ui.Post(_ => Tell(() => OnGuardEnded(its)), null));
    }

    /// <summary>Сторожа оборвали отдельно. Нужен новый — но не по кругу, если его закрывает, скажем, антивирус.</summary>
    void OnGuardEnded(ProcessEnd its)
    {
        if (its != _guard) return;
        its.Dispose();
        _guard = null;
        Log.Write("панель", $"сторожа закрыли");
        if (Clock.Now - _guardedAt > 10 && !s_isCrashing && Launch($"{Middleman}{Environment.ProcessId}", out uint _) is { IsNull: false } middleman) Adopt(middleman);
    }

    static HANDLE Launch(string parent, out uint id)
    {
        var command = $"\"{Environment.ProcessPath}\" {GuardArgument} {parent}\0".ToCharArray();
        var startup = new STARTUPINFOW { cb = (uint)sizeof(STARTUPINFOW), dwFlags = STARTUPINFOW_FLAGS.STARTF_FORCEOFFFEEDBACK };
        PROCESS_INFORMATION process = default;
        fixed (char* text = command) PInvoke.CreateProcess(default(PCWSTR), text, null, null, false, 0, null, default(PCWSTR), &startup, &process);
        if (!process.hThread.IsNull) PInvoke.CloseHandle(process.hThread);
        id = process.dwProcessId;
        return process.hProcess;
    }

    /// <summary>Работа сторожа: дождаться конца острова и, если панель осталась спрятанной, вернуть её.</summary>
    /// <param name="parent">Номер процесса острова.</param>
    public static void Serve(string parent)
    {
        if (parent.StartsWith(Middleman))
        {
            Launch(parent[1..], out uint id);
            Environment.ExitCode = (int)id;
            return;
        }
        if (!uint.TryParse(parent, out uint owner)) return;
        // Пока дескриптор открыт, номер прежнего острова не достанется новому, и в записи их не спутать.
        var island = PInvoke.OpenProcess(PROCESS_ACCESS_RIGHTS.PROCESS_SYNCHRONIZE, false, owner);
        if (!island.IsNull)
        {
            PInvoke.SetProcessWorkingSetSize(PInvoke.GetCurrentProcess(), nuint.MaxValue, nuint.MaxValue); // ждать, может быть, недели
            PInvoke.WaitForSingleObject(island, PInvoke.INFINITE);
        }
        // Проводник мог зависнуть, а мог и перезапускаться: его ждут до минуты. Но если остров как раз ставят или удаляют, то не дольше полсекунды: пока сторож работает, файл программы не заменить.
        for (double start = Clock.Now, passed = 0; !Release(owner) && passed < (IsSetupRunning ? 0.5 : 60); passed = Clock.Now - start) Thread.Sleep(passed < 0.5 ? 15 : 250);
    }

    static bool IsSetupRunning
    {
        get
        {
            try
            {
                if (!Mutex.TryOpenExisting(Setup.SetupApp.MutexName, out var setup)) return false;
                setup.Dispose();
            }
            catch (UnauthorizedAccessException) { } // установщик запустили от имени администратора
            return true;
        }
    }

    /// <summary>Остров удаляют: если он не успел вернуть панель, например вместе с компьютером, позже сделать этого будет некому.</summary>
    public static void RestoreForGood()
    {
        for (double until = Clock.Now + 5; !Release(null) && Clock.Now < until;) Thread.Sleep(50);
    }
}
