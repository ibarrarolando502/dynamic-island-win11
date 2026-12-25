using System.Diagnostics;
using Island.Interop;
using Island.Settings;
using Island.Setup;
using Microsoft.Win32;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Island.Services;

/// <summary>То, от чего на чужом компьютере зависит, увидит ли остров уведомления. Пишется в журнал, когда его включают и когда проверяют уведомления.</summary>
static class SystemReport
{
    const string Windows = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", User = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion", Machine = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion";
    const string Senders = @"Software\Microsoft\Windows\CurrentVersion\Notifications\Settings";

    /// <summary>Программы, которые правят проводник или его окна: с ними уведомления может рисовать кто-то другой.</summary>
    static readonly string[] s_shells = ["TopNotify", "windhawk", "StartAllBackCfg", "ep_dwm", "ep_taskbar", "yasb", "seelen-ui"];

    /// <summary>Занимает десятки миллисекунд, поэтому не в потоке интерфейса.</summary>
    public static void Write()
    {
        var settings = new AppSettings();
        Tell("остров", () => $"версия {Installer.Version}, {Log.Hide(Environment.ProcessPath ?? "")}, с правами администратора: {Environment.IsPrivilegedProcess}");
        Tell("Windows", () => $"{(Read(Windows, "CurrentBuild") is string build && int.TryParse(build, out int number) && number >= 22000 ? 11 : 10)}, {Read(Windows, "DisplayVersion")}, сборка {Read(Windows, "CurrentBuild")}.{Read(Windows, "UBR")}, {Read(Windows, "EditionID")}, язык {Read(@"HKEY_CURRENT_USER\Control Panel\International", "LocaleName")}, включена {TimeSpan.FromMilliseconds(Environment.TickCount64):d\\.hh\\:mm} назад");
        Tell("настройки", () => $"читать: {settings.ReadNotifications}, показывать: {settings.ShowNotifications}, прятать в полноэкранных: {settings.HideInFullscreen}, место: {settings.Placement}");
        Tell("уведомления Windows", () => $"включены: {Read(User + @"\PushNotifications", "ToastEnabled") ?? "да"}, запрет политикой: {Read(@"HKEY_CURRENT_USER\Software\Policies\Microsoft\Windows\CurrentVersion\PushNotifications", "NoToastApplicationNotification") ?? "нет"}, режим: {ToastNotificationManager.GetDefault().NotificationMode}");
        Tell("доступ к ним", () => $"слушатель: {UserNotificationListener.Current.GetAccessStatus()}, компьютер: {Consent(Machine)}, пользователь: {Consent(User)}, политика: {Read(@"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessNotifications") ?? "нет"}");
        Tell("база", ToastBase.Describe);
        Tell("службы", () => string.Join(", ", Process.GetProcesses().Where(its => its.ProcessName is "ShellExperienceHost" or "explorer" || s_shells.Contains(its.ProcessName, StringComparer.OrdinalIgnoreCase)).Select(its => its.ProcessName).Distinct()));
        Tell("отправители", () =>
        {
            using var senders = Registry.CurrentUser.OpenSubKey(Senders);
            return string.Join("; ", (senders?.GetSubKeyNames() ?? []).Take(80).Select(app =>
            {
                using var its = senders!.OpenSubKey(app);
                string limits = string.Concat(new[] { "Enabled", "ShowBanner", "ShowInActionCenter" }.Where(name => its?.GetValue(name) is 0).Select(name => $" {name}=0"));
                return app + limits;
            }));
        });
    }

    /// <summary>Любая строчка отчёта может не выйти, и это тоже ответ.</summary>
    static void Tell(string area, Func<string> text)
    {
        string line;
        try { line = text(); }
        catch (Exception e) { line = "не вышло: " + Log.Describe(e); }
        Log.Write(area, $"{line}");
    }

    static object? Read(string key, string name) => Registry.GetValue(key, name, null);

    static object Consent(string root) => Read(root + @"\CapabilityAccessManager\ConsentStore\userNotificationListener", "Value") ?? "не задано";
}
