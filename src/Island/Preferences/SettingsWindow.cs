using System.Drawing;
using System.Numerics;
using System.Runtime.InteropServices;
using Island.Core.Keys;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.HiDpi;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Island.Preferences;

/// <summary>Обычное окно с заголовком. Размер у него постоянный, а чёрный заголовок продолжает содержимое.</summary>
sealed unsafe class SettingsWindow : IDisposable
{
    /// <summary>Столько остаётся до краёв экрана, если окно целиком на него не помещается.</summary>
    const float ScreenGap = 12;
    const WINDOW_STYLE Style = WINDOW_STYLE.WS_OVERLAPPED | WINDOW_STYLE.WS_CAPTION | WINDOW_STYLE.WS_SYSMENU | WINDOW_STYLE.WS_MINIMIZEBOX;
    const WINDOW_EX_STYLE ExtendedStyle = WINDOW_EX_STYLE.WS_EX_NOREDIRECTIONBITMAP;

    static SettingsWindow? s_instance;

    readonly HWND _window;
    readonly Vector2 _wanted; // величина содержимого, если оно помещается на экран
    bool _isTracking, _isPressed;
    int _wheel; // непрокрученный остаток: тачпады шлют поворот колеса мелкими долями

    /// <param name="className">Класс окна: по нему его находят другие копии программы.</param>
    /// <param name="title">Заголовок.</param>
    public SettingsWindow(string className, string title, Vector2 size)
    {
        (s_instance, _wanted) = (this, size);
        var instance = PInvoke.GetModuleHandle(default(PCWSTR));
        const int applicationIcon = 32512; // под этим номером компилятор C# встраивает значок программы
        fixed (char* name = className, caption = title)
        {
            var windowClass = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = &WindowProcedure,
                hInstance = instance,
                hCursor = PInvoke.LoadCursor(default, PInvoke.IDC_ARROW),
                hIcon = new HICON(PInvoke.LoadImage(instance, new PCWSTR((char*)applicationIcon), GDI_IMAGE_TYPE.IMAGE_ICON, 0, 0, IMAGE_FLAGS.LR_DEFAULTSIZE | IMAGE_FLAGS.LR_SHARED).Value),
                lpszClassName = name,
            };
            PInvoke.RegisterClassEx(&windowClass);

            PInvoke.GetCursorPos(out var cursor);
            var monitor = PInvoke.MonitorFromPoint(cursor, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST);
            PInvoke.GetDpiForMonitor(monitor, MONITOR_DPI_TYPE.MDT_EFFECTIVE_DPI, out uint dpi, out _);
            var area = WorkArea(monitor);
            Scale = dpi / 96f;
            var outer = Measure(area);
            _window = PInvoke.CreateWindowEx(ExtendedStyle, name, caption, Style, area.X + (area.Width - outer.Width) / 2, area.Y + (area.Height - outer.Height) / 2, outer.Width, outer.Height, default, default, instance, null);
        }
        if (_window.IsNull) throw new InvalidOperationException($"Окно не создано, ошибка {Marshal.GetLastPInvokeError()}.");
        BOOL isDark = true;
        var black = default(COLORREF);
        PInvoke.DwmSetWindowAttribute(_window, DWMWINDOWATTRIBUTE.DWMWA_USE_IMMERSIVE_DARK_MODE, &isDark, (uint)sizeof(BOOL));
        PInvoke.DwmSetWindowAttribute(_window, DWMWINDOWATTRIBUTE.DWMWA_CAPTION_COLOR, &black, (uint)sizeof(COLORREF));
    }

    public string Title { set => PInvoke.SetWindowText(_window, value); }

    public nint Hwnd => _window;
    public float Scale { get; private set; }
    /// <summary>Место под содержимое в логических пикселях.</summary>
    public Vector2 Size { get; private set; }
    /// <summary>Курсор над строкой ввода: там он выглядит чертой.</summary>
    public bool IsOverText { get; set; }

    // Координаты мыши — логические пиксели от угла содержимого.
    public event Action<Vector2>? PointerMoved, PointerPressed, PointerReleased;
    public event Action? PointerLeft;
    /// <summary>Плюс — дальше по списку.</summary>
    public event Action<int>? Scrolled;
    public event Action<char>? Typed;
    /// <summary>Вторым приходит, повтор ли это: клавишу просто держат.</summary>
    public event Action<VIRTUAL_KEY, bool>? KeyPressed;
    /// <summary>Во время записи сочетания: клавиша и всё, что держат вместе с ней; 0 — изменилось только то, что держат.</summary>
    public event Action<int, KeyModifiers>? Recorded;
    public event Action? Activated, Deactivated, ScaleChanged, CloseRequested;

    /// <summary>Просьба открыть страницу: её номер приходит с сообщением.</summary>
    public event Action<int>? PageAsked;
    const uint OpenPage = PInvoke.WM_APP + 20;

    /// <summary>Поднимает окно, открытое другим процессом. Windows это разрешает: его только что запустили щелчком в трее.</summary>
    /// <param name="page">Какую страницу в нём открыть; null — ту, что в нём и так.</param>
    public static void ShowExisting(string className, int? page = null)
    {
        var window = PInvoke.FindWindow(className, null);
        if (window.IsNull) return;
        if (page is { } its) PInvoke.PostMessage(window, OpenPage, (nuint)its, 0);
        if (PInvoke.IsIconic(window)) PInvoke.ShowWindow(window, SHOW_WINDOW_CMD.SW_RESTORE);
        PInvoke.SetForegroundWindow(window);
    }

    public void Show()
    {
        PInvoke.ShowWindow(_window, SHOW_WINDOW_CMD.SW_SHOWNORMAL);
        PInvoke.SetForegroundWindow(_window);
    }

    public void Hide() => PInvoke.ShowWindow(_window, SHOW_WINDOW_CMD.SW_HIDE);

    /// <summary>Свободно ли сочетание: Windows отдаёт каждое только одной программе. На миг оно становится нашим.</summary>
    public bool CanRegister(KeyCombo combo)
    {
        const int id = 1;
        if (!PInvoke.RegisterHotKey(_window, id, (HOT_KEY_MODIFIERS)combo.Modifiers, (uint)combo.Key)) return false;
        PInvoke.UnregisterHotKey(_window, id);
        return true;
    }

    static Rectangle WorkArea(HMONITOR monitor)
    {
        var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        PInvoke.GetMonitorInfo(monitor, ref info);
        return Rectangle.FromLTRB(info.rcWork.left, info.rcWork.top, info.rcWork.right, info.rcWork.bottom);
    }

    /// <summary>Считает место под содержимое. На низком экране окно ниже, и страницы в нём прокручиваются.</summary>
    /// <returns>Величина окна вместе с заголовком, в пикселях экрана.</returns>
    Size Measure(Rectangle area)
    {
        RECT frame = default;
        PInvoke.AdjustWindowRectExForDpi(&frame, Style, false, ExtendedStyle, (uint)MathF.Round(Scale * 96));
        int width = (int)MathF.Round(_wanted.X * Scale), height = (int)MathF.Round(_wanted.Y * Scale), frameHeight = frame.bottom - frame.top;
        if (area.Height > 0) height = Math.Min(height, area.Height - frameHeight - (int)(2 * ScreenGap * Scale));
        Size = new Vector2(width, height) / Scale;
        return new(width + frame.right - frame.left, height + frameHeight);
    }

    public void Dispose()
    {
        s_instance = null; // исчезая, окно ещё шлёт сообщения, а отвечать на них уже нечем
        PInvoke.DestroyWindow(_window);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    static LRESULT WindowProcedure(HWND window, uint message, WPARAM w, LPARAM l) =>
        s_instance?.Handle(message, w, l) ?? PInvoke.DefWindowProc(window, message, w, l);

    /// <returns>null, если сообщение должно пойти в обработку по умолчанию.</returns>
    LRESULT? Handle(uint message, WPARAM w, LPARAM l)
    {
        switch (message)
        {
            case PInvoke.WM_ERASEBKGND: return new LRESULT(1);
            case PInvoke.WM_CLOSE:
                CloseRequested?.Invoke();
                return new LRESULT(0);
            case PInvoke.WM_DPICHANGED:
                Scale = (uint)(w.Value & 0xFFFF) / 96f;
                var place = *(RECT*)l.Value;
                var outer = Measure(WorkArea(PInvoke.MonitorFromRect(&place, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONEAREST)));
                PInvoke.SetWindowPos(_window, default, place.left, place.top, outer.Width, outer.Height, SET_WINDOW_POS_FLAGS.SWP_NOZORDER | SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE);
                ScaleChanged?.Invoke();
                return new LRESULT(0);
            case PInvoke.WM_ACTIVATE:
                ((w.Value & 0xFFFF) == 0 ? Deactivated : Activated)?.Invoke();
                return null;

            case PInvoke.WM_MOUSEMOVE:
                TrackLeave();
                PointerMoved?.Invoke(ToLogical(l));
                return new LRESULT(0);
            case PInvoke.WM_LBUTTONDOWN:
                PInvoke.SetCapture(_window);
                _isPressed = true;
                PointerPressed?.Invoke(ToLogical(l));
                return new LRESULT(0);
            case PInvoke.WM_LBUTTONUP when _isPressed:
                _isPressed = false;
                PInvoke.ReleaseCapture();
                PointerReleased?.Invoke(ToLogical(l));
                return new LRESULT(0);
            case PInvoke.WM_CAPTURECHANGED when _isPressed:
            case PInvoke.WM_MOUSELEAVE:
                _isTracking = _isPressed = false;
                PointerLeft?.Invoke();
                return new LRESULT(0);
            case PInvoke.WM_MOUSEWHEEL:
                _wheel -= (short)(w.Value >> 16);
                int steps = _wheel / 120;
                _wheel -= steps * 120;
                if (steps != 0) Scrolled?.Invoke(steps);
                return new LRESULT(0);
            case PInvoke.WM_SETCURSOR when IsOverText && (l.Value & 0xFFFF) == 1: // над содержимым, а не над заголовком
                PInvoke.SetCursor(PInvoke.LoadCursor(default, PInvoke.IDC_IBEAM));
                return new LRESULT(1);

            case PInvoke.WM_KEYDOWN:
                KeyPressed?.Invoke((VIRTUAL_KEY)w.Value, (l.Value & 1 << 30) != 0);
                return new LRESULT(0);
            case PInvoke.WM_CHAR:
                if (!char.IsControl((char)w.Value)) Typed?.Invoke((char)w.Value); // сочетания с Ctrl тоже дают «буквы»
                return new LRESULT(0);
            case OpenPage:
                PageAsked?.Invoke((int)w.Value);
                return new LRESULT(0);
            case KeyRecorder.Message:
                Recorded?.Invoke((int)w.Value, (KeyModifiers)l.Value);
                return new LRESULT(0);
            default: return null;
        }
    }

    /// <summary>Просит систему сообщить, когда курсор уйдёт.</summary>
    void TrackLeave()
    {
        if (_isTracking) return;
        var track = new TRACKMOUSEEVENT { cbSize = (uint)sizeof(TRACKMOUSEEVENT), dwFlags = TRACKMOUSEEVENT_FLAGS.TME_LEAVE, hwndTrack = _window };
        _isTracking = PInvoke.TrackMouseEvent(&track);
    }

    Vector2 ToLogical(LPARAM l) => new Vector2((short)l.Value, (short)(l.Value >> 16)) / Scale;
}
