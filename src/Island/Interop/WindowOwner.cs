using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;

namespace Island.Interop;

/// <summary>Чьё это окно.</summary>
static unsafe partial class WindowOwner
{
    /// <summary>ProcessCommandLineInformation</summary>
    const int CommandLine = 60;

    /// <summary>SystemProcessIdInformation</summary>
    const int ImageName = 88;

    [LibraryImport("ntdll.dll")]
    private static partial int NtQuerySystemInformation(int subject, void* answer, uint size, uint* needed);
    [LibraryImport("user32.dll")]
    private static partial nint HungWindowFromGhostWindow(nint window);
    [LibraryImport("user32.dll")]
    private static partial nint GhostWindowFromHungWindow(nint window);
    [LibraryImport("ntdll.dll")]
    private static partial int NtQueryInformationProcess(nint process, int subject, void* answer, uint size, uint* needed);
    [LibraryImport("shell32.dll")]
    private static partial char** CommandLineToArgvW(char* line, out int count);
    [LibraryImport("shell32.dll")]
    private static partial int SHGetPropertyStoreForWindow(nint window, in Guid type, out nint store);
    [LibraryImport("kernel32.dll")]
    private static partial int GetApplicationUserModelId(nint process, uint* length, char* app);

    /// <summary>Все окна на экране и вне его, верхние первыми. Сначала весь список, а разбираться с окнами потом: пока это делаешь, они меняются местами.</summary>
    public static List<HWND> All()
    {
        var all = new List<HWND>();
        var list = GCHandle.Alloc(all);
        PInvoke.EnumWindows(&Add, GCHandle.ToIntPtr(list));
        list.Free();
        return all;

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        static BOOL Add(HWND window, LPARAM list)
        {
            ((List<HWND>)GCHandle.FromIntPtr(list).Target!).Add(window);
            return true;
        }
    }

    public static uint ProcessOf(HWND window)
    {
        uint id = 0;
        PInvoke.GetWindowThreadProcessId(window, &id);
        return id;
    }

    /// <returns>Файл программы; null, если Windows его не говорит.</returns>
    public static string? PathOf(HWND window) => PathOf(ProcessOf(window));

    /// <summary>Окно ли это программы, которую Windows зовёт так.</summary>
    /// <param name="file">Её файл, если он известен: само окно называет себя не всегда.</param>
    public static bool IsOf(HWND window, string app, string? file)
    {
        if (window.IsNull) return false;
        if (AppOf(window) == app) return true;
        uint id = ProcessOf(window);
        return file is not null && Path.GetFileName(PathOf(id) ?? "").Equals(Path.GetFileName(file), StringComparison.OrdinalIgnoreCase) || app.Contains('!') && PackageOf(id) == app;
    }

    /// <summary>Работает ли программа из магазина, пусть и без окон.</summary>
    public static bool IsPackageRunning(string app)
    {
        var all = System.Diagnostics.Process.GetProcesses();
        bool isRunning = Array.Exists(all, its => PackageOf((uint)its.Id) == app);
        foreach (var its in all) its.Dispose();
        return isRunning;
    }

    /// <summary>Имя программы из магазина: его знает сам процесс.</summary>
    public static string? PackageOf(uint id)
    {
        var process = PInvoke.OpenProcess(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, id);
        if (process.IsNull) return null;
        uint length = 256;
        char* app = stackalloc char[(int)length];
        bool isKnown = GetApplicationUserModelId((nint)process.Value, &length, app) == 0;
        PInvoke.CloseHandle(process);
        return isKnown ? new(app) : null;
    }

    public static string? PathOf(uint id)
    {
        var process = PInvoke.OpenProcess(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, id);
        if (process.IsNull) return null;
        const int length = 1024;
        char* path = stackalloc char[length];
        uint size = length;
        bool isKnown = PInvoke.QueryFullProcessImageName(process, PROCESS_NAME_FORMAT.PROCESS_NAME_WIN32, path, &size);
        PInvoke.CloseHandle(process);
        return isKnown ? new(path, 0, (int)size) : null;
    }

