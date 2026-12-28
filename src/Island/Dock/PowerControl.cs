using System.Runtime.InteropServices;
using Island.Core.Dock;
using Island.Interop;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security;
using Windows.Win32.System.Power;
using Windows.Win32.System.RemoteDesktop;
using Windows.Win32.System.Shutdown;

namespace Island.Dock;

/// <summary>
/// Выключение, перезагрузка, сон и выход — теми же вызовами, что и меню самой Windows (shutdownux.dll). Программы никто не обрывает: у той, где что-то не сохранено, спросят, и человек может передумать.
/// </summary>
static unsafe class PowerControl
{
    const string Shown = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\FlyoutMenuSettings", Explorer = @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", System = @"Software\Microsoft\Windows\CurrentVersion\Policies\System", Start = @"SOFTWARE\Microsoft\PolicyManager\current\device\Start";
    /// <summary>Отсюда меню Windows узнаёт, что ему предложить: 2 — обновить и перезагрузить, 8 — обновить и выключить.</summary>
    const string Updates = @"SOFTWARE\Microsoft\WindowsUpdate\Orchestrator";
    const SHUTDOWN_REASON Planned = (SHUTDOWN_REASON)0x80000000;

    /// <summary>Что сейчас можно, сверху вниз, в том же порядке, что и у Windows. Блокировку, сон и гибернацию человек включает и убирает в её «Электропитании».</summary>
    public static IReadOnlyList<PowerAction> Actions
    {
        get
        {
            List<PowerAction> actions = [];
            if (PInvoke.GetSystemMetrics(Windows.Win32.UI.WindowsAndMessaging.SYSTEM_METRICS_INDEX.SM_REMOTESESSION) != 0) return actions; // компьютер далеко, и включить его потом будет некому
            if (Has(Explorer, "NoClose") || Has(Explorer, "HidePowerOptions") || Has(Start, "HidePowerButton")) return actions;
            int offers = Registry.GetValue($@"HKEY_LOCAL_MACHINE\{Updates}", "ShutdownFlyoutOptions", 0) is int its and > 0 and <= 15 ? its : 0;
            if (CanLock) actions.Add(PowerAction.Lock);
            var (canSleep, canHibernate) = Abilities;
            if (canSleep && IsShown("ShowSleepOption", isUsual: true) && !Has(Start, "HideSleep")) actions.Add(PowerAction.Sleep);
            if (canHibernate && IsShown("ShowHibernateOption", isUsual: false) && !Has(Start, "HideHibernate")) actions.Add(PowerAction.Hibernate);
            if (!Has(Start, "HideShutDown")) actions.AddRange((offers & 8) != 0 ? [PowerAction.UpdateAndShutDown, PowerAction.ShutDown] : [PowerAction.ShutDown]);
            if (!Has(Start, "HideRestart")) actions.AddRange((offers & 2) != 0 ? [PowerAction.UpdateAndRestart, PowerAction.Restart] : [PowerAction.Restart]);
            return actions;
        }
    }

    public static bool CanLock => IsShown("ShowLockOption", isUsual: true) && !Has(System, "DisableLockWorkstation") && !Has(Start, "HideLock");
    public static bool CanSignOut => !Has(Explorer, "NoLogoff") && !Has(Start, "HideSignOut");

    /// <summary>Запрещено ли это политикой компьютера или пользователя.</summary>
    static bool Has(string key, string name) => Registry.GetValue($@"HKEY_LOCAL_MACHINE\{key}", name, 0) is int and > 0 || Registry.GetValue($@"HKEY_CURRENT_USER\{key}", name, 0) is int and > 0;

    static bool IsShown(string name, bool isUsual) => Registry.GetValue($@"HKEY_LOCAL_MACHINE\{Shown}", name, null) is int its ? its != 0 : isUsual;

    static (bool Sleep, bool Hibernate) Abilities
    {
        get
        {
            SYSTEM_POWER_CAPABILITIES its;
            bool isTold = PInvoke.CallNtPowerInformation(POWER_INFORMATION_LEVEL.SystemPowerCapabilities, null, 0, &its, (uint)sizeof(SYSTEM_POWER_CAPABILITIES)).SeverityCode == NTSTATUS.Severity.Success;
            return isTold ? (its.SystemS1 || its.SystemS2 || its.SystemS3 || its.AoAc, its.SystemS4 && its.HiberFilePresent) : default;
        }
    }

