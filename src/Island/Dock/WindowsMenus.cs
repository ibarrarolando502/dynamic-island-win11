using Island.Core.Dock;
using Island.Interop;
using Island.Shell;
using Windows.Win32;
using Windows.Win32.Foundation;

namespace Island.Dock;

/// <summary>«Пуск», поиск и другие окошки самой Windows. Рисуют их особые процессы, а класс у окон тот же, что у приложений из магазина. Закрытое, окно никуда не девается, а только скрыто самой системой.</summary>
static unsafe class WindowsMenus
{
    const string CoreWindow = "Windows.UI.Core.CoreWindow", StartFile = "startmenuexperiencehost.exe", SearchFile = "searchhost.exe";

    /// <returns>Окно «Пуска» или поиска; пустое, если его процесс ещё не запущен.</returns>
    public static HWND Find(WinWish which)
    {
        HWND found = default;
        for (HWND window = default; !(window = PInvoke.FindWindowEx(default, window, CoreWindow, null)).IsNull;)
        {
            if (FileOf(window) != (which == WinWish.Start ? StartFile : SearchFile)) continue;
            if (PInvoke.IsWindowVisible(window)) return window;
            if (found.IsNull) found = window;
        }
        return found;
    }

    public static bool IsOpen(HWND window) => !window.IsNull && PInvoke.IsWindowVisible(window) && ToastWindow.IsShown(window);

    /// <summary>Из этих ли оно окошек: «Пуск», поиск, быстрые настройки, центр уведомлений.</summary>
    public static bool Is(HWND window) => ClassOf(window) is CoreWindow or "ControlCenterWindow" && FileOf(window) is StartFile or SearchFile or "shellexperiencehost.exe" or "shellhost.exe";

    /// <summary>«Пуск» ли это или поиск. Активным вместе с «Пуском» становится окно поиска: в нём строка, куда печатают.</summary>
    public static bool IsMenu(HWND window) => ClassOf(window) is CoreWindow && FileOf(window) is StartFile or SearchFile;

    static string ClassOf(HWND window)
    {
        const int length = 48;
        var name = stackalloc char[length];
        return new(name, 0, PInvoke.GetClassName(window, name, length));
    }

    static string? FileOf(HWND window) => Path.GetFileName(WindowOwner.PathOf(window))?.ToLowerInvariant();

    /// <summary>Остров оборвали в тот самый миг, когда он менял одно из них своим: невидимым оно осталось бы до выхода из Windows.</summary>
    public static void Restore()
    {
        foreach (var which in (ReadOnlySpan<WinWish>)[WinWish.Start, WinWish.Search])
        {
            var window = Find(which);
            if (window.IsNull) continue;
            var veil = new Veil(window);
            if (!veil.IsInvisible) continue;
            veil.Return();
            veil.Wait(300);
        }
    }
}
