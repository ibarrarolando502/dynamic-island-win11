using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Island.Core;
using Windows.Win32;
using Windows.Win32.Devices.Display;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.System.Power;
using Windows.Win32.System.Registry;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Island.Services;

/// <summary>
/// Яркость одного экрана. Встроенный слушается схемы питания: туда её записывают и клавиши ноутбука, и сама Windows, и об этом приходит уведомление.
/// С внешним монитором разговор идёт по его кабелю (DDC/CI): ответа ждут десятки миллисекунд, а иногда его и нет.
/// Экран спрашивают в фоне и строго по одному, состояние меняется только в потоке интерфейса.
/// </summary>
internal sealed class BrightnessService : IBrightnessService, IDisposable
{
    /// <summary>Шкала экрана и место на ней.</summary>
    readonly record struct Screen(bool IsBuiltIn, uint Minimum, uint Maximum, uint Value)
    {
        public float Level => (float)(Value - Minimum) / (Maximum - Minimum);
        public static Screen BuiltIn(uint percent) => new(true, 0, 100, percent);
    }

    // Уведомление может прийти и во время отписки, поэтому обработчик ищет службу здесь по номеру, а не по указателю.
    static volatile BrightnessService[] s_all = [];
    static int s_lastNumber;
    /// <summary>Мониторам говорят по одному: два разговора разом заняли бы и видеокарту, и кадры на обоих экранах.</summary>
    static readonly Lock s_cable = new();

    readonly SynchronizationContext _ui = SynchronizationContext.Current!;
    readonly HPOWERNOTIFY _registration;
    readonly int _number = ++s_lastNumber;
    readonly nint _monitor;

    Screen? _screen;
    uint? _policy; // яркость из схемы питания; она есть и на компьютере без встроенного экрана, где ничего не значит
    readonly List<uint> _echoes = []; // свои значения, которые Windows ещё не повторила в уведомлениях
    bool _isBusy, _isUnsent, _isDisposed;

    /// <param name="monitor">Экран (HMONITOR); 0 — основной, какой бы им ни был.</param>
    public BrightnessService(nint monitor = 0)
    {
        _monitor = monitor;
        s_all = [.. s_all, this];
        _registration = Register(_number);
    }

    public float? Level => _screen?.Level;
    public event Action? Changed;
    public event Action? Loaded;

    public async void Load()
    {
        if (_isBusy || _isDisposed) return;
        _isBusy = true;
        var screen = await Task.Run(Ask);
        _isBusy = false;
        if (_isUnsent)
        {
            Send(); // пока экран отвечал, ползунок уже повели, и ответ устарел
            return;
        }
        if (screen is { IsBuiltIn: true }) screen = _policy is { } percent ? Screen.BuiltIn(percent) : null;
        _screen = screen;
        if (!_isDisposed) Loaded?.Invoke();
    }

    public void SetLevel(float level)
    {
        if (_screen is not { } screen) return;
        uint value = screen.Minimum + (uint)MathF.Round(Math.Clamp(level, 0, 1) * (screen.Maximum - screen.Minimum));
        if (value == screen.Value) return;
        _screen = screen with { Value = value };
        _isUnsent = true;
        if (!_isBusy) Send();
        Changed?.Invoke();
    }

    /// <summary>Пока экран принимает одно значение, приходит много новых; дальше отправляется только последнее.</summary>
    async void Send()
    {
        _isBusy = true;
        bool isAccepted = true;
        while (_isUnsent && !_isDisposed)
        {
            _isUnsent = false;
            var (isBuiltIn, _, _, value) = _screen!.Value;
            if (isBuiltIn) _echoes.Add(value);
            // Ноутбук могли подключить к монитору уже после Load: тогда значение досталось бы не тому экрану.
            isAccepted = await Task.Run(() => IsBuiltIn() == isBuiltIn
                && (isBuiltIn ? WritePolicy(value) : TalkToMonitor(monitor => PInvoke.SetMonitorBrightness(monitor, value) != 0)));
        }
        _isBusy = false;
        if (!isAccepted) Load(); // ползунок вернётся к тому, что есть на самом деле
    }

    void PolicyChanged(uint percent, bool isBuiltIn)
    {
        // Первое уведомление приходит сразу после подписки и сообщает нынешнее значение.
        bool isChange = _policy is { } known && known != percent;
        _policy = percent;
        // Свои значения Windows тоже повторяет, и с опозданием. Пока не повторено последнее, отголоски прежних дёргали бы ползунок назад.
        int echo = _echoes.IndexOf(percent);
        _echoes.RemoveRange(0, echo < 0 ? _echoes.Count : echo + 1);
        if (!isChange || !isBuiltIn || _isBusy || _echoes.Count > 0 || _isDisposed || _screen == Screen.BuiltIn(percent)) return;
        _screen = Screen.BuiltIn(percent);
        Changed?.Invoke();
    }

    public void Dispose()
    {
        _isDisposed = true;
        s_all = [.. s_all.Where(its => its != this)];
        if (!_registration.IsNull) PInvoke.PowerSettingUnregisterNotification(_registration);
    }

