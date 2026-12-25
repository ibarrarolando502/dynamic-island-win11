using System.Runtime.InteropServices;
using Island.Core.Keys;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Island.Preferences;

/// <summary>
/// Ловит сочетание раньше всех остальных: иначе Win открыл бы меню «Пуск», а занятое сочетание сработало бы у своей программы.
/// Подключён только на время записи и только пока активно окно настроек. Услышанное приходит окну сообщением: сама ловушка должна отвечать Windows сразу.
/// </summary>
sealed unsafe class KeyRecorder(nint window)
{
    public const uint Message = PInvoke.WM_APP + 3;

    static KeyRecorder? s_instance;

    readonly HashSet<int> _held = []; // клавиши, нажатия которых до системы не дошли
    HHOOK _hook;
    HWINEVENTHOOK _desktop;
    int _ignored; // клавиша, которой запись начали: её ещё не отпустили
    bool _isRecording;

    public void Start()
    {
        Abort();
        (s_instance, _isRecording) = (this, true);
        _ignored = 0;
        foreach (var key in (ReadOnlySpan<VIRTUAL_KEY>)[VIRTUAL_KEY.VK_RETURN, VIRTUAL_KEY.VK_SPACE])
            if (PInvoke.GetAsyncKeyState((int)key) < 0) _ignored = (int)key;
        _hook = PInvoke.SetWindowsHookEx(WINDOWS_HOOK_ID.WH_KEYBOARD_LL, &Hook, PInvoke.GetModuleHandle(default(PCWSTR)), 0);
        _desktop = PInvoke.SetWinEventHook(PInvoke.EVENT_SYSTEM_DESKTOPSWITCH, PInvoke.EVENT_SYSTEM_DESKTOPSWITCH, default(HMODULE), &OnDesktopSwitch, 0, 0, PInvoke.WINEVENT_OUTOFCONTEXT);
    }

    /// <summary>Запись закончена. Ловушка ждёт, пока клавиши отпустят: повторы удержанного Esc закрыли бы окно, а повторы Enter начали бы запись снова.</summary>
    public void Stop()
    {
        _isRecording = false;
        if (_held.Count == 0) Abort();
    }

    /// <summary>Отключается немедленно: клавиатура понадобилась другому окну.</summary>
    public void Abort()
    {
        if (!_hook.IsNull) PInvoke.UnhookWindowsHookEx(_hook);
        if (!_desktop.IsNull) PInvoke.UnhookWinEvent(_desktop);
        (_hook, _desktop, _isRecording) = (default, default, false);
        _held.Clear();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    static LRESULT Hook(int code, WPARAM w, LPARAM l)
    {
        bool isTaken = code == 0 && s_instance?.Take((int)((KBDLLHOOKSTRUCT*)l.Value)->vkCode, isUp: (uint)w.Value is PInvoke.WM_KEYUP or PInvoke.WM_SYSKEYUP) == true;
        return isTaken ? new LRESULT(1) : PInvoke.CallNextHookEx(default, code, w, l);
    }

    /// <summary>После Ctrl+Alt+Del клавиши отпускают уже на экране Windows, куда ловушка не достаёт: без этого они остались бы нажатыми и приписались бы к следующей.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    static void OnDesktopSwitch(HWINEVENTHOOK hook, uint type, HWND window, int objectId, int childId, uint thread, uint time) => s_instance?.Forget();

    void Forget()
    {
        _held.Clear();
        if (_isRecording) Post(0);
        else Abort();
    }

    /// <returns>true, если дальше клавиша идти не должна.</returns>
    bool Take(int key, bool isUp)
    {
        if (isUp)
        {
            if (key == _ignored) _ignored = 0;
            if (!_held.Remove(key)) return false; // нажатие система видела, должна увидеть и отпускание
            if (_isRecording && ModifierOf(key) != 0) Post(0);
            else if (!_isRecording && _held.Count == 0) Abort();
            return true;
        }
        if (!_isRecording) return _held.Contains(key);
        if (key == _ignored || PInvoke.GetForegroundWindow() != (HWND)window) return false;
        if (_held.Add(key)) Post(ModifierOf(key) == 0 ? key : 0);
        return true;
    }

    void Post(int key)
    {
        var modifiers = KeyModifiers.None;
        foreach (int its in _held) modifiers |= ModifierOf(its);
        PInvoke.PostMessage((HWND)window, Message, (nuint)key, (nint)modifiers);
    }

    static KeyModifiers ModifierOf(int key) => (VIRTUAL_KEY)key switch
    {
        VIRTUAL_KEY.VK_LCONTROL or VIRTUAL_KEY.VK_RCONTROL or VIRTUAL_KEY.VK_CONTROL => KeyModifiers.Control,
        VIRTUAL_KEY.VK_LMENU or VIRTUAL_KEY.VK_RMENU or VIRTUAL_KEY.VK_MENU => KeyModifiers.Alt,
        VIRTUAL_KEY.VK_LSHIFT or VIRTUAL_KEY.VK_RSHIFT or VIRTUAL_KEY.VK_SHIFT => KeyModifiers.Shift,
        VIRTUAL_KEY.VK_LWIN or VIRTUAL_KEY.VK_RWIN => KeyModifiers.Windows,
        _ => KeyModifiers.None,
    };
}
