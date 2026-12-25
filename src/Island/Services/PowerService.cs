using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Island.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Power;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Island.Services;

internal sealed unsafe class PowerService : IPowerService, IDisposable
{
    const byte NoBattery = 128, Unknown = 255;

    // Уведомление может прийти и во время отписки, поэтому обработчик ищет службу здесь, а не по указателю, который к тому времени освобождён.
    static volatile PowerService? s_instance;

    readonly SynchronizationContext _ui = SynchronizationContext.Current!;
    readonly HPOWERNOTIFY[] _registrations;
    int? _percent;
    bool? _isPluggedIn;

    public PowerService()
    {
        Status = Read();
        s_instance = this;
        // Число батарей нужно, чтобы заметить вставленную или вынутую батарею.
        _registrations = [Register(PInvoke.GUID_BATTERY_PERCENTAGE_REMAINING), Register(PInvoke.GUID_ACDC_POWER_SOURCE), Register(PInvoke.GUID_BATTERY_COUNT), Register(PInvoke.GUID_CONSOLE_DISPLAY_STATE)];
    }

    public PowerStatus? Status { get; private set; }
    public event Action? Changed;
    public event Action? ScreenTurnedOff;

    static HPOWERNOTIFY Register(Guid setting)
    {
        var parameters = new DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS { Callback = &OnPowerSetting };
        void* registration;
        var error = PInvoke.PowerSettingRegisterNotification(&setting, REGISTER_NOTIFICATION_FLAGS.DEVICE_NOTIFY_CALLBACK, (HANDLE)(nint)(&parameters), &registration);
        // Без одного из уведомлений индикатор будет менее точен, но это не повод не запускать остров.
        return error == WIN32_ERROR.ERROR_SUCCESS ? (HPOWERNOTIFY)(nint)registration : default;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static uint OnPowerSetting(void* context, uint type, void* data)
    {
        if (type != PInvoke.PBT_POWERSETTINGCHANGE || data == null || s_instance is not { } self) return 0;
        var setting = (POWERBROADCAST_SETTING*)data;
        var id = setting->PowerSetting;
        int value = setting->DataLength >= sizeof(int) ? *(int*)&setting->Data : -1;
        self._ui.Post(_ => self.Apply(id, value), null);
        return 0;
    }

    void Apply(Guid setting, int value)
    {
        if (s_instance != this) return;
        if (setting == PInvoke.GUID_CONSOLE_DISPLAY_STATE)
        {
            if (value == 0) ScreenTurnedOff?.Invoke(); // 1 - экран горит, 2 - притушен
            return;
        }
        // Значения берутся из самого уведомления: GetSystemPowerStatus в этот момент может отдавать ещё прежние.
        if (setting == PInvoke.GUID_BATTERY_PERCENTAGE_REMAINING && value is >= 0 and <= 100) _percent = value;
        if (setting == PInvoke.GUID_ACDC_POWER_SOURCE) _isPluggedIn = value == 0; // 1 - батарея, 2 - ИБП

        var status = Read();
        if (status == Status) return;
        Status = status;
        Changed?.Invoke();
    }

    PowerStatus? Read()
    {
        SYSTEM_POWER_STATUS power;
        if (!PInvoke.GetSystemPowerStatus(&power) || (power.BatteryFlag & NoBattery) != 0)
        {
            _percent = null;
            return null;
        }
        if (_percent is null && power.BatteryLifePercent == Unknown) return null;
        return new PowerStatus(_percent ?? power.BatteryLifePercent, _isPluggedIn ?? power.ACLineStatus == 1);
    }

    public void Dispose()
    {
        if (s_instance == this) s_instance = null;
        foreach (var registration in _registrations)
            if (!registration.IsNull) PInvoke.PowerSettingUnregisterNotification(registration);
    }
}
