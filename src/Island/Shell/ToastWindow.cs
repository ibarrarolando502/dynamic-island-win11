using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Island.Core;
using Island.Interop;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.System.Threading;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Island.Shell;

/// <summary>
/// Окошки уведомлений самой Windows. Пока уведомления показывает остров, на экране их не бывает: окно становится прозрачным и пропускает щелчки, едва слушатель сообщит
/// о новом уведомлении или само окно начнёт появляться. Windows этого не замечает: звук, центр уведомлений и настройки программ работают как всегда.
/// Прозрачным окно остаётся, только пока уведомления идут и ещё несколько секунд. Держать его таким всегда нельзя: остров, который оборвали из диспетчера задач,
/// оставил бы человека вовсе без уведомлений. По той же причине окошко, о котором остров так ничего и не узнал, возвращается, а следующие он уже не прячет,
/// пока Windows снова не заговорит.
/// </summary>
sealed unsafe class ToastWindow : IDisposable
{
    const string ClassName = "Windows.UI.Core.CoreWindow", Host = @"\ShellExperienceHost.exe";
    /// <summary>Ширина окошка в логических пикселях. У других окон того же процесса она иная, а название зависит от языка.</summary>
    const float Width = 396;
    /// <summary>Столько секунд сверх обычного срока окошко ещё может уходить. Дольше висит только то, что ждёт ответа: звонок, будильник.</summary>
    const double Patience = 3;
    /// <summary>Столько секунд после последнего уведомления окно ещё прозрачно: следующее, скорее всего, уже в пути.</summary>
    const double Quiet = 5;
    /// <summary>За столько секунд уходит окошко, на которое ответили.</summary>
    const double CheckDelay = 2;
    /// <summary>За столько секунд остров успевает узнать, что за окошко вышло на экран.</summary>
    const double AnswerTime = 1.2;
    /// <summary>Окошки Windows показывает по очереди, и о каждом остров знает заранее. Дольше стольких окошек очередь не бывает.</summary>
    const int LongestQueue = 8;
    const double Never = double.PositiveInfinity;
    const nint Layered = (nint)WINDOW_EX_STYLE.WS_EX_LAYERED, Transparent = (nint)WINDOW_EX_STYLE.WS_EX_TRANSPARENT;

    // Системные обработчики не принимают свой параметр, поэтому экземпляр один на приложение.
    static ToastWindow? s_instance;

    readonly MessageLoop.Alarm _restore, _await, _doubt;
    HWND _window;
    HWINEVENTHOOK _hook;
    bool _isHiding;
    bool _isBlind = true; // о прошлом окошке остров не узнал ничего; и пока слушатель ни разу не доказал, что работает, считается, что не узнает и о следующем
    bool _isExplained; // за то, что сейчас на экране, остров поручился
    double _knownUntil = double.NegativeInfinity, _appearedAt; // до этого времени на экран выходит то, что остров показал или вот-вот покажет; когда вышло нынешнее

    // Стиль меняет фоновая задача, и всегда на последний, о котором просили: смена ждёт ответа чужого процесса, а Windows его усыпляет.
    readonly Lock _dressing = new();
    volatile Look? _look;
    Task _dressed = Task.CompletedTask;

    // Прозрачность ответа не ждёт. Но окно принимает её только с нужным стилем, поэтому задача ставит её ещё раз, причём нынешнюю:
    // запоздавшее «снова видно» на миг показало бы следующее окошко.
    readonly Lock _painting = new();
    byte _opacity = 255;

    sealed record Look(HWND Window, nint Style);

    public ToastWindow(MessageLoop loop)
    {
        s_instance = this;
        _restore = loop.CreateAlarm(_ => ShowAgain());
        _doubt = loop.CreateAlarm(_ => GiveBack());
        _await = loop.CreateAlarm(_ =>
        {
            if (!IsOnScreen || _isBlind) return;
            Hide();
            Awaiting?.Invoke();
        });
    }

    /// <summary>Windows показала бы окошко прямо сейчас.</summary>
    public event Action? Appeared;
    /// <summary>Обычный срок прошёл, а окошко не уходит: в нём то, что ждёт ответа.</summary>
    public event Action? Awaiting;
    /// <summary>Окошек больше нет.</summary>
    public event Action? Gone;

    /// <summary>Прятать ли окошки: да, пока уведомления показывает остров.</summary>
    public bool IsHiding
    {
        set
        {
            if (_isHiding == value) return;
            _isHiding = value;
            Log.Write("окошки", $"прятать: {value}");
            if (!value) Leave();
            else
            {
                // По всей системе, а не в одном процессе: тот, что рисует окошки, Windows перезапускает, когда ей вздумается. Такие события случаются редко.
                _hook = PInvoke.SetWinEventHook(PInvoke.EVENT_OBJECT_CLOAKED, PInvoke.EVENT_OBJECT_UNCLOAKED, default(HMODULE), &OnWinEvent, 0, 0, PInvoke.WINEVENT_OUTOFCONTEXT | PInvoke.WINEVENT_SKIPOWNPROCESS);
                if (_hook.IsNull) Log.Write("окошки", $"события окон не подключились");
                Take(Find());
            }
        }
    }