    /// <summary>Файл процесса, о котором Windows не говорит ничего другого: защищённая программа, античит. Имя у него такое, каким его знает сама система: «\Device\HarddiskVolume3\…».</summary>
    /// <returns>null, если процесса уже нет.</returns>
    public static string? ImageOf(uint id)
    {
        const int length = 1024;
        char* name = stackalloc char[length];
        var question = new ImageQuestion { Process = (nint)id, Name = new() { Buffer = name, MaximumLength = length * sizeof(char) } };
        return NtQuerySystemInformation(ImageName, &question, (uint)sizeof(ImageQuestion), null) >= 0 && question.Name.Length > 0 ? new(name, 0, question.Name.Length / sizeof(char)) : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ImageQuestion
    {
        public nint Process;
        public UNICODE_STRING Name;
    }

    /// <summary>Когда процесс запустили; null, если его нет или Windows не говорит.</summary>
    public static long? StartOf(uint id)
    {
        var process = PInvoke.OpenProcess(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, id);
        if (process.IsNull) return null;
        System.Runtime.InteropServices.ComTypes.FILETIME start, end, kernel, user;
        bool isKnown = PInvoke.GetProcessTimes(process, &start, &end, &kernel, &user);
        PInvoke.CloseHandle(process);
        return isKnown ? (long)start.dwHighDateTime << 32 | (uint)start.dwLowDateTime : null;
    }

    /// <summary>Сколько секунд работает программа, чьё это окно; бесконечность, если Windows не говорит или часы успели перевести.</summary>
    public static double AgeOf(HWND window) => StartOf(ProcessOf(window)) is { } start && (DateTime.UtcNow - DateTime.FromFileTimeUtc(start)).TotalSeconds is >= 0 and var age ? age : double.PositiveInfinity;

    /// <summary>Программа зависла, и вместо её окна Windows показывает его бледный снимок. Панели нужно само окно: снимок принадлежит уже не ей.</summary>
    public static HWND RealOf(HWND window)
    {
        const int length = 8;
        char* name = stackalloc char[length];
        return new ReadOnlySpan<char>(name, PInvoke.GetClassName(window, name, length)) is "Ghost" && HungWindowFromGhostWindow((nint)window.Value) is not 0 and var real ? (HWND)real : window;
    }

    /// <summary>Наоборот: то, что на экране вместо зависшего окна; у живого это оно само. Снимок Windows можно и свернуть, и вывести вперёд, а щелчок по его крестику предложит закрыть программу.</summary>
    public static HWND ShownOf(HWND window) => PInvoke.IsHungAppWindow(window) && GhostWindowFromHungWindow((nint)window.Value) is not 0 and var ghost ? (HWND)ghost : window;

    /// <summary>То, как окно представилось Windows, см. <see cref="PropertyStore"/>.</summary>
    /// <returns>0, если спросить не вышло.</returns>
    public static nint StoreOf(HWND window) => SHGetPropertyStoreForWindow((nint)window.Value, PropertyStore.Type, out nint store) < 0 ? 0 : store;

    /// <summary>Имя, под которым панель задач собирает окна вместе.</summary>
    /// <returns>Пусто, если окно его не называет.</returns>
    public static string AppOf(HWND window)
    {
        if (SHGetPropertyStoreForWindow((nint)window.Value, PropertyStore.Type, out nint store) < 0) return "";
        string? app = PropertyStore.App(store);
        RawCom.Release(ref store);
        return app ?? "";
    }

    /// <summary>С чем программу запустили.</summary>
    /// <returns>Пусто, если Windows этого не говорит.</returns>
    public static string[] ArgumentsOf(uint id)
    {
        var process = PInvoke.OpenProcess(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, id);
        if (process.IsNull) return [];
        uint size = 0;
        NtQueryInformationProcess(process, CommandLine, null, 0, &size);
        byte[] answer = new byte[size + 2]; // и ноль в конце строки
        fixed (byte* its = answer)
        {
            int code = size == 0 ? -1 : NtQueryInformationProcess(process, CommandLine, its, size, &size);
            PInvoke.CloseHandle(process);
            if (code != 0) return [];
            var words = CommandLineToArgvW(((UNICODE_STRING*)its)->Buffer, out int count);
            if (words is null) return [];
            string[] all = [.. Enumerable.Range(0, count).Select(i => new string(words[i]))];
            PInvoke.LocalFree((HLOCAL)words);
            return all;
        }
    }
}
