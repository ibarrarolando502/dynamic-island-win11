using System.Drawing;
using System.Numerics;
using System.Runtime.InteropServices;
using Island.Core;
using Island.Interop;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.HiDpi;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Island.Shell;

/// <summary>
/// Остров состоит из двух окон. Видимое показывает капсулу с тенью и никогда не получает мышь. Второе ничего не рисует, а его область
/// повторяет очертания капсулы и ловит мышь. Поэтому щелчки по тени и рядом с капсулой достаются тому, что под островом.
/// Одним окном не обойтись: область, заданная окну, обрезает и его картинку вместе с тенью.
/// </summary>
sealed unsafe class IslandWindow : IDisposable
{
    const string ClassName = "Island.Window";

    static IslandWindow? s_instance; // оконная процедура — статическая функция, а остров в процессе один

    readonly HWND _visual, _input;
    (int Left, int Top, int Right, int Bottom, int Radius) _shape;
    Point _origin;          // левый верхний угол окна на экране
    Point _cursorAtReshape; // где был курсор, когда область мыши последний раз менялась
    bool _isTracking, _isPressed, _letsClicksThrough;
    bool _isTransparent;    // мышь сейчас проходит сквозь остров, а за курсором смотрит таймер
    Point _cursorAtWatch;   // где курсор остановился, пока за ним смотрят
    bool _isPassedBy;       // курсор щёлкнул по окну под островом: пришёл он не к острову
    int _wheel; // непрокрученный остаток: тачпады шлют поворот колеса мелкими долями
    bool _hasKeyboard;
    HWND _previous; // окно, у которого остров взял клавиатуру
    bool _returnsLater; // и которому вернёт её, когда отпустят клавишу

