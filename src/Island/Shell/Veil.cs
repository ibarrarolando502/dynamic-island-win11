using System.Runtime.InteropServices;
using Island.Core;
using Island.Interop;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Island.Shell;

/// <summary>
/// Делает чужое окно невидимым: прозрачным и проницаемым для мыши. Прозрачность меняется сразу и из любого потока. Но принимает её окно только с особым стилем,
/// а смена стиля ждёт ответа чужого процесса, который Windows то усыпляет, то будит. Поэтому стиль меняет фоновая задача, и окну его дают заранее.
/// </summary>
sealed unsafe class Veil(HWND window)
{
    const nint Layered = (nint)WINDOW_EX_STYLE.WS_EX_LAYERED, Transparent = (nint)WINDOW_EX_STYLE.WS_EX_TRANSPARENT;

    readonly Lock _painting = new();
    byte _opacity = byte.MaxValue;
    nint _style;
    bool _isDressing, _isReturned;
    Task _dressed = Task.CompletedTask;

    public HWND Window { get; } = window;

    /// <summary>Окно видно, но спрятать его теперь можно мгновенно.</summary>
    public void Prepare() => Set(byte.MaxValue, Layered);

    /// <summary>Каждый раз заново, даже если окно уже спрятано: вернуть ему прежний вид могла и другая программа.</summary>
    public void Hide() => Set(0, Layered | Transparent);

    /// <summary>Возвращает окну прежний вид. Чужой поток, который как раз собирался его спрятать, сделать этого уже не сможет.</summary>
    public void Return() => Set(byte.MaxValue, 0, isReturned: true);

    /// <summary>Только прозрачность, зато не дожидаясь никого.</summary>
    public void Dim()
    {
        lock (_painting)
        {
            if (_isReturned) return;
            _opacity = 0;
            Paint();
        }
    }

    /// <summary>Не видно ли окно на самом деле, что бы о нём ни думал остров.</summary>
    public bool IsInvisible
    {
        get
        {
            byte opacity = byte.MaxValue;
            LAYERED_WINDOW_ATTRIBUTES_FLAGS flags;
            return PInvoke.GetLayeredWindowAttributes(Window, null, &opacity, &flags) && flags.HasFlag(LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA) && opacity == 0;
        }
    }

    /// <summary>Ждёт, пока окно примет последний стиль.</summary>
    public void Wait(int milliseconds) => _dressed.Wait(milliseconds);

    void Set(byte opacity, nint style, bool isReturned = false)
    {
        lock (_painting)
        {
            (_opacity, _style, _isReturned) = (opacity, style, isReturned);
            Paint();
            if (_isDressing) return; // задача ещё ждёт окна, и новый стиль она заметит сама
            _isDressing = true;
            _dressed = Task.Run(Dress);
        }
    }

    void Paint() => PInvoke.SetLayeredWindowAttributes(Window, default, _opacity, LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA);

    void Dress()
    {
        nint style;
        lock (_painting) style = _style;
        while (true)
        {
            Change(style);
            lock (_painting)
            {
                Paint(); // до смены стиля окно могло прозрачности и не принять. Нынешнюю: запоздавшее «снова видно» на миг показало бы следующее окошко
                if (_style == style)
                {
                    _isDressing = false;
                    return;
                }
                style = _style;
            }
        }
    }

    void Change(nint style)
    {
        nint its = PInvoke.GetWindowLongPtr(Window, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE), wanted = its & ~(Layered | Transparent) | style;
        if (its == wanted) return;
        Marshal.SetLastPInvokeError(0);
        double start = Clock.Now;
        PInvoke.SetWindowLongPtr(Window, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE, wanted);
        Log.Write("окошки", $"стиль {its:x} → {wanted:x}, стал {PInvoke.GetWindowLongPtr(Window, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE):x}, ошибка {Marshal.GetLastPInvokeError()}, за {(Clock.Now - start) * 1000:0} мс");
    }
}
