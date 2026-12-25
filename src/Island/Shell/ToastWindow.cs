using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Island.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.System.Threading;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Island.Shell;

/// <summary>
/// Окошки уведомлений самой Windows. Пока уведомления показывает остров, каждое в миг появления становится прозрачным и пропускает щелчки, а уйдя с экрана,
/// снова обычное. Windows этого не замечает: звук, центр уведомлений и настройки программ работают как всегда. Всё время прозрачным окно держать нельзя:
/// остров, который оборвали из диспетчера задач, оставил бы человека вовсе без уведомлений. По той же причине окошко, о котором остров промолчал, сразу возвращается.
/// </summary>
sealed unsafe class ToastWindow : IDisposable
{
    const string ClassName = "Windows.UI.Core.CoreWindow", Host = @"\ShellExperienceHost.exe";
    /// <summary>Ширина окошка в логических пикселях. У других окон того же процесса она иная, а название зависит от языка.</summary>
    const float Width = 396;
    /// <summary>Столько секунд сверх обычного срока окошко ещё может уходить. Дольше висит только то, что ждёт ответа: звонок, будильник. Его нужно вернуть.</summary>
    const double Patience = 3;
    /// <summary>За столько секунд остров успевает сказать об уведомлении сам. Промолчал — значит, кроме Windows, показать его некому: слушатель отдаёт не всё.</summary>
    const double AnswerTime = 1;
    /// <summary>А узнать о нём остров может и раньше, чем окошко выйдет на экран, но не больше чем на столько секунд.</summary>
    const double Lead = 2;
    const double Never = double.PositiveInfinity;
    const nint Layered = (nint)WINDOW_EX_STYLE.WS_EX_LAYERED, Transparent = (nint)WINDOW_EX_STYLE.WS_EX_TRANSPARENT;

    // Системные обработчики не принимают свой параметр, поэтому экземпляр один на приложение.
    static ToastWindow? s_instance;

    readonly MessageLoop.Alarm _reveal;
    HWND _window;
    HWINEVENTHOOK _hook;
    Task _dressed = Task.CompletedTask;
    bool _isHiding, _isHidden;
    bool _isSpared; // окошко, которое сейчас на экране, показывает Windows, и прятать его нельзя
    double _hiddenAt, _noticedAt = double.NegativeInfinity, _passedAt = double.NegativeInfinity;

    public ToastWindow(MessageLoop loop)
    {
        s_instance = this;
        _reveal = loop.CreateAlarm(_ => GiveBack());
    }

    /// <summary>Прятать ли окошки: да, только пока уведомления и правда показывает остров.</summary>
    public bool IsHiding
    {
        set
        {
            if (_isHiding == value) return;
            _isHiding = value;
            if (value) Watch(isNew: false);
            else Leave();
        }
    }

    /// <summary>Пришло уведомление, и показывает его остров.</summary>
    public void Notice()
    {
        _noticedAt = Clock.Now;
        if (!_isHiding) return;
        if (_isHidden) Schedule();
        else if (_window.IsNull || !PInvoke.IsWindow(_window)) Watch(isNew: true); // процесс Windows с этим окном перезапускается, когда ему вздумается
        else if (_noticedAt - _hiddenAt < Lead && IsOnScreen(_window)) Hide(); // остров узнал о нём чуть позже, чем его ждали, и окошко уже вернулось
    }

    /// <summary>Пришло уведомление, о котором остров промолчит: включено «не беспокоить». Раз Windows всё-таки решила его показать, пусть показывает.</summary>
    public void Pass()
    {
        _passedAt = Clock.Now;
        if (!_isHidden) return;
        _isSpared = true;
        Reveal();
    }

    /// <summary>
    /// Находит окно и ждёт его появлений. Пока после входа не пришло ни одного уведомления, окна может и не быть: тогда ждёт, когда хоть какое-нибудь окно
    /// выйдет из невидимости, случается это нечасто.
    /// </summary>
    /// <param name="isNew">Если окошко уже на экране, оно появилось только что. Иначе вышло оно, когда острова не было, и пусть спокойно уйдёт: остров о нём не скажет.</param>
    void Watch(bool isNew)
    {
        Unhook();
        _window = Find();
        uint process = 0, thread = _window.IsNull ? 0 : PInvoke.GetWindowThreadProcessId(_window, &process);
        _hook = PInvoke.SetWinEventHook(PInvoke.EVENT_OBJECT_CLOAKED, PInvoke.EVENT_OBJECT_UNCLOAKED, default(HMODULE), &OnWinEvent, process, thread, PInvoke.WINEVENT_OUTOFCONTEXT | PInvoke.WINEVENT_SKIPOWNPROCESS);
        if (_window.IsNull) return;
        bool isOnScreen = IsOnScreen(_window);
        _isSpared = isOnScreen && !isNew;
        if (isOnScreen && isNew) Hide();
        else Dress(Layered, 255); // заранее, чтобы потом хватило одного мгновенного вызова
    }

