using Windows.Win32;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Island.Services;

/// <summary>Открывает файлы и папки так, как это сделал бы проводник.</summary>
static class Explorer
{
    public static void Open(string path) => Run(path, null, Path.GetDirectoryName(path)); // проводник тоже запускает программы в их папке

    /// <summary>Открывает папку, в которой лежит файл, и выделяет его.</summary>
    public static void Reveal(string path) => Run("explorer.exe", $"/select,\"{path}\"", null);

    /// <param name="isElevated">От имени администратора: Windows спросит разрешения.</param>
    public static void Run(string file, string? arguments, string? folder, bool isElevated = false)
    {
        // Запуск занимает десятки миллисекунд, а с уснувшего диска и секунды. Расширениям оболочки нужен однопоточный апартамент.
        var thread = new Thread(() => Execute(file, arguments, folder, isElevated)) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    /// <summary>То же, но дожидается, пока программа запустится. Потоку нужна однопоточная модель COM.</summary>
    public static unsafe void Execute(string file, string? arguments, string? folder, bool isElevated = false)
    {
        fixed (char* name = file, line = arguments, place = folder, verb = isElevated ? "runas" : null)
        {
            var info = new SHELLEXECUTEINFOW
            {
                cbSize = (uint)sizeof(SHELLEXECUTEINFOW),
                fMask = PInvoke.SEE_MASK_NOASYNC, // поток завершится сразу после вызова
                lpVerb = verb,
                lpFile = name,
                lpParameters = line,
                lpDirectory = place,
                nShow = (int)SHOW_WINDOW_CMD.SW_SHOWNORMAL,
            };
            PInvoke.ShellExecuteEx(&info); // если открыть не удалось, Windows объяснит это сама
        }
    }
}
