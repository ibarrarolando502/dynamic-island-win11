using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Island.Core.Dock;
using Island.Interop;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Island.Dock;

/// <summary>
/// Win открывает свой «Пуск», Win+S — свой поиск. Обычным сочетанием их не занять: и то и другое Windows оставляет себе, поэтому о нажатиях узнаёт ловушка клавиатуры.
/// Саму Win она не задерживает: в нужный миг вставляет ничего не значащую клавишу, и Windows считает, что было сочетание. А занято это сочетание невидимым окном панели, и вместе с ним приходит право стать активной.
/// Набранного ловушка не помнит и не записывает: её занимают только Win и S. Пока впереди программа с правами администратора, Windows о клавишах не рассказывает, и открывается её собственный «Пуск».
/// </summary>
sealed unsafe class WinKeys : IWinKeys, IDisposable
{
    /// <summary>Номер сочетания для «Пуска»; у поиска следующий.</summary>
    public const int HotkeyId = 0x3E8;
    /// <summary>Клавиш с такими номерами не бывает.</summary>
    const VIRTUAL_KEY StartMask = (VIRTUAL_KEY)0xE8, SearchMask = (VIRTUAL_KEY)0x97;
    /// <summary>Пометка на том, что нажато отсюда.</summary>
    const nuint Tag = 0x49534C44;
    const uint Again = PInvoke.WM_APP + 1;

    static WinTap s_tap;

    readonly ShellMessages _shell;
    Thread? _thread;
    uint _threadId;
    bool _isOn, _isSuspended;

    public WinKeys(ShellMessages shell)
    {
        _shell = shell;
        shell.HotkeyPressed += OnHotkey;
    }

    public event Action<WinWish>? Pressed;

    public bool IsOn
    {
        set
        {
            _isOn = value;
            Arrange();
        }
    }

    public bool IsSuspended
    {
        set
        {
            if (value == _isSuspended) return;
            _isSuspended = value;
            Arrange();
        }
    }

    void OnHotkey(int id)
    {
        if (_thread is not null && id is HotkeyId or HotkeyId + 1) Pressed?.Invoke(id == HotkeyId ? WinWish.Start : WinWish.Search);
    }

    void Arrange()
    {
        bool isNeeded = _isOn && !_isSuspended;
        if (isNeeded == _thread is not null) return;
        if (!isNeeded)
        {
            Stop();
            return;
        }
        if (!Take(HotkeyId, StartMask) || !Take(HotkeyId + 1, SearchMask))
        {
            Log.Write("клавиши", $"сочетание занято: {Marshal.GetLastPInvokeError()}");
            Free();
            return; // без него свой «Пуск» не стал бы активным: пусть открывается тот, что у Windows
        }
        using var ready = new ManualResetEventSlim();
        _thread = new(() => Run(ready), 128 * 1024) { IsBackground = true, Name = "WinKeys", Priority = ThreadPriority.Highest };
        _thread.Start();
        ready.Wait();
        Log.Write("клавиши", $"Win и Win+S открывают свои меню");
    }

    bool Take(int id, VIRTUAL_KEY key) => PInvoke.RegisterHotKey((HWND)_shell.Hwnd, id, HOT_KEY_MODIFIERS.MOD_WIN | HOT_KEY_MODIFIERS.MOD_NOREPEAT, (uint)key);

    void Free()
    {
        PInvoke.UnregisterHotKey((HWND)_shell.Hwnd, HotkeyId);
        PInvoke.UnregisterHotKey((HWND)_shell.Hwnd, HotkeyId + 1);
    }

    void Stop()
    {
        PInvoke.PostThreadMessage(_threadId, PInvoke.WM_QUIT, 0, 0);
        _thread!.Join(1000);
        _thread = null;
        Free();
        Log.Write("клавиши", $"Win снова у Windows");
    }

    /// <summary>Ставит ловушку заново. Windows снимает её молча, если компьютер надолго задумался.</summary>
    public void Renew()
    {
        if (_thread is not null) PInvoke.PostThreadMessage(_threadId, Again, 0, 0);
    }

    // ---- Поток ловушки ----

    void Run(ManualResetEventSlim ready)
    {
        MSG message;
        PInvoke.PeekMessage(&message, default, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_NOREMOVE); // заводит очередь потока
        _threadId = PInvoke.GetCurrentThreadId();
        var hook = Set();
        ready.Set();
        while (PInvoke.GetMessage(&message, default, 0, 0) > 0)
        {
            if (message.message != Again) continue;
            PInvoke.UnhookWindowsHookEx(hook);
            hook = Set();
        }
        PInvoke.UnhookWindowsHookEx(hook);
    }

    static HHOOK Set()
    {
        s_tap = default;
        var hook = PInvoke.SetWindowsHookEx(WINDOWS_HOOK_ID.WH_KEYBOARD_LL, &OnKey, PInvoke.GetModuleHandle(default(PCWSTR)), 0);
        if (hook.IsNull) Log.Write("клавиши", $"ловушка не встала: {Marshal.GetLastPInvokeError()}");
        return hook;
    }

    /// <summary>Вызывается на каждое нажатие во всей Windows, поэтому для чужих клавиш здесь нет ничего, кроме одного сравнения.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static LRESULT OnKey(int code, WPARAM w, LPARAM l)
    {
        if (code == 0)
        {
            var key = (KBDLLHOOKSTRUCT*)l.Value;
            if (key->dwExtraInfo != Tag)
            {
                int its = (int)key->vkCode;
                bool isKnown = WinTap.Matters(its);
                var (wish, isEaten) = s_tap.Take(its, key->flags.HasFlag(KBDLLHOOKSTRUCT_FLAGS.LLKHF_UP), key->time, isKnown && IsDown(its), isKnown && (IsDown(WinTap.LeftWin) || IsDown(WinTap.RightWin)), isKnown && (IsDown((int)VIRTUAL_KEY.VK_SHIFT) || IsDown((int)VIRTUAL_KEY.VK_CONTROL) || IsDown((int)VIRTUAL_KEY.VK_MENU)));
                if (wish != WinWish.None) Press(wish);
                if (isEaten) return new(1);
            }
        }
        return PInvoke.CallNextHookEx(default, code, w, l); // отпускание Win всегда идёт дальше: залипнуть ей не от чего
    }

    static bool IsDown(int key) => PInvoke.GetAsyncKeyState(key) < 0;

    static void Press(WinWish wish)
    {
        var inputs = stackalloc INPUT[2];
        for (int i = 0; i < 2; i++)
        {
            inputs[i] = new() { type = INPUT_TYPE.INPUT_KEYBOARD };
            inputs[i].Anonymous.ki = new() { wVk = wish == WinWish.Start ? StartMask : SearchMask, dwFlags = i == 0 ? 0 : KEYBD_EVENT_FLAGS.KEYEVENTF_KEYUP, dwExtraInfo = Tag };
        }
        PInvoke.SendInput(2, inputs, sizeof(INPUT)); // не дошло — откроется «Пуск» Windows
    }

    public void Dispose()
    {
        if (_thread is not null) Stop();
        _shell.HotkeyPressed -= OnHotkey;
    }
}
