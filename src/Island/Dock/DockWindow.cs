using System.Drawing;
using System.Numerics;
using System.Runtime.InteropServices;
using Island.Core.Dock;
using Island.Interop;
using Island.Shell;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.HiDpi;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Island.Dock;

enum MouseButton { Left, Right, Middle }

/// <summary>
/// Окно панели на одном экране: полоса во всю его ширину, в которой помещаются и сама панель, и карточки над ней. Окон, как и у острова, два: видимое пропускает мышь,
/// а у невидимого область повторяет очертания того, что нарисовано. Поэтому щелчки мимо панели достаются окну под ней.
/// </summary>
sealed unsafe class DockWindow : IDisposable
{
    const string ClassName = "Island.Dock";
    /// <summary>Высота окна в логических пикселях: панель, над ней самая высокая карточка и место для отскока.</summary>
    public const float Height = DockLayout.Gap + DockLayout.Height + SearchCard.Tall + 18;

    /// <summary>Своё сообщение: посмотреть, у кого клавиатура теперь.</summary>
    const uint LookAtFocus = PInvoke.WM_APP + 60;

    static readonly Dictionary<nint, DockWindow> s_windows = []; // оконная процедура одна на все экраны

    readonly HWND _visual, _input;
    readonly Point _origin;
    Rectangle[] _shape = [];
    Point _cursorAtReshape; // область мыши изменилась под неподвижным курсором: это ещё не наведение
    bool _isTracking;
    MouseButton? _pressed;
    int _wheel;
    HWND _before; // что было активным, пока активной не стала панель; помнится, пока открыта карточка
    // Куда щёлкнули по значку программы, чей он и какие её окна уже лежали поверх панели.
    Point _at;
    uint _program;
    string _folder = ""; // у иной программы меню рисует другой её процесс, как у Steam, но файл его лежит рядом
    HWND[] _above = [];
    bool _wantsFocus, _isTyping, _isLosing; // _isLosing — клавиатуру как раз забирает другое окно