    static unsafe HPOWERNOTIFY Register(int number)
    {
        var parameters = new DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS { Callback = &OnPowerSetting, Context = (void*)number };
        var setting = PInvoke.GUID_DEVICE_POWER_POLICY_VIDEO_BRIGHTNESS;
        void* registration;
        var error = PInvoke.PowerSettingRegisterNotification(&setting, REGISTER_NOTIFICATION_FLAGS.DEVICE_NOTIFY_CALLBACK, (HANDLE)(nint)(&parameters), &registration);
        // Без уведомлений остров не заметит клавиш яркости, но это не повод не запускаться.
        return error == WIN32_ERROR.ERROR_SUCCESS ? (HPOWERNOTIFY)(nint)registration : default;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static unsafe uint OnPowerSetting(void* context, uint type, void* data)
    {
        if (type != PInvoke.PBT_POWERSETTINGCHANGE || data == null || Array.Find(s_all, its => its._number == (int)context) is not { } self) return 0;
        var setting = (POWERBROADCAST_SETTING*)data;
        if (setting->DataLength < sizeof(uint)) return 0;
        uint percent = *(uint*)&setting->Data;
        bool isBuiltIn = self.IsBuiltIn();
        self._ui.Post(_ => self.PolicyChanged(percent, isBuiltIn), null);
        return 0;
    }

    // ---- Фон: разговор с экраном ----

    /// <returns>null, если экран не отвечает. Значение встроенного хранится в <see cref="_policy"/>, здесь вместо него ноль.</returns>
    unsafe Screen? Ask()
    {
        if (IsBuiltIn()) return Screen.BuiltIn(0);
        Screen? screen = null;
        TalkToMonitor(monitor =>
        {
            uint minimum, value, maximum;
            if (PInvoke.GetMonitorBrightness(monitor, &minimum, &value, &maximum) == 0 || maximum <= minimum) return false;
            screen = new(false, minimum, maximum, Math.Clamp(value, minimum, maximum));
            return true;
        });
        return screen;
    }

    /// <summary>Повторяет просьбу, пока монитор её не поймёт. Когда рабочий стол дублируется на несколько мониторов, говорит первый из ответивших.</summary>
    unsafe bool TalkToMonitor(Func<HANDLE, bool> request)
    {
        const int attempts = 3, pause = 50; // мс
        using var turn = s_cable.EnterScope();
        var screen = _monitor != 0 ? (HMONITOR)_monitor : PInvoke.MonitorFromPoint(default, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTOPRIMARY);
        uint count;
        if (!PInvoke.GetNumberOfPhysicalMonitorsFromHMONITOR(screen, &count)) return false;
        var monitors = stackalloc PHYSICAL_MONITOR[(int)count];
        if (!PInvoke.GetPhysicalMonitorsFromHMONITOR(screen, count, monitors)) return false;
        bool isUnderstood = false;
        for (int i = 0; i < count * attempts && !isUnderstood; i++)
        {
            if (i > 0) Thread.Sleep(pause);
            isUnderstood = request(monitors[i / attempts].hPhysicalMonitor);
        }
        PInvoke.DestroyPhysicalMonitors(count, monitors);
        return isUnderstood;
    }

    /// <summary>Встроенный ли это экран. Среди подключённых он узнаётся по своему углу: у основного это начало координат.</summary>
    unsafe bool IsBuiltIn()
    {
        var corner = new RECT();
        if (_monitor != 0)
        {
            var info = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
            if (!PInvoke.GetMonitorInfo((HMONITOR)_monitor, ref info)) return false; // его уже отключили
            corner = info.rcMonitor;
        }
        const QUERY_DISPLAY_CONFIG_FLAGS active = QUERY_DISPLAY_CONFIG_FLAGS.QDC_ONLY_ACTIVE_PATHS;
        uint pathCount, modeCount;
        if (PInvoke.GetDisplayConfigBufferSizes(active, &pathCount, &modeCount) != WIN32_ERROR.ERROR_SUCCESS) return false;
        var paths = stackalloc DISPLAYCONFIG_PATH_INFO[(int)pathCount];
        var modes = stackalloc DISPLAYCONFIG_MODE_INFO[(int)modeCount];
        // Ошибка здесь означает, что экраны как раз переключаются.
        if (PInvoke.QueryDisplayConfig(active, &pathCount, paths, &modeCount, modes, null) != WIN32_ERROR.ERROR_SUCCESS) return false;
        for (int i = 0; i < pathCount; i++)
        {
            uint source = paths[i].sourceInfo.modeInfoIdx;
            // Встроенный помечен старшим битом (INTERNAL) или видом разъёма, а минус один — это неизвестный разъём.
            if (source < modeCount && modes[source].sourceMode.position is var place && (place.x, place.y) == (corner.left, corner.top)
                && paths[i].targetInfo.outputTechnology is < DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_OTHER
                    or DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_LVDS
                    or DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_DISPLAYPORT_EMBEDDED
                    or DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY.DISPLAYCONFIG_OUTPUT_TECHNOLOGY_UDI_EMBEDDED) return true;
        }
        return false;
    }

    /// <summary>Так яркость советует менять Microsoft: в нынешней схеме питания, для нынешнего источника. Запись вступает в силу, когда схему включают заново.</summary>
    static unsafe bool WritePolicy(uint percent)
    {
        Guid group = PInvoke.GUID_VIDEO_SUBGROUP, setting = PInvoke.GUID_DEVICE_POWER_POLICY_VIDEO_BRIGHTNESS;
        Guid* scheme;
        if (PInvoke.PowerGetActiveScheme(default(HKEY), &scheme) != WIN32_ERROR.ERROR_SUCCESS) return false;
        SYSTEM_POWER_STATUS power;
        bool isOnBattery = PInvoke.GetSystemPowerStatus(&power) && power.ACLineStatus == 0;
        uint error = isOnBattery
            ? PInvoke.PowerWriteDCValueIndex(default(HKEY), scheme, &group, &setting, percent)
            : (uint)PInvoke.PowerWriteACValueIndex(default(HKEY), scheme, &group, &setting, percent);
        if (error == 0) error = (uint)PInvoke.PowerSetActiveScheme(default(HKEY), scheme);
        PInvoke.LocalFree((HLOCAL)(nint)scheme);
        return error == 0;
    }
}