    void Hide()
    {
        double now = Clock.Now;
        if (!_isHiding || _isHidden || _isSpared) return;
        if (now - _passedAt < Lead)
        {
            _isSpared = true;
            return;
        }
        (_isHidden, _hiddenAt) = (true, now);
        PInvoke.SetLayeredWindowAttributes(_window, default, 0, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
        Dress(Layered | Transparent, 0);
        Schedule();
    }

    /// <summary>Сказал ли остров о том, что сейчас спрятано.</summary>
    bool IsNoticed => _noticedAt >= _hiddenAt - Lead;

    /// <summary>Решает, когда вернуть окошко, если само оно так и не уйдёт. Сообщения могут идти одно за другим, но кнопки звонка не должны ждать их все.</summary>
    void Schedule()
    {
        double duration = Duration;
        _reveal.Due = IsNoticed ? Math.Min(Math.Max(_noticedAt, _hiddenAt) + duration, _hiddenAt + 2 * duration) + Patience : _hiddenAt + AnswerTime;
    }

    /// <summary>Окошко всё ещё на экране, хотя прятать его больше незачем.</summary>
    void GiveBack()
    {
        _isSpared = IsNoticed; // остров о нём уже сказал, а оно висит: ждёт ответа, и до самого ухода его больше не трогаем
        Reveal();
    }

    void Reveal()
    {
        _reveal.Due = Never;
        if (!_isHidden) return;
        _isHidden = false;
        Dress(Layered, 255);
    }

    /// <summary>Отдаёт окошки Windows.</summary>
    void Leave()
    {
        Unhook();
        (_reveal.Due, _isHidden, _isSpared) = (Never, false, false);
        if (!_window.IsNull) Dress(0, 255);
        _window = default;
    }

    void Unhook()
    {
        if (!_hook.IsNull) PInvoke.UnhookWinEvent(_hook);
        _hook = default;
    }

    /// <summary>По очереди и не в потоке интерфейса: смена стиля ждёт ответа самого окна, а его процесс Windows усыпляет.</summary>
    void Dress(nint style, byte opacity)
    {
        var window = _window;
        _dressed = _dressed.ContinueWith(_ => Dress(window, style, opacity), TaskScheduler.Default);
    }

    static void Dress(HWND window, nint style, byte opacity)
    {
        nint its = PInvoke.GetWindowLongPtr(window, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE), wanted = its & ~(Layered | Transparent) | style;
        if (style == 0) PInvoke.SetLayeredWindowAttributes(window, default, opacity, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
        if (its != wanted) PInvoke.SetWindowLongPtr(window, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, wanted);
        if (style != 0) PInvoke.SetLayeredWindowAttributes(window, default, opacity, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);
    }

    /// <summary>Последнее, что остров делает перед падением: иначе окошко, которое сейчас спрятано, осталось бы невидимым. Ждать ответа чужого окна можно долго.</summary>
    public static void Restore()
    {
        if (s_instance is { _isHidden: true, _window: var window }) Dress(window, 0, 255);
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
    public static bool IsAnyOnScreen => Find() is { IsNull: false } window && IsOnScreen(window);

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

    static bool IsOnScreen(HWND window)
    {
        uint cloaked = 0;
        return PInvoke.DwmGetWindowAttribute(window, DWMWINDOWATTRIBUTE.DWMWA_CLOAKED, &cloaked, sizeof(uint)).Succeeded && cloaked == 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static void OnWinEvent(HWINEVENTHOOK hook, uint type, HWND window, int objectId, int childId, uint thread, uint time)
    {
        if (s_instance is not { } self || objectId != (int)OBJECT_IDENTIFIER.OBJID_WINDOW) return;
        if (self._window.IsNull)
        {
            if (type == PInvoke.EVENT_OBJECT_UNCLOAKED && IsToast(window)) self.Watch(isNew: true); // первое уведомление после входа
            return;
        }
        if (window != self._window) return;
        self._isSpared = false; // то окошко ушло, а это уже другое
        if (type == PInvoke.EVENT_OBJECT_UNCLOAKED) self.Hide();
        else self.Reveal();
    }

    public void Dispose()
    {
        IsHiding = false;
        _dressed.Wait(500); // дольше ждать нельзя: Windows могла усыпить процесс с этим окном
        s_instance = null;
    }
}