    /// <summary>Есть ли сейчас окошко, пусть и прозрачное.</summary>
    public bool IsOnScreen => !_window.IsNull && IsShown(_window);

    /// <summary>На экране окошко, о котором остров ничего не сказал.</summary>
    public bool IsUnexplained => IsOnScreen && !_isExplained;

    /// <summary>Когда на экран вышло последнее окошко.</summary>
    public double AppearedAt => _appearedAt;

    /// <summary>С каких пор выходят окошки, о которых остров ничего не сказал: в потоке сообщений они сменяют друг друга.</summary>
    public double UnexplainedSince { get; private set; }

    /// <summary>Слушатель сообщил о новом уведомлении. Окошко появится следом, и к этому времени оно уже должно быть прозрачным.</summary>
    public void Notice()
    {
        if (!_isHiding) return;
        _isBlind = false;
        if (_window.IsNull || !PInvoke.IsWindow(_window)) Take(Find());
        Hide();
        if (IsOnScreen) _await.Due = Math.Min(_await.Due, Clock.Now + Duration + Patience); // звонок не должен ждать, пока кто-то допишет
        else _restore.Due = Clock.Now + Quiet;
    }

    /// <summary>Уведомление остров покажет сам, и возвращать окошко с ним незачем. Выйти оно может и нескоро: впереди бывают другие.</summary>
    public void Vouch()
    {
        double its = Duration + Patience;
        _knownUntil = Math.Min(Math.Max(_knownUntil, Clock.Now) + its, Clock.Now + LongestQueue * its);
        (_isExplained, _doubt.Due) = (true, Never);
    }

    /// <summary>С одним уведомлением разобрались. Окошко на всех одно, и ждать ответа в нём может ещё что-то.</summary>
    public void CheckAgain() => _await.Due = Clock.Now + CheckDelay;

    void Take(HWND window)
    {
        _window = window;
        if (Log.IsOn) Log.Write("окошки", $"окно {(window.IsNull ? "не найдено; " + string.Join("; ", Candidates()) : Describe(window))}");
        if (window.IsNull) return; // пока после входа не было ни одного уведомления, окна может и не быть
        if (IsShown(window)) Appear();
        else Show(Layered); // заранее, чтобы потом хватило одного мгновенного вызова
    }

    void Appear()
    {
        double now = Clock.Now;
        bool isKnown = now < _knownUntil;
        if (_isExplained || now > _appearedAt + Duration) UnexplainedSince = now;
        (_appearedAt, _isExplained) = (now, isKnown);
        Log.Write("окошки", $"на экране; остров о нём знает: {isKnown}, прячет: {!_isBlind}");
        if (!_isBlind) Hide();
        (_restore.Due, _await.Due) = (Never, now + Duration + Patience);
        if (!isKnown) _doubt.Due = now + AnswerTime;
        Appeared?.Invoke();
    }

    /// <summary>Что в окошке на экране, остров так и не узнал. Значит, показать это может только сама Windows.</summary>
    void GiveBack()
    {
        if (!IsOnScreen) return;
        Log.Write("окошки", $"об этом уведомлении Windows острову не сказала: окошко возвращено");
        _isBlind = true;
        Show(Layered);
    }

    /// <summary>Каждый раз заново, даже если окно уже спрятано: вернуть ему прежний вид могла и другая программа.</summary>
    void Hide()
    {
        if (_window.IsNull) return;
        Paint(_window, 0);
        Dress(Layered | Transparent);
    }

    void ShowAgain()
    {
        if (!_window.IsNull && !IsOnScreen) Show(Layered); // а если окошко ещё стоит, вернём, когда уйдёт
    }

    void Show(nint style)
    {
        Paint(_window, 255);
        Dress(style);
    }

    /// <summary>Отдаёт окошки Windows.</summary>
    void Leave()
    {
        if (!_hook.IsNull) PInvoke.UnhookWinEvent(_hook);
        (_hook, _restore.Due, _await.Due, _doubt.Due) = (default, Never, Never, Never);
        if (!_window.IsNull) Show(0);
        _window = default;
    }

    void Dress(nint style)
    {
        _look = new(_window, style);
        _dressed = Task.Run(() =>
        {
            lock (_dressing)
            {
                if (Interlocked.Exchange(ref _look, null) is not { } look) return;
                Dress(look);
                Paint(look.Window);
            }
        });
    }

