using Island.Interop;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security;
using Windows.Win32.System.Threading;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Island.Shell;

static unsafe class Keyboard
{
    /// <summary>Держат ли клавишу. Отвечает о том мгновении, к которому относится разбираемое сообщение.</summary>
    public static bool IsDown(VIRTUAL_KEY key) => PInvoke.GetKeyState((int)key) < 0;
    /// <summary>Держат ли её прямо сейчас, какому бы окну она ни доставалась.</summary>
    public static bool IsHeld(VIRTUAL_KEY key) => PInvoke.GetAsyncKeyState((int)key) < 0;

    /// <summary>Держали ли Ctrl и Shift, когда нажали кнопку мыши. Спрашивать об этом позже нельзя: у острова нет фокуса, и о клавишах он сам не узнаёт.</summary>
    public static bool HadControl { get; private set; }
    public static bool HadShift { get; private set; }

    /// <param name="flags">То, что пришло вместе с сообщением о кнопке мыши.</param>
    public static void Note(nuint flags) => (HadControl, HadShift) = ((flags & 8) != 0, (flags & 4) != 0); // MK_CONTROL, MK_SHIFT

    /// <summary>Сколько секунд к клавиатуре и мыши никто не прикасался.</summary>
    public static double IdleTime
    {
        get
        {
            var last = new LASTINPUTINFO { cbSize = (uint)sizeof(LASTINPUTINFO) };
            return PInvoke.GetLastInputInfo(&last) ? unchecked((uint)Environment.TickCount - last.dwTime) / 1000.0 : 0;
        }
    }

    /// <summary>Сколько раз и через сколько миллисекунд проверять, сменилось ли активное окно. Обычно хватает долей миллисекунды, а занятую программу дольше ждать незачем.</summary>
    const int Tries = 10, Step = 10;

    /// <summary>Активное окно. Пока одно сменяет другое, его нет вовсе, и этот миг стоит переждать.</summary>
    /// <returns>Пустое, если новое окно так и не отозвалось.</returns>
    public static HWND WaitForActive()
    {
        var window = PInvoke.GetForegroundWindow();
        for (int i = 0; i < Tries && window.IsNull; i++)
        {
            Thread.Sleep(Step);
            window = PInvoke.GetForegroundWindow();
        }
        return window;
    }

    /// <summary>Нажимает сочетание клавиш Windows за пользователя: системное меню открывается в точности таким же, как с клавиатуры.</summary>
    /// <returns>false, если нажатие не дошло бы: активна программа с правами администратора, и Windows молча его отбросит.</returns>
    public static bool Press(params ReadOnlySpan<VIRTUAL_KEY> keys)
    {
        // Окно, которое только что сделали активным, клавиатуру получает чуть погодя, а нажатия уже достались бы его программе: с правами администратора она их отбрасывает, а раскладка сменилась бы у прежней.
        var info = new GUITHREADINFO { cbSize = (uint)sizeof(GUITHREADINFO) };
        for (int i = 0; i < Tries && PInvoke.GetGUIThreadInfo(0, ref info) && info.hwndFocus.IsNull; i++) Thread.Sleep(Step);
        if (!Environment.IsPrivilegedProcess && IsForegroundElevated()) return false;
        int count = 2 * keys.Length;
        var inputs = stackalloc INPUT[count];
        for (int i = 0; i < keys.Length; i++)
        {
            inputs[i] = Key(keys[i], 0);
            inputs[count - 1 - i] = Key(keys[i], KEYBD_EVENT_FLAGS.KEYEVENTF_KEYUP); // отпускаем в обратном порядке
        }
        return PInvoke.SendInput((uint)count, inputs, sizeof(INPUT)) == count;
    }

    static INPUT Key(VIRTUAL_KEY key, KEYBD_EVENT_FLAGS flags)
    {
        var input = new INPUT { type = INPUT_TYPE.INPUT_KEYBOARD };
        input.Anonymous.ki = new() { wVk = key, dwFlags = flags };
        return input;
    }

    static bool IsForegroundElevated()
    {
        uint id = WindowOwner.ProcessOf(PInvoke.GetForegroundWindow());
        if (id == 0) return false; // активного окна так и не дождались
        var process = PInvoke.OpenProcess(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, id);
        HANDLE token;
        TOKEN_ELEVATION elevation = default;
        uint size;
        // Если в сведениях отказано, у программы точно больше прав, чем у острова.
        bool isKnown = PInvoke.OpenProcessToken(process, TOKEN_ACCESS_MASK.TOKEN_QUERY, &token);
        if (isKnown)
        {
            isKnown = PInvoke.GetTokenInformation(token, TOKEN_INFORMATION_CLASS.TokenElevation, &elevation, (uint)sizeof(TOKEN_ELEVATION), &size);
            PInvoke.CloseHandle(token);
        }
        PInvoke.CloseHandle(process);
        return !isKnown || elevation.TokenIsElevated != 0;
    }
}
