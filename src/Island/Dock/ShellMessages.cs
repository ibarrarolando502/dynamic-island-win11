using System.Runtime.InteropServices;
using Island.Core.Dock;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Island.Dock;

/// <summary>
/// Сообщения оболочки: окно появилось, закрылось, стало активным, просит внимания, сменилась раскладка. По ним живёт и панель самой Windows; рассылает их система любому окну, которое об этом попросит.
/// </summary>
sealed unsafe class ShellMessages : IDisposable
{
    /// <summary>Просит внимания: HSHELL_REDRAW, 6, со старшим битом.</summary>
    public const uint Flash = 0x8006;
    /// <summary>Сменился заголовок, значок или кончилась просьба внимания.</summary>
    public const uint Redraw = 6;
    /// <summary>Свои сообщения, см. <see cref="HotkeyDue"/> и <see cref="Taken"/>.</summary>
    public const uint Due = PInvoke.WM_APP + 1, TakenOver = PInvoke.WM_APP + 2;

    static ShellMessages? s_instance;

    readonly HWND _window;
    readonly uint _message = PInvoke.RegisterWindowMessage("SHELLHOOK");

    public ShellMessages()
    {
        s_instance = this;
        var instance = PInvoke.GetModuleHandle(default(PCWSTR));
        fixed (char* name = Program.Name + ".Shell")
        {
            var windowClass = new WNDCLASSEXW { cbSize = (uint)sizeof(WNDCLASSEXW), lpfnWndProc = &WindowProcedure, hInstance = instance, lpszClassName = name };
            PInvoke.RegisterClassEx(&windowClass);
            _window = PInvoke.CreateWindowEx(WINDOW_EX_STYLE.WS_EX_TOOLWINDOW, name, name, WINDOW_STYLE.WS_POPUP, 0, 0, 0, 0, default, default, instance, null);
        }
        PInvoke.RegisterShellHookWindow(_window);
    }

    /// <summary>Что случилось и с каким окном.</summary>
    public event Action<uint, nint>? Received;
    /// <summary>Нажали сочетание, которое записано за этим окном.</summary>
    public event Action<int>? HotkeyPressed;
    /// <summary>Сочетание с этим номером нажали за человека, и к этому времени оно уже должно было прийти.</summary>
    public event Action<int>? HotkeyDue;
    /// <summary>Меню Windows закрыли, чтобы вместо него открыть своё.</summary>
    public event Action<WinWish, nint>? Taken;
    /// <summary>Невидимое окно: сделав активным его, можно нажать за человека клавиши, даже если до этого была активна программа с правами администратора.</summary>
    public nint Hwnd => _window;

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    static LRESULT WindowProcedure(HWND window, uint message, WPARAM w, LPARAM l)
    {
        if (s_instance is not { } self || message != self._message && message is not (PInvoke.WM_HOTKEY or Due or TakenOver)) return PInvoke.DefWindowProc(window, message, w, l);
        if (message == PInvoke.WM_HOTKEY) self.HotkeyPressed?.Invoke((int)w.Value);
        else if (message == Due) self.HotkeyDue?.Invoke((int)w.Value);
        else if (message == TakenOver) self.Taken?.Invoke((WinWish)w.Value, l.Value);
        else self.Received?.Invoke((uint)w.Value, l.Value);
        return default;
    }

    public void Dispose()
    {
        s_instance = null;
        PInvoke.DeregisterShellHookWindow(_window);
        PInvoke.DestroyWindow(_window);
    }
}