    static void Dress(Look look)
    {
        nint its = PInvoke.GetWindowLongPtr(look.Window, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE), wanted = its & ~(Layered | Transparent) | look.Style;
        if (its == wanted) return;
        Marshal.SetLastPInvokeError(0);
        double start = Clock.Now;
        PInvoke.SetWindowLongPtr(look.Window, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, wanted);
        Log.Write("окошки", $"стиль {its:x} → {wanted:x}, стал {PInvoke.GetWindowLongPtr(look.Window, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE):x}, ошибка {Marshal.GetLastPInvokeError()}, за {(Clock.Now - start) * 1000:0} мс");
    }

    /// <param name="opacity">null — та, что нужна сейчас.</param>
    void Paint(HWND window, byte? opacity = null)
    {
        lock (_painting)
        {
            _opacity = opacity ?? _opacity;
            PInvoke.SetLayeredWindowAttributes(window, default, _opacity, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
        }
    }

    /// <summary>Последнее, что остров делает перед падением: иначе окошки остались бы невидимыми. Ждать ответа чужого окна можно долго.</summary>
    public static void Restore()
    {
        if (s_instance is not { _window: { IsNull: false } window } self) return;
        self.Paint(window, 255);
        Dress(new Look(window, 0));
    }

    /// <summary>Сколько секунд Windows держит уведомление на экране; это настраивают в её параметрах.</summary>
    static double Duration
    {
        get
        {
            uint seconds = 0;
            return PInvoke.SystemParametersInfo(SYSTEM_PARAMETERS_INFO_ACTION.SPI_GETMESSAGEDURATION, 0, &seconds, 0) && seconds > 0 ? seconds : 5;
        }
    }

    /// <summary>Видно ли сейчас хоть одно окошко, пусть и прозрачное.</summary>
    public static bool IsAnyOnScreen => Find() is { IsNull: false } window && IsShown(window);

    public static HWND Find()
    {
        HWND window = default;
        while (true)
        {
            window = PInvoke.FindWindowEx(default, window, ClassName, null);
            if (window.IsNull || IsToast(window)) return window;
        }
    }

    static bool IsToast(HWND window)
    {
        RECT place;
        if (!PInvoke.GetWindowRect(window, &place) || MathF.Abs((place.right - place.left) * 96f / PInvoke.GetDpiForWindow(window) - Width) > 4) return false;
        uint id;
        PInvoke.GetWindowThreadProcessId(window, &id);
        var process = PInvoke.OpenProcess(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, id);
        if (process.IsNull) return false;
        const int length = 1024;
        char* path = stackalloc char[length];
        uint size = length;
        bool isKnown = PInvoke.QueryFullProcessImageName(process, PROCESS_NAME_FORMAT.PROCESS_NAME_WIN32, path, &size);
        PInvoke.CloseHandle(process);
        return isKnown && new ReadOnlySpan<char>(path, (int)size).EndsWith(Host, StringComparison.OrdinalIgnoreCase);
    }

    static string Describe(HWND window)
    {
        RECT place;
        PInvoke.GetWindowRect(window, &place);
        return $"{(nint)window.Value:x}, {place.right - place.left}×{place.bottom - place.top} при {PInvoke.GetDpiForWindow(window)} точках на дюйм, на экране: {IsShown(window)}";
    }

    /// <summary>Похожие окна: в другой Windows уведомления может рисовать другое.</summary>
    static IEnumerable<string> Candidates()
    {
        var found = new List<string>();
        for (HWND window = default; found.Count < 20 && (window = PInvoke.FindWindowEx(default, window, ClassName, null)) is { IsNull: false };) found.Add(Describe(window));
        return found;
    }

    static bool IsShown(HWND window)
    {
        uint cloaked = 0;
        return PInvoke.DwmGetWindowAttribute(window, DWMWINDOWATTRIBUTE.DWMWA_CLOAKED, &cloaked, sizeof(uint)).Succeeded && cloaked == 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static void OnWinEvent(HWINEVENTHOOK hook, uint type, HWND window, int objectId, int childId, uint thread, uint time)
    {
        if (s_instance is not { _isHiding: true } self || objectId != (int)OBJECT_IDENTIFIER.OBJID_WINDOW) return;
        if (window == self._window)
        {
            if (type == PInvoke.EVENT_OBJECT_UNCLOAKED) self.Appear();
            else
            {
                Log.Write("окошки", $"ушло с экрана");
                (self._restore.Due, self._await.Due, self._doubt.Due) = (Clock.Now + Quiet, Never, Never);
                if (self._knownUntil > self._appearedAt) self._knownUntil += Math.Max(0, Clock.Now - self._appearedAt - Duration - Patience); // задержалось и задержало остальных
                self.Gone?.Invoke();
            }
        }
        else if (type == PInvoke.EVENT_OBJECT_UNCLOAKED && IsToast(window)) self.Take(window); // первое уведомление после входа или новый процесс
    }

    public void Dispose()
    {
        IsHiding = false;
        _dressed.Wait(500); // дольше ждать нельзя: Windows могла усыпить процесс с этим окном
        s_instance = null;
    }
}
