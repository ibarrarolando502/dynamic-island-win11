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

    [LibraryImport("ntdll.dll")]
    private static partial int NtQueryInformationProcess(nint process, int subject, void* answer, uint size, uint* needed);
    [LibraryImport("shell32.dll")]
    private static partial char** CommandLineToArgvW(char* line, out int count);
    [LibraryImport("shell32.dll")]
    private static partial int SHGetPropertyStoreForWindow(nint window, in Guid type, out nint store);

    /// <returns>Файл программы; null, если Windows его не говорит.</returns>
    public static string? PathOf(HWND window)
    {
        uint id;
        PInvoke.GetWindowThreadProcessId(window, &id);
        return PathOf(id);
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
