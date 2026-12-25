using System.Drawing;

namespace Island.Core;

/// <summary>
/// Отличает полноэкранную программу от обычного развёрнутого окна. Одних размеров мало: когда панель задач скрывается сама,
/// развёрнутое окно тоже закрывает весь монитор. Разница в стилях: переходя в полный экран, программы снимают с окна заголовок
/// и рамку, а программы с собственным заголовком (Chrome, VS Code) в обычном виде их оставляют и только не рисуют.
/// </summary>
public static class FullscreenRule
{
    const uint WS_CAPTION = 0x00C00000, WS_THICKFRAME = 0x00040000;
    const uint WS_EX_TRANSPARENT = 0x00000020, WS_EX_TOOLWINDOW = 0x00000080, WS_EX_APPWINDOW = 0x00040000, WS_EX_NOACTIVATE = 0x08000000;

    public static bool IsFullscreen(Rectangle window, Rectangle monitor, uint style, uint exStyle, bool isMaximized, string className)
    {
        if (monitor.IsEmpty || !window.Contains(monitor)) return false;
        if (IsShell(className) || (exStyle & WS_EX_TOOLWINDOW) != 0) return false;
        if ((style & WS_CAPTION) == WS_CAPTION) return false;

        // Сама по себе развёрнутость ничего не решает: браузер, развёрнутый до F11, остаётся развёрнутым и в полном экране.
        // Но вместе с рамкой для изменения размера это обычное окно с собственным заголовком.
        return !(isMaximized && (style & WS_THICKFRAME) != 0);
    }

    /// <summary>
    /// Окно, с которым работают, а значит, остров не должен его загораживать. Части самой Windows, панели и накладки
    /// (счётчик кадров, подсказки) не в счёт: их окна бывают невидимыми и во весь экран.
    /// </summary>
    public static bool IsWorkWindow(uint exStyle, string className) =>
        !IsShell(className) && (exStyle & (WS_EX_TRANSPARENT | WS_EX_NOACTIVATE)) == 0 && (exStyle & (WS_EX_TOOLWINDOW | WS_EX_APPWINDOW)) != WS_EX_TOOLWINDOW;

    /// <summary>Рабочий стол. Всё, что лежит ниже него, на экране не видно.</summary>
    public static bool IsDesktop(string className) => className is "Progman" or "WorkerW";

    static bool IsShell(string className) => IsDesktop(className) || className is
        "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
        or "XamlExplorerHostIslandWindow" or "XamlExplorerHostIslandWindow_WASDK" or "MultitaskingViewFrame" // Alt+Tab и представление задач
        or "TaskSwitcherWnd" or "ForegroundStaging"
        or "Windows.UI.Core.CoreWindow"; // «Пуск», поиск, центр уведомлений; обычные приложения UWP живут внутри ApplicationFrameWindow
}
