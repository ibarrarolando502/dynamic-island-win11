using Island.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.RemoteDesktop;

namespace Island.Services;

internal sealed class SystemActions : ISystemActions
{
    public void OpenSettings(bool ofTaskbar) => Explorer.Run(Environment.ProcessPath!, Preferences.SettingsApp.Argument + (ofTaskbar ? $" {Preferences.SettingsTab.Taskbar}" : ""), null);

    public void Search(string track) => Explorer.Run($"https://www.youtube.com/results?search_query={Uri.EscapeDataString(track)}", null, null);

    public unsafe bool IsLocked
    {
        get
        {
            PWSTR buffer;
            uint size;
            if (!PInvoke.WTSQuerySessionInformation(default, PInvoke.WTS_CURRENT_SESSION, WTS_INFO_CLASS.WTSSessionInfoEx, &buffer, &size)) return false;
            bool isLocked = ((WTSINFOEXW*)buffer.Value)->Data.WTSInfoExLevel1.SessionFlags == 0; // WTS_SESSIONSTATE_LOCK
            PInvoke.WTSFreeMemory(buffer);
            return isLocked;
        }
    }
}