    /// <summary>Вошёл ли кто-нибудь ещё, хотя бы и ушёл потом, не выходя. Без его ведома Windows компьютер не выключит, и спросить нужно до того.</summary>
    public static bool HasOthers
    {
        get
        {
            WTS_SESSION_INFOW* sessions;
            uint count, own = PInvoke.WTSGetActiveConsoleSessionId();
            if (!PInvoke.WTSEnumerateSessions(default, 0, 1, &sessions, &count)) return false;
            bool isFound = false;
            for (uint i = 0; i < count && !isFound; i++)
            {
                if (sessions[i].SessionId == own || sessions[i].State is not (WTS_CONNECTSTATE_CLASS.WTSActive or WTS_CONNECTSTATE_CLASS.WTSDisconnected)) continue;
                PWSTR name;
                uint size;
                if (!PInvoke.WTSQuerySessionInformation(default, sessions[i].SessionId, WTS_INFO_CLASS.WTSUserName, &name, &size)) continue;
                isFound = name.Value[0] != 0; // у служебного сеанса имени нет
                PInvoke.WTSFreeMemory(name);
            }
            PInvoke.WTSFreeMemory(sessions);
            return isFound;
        }
    }

    /// <summary>Звать не из потока интерфейса: сон, например, вернётся, только когда компьютер проснётся.</summary>
    /// <param name="evenOthers">Даже если работает кто-то ещё: об этом уже спросили.</param>
    public static void Do(PowerAction action, bool evenOthers)
    {
        bool isAccepted = action switch
        {
            PowerAction.Lock => PInvoke.LockWorkStation(),
            PowerAction.SignOut => PInvoke.ExitWindowsEx(EXIT_WINDOWS_FLAGS.EWX_LOGOFF, Planned),
            PowerAction.Sleep or PowerAction.Hibernate => TakeRight() && PInvoke.SetSuspendState(action == PowerAction.Hibernate, false, false),
            PowerAction.Restart => Shut(SHUTDOWN_FLAGS.SHUTDOWN_RESTART, evenOthers),
            PowerAction.UpdateAndRestart => Shut(SHUTDOWN_FLAGS.SHUTDOWN_RESTART | SHUTDOWN_FLAGS.SHUTDOWN_INSTALL_UPDATES, evenOthers),
            PowerAction.UpdateAndShutDown => Shut(SHUTDOWN_FLAGS.SHUTDOWN_POWEROFF | SHUTDOWN_FLAGS.SHUTDOWN_INSTALL_UPDATES, evenOthers),
            _ => Shut(SHUTDOWN_FLAGS.SHUTDOWN_POWEROFF | SHUTDOWN_FLAGS.SHUTDOWN_HYBRID, evenOthers), // так включится быстрее
        };
        if (!isAccepted) Log.Write("пуск", $"{action}: Windows отказала, {Marshal.GetLastPInvokeError()}");
    }

    static bool Shut(SHUTDOWN_FLAGS flags, bool evenOthers)
    {
        const SHUTDOWN_FLAGS signBackIn = (SHUTDOWN_FLAGS)0x2000; // SHUTDOWN_ARSO
        if (!TakeRight()) return false;
        if (SignsBackIn) flags |= signBackIn;
        if (evenOthers) flags |= SHUTDOWN_FLAGS.SHUTDOWN_FORCE_OTHERS;
        uint error = PInvoke.InitiateShutdown(default(PWSTR), default, 0, flags, Planned);
        Marshal.SetLastPInvokeError((int)error);
        return error == 0;
    }

    /// <summary>Выключать компьютер обычной программе можно, но это право нужно сначала включить.</summary>
    static bool TakeRight()
    {
        HANDLE token;
        if (!PInvoke.OpenProcessToken(PInvoke.GetCurrentProcess(), TOKEN_ACCESS_MASK.TOKEN_ADJUST_PRIVILEGES | TOKEN_ACCESS_MASK.TOKEN_QUERY, &token)) return false;
        TOKEN_PRIVILEGES right = new() { PrivilegeCount = 1 };
        right.Privileges[0].Attributes = TOKEN_PRIVILEGES_ATTRIBUTES.SE_PRIVILEGE_ENABLED;
        bool isTaken;
        fixed (char* name = "SeShutdownPrivilege") isTaken = PInvoke.LookupPrivilegeValue(default, name, &right.Privileges.e0.Luid) && PInvoke.AdjustTokenPrivileges(token, false, &right, 0, null, null) && Marshal.GetLastSystemError() == 0; // «готово» Windows отвечает и тогда, когда права нет
        PInvoke.CloseHandle(token);
        return isTaken;
    }

    /// <summary>Разрешил ли человек Windows самой войти после перезагрузки и тут же закрыться на замок: тогда к его приходу всё уже готово.</summary>
    static bool SignsBackIn
    {
        get
        {
            int isEnabled = 0, isAllowed = 0;
            try { return LsaIsUserArsoEnabled(0, &isEnabled) >= 0 && isEnabled != 0 && LsaIsUserArsoAllowed(&isAllowed) >= 0 && isAllowed != 0; }
            catch (Exception e) when (e is EntryPointNotFoundException or DllNotFoundException) { return false; } // эти два вызова нигде не описаны
        }
    }

    [DllImport("advapi32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int LsaIsUserArsoEnabled(nint user, int* isEnabled);
    [DllImport("advapi32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    static extern int LsaIsUserArsoAllowed(int* isAllowed);
}
