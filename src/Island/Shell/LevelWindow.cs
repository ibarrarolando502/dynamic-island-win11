using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Island.Shell;

/// <summary>
/// Окно громкости и яркости самой Windows: пока их показывает остров, оно не нужно. Клавиши громкости остров берёт себе, и до Windows они не доходят,
/// но громкость меняют и наушники, а яркость — клавиши ноутбука. Для таких случаев окно сворачивается. Оно принадлежит проводнику, живёт всё время
/// и, свёрнутое, остаётся свёрнутым, даже когда проводник его показывает. Просьбы к нему не ждут ответа: проводник бывает и зависшим.
/// </summary>
static unsafe class LevelWindow
{
    const string ClassName = "XamlExplorerHostIslandWindow";

    /// <returns>false, если окна пока нет: Windows создаёт его, когда показывает впервые после входа.</returns>
    public static bool Hide()
    {
        if (Find() is not { IsNull: false } window) return false;
        if (!PInvoke.IsIconic(window)) PInvoke.ShowWindowAsync(window, SHOW_WINDOW_CMD.SW_SHOWMINNOACTIVE);
        return true;
    }

    /// <summary>Отдаёт окно Windows: без острова громкость снова показывает она.</summary>
    public static void Restore()
    {
        if (Find() is not { IsNull: false } window || !PInvoke.IsIconic(window)) return;
        PInvoke.ShowWindowAsync(window, SHOW_WINDOW_CMD.SW_SHOWNOACTIVATE);
        PInvoke.ShowWindowAsync(window, SHOW_WINDOW_CMD.SW_HIDE);
    }

    /// <summary>Таких окон у проводника несколько: переключатель задач, подсказки раскладок. У нужного нет заголовка, оно маленькое и не берёт фокус.</summary>
    static HWND Find()
    {
        HWND window = default;
        while (true)
        {
            window = PInvoke.FindWindowEx(default, window, ClassName, null);
            if (window.IsNull) return default;
            const WINDOW_EX_STYLE needed = WINDOW_EX_STYLE.WS_EX_NOACTIVATE | WINDOW_EX_STYLE.WS_EX_TOPMOST;
            var style = (WINDOW_EX_STYLE)PInvoke.GetWindowLong(window, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);
            if ((style & needed) != needed || PInvoke.GetWindowTextLength(window) > 0) continue;
            RECT place;
            if (PInvoke.IsIconic(window) || PInvoke.GetWindowRect(window, &place) && place.right - place.left is > 0 and < 700 && place.bottom - place.top is > 0 and < 300) return window;
        }
    }
}