    /// <param name="size">Величина окна вместе с запасом под тень и отскок, в логических пикселях.</param>
    public IslandWindow(Vector2 size)
    {
        s_instance = this;
        Size = size;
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
            PInvoke.RegisterClassEx(&windowClass);

            // TOOLWINDOW убирает остров с панели задач и из Alt+Tab, NOACTIVATE не даёт ему забрать фокус.
            const WINDOW_EX_STYLE common = WINDOW_EX_STYLE.WS_EX_TOPMOST | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW | WINDOW_EX_STYLE.WS_EX_NOACTIVATE | WINDOW_EX_STYLE.WS_EX_NOREDIRECTIONBITMAP;
            _visual = PInvoke.CreateWindowEx(common | WINDOW_EX_STYLE.WS_EX_LAYERED | WINDOW_EX_STYLE.WS_EX_TRANSPARENT, name, name, WINDOW_STYLE.WS_POPUP, 0, 0, 0, 0, default, default, windowClass.hInstance, null);
            // Окно мыши принадлежит видимому, поэтому вместе они и поднимаются.
            _input = PInvoke.CreateWindowEx(common, name, name, WINDOW_STYLE.WS_POPUP, 0, 0, 0, 0, _visual, default, windowClass.hInstance, null);
        }
        if (_visual.IsNull || _input.IsNull) throw new InvalidOperationException($"Окно острова не создано, ошибка {Marshal.GetLastPInvokeError()}.");
        Place();
    }

    public bool HasKeyboard => _hasKeyboard;

    public nint Hwnd => _visual;
    /// <summary>Окно, которое получает мышь.</summary>
    public nint InputHwnd => _input;
    public float Scale { get; private set; }
    /// <summary>Размер окна в логических пикселях.</summary>
    public Vector2 Size { get; }
    public nint Monitor { get; private set; }
    /// <summary>Весь экран острова в физических пикселях.</summary>
    public Rectangle Screen { get; private set; }

    /// <summary>Где на этом экране начинается место для окон.</summary>
    public int WorkTop
    {
        get
        {
            var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
            return PInvoke.GetMonitorInfo((HMONITOR)Monitor, ref info) ? info.rcWork.top : Screen.Top;
        }
    }

    /// <summary>Сколько кадров в секунду показывает экран.</summary>
    public double RefreshRate { get; private set; } = 60;
    /// <summary>На сколько логических пикселей окно поднято за край экрана: в своей полосе капсула стоит к нему ближе.</summary>
    public float Lift { get; set; }
    public bool IsVisible { get; private set; }

    /// <summary>
    /// Щелчки нужнее окну под островом: у самого верха экрана курсор чаще метит во вкладку. Поэтому остров курсор только замечает:
    /// с первым же движением он становится прозрачным для мыши, а дальше за курсором смотрит таймер.
    /// </summary>
    public bool LetsClicksThrough
    {
        set
        {
            _letsClicksThrough = value;
            if (value || !_isTransparent) return;
            StopWatching();
            // Остров вышел к курсору. Пока мышь доставалась другому окну, просить об уходе рано: Windows сочла бы, что курсор уже ушёл.
            // Обычно тут же приходит сообщение о мыши, даже о неподвижной, и просит уже оно. Но если другое окно в этот миг держит кнопку мыши
            // или легло сверху, сообщения не будет, и через мгновение спросим сами.
            if (IsOver(_cursorAtReshape)) PInvoke.SetTimer(_input, 1, 50, null);
            else TrackLeave();
        }
    }

    /// <summary>Когда к самому острову в последний раз прикасались мышью или клавиатурой.</summary>
    public double TouchedAt { get; private set; } = double.NegativeInfinity;

    /// <summary>
    /// Сам собой остров клавиатуру не забирает никогда, а берёт её, только когда карточку открыли клавишей или в ней щёлкнули: программе, которой достались щелчок или сочетание, Windows это разрешает.
    /// </summary>
    /// <returns>false, если клавиатура осталась у другого окна.</returns>
    public bool TakeKeyboard()
    {
        (_returnsLater, TouchedAt) = (false, Clock.Now);
        var window = PInvoke.GetForegroundWindow();
        // Пока одно окно сменяет другое, активного нет вовсе, и возвращать клавиатуру было бы некому.
        for (int i = 0; window.IsNull && i < 10; i++)
        {
            Thread.Sleep(10);
            window = PInvoke.GetForegroundWindow();
        }
        if (window != _input)
        {
            _previous = window;
            PInvoke.SetForegroundWindow(_input);
        }
        return _hasKeyboard = PInvoke.GetForegroundWindow() == _input;
    }

    /// <summary>Возвращает клавиатуру окну, в котором печатали раньше.</summary>
    public void ReturnKeyboard()
    {
        if (!_hasKeyboard) return;
        _hasKeyboard = false; // клавиатуру отдаём сами, и сообщать об этом не нужно
        // Enter ещё держат, и в прежнем окне его повторы отправили бы недописанное письмо, а повторы Alt+F4 закрыли бы само окно.
        _returnsLater = IsFinishing;
        if (!_returnsLater) GiveKeyboardBack();
    }

    /// <summary>Нажата ли клавиша, которой ввод заканчивают.</summary>
    static bool IsFinishing => Keyboard.IsDown(VIRTUAL_KEY.VK_RETURN) || Keyboard.IsDown(VIRTUAL_KEY.VK_SPACE) || Keyboard.IsDown(VIRTUAL_KEY.VK_ESCAPE) || Keyboard.IsDown(VIRTUAL_KEY.VK_F4);

    void GiveKeyboardBack()
    {
        _returnsLater = false;
        if (!PInvoke.SetForegroundWindow(_previous)) PInvoke.SetForegroundWindow(PInvoke.GetShellWindow()); // того окна уже нет
    }

    // Приходят, только пока клавиатура у острова.
    public event Action<char>? Typed;
    public event Action<VIRTUAL_KEY>? KeyPressed;
    /// <summary>Клавиатуру забрало другое окно.</summary>
    public event Action? KeyboardLost;

    // Координаты мыши — логические пиксели от левого верхнего угла окна.
    public event Action<Vector2>? PointerMoved, PointerPressed, PointerReleased;
    public event Action? PointerLeft;
    /// <summary>Колесо повернули на столько шагов; плюс — на себя, то есть дальше по списку.</summary>
    public event Action<int>? Scrolled;
    public event Action<Vector2>? RightClicked;
    /// <summary>Нажали сочетание, которое остров взял себе; приходит его номер, см. <see cref="Hotkeys"/>.</summary>
    public event Action<int>? HotkeyPressed;
    /// <summary>Систему просят закрыть программу: например, taskkill без /F.</summary>
    public event Action? CloseRequested;
    /// <summary>Windows завершает работу и ждать больше не будет.</summary>
    public event Action? SessionEnding;

    /// <summary>Остров переехал на другой экран или сменился масштаб.</summary>
    public event Action? Moved;

    /// <summary>Перевели часы, сменили формат времени или цвет Windows.</summary>
    public event Action? SettingsChanged;
    /// <summary>Проводник пересчитал место для окон.</summary>
    public event Action? WorkAreaChanged;

    /// <summary>Ставит окно к верхнему краю основного экрана.</summary>
    public void Place()
    {
        var monitor = PInvoke.MonitorFromPoint(default, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTOPRIMARY);
        var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        if (!PInvoke.GetMonitorInfo(monitor, ref info)) return; // экраны как раз переключаются, следом придёт ещё одно сообщение
        PInvoke.GetDpiForMonitor(monitor, MONITOR_DPI_TYPE.MDT_EFFECTIVE_DPI, out uint dpi, out _);

        (Monitor, Scale) = ((nint)monitor.Value, dpi / 96f);
        var area = info.rcMonitor;
        Screen = Rectangle.FromLTRB(area.left, area.top, area.right, area.bottom);
        Log.Write("экран", $"{Screen.Width}×{Screen.Height}, масштаб {Scale:0.##}");
        int width = (int)MathF.Ceiling(Size.X * Scale), height = (int)MathF.Ceiling(Size.Y * Scale);
        _origin = new(area.left + (area.right - area.left - width) / 2, area.top - (int)MathF.Round(Lift * Scale));
        foreach (var window in (ReadOnlySpan<HWND>)[_visual, _input])
            PInvoke.SetWindowPos(window, default, _origin.X, _origin.Y, width, height, SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
        _shape = default;

        // У основного экрана, а не у DWM: тот называет частоту самого быстрого из них.
        var screen = PInvoke.GetDC(default);
        if (PInvoke.GetDeviceCaps(screen, GET_DEVICE_CAPS_INDEX.VREFRESH) is > 1 and var rate) RefreshRate = rate;
        PInvoke.ReleaseDC(default, screen);
    }

    public void Show(bool visible)
    {
        if (IsVisible == visible) return;
        IsVisible = visible;
        PInvoke.GetCursorPos(out _cursorAtReshape);
        foreach (var window in (ReadOnlySpan<HWND>)[_visual, _input])
            PInvoke.ShowWindow(window, visible ? SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE : SHOW_WINDOW_CMD.SW_HIDE);
        if (visible) BringToTop();
        else
        {
            if (_isPressed) PInvoke.ReleaseCapture(); // иначе мышь осталась бы у спрятанного окна
            CancelPointer();
        }
    }

    /// <summary>Поднимает остров над другими окнами «поверх всех»: среди них действует обычная очередь.</summary>
    public void BringToTop()
    {
        if (IsVisible && !IsUnderOverlay()) PInvoke.SetWindowPos(_visual, HWND.HWND_TOPMOST, 0, 0, 0, 0, SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
    }

    /// <summary>Открыты «Ножницы»: они накрывают весь экран, а панель выбора у них ровно на месте острова.</summary>
    bool IsUnderOverlay()
    {
        var window = PInvoke.GetForegroundWindow();
        const int length = 16;
        var name = stackalloc char[length];
        RECT rect;
        return new ReadOnlySpan<char>(name, PInvoke.GetClassName(window, name, length)) is "XamlWindow"
            && PInvoke.GetWindowRect(window, &rect)
            && Rectangle.FromLTRB(rect.left, rect.top, rect.right, rect.bottom).Contains(new Rectangle(_origin.X, Screen.Top, (int)(Size.X * Scale), (int)(Size.Y * Scale)));
    }

    /// <summary>Очертания, внутри которых остров получает мышь. Капсула всегда посередине окна.</summary>
    public void SetHitShape(Vector2 size, float top, float radius)
    {
        float left = (Size.X - size.X) / 2;
        // Выше своего экрана остров мышь не ловит: там может стоять другой.
        var shape = (Left: (int)MathF.Ceiling(left * Scale), Top: Math.Max((int)MathF.Ceiling(top * Scale), Screen.Top - _origin.Y),
            Right: (int)((left + size.X) * Scale), Bottom: (int)((top + size.Y) * Scale), Radius: (int)(radius * Scale));
        if (shape == _shape) return;
        _shape = shape;
        if (!_isTransparent) ApplyShape();
    }

    void ApplyShape()
    {
        PInvoke.GetCursorPos(out _cursorAtReshape);
        var (left, top, right, bottom, radius) = _shape;
        PInvoke.SetWindowRgn(_input, PInvoke.CreateRoundRectRgn(left, top, right + 1, bottom + 1, 2 * radius, 2 * radius), false); // дальше областью владеет система
    }

    public void Dispose()
    {
        ReturnKeyboard();
        if (_returnsLater) GiveKeyboardBack();
        s_instance = null; // исчезая, окна ещё шлют сообщения, а отвечать на них уже нечем
        PInvoke.DestroyWindow(_input);
        PInvoke.DestroyWindow(_visual);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    static LRESULT WindowProcedure(HWND window, uint message, WPARAM w, LPARAM l) =>
        s_instance?.Handle(window, message, w, l) ?? PInvoke.DefWindowProc(window, message, w, l);

    /// <returns>null, если сообщение должно пойти в обработку по умолчанию.</returns>
    LRESULT? Handle(HWND window, uint message, WPARAM w, LPARAM l)
    {
        if (message is PInvoke.WM_HOTKEY or PInvoke.WM_KEYDOWN or PInvoke.WM_CHAR or PInvoke.WM_LBUTTONDOWN or PInvoke.WM_RBUTTONUP or PInvoke.WM_MOUSEWHEEL or PInvoke.WM_MOUSEHWHEEL) TouchedAt = Clock.Now;
        switch (message)
        {
            case PInvoke.WM_MOUSEACTIVATE: return new LRESULT((nint)PInvoke.MA_NOACTIVATE);
            case PInvoke.WM_ERASEBKGND: return new LRESULT(1);

            // Приходят обоим окнам, а переставляются они вместе. Обработка по умолчанию сама изменила бы их размер.
            case PInvoke.WM_DISPLAYCHANGE:
            case PInvoke.WM_DPICHANGED:
                if (window != _visual) return new LRESULT(0);
                Place();
                Moved?.Invoke();
                return new LRESULT(0);

            case PInvoke.WM_TIMECHANGE:
            case PInvoke.WM_SETTINGCHANGE:
                if (window == _visual) (message == PInvoke.WM_SETTINGCHANGE && w.Value == (nuint)SYSTEM_PARAMETERS_INFO_ACTION.SPI_SETWORKAREA ? WorkAreaChanged : SettingsChanged)?.Invoke();
                return null;

            case PInvoke.WM_CLOSE:
                CloseRequested?.Invoke();
                return new LRESULT(0);

            case PInvoke.WM_ENDSESSION:
                if (w.Value != 0) SessionEnding?.Invoke();
                return new LRESULT(0);

            case PInvoke.WM_MOUSEMOVE:
                // Это сообщение приходит и тогда, когда остров вырос или появился под неподвижным курсором. Наведение — только движение самой мыши.
                bool hasMoved = new Point(_origin.X + (short)l.Value, _origin.Y + (short)(l.Value >> 16)) != _cursorAtReshape;
                if (!_letsClicksThrough) TrackLeave();
                else if (!_isTransparent) StartWatching(hasMoved ? 15u : 500);
                if (!hasMoved) return new LRESULT(0);
                TouchedAt = Clock.Now;
                PointerMoved?.Invoke(ToLogical(l));
                return new LRESULT(0);
            case PInvoke.WM_TIMER when _isTransparent:
                WatchCursor();
                return new LRESULT(0);
            case PInvoke.WM_TIMER: // остров только что вышел к курсору, см. LetsClicksThrough
                PInvoke.KillTimer(_input, 1);
                TrackLeave();
                return new LRESULT(0);
            case PInvoke.WM_MOUSEWHEEL:
            case PInvoke.WM_MOUSEHWHEEL:
                int delta = (short)(w.Value >> 16);
                _wheel += message == PInvoke.WM_MOUSEWHEEL ? -delta : delta;
                int steps = _wheel / 120;
                _wheel -= steps * 120;
                if (steps != 0) Scrolled?.Invoke(steps);
                return new LRESULT(0);
            case PInvoke.WM_LBUTTONDOWN:
                // Отпускание прошлого нажатия могло не дойти. Тогда захват ещё наш, SetCapture пришлёт о нём WM_CAPTURECHANGED, и отменить оно должно то нажатие, а не это.
                PInvoke.SetCapture(_input);
                _isPressed = true;
                Keyboard.Note(w.Value);
                PointerPressed?.Invoke(ToLogical(l));
                return new LRESULT(0);
            case PInvoke.WM_LBUTTONUP when _isPressed:
                _isPressed = false;
                PInvoke.ReleaseCapture();
                PointerReleased?.Invoke(ToLogical(l));
                // Пока мышь была захвачена, об уходе курсора система молчала; этот вызов сообщит о нём сразу.
                _isTracking = false;
                TrackLeave();
                return new LRESULT(0);
            case PInvoke.WM_CAPTURECHANGED when _isPressed:
            case PInvoke.WM_MOUSELEAVE:
                CancelPointer();
                return new LRESULT(0);
            case PInvoke.WM_RBUTTONUP:
                RightClicked?.Invoke(ToLogical(l));
                return new LRESULT(0);
            case PInvoke.WM_HOTKEY:
                HotkeyPressed?.Invoke((int)w.Value);
                return new LRESULT(0);

            case PInvoke.WM_KILLFOCUS:
                _returnsLater = false;
                if (!_hasKeyboard) return new LRESULT(0);
                _hasKeyboard = false;
                KeyboardLost?.Invoke();
                return new LRESULT(0);
            case PInvoke.WM_KEYDOWN:
                const int repeated = 1 << 30; // клавишу держат: второй Enter подряд отменил бы сделанное первым
                if ((l.Value & repeated) != 0 && (VIRTUAL_KEY)w.Value is VIRTUAL_KEY.VK_RETURN or VIRTUAL_KEY.VK_ESCAPE or VIRTUAL_KEY.VK_SPACE) return new LRESULT(0);
                KeyPressed?.Invoke((VIRTUAL_KEY)w.Value);
                return new LRESULT(0);
            case PInvoke.WM_SYSKEYDOWN when (VIRTUAL_KEY)w.Value == VIRTUAL_KEY.VK_F4: // Alt+F4 закрыл бы весь остров, а не строку
                KeyPressed?.Invoke(VIRTUAL_KEY.VK_ESCAPE);
                return new LRESULT(0);
            case PInvoke.WM_KEYUP or PInvoke.WM_SYSKEYUP when _returnsLater && !IsFinishing:
                GiveKeyboardBack();
                return new LRESULT(0);
            case PInvoke.WM_CHAR:
                if (!char.IsControl((char)w.Value)) Typed?.Invoke((char)w.Value); // сочетания с Ctrl тоже дают «буквы»
                return new LRESULT(0);
            default: return null;
        }
    }

    /// <summary>Просит систему сообщить, когда курсор уйдёт. Если его над островом уже нет, сообщение придёт сразу.</summary>
    public void TrackLeave()
    {
        if (_isTracking) return;
        var track = new TRACKMOUSEEVENT { cbSize = (uint)sizeof(TRACKMOUSEEVENT), dwFlags = TRACKMOUSEEVENT_FLAGS.TME_LEAVE, hwndTrack = _input };
        _isTracking = PInvoke.TrackMouseEvent(&track);
    }

    void StartWatching(uint period)
    {
        _isTransparent = true;
        PInvoke.SetWindowRgn(_input, PInvoke.CreateRectRgn(0, 0, 0, 0), false);
        WasPressed(); // прежние щелчки не в счёт
        PInvoke.GetCursorPos(out _cursorAtWatch);
        _isPassedBy = false;
        PInvoke.SetTimer(_input, 1, period, null);
    }

    void WatchCursor()
    {
        PInvoke.GetCursorPos(out var cursor);
        bool isOver = IsOver(cursor), wasPressed = WasPressed();
        // Стоит на месте: ждёт остров. Или щёлкнул по вкладке, и осталось дождаться, пока он уйдёт.
        if (isOver && !wasPressed && (_isPassedBy || Math.Abs(cursor.X - _cursorAtWatch.X) < 8 * Scale)) return;
        (_cursorAtWatch, _isPassedBy) = (cursor, wasPressed);
        if (isOver) PInvoke.SetTimer(_input, 1, wasPressed ? 200u : 15, null);
        else StopWatching();
        PointerLeft?.Invoke();
        if (isOver && !wasPressed) PointerMoved?.Invoke(ToLogical(cursor)); // скользит вдоль вкладок: ожидание начинается сначала
    }

    bool IsOver(Point cursor) => Rectangle.FromLTRB(_shape.Left, _shape.Top, _shape.Right, _shape.Bottom).Contains(cursor.X - _origin.X, cursor.Y - _origin.Y);

    void StopWatching()
    {
        _isTransparent = false;
        PInvoke.KillTimer(_input, 1);
        ApplyShape();
    }

    /// <summary>Нажата ли сейчас кнопка мыши или нажималась ли с прошлого вызова. О щелчках по программам с правами администратора Windows не сообщает.</summary>
    static bool WasPressed()
    {
        static bool Check(VIRTUAL_KEY key) => PInvoke.GetAsyncKeyState((int)key) != 0;
        return Check(VIRTUAL_KEY.VK_LBUTTON) | Check(VIRTUAL_KEY.VK_RBUTTON) | Check(VIRTUAL_KEY.VK_MBUTTON); // о каждой: ответ стирает память о нажатии
    }

    void CancelPointer()
    {
        _isTracking = _isPressed = false;
        _wheel = 0;
        PointerLeft?.Invoke();
    }

    Vector2 ToLogical(LPARAM l) => new Vector2((short)l.Value, (short)(l.Value >> 16)) / Scale;

    /// <summary>Место на экране, в физических пикселях.</summary>
    public Rectangle ToScreen(RectangleF place) => Rectangle.Truncate(new(_origin.X + place.X * Scale, _origin.Y + place.Y * Scale, place.Width * Scale, place.Height * Scale));

    /// <param name="screen">Точка экрана в физических пикселях: так приходят координаты при перетаскивании файлов.</param>
    public Vector2 ToLogical(Point screen) => new Vector2(screen.X - _origin.X, screen.Y - _origin.Y) / Scale;
}