    /// <param name="monitor">Экран (HMONITOR).</param>
    public DockWindow(nint monitor)
    {
        Monitor = monitor;
        var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        PInvoke.GetMonitorInfo((HMONITOR)monitor, ref info);
        PInvoke.GetDpiForMonitor((HMONITOR)monitor, MONITOR_DPI_TYPE.MDT_EFFECTIVE_DPI, out uint dpi, out _);
        Scale = dpi / 96f;
        var area = info.rcMonitor;
        Screen = Rectangle.FromLTRB(area.left, area.top, area.right, area.bottom);
        int height = Math.Min(Screen.Height, (int)MathF.Ceiling(Height * Scale));
        _origin = new(area.left, area.bottom - height);
        Size = new Vector2(Screen.Width, height) / Scale;

        fixed (char* name = ClassName)
        {
            var windowClass = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = &WindowProcedure,
                hInstance = PInvoke.GetModuleHandle(default(PCWSTR)),
                hCursor = PInvoke.LoadCursor(default, PInvoke.IDC_ARROW),
                lpszClassName = name,
            };
            PInvoke.RegisterClassEx(&windowClass); // второй раз не получится, и это не беда: класс уже есть

            const WINDOW_EX_STYLE common = WINDOW_EX_STYLE.WS_EX_TOPMOST | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE | WINDOW_EX_STYLE.WS_EX_NOREDIRECTIONBITMAP;
            _visual = PInvoke.CreateWindowEx(common | WINDOW_EX_STYLE.WS_EX_LAYERED | WINDOW_EX_STYLE.WS_EX_TRANSPARENT, name, name, WINDOW_STYLE.WS_POPUP, _origin.X, _origin.Y, Screen.Width, height, default, default, windowClass.hInstance, null);
            _input = PInvoke.CreateWindowEx(common, name, name, WINDOW_STYLE.WS_POPUP, _origin.X, _origin.Y, Screen.Width, height, _visual, default, windowClass.hInstance, null);
        }
        if (_visual.IsNull || _input.IsNull) throw new InvalidOperationException($"Окно панели не создано, ошибка {Marshal.GetLastPInvokeError()}.");
        (s_windows[_visual], s_windows[_input]) = (this, this);
        BOOL isAllowed = true;
        PInvoke.DwmSetWindowAttribute(_visual, DWMWINDOWATTRIBUTE.DWMWA_USE_HOSTBACKDROPBRUSH, &isAllowed, (uint)sizeof(BOOL)); // без этого стеклу нечего размывать
        PInvoke.SetWindowRgn(_input, PInvoke.CreateRectRgn(0, 0, 0, 0), false);
    }

    public nint Hwnd => _visual;
    public nint Monitor { get; }
    public float Scale { get; }
    public Rectangle Screen { get; }
    /// <summary>Размер окна в логических пикселях.</summary>
    public Vector2 Size { get; }
    public bool IsVisible { get; private set; }

    // Координаты — логические пиксели от левого верхнего угла окна.
    public event Action<Vector2>? PointerMoved;
    public event Action<Vector2, MouseButton>? PointerPressed, PointerReleased;
    public event Action? PointerLeft;
    /// <summary>Колесо повернули на столько шагов; плюс — на себя.</summary>
    public event Action<int>? Scrolled;
    /// <summary>Нажали Escape, пока панель была активной.</summary>
    public event Action? Cancelled;
    // Пока в карточке печатают, см. TakeKeyboard.
    public event Action<char>? Typed;
    public event Action<VIRTUAL_KEY>? KeyPressed;
    /// <summary>Клавишу держат, и это уже не первое её нажатие.</summary>
    public bool IsRepeated { get; private set; }
    /// <summary>Печатали в карточке, а активным стало другое окно.</summary>
    public event Action? KeyboardLost;
    /// <summary>Панель была активной, см. <see cref="Activate"/>, а теперь активно другое окно: щёлкнули мимо неё.</summary>
    public event Action? Deactivated;
    /// <summary>Экраны или масштаб изменились. Приходит от каждой из панелей.</summary>
    public static event Action? ScreensChanged;

    public void Show(bool isVisible)
    {
        if (IsVisible == isVisible) return;
        IsVisible = isVisible;
        foreach (var window in (ReadOnlySpan<HWND>)[_visual, _input])
            PInvoke.ShowWindow(window, isVisible ? SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE : SHOW_WINDOW_CMD.SW_HIDE);
        if (isVisible) BringToTop();
        else CancelPointer();
    }

    /// <summary>Поднимает панель над другими окнами «поверх всех», кроме «Ножниц»: они накрывают весь экран, чтобы его снять. Открытое меню она не накрывает тоже.</summary>
    public void BringToTop()
    {
        if (!IsVisible || IsUnderMenu) return;
        var window = PInvoke.GetForegroundWindow();
        const int length = 16;
        var name = stackalloc char[length];
        RECT rect;
        if (new ReadOnlySpan<char>(name, PInvoke.GetClassName(window, name, length)) is "XamlWindow" && PInvoke.GetWindowRect(window, &rect) && Rectangle.FromLTRB(rect.left, rect.top, rect.right, rect.bottom).Contains(Screen)) return;
        PInvoke.SetWindowPos(_visual, HWND.HWND_TOPMOST, 0, 0, 0, 0, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
    }

    // ---- Меню других программ ----

    /// <summary>
    /// Становится ли панель активной от щелчка. Обычно нет: человек работает с другим окном, и отнимать у него клавиатуру незачем. Но открытое меню закрывается, только когда активным становится что-то ещё,
    /// и пока оно открыто, Windows не даст программе, по значку которой щёлкнули, выйти вперёд со своим.
    /// </summary>
    public Func<bool>? TakesFocus { get; set; }

    public bool IsActive => PInvoke.GetForegroundWindow() == _input;
    /// <summary>Нужно ли панели оставаться активной: на ней открыто меню.</summary>
    public Func<bool>? KeepsFocus { get; set; }

    /// <summary>
    /// Делает панель активной: в ней открыли меню. Только так и узнают, что щёлкнули мимо него, где бы это ни случилось, и Escape тоже достаётся ему. Возвращает всё <see cref="GiveFocusBack"/>.
    /// </summary>
    /// <param name="isCalled">Позвали из самой игры, клавишей.</param>
    /// <returns>false, если Windows не позволила или если экран целиком отдан игре: она от этого свернулась бы. Но на Win она сворачивается и у самой Windows.</returns>
    public bool Activate(bool isCalled = false) => IsActive || (isCalled || !Games.IsExclusive) && TakeFocus();

    /// <summary>Больше не печатают, но меню ещё открыто, и активной панель остаётся.</summary>
    public void StopTyping() => _isTyping = false;

    /// <summary>Берёт клавиатуру: в карточке сейчас будут печатать. Возвращает её <see cref="GiveFocusBack"/>.</summary>
    /// <returns>false, если Windows её не отдала.</returns>
    public bool TakeKeyboard()
    {
        _isTyping = true; // раньше самой смены окна: по дороге спросят, чья раскладка на панели
        if (!TakeFocus()) return _isTyping = false;
        PInvoke.SetFocus(_input);
        return true;
    }

    /// <summary>Печатают ли сейчас в карточке одной из панелей.</summary>
    public static bool IsTyping => s_windows.Values.Any(window => window._isTyping);

    /// <summary>
    /// Возвращает клавиатуру окну, с которым работали, если она так и осталась у панели. Себе панель её не оставляет никогда: буквы пропадали бы.
    /// Но не посреди нажатия, а после него: вместе с клавиатурой Windows отняла бы у панели и мышь, и щелчок пропал бы.
    /// </summary>
    public void GiveFocusBack()
    {
        if (_isLosing) return; // возвращать уже нечего: человек сам выбрал, где печатать дальше
        _isTyping = false;
        if (_pressed is not null) return;
        if (IsActive) PInvoke.SetForegroundWindow(Home);
        (_wantsFocus, _before) = (false, default);
    }

    /// <summary>
    /// Кому вернётся клавиатура. Окно, с которым работали, могло тем временем закрыться или свернуться: тогда следующему, как решила бы и сама Windows.
    /// Рабочему столу, если были не на нём, — только когда открытых окон нет: печатать там нечего, а Alt+F4 предложил бы выключить компьютер.
    /// </summary>
    HWND Home => DockApps.IsOpen(_before) ? DockApps.Front(_before) : Last;
    static HWND Last => DockApps.Latest is not 0 and var latest ? DockApps.Front((HWND)latest) : PInvoke.GetShellWindow();

    /// <summary>У кого клавиатуру забрало невидимое окно острова, см. <see cref="WinKeys"/>; пустое, если она не у него.</summary>
    public static HWND Lender { get; set; }
    /// <summary>Своё меню ею не воспользовалось, а печатать в невидимом окне нечего.</summary>
    public static void GiveUp() => PInvoke.SetForegroundWindow(DockApps.IsOpen(Lender) ? DockApps.Front(Lender) : Last);

    /// <summary>Активное окно, а пока клавиатура у панели — то, которому она вернётся.</summary>
    public static HWND Foreground
    {
        get
        {
            var window = PInvoke.GetForegroundWindow();
            return s_windows.TryGetValue(window, out var own) ? own.Home : window;
        }
    }

    /// <summary>Пока открыто чужое меню, Windows откажет: тогда его просят закрыться, а к отпусканию кнопки просьбу повторяют.</summary>
    /// <returns>Отдала ли Windows клавиатуру сразу.</returns>
    bool TakeFocus()
    {
        var active = PInvoke.GetForegroundWindow();
        if (active == _input) return true;
        // Невидимое окно заводит программа, у которой уже открывали меню: возвращать клавиатуру нужно не ей, а тому, с чем работали до неё. Не нужна она и острову: без неё его карточка закроется.
        if (s_windows.TryGetValue(active, out var other)) _before = other._before; // щёлкали по панели другого экрана
        else if (DockApps.IsOpen(active) && WindowOwner.ProcessOf(active) != (uint)Environment.ProcessId) _before = active;
        else if (DockApps.IsOpen(Lender)) _before = Lender;
        if (PInvoke.SetForegroundWindow(_input)) return true;
        var info = new GUITHREADINFO { cbSize = (uint)sizeof(GUITHREADINFO) };
        if (PInvoke.GetGUIThreadInfo(0, ref info) && !info.hwndMenuOwner.IsNull) PInvoke.PostMessage(info.hwndMenuOwner, PInvoke.WM_CANCELMODE, default, default);
        return false;
    }

    /// <summary>Это окно самой панели.</summary>
    public static bool IsOwn(nint window) => s_windows.ContainsKey(window);

    /// <summary>Сейчас в этом месте экрана щёлкнут по значку программы. Всё новое, что она покажет рядом поверх панели, — её меню.</summary>
    /// <param name="program">Окно, которому принадлежит значок.</param>
    public void ExpectMenu(Point at, nint program)
    {
        (_at, _program, _above) = (at, WindowOwner.ProcessOf((HWND)program), []);
        _folder = Path.GetDirectoryName(WindowOwner.PathOf((HWND)program)) is { } folder && !folder.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase) ? folder + "\\" : "";
        _above = [.. Above()];
    }

    public void ForgetMenu() => (_program, _folder, _above) = (0, "", []);

    /// <summary>Открыто ли меню. Одни программы просят его у Windows, другие рисуют сами, но и такое встаёт поверх панели рядом с местом щелчка.</summary>
    public bool IsUnderMenu
    {
        get
        {
            const GUITHREADINFO_FLAGS menu = GUITHREADINFO_FLAGS.GUI_INMENUMODE | GUITHREADINFO_FLAGS.GUI_POPUPMENUMODE;
            var info = new GUITHREADINFO { cbSize = (uint)sizeof(GUITHREADINFO) };
            if (PInvoke.GetGUIThreadInfo(0, ref info) && (info.flags & menu) != 0) return true;
            return Above().Exists(window => !_above.Contains(window));
        }
    }

    /// <summary>
    /// Мышь держит чужая программа: так живут меню и списки, которые она рисует сама, например в браузере. Щелчок мимо них она замечает, только если вместе с ним сменилось активное окно.
    /// </summary>
    public static bool IsMouseTaken
    {
        get
        {
            var info = new GUITHREADINFO { cbSize = (uint)sizeof(GUITHREADINFO) };
            return PInvoke.GetGUIThreadInfo(0, ref info) && !info.hwndCapture.IsNull && WindowOwner.ProcessOf(info.hwndCapture) != (uint)Environment.ProcessId;
        }
    }

    /// <summary>Окна этой программы поверх панели рядом с местом щелчка. Подсказки и то, что пропускает мышь насквозь, не в счёт.</summary>
    List<HWND> Above()
    {
        const int near = 48, small = 24, most = 100; // порядок окон меняется на ходу, и обход мог бы пойти по кругу
        var found = new List<HWND>();
        if (_program == 0) return found;
        var window = PInvoke.GetTopWindow(default);
        for (int i = 0; i < most && !window.IsNull && window != _input && window != _visual; i++, window = PInvoke.GetWindow(window, GET_WINDOW_CMD.GW_HWNDNEXT))
        {
            RECT rect;
            if (!PInvoke.IsWindowVisible(window) || !PInvoke.GetWindowRect(window, &rect) || rect.right - rect.left < small || rect.bottom - rect.top < small) continue;
            if (!Rectangle.FromLTRB(rect.left - near, rect.top - near, rect.right + near, rect.bottom + near).Contains(_at) || !IsOfProgram(window)) continue;
            if (!((WINDOW_EX_STYLE)PInvoke.GetWindowLong(window, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE)).HasFlag(WINDOW_EX_STYLE.WS_EX_TRANSPARENT) && !DockApps.IsTask(window) && ToastWindow.IsShown(window)) found.Add(window);
        }
        return found;

        bool IsOfProgram(HWND window) => WindowOwner.ProcessOf(window) == _program || _folder.Length > 0 && WindowOwner.PathOf(window)?.StartsWith(_folder, StringComparison.OrdinalIgnoreCase) == true;
    }

    /// <summary>Активно обычное окно: программа ответила на щелчок не меню, а вышла вперёд сама.</summary>
    public static bool IsProgramOpen => DockApps.IsTask(PInvoke.GetForegroundWindow());

    /// <summary>Места, где панель получает мышь.</summary>
    public void SetHitShape(params ReadOnlySpan<RectangleF> places)
    {
        var shape = new Rectangle[places.Length];
        for (int i = 0; i < shape.Length; i++) shape[i] = Rectangle.FromLTRB((int)MathF.Floor(places[i].Left * Scale), (int)MathF.Floor(places[i].Top * Scale), (int)MathF.Ceiling(places[i].Right * Scale), (int)MathF.Ceiling(places[i].Bottom * Scale));
        if (shape.AsSpan().SequenceEqual(_shape)) return;
        _shape = shape;
        PInvoke.GetCursorPos(out _cursorAtReshape);
        var region = PInvoke.CreateRectRgn(0, 0, 0, 0);
        foreach (var place in shape)
        {
            var part = PInvoke.CreateRectRgn(place.Left, place.Top, place.Right, place.Bottom);
            PInvoke.CombineRgn(region, region, part, RGN_COMBINE_MODE.RGN_OR);
            PInvoke.DeleteObject(part);
        }
        PInvoke.SetWindowRgn(_input, region, false); // дальше областью владеет система
    }

    /// <summary>Место на экране, в физических пикселях.</summary>
    public Rectangle ToScreen(RectangleF place) => Rectangle.Truncate(new(_origin.X + place.X * Scale, _origin.Y + place.Y * Scale, place.Width * Scale, place.Height * Scale));
    public Point ToScreen(Vector2 point) => new(_origin.X + (int)(point.X * Scale), _origin.Y + (int)(point.Y * Scale));

    /// <summary>Убирает панель с экрана насовсем. Исчезая, окна ещё шлют сообщения, а отвечать на них уже нечем.</summary>
    public void Close()
    {
        (PointerMoved, PointerPressed, PointerReleased, PointerLeft, Scrolled, Cancelled, TakesFocus) = (null, null, null, null, null, null, null);
        (Typed, KeyPressed, KeyboardLost, Deactivated, KeepsFocus) = (null, null, null, null, null);
        Show(false);
    }

    public void Dispose()
    {
        foreach (var window in (ReadOnlySpan<HWND>)[_input, _visual])
        {
            s_windows.Remove(window);
            PInvoke.DestroyWindow(window);
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    static LRESULT WindowProcedure(HWND window, uint message, WPARAM w, LPARAM l) =>
        s_windows.GetValueOrDefault(window)?.Handle(window, message, w, l) ?? PInvoke.DefWindowProc(window, message, w, l);

    LRESULT? Handle(HWND window, uint message, WPARAM w, LPARAM l)
    {
        switch (message)
        {
            case PInvoke.WM_MOUSEACTIVATE: return new LRESULT((nint)PInvoke.MA_NOACTIVATE);
            case PInvoke.WM_CLOSE: // Alt+F4, пока активна панель: закрыть она может разве что карточку
                Cancelled?.Invoke();
                return new LRESULT(0);
            case PInvoke.WM_KEYDOWN when _isTyping:
                const int repeated = 1 << 30; // клавишу держат: второй Enter подряд отправил бы то же самое ещё раз
                IsRepeated = (l.Value & repeated) != 0;
                if (!IsRepeated || (VIRTUAL_KEY)w.Value is not (VIRTUAL_KEY.VK_RETURN or VIRTUAL_KEY.VK_ESCAPE)) KeyPressed?.Invoke((VIRTUAL_KEY)w.Value);
                return new LRESULT(0);
            case PInvoke.WM_CHAR when _isTyping:
                if (!char.IsControl((char)w.Value)) Typed?.Invoke((char)w.Value); // сочетания с Ctrl тоже дают «буквы»
                return new LRESULT(0);
            case PInvoke.WM_KILLFOCUS when _isTyping: // бывает, что и на миг, пока окно лишь становится активным: кому клавиатура досталась, видно чуть погодя
                PInvoke.PostMessage(_input, LookAtFocus, default, default);
                return new LRESULT(0);
            case PInvoke.WM_ACTIVATE when window == _input:
                PInvoke.PostMessage(_input, LookAtFocus, default, default);
                return null;
            case LookAtFocus:
                if (IsActive)
                {
                    if (_isTyping) PInvoke.SetFocus(_input);
                    // Меню уже закрылось, а активной панель сделала сама Windows: закрыли «Пуск», который открыли поверх меню. Буквы здесь пропадали бы.
                    else if (_pressed is null && KeepsFocus?.Invoke() != true) GiveFocusBack();
                    return new LRESULT(0);
                }
                if (_isTyping)
                {
                    (_isTyping, _wantsFocus, _before, _isLosing) = (false, false, default, true);
                    KeyboardLost?.Invoke();
                    _isLosing = false;
                }
                Deactivated?.Invoke();
                return new LRESULT(0);
            case PInvoke.WM_KEYDOWN when w.Value == (nuint)VIRTUAL_KEY.VK_ESCAPE:
                Cancelled?.Invoke();
                return new LRESULT(0);
            case PInvoke.WM_ERASEBKGND: return new LRESULT(1);
            case PInvoke.WM_DISPLAYCHANGE or PInvoke.WM_DPICHANGED:
                if (window == _visual) ScreensChanged?.Invoke();
                return new LRESULT(0);

            case PInvoke.WM_MOUSEMOVE:
                TrackLeave();
                if (new Point(_origin.X + (short)l.Value, _origin.Y + (short)(l.Value >> 16)) != _cursorAtReshape) PointerMoved?.Invoke(ToLogical(l));
                return new LRESULT(0);
            case PInvoke.WM_LBUTTONDOWN: return Press(MouseButton.Left, l);
            case PInvoke.WM_RBUTTONDOWN: return Press(MouseButton.Right, l);
            case PInvoke.WM_MBUTTONDOWN: return Press(MouseButton.Middle, l);
            case PInvoke.WM_LBUTTONUP: return Release(MouseButton.Left, l);
            case PInvoke.WM_RBUTTONUP: return Release(MouseButton.Right, l);
            case PInvoke.WM_MBUTTONUP: return Release(MouseButton.Middle, l);
            case PInvoke.WM_CAPTURECHANGED when _pressed is not null:
            case PInvoke.WM_MOUSELEAVE:
                CancelPointer();
                return new LRESULT(0);
            case PInvoke.WM_MOUSEWHEEL:
                _wheel -= (short)(w.Value >> 16);
                int steps = _wheel / 120;
                _wheel -= steps * 120;
                if (steps != 0) Scrolled?.Invoke(steps);
                return new LRESULT(0);
            default: return null;
        }
    }

    LRESULT Press(MouseButton button, LPARAM l)
    {
        if (_pressed is not null) return new(0); // одну кнопку уже держат: вторая сбила бы начатое
        PInvoke.SetCapture(_input);
        _pressed = button;
        PointerMoved?.Invoke(ToLogical(l)); // панель могла выйти прямо под курсор, и о нём ещё никто не знает
        if (_wantsFocus = TakesFocus?.Invoke() == true) TakeFocus();
        PointerPressed?.Invoke(ToLogical(l), button);
        return new(0);
    }

    LRESULT Release(MouseButton button, LPARAM l)
    {
        if (_pressed != button) return new(0);
        _pressed = null;
        PInvoke.ReleaseCapture();
        if (_wantsFocus) TakeFocus();
        PointerReleased?.Invoke(ToLogical(l), button);
        // Пока мышь была захвачена, об уходе курсора система молчала; этот вызов сообщит о нём сразу.
        _isTracking = false;
        TrackLeave();
        return new(0);
    }

    void TrackLeave()
    {
        if (_isTracking) return;
        var track = new TRACKMOUSEEVENT { cbSize = (uint)sizeof(TRACKMOUSEEVENT), dwFlags = TRACKMOUSEEVENT_FLAGS.TME_LEAVE, hwndTrack = _input };
        _isTracking = PInvoke.TrackMouseEvent(&track);
    }

    void CancelPointer()
    {
        bool wasPressed = _pressed is not null;
        (_isTracking, _pressed, _wheel) = (false, null, 0);
        if (wasPressed) PInvoke.ReleaseCapture();
        PointerLeft?.Invoke();
    }

    Vector2 ToLogical(LPARAM l) => new Vector2((short)l.Value, (short)(l.Value >> 16)) / Scale;
}
