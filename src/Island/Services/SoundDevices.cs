using Island.Core;
using Island.Interop;
using Windows.Win32;
using Windows.Win32.System.Com;

namespace Island.Services;

/// <summary>
/// Устройства вывода и выбор одного из них. Готового вызова «сделать основным» у Windows для программ нет, и остров пользуется тем же внутренним
/// интерфейсом, что и её собственные настройки звука. Всё это идёт в фоне: ответ занимает миллисекунды, а от спящих наушников и дольше.
/// </summary>
sealed unsafe class SoundDevices : ISoundDevices, IDisposable
{
    readonly SynchronizationContext _ui = SynchronizationContext.Current!;
    readonly EndpointVolume _volume;
    SoundDevice[] _devices = [];
    Task _background = Task.CompletedTask;
    bool _isAsked, _isDisposed;

    /// <param name="volume">Он узнаёт от Windows, что выбрано другое устройство или какое-то подключили либо отключили.</param>
    public SoundDevices(EndpointVolume volume)
    {
        _volume = volume;
        volume.DeviceChanged += OnDeviceChanged;
        volume.ListChanged += OnDeviceChanged;
    }

    public SoundDevice? Current { get; private set; }
    public IReadOnlyList<SoundDevice> Items => _devices;
    public bool CanSwitch => _devices.Length > 1;
    public event Action? Changed;

    void OnDeviceChanged()
    {
        if (_isAsked) Load(); // пока о звуке не спрашивали, и смотреть незачем
    }

    public void Load() => Run(() => { }, isAnswered: false);

    public void Next() => Run(() =>
    {
        var (devices, current) = Ask();
        if (devices.Length < 2) return;
        int at = Array.FindIndex(devices, device => device.Id == current);
        SetMain(devices[(at + 1) % devices.Length].Id);
    }, isAnswered: true);

    public void Choose(SoundDevice device) => Run(() => SetMain(device.Id), isAnswered: true);

    /// <param name="isAnswered">Сообщить, даже если всё осталось как было: о смене попросил человек, и он ждёт ответа.</param>
    void Run(Action action, bool isAnswered)
    {
        _isAsked = true;
        _background = _background.ContinueWith(_ =>
        {
            action();
            var (devices, current) = Ask();
            _ui.Post(_ =>
            {
                if (_isDisposed) return;
                var chosen = Array.Find(devices, device => device.Id == current);
                bool isSame = chosen == Current && devices.SequenceEqual(_devices);
                (_devices, Current) = (devices, chosen);
                if (!isSame || isAnswered) Changed?.Invoke();
            }, null);
        }, TaskScheduler.Default);
    }

    public void Dispose()
    {
        _isDisposed = true;
        _volume.DeviceChanged -= OnDeviceChanged;
        _volume.ListChanged -= OnDeviceChanged;
    }

    // ---- Фон ----

    static (SoundDevice[] Devices, string Current) Ask()
    {
        if (CoreAudio.CreateEnumerator() is not { } enumerator) return ([], "");
        var devices = new List<SoundDevice>();
        string current = "";
        if (enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console, out var main) >= 0 && main is not null)
        {
            current = IdOf(main);
            CoreAudio.Release(main);
        }
        const uint active = 1;
        if (enumerator.EnumAudioEndpoints(DataFlow.Render, active, out var all) >= 0 && all is not null)
        {
            all.GetCount(out uint count);
            for (uint i = 0; i < count; i++)
            {
                if (all.Item(i, out var device) < 0 || device is null) continue;
                devices.Add(Describe(device));
                CoreAudio.Release(device);
            }
            CoreAudio.Release(all);
        }
        CoreAudio.Release(enumerator);
        return ([.. devices], current);
    }

    static string IdOf(IMMDevice device)
    {
        if (device.GetId(out nint text) < 0) return "";
        string id = new((char*)text);
        PInvoke.CoTaskMemFree((void*)text);
        return id;
    }

    static SoundDevice Describe(IMMDevice device)
    {
        string name = "";
        uint form = 0;
        if (device.OpenPropertyStore(0, out var store) >= 0 && store is not null)
        {
            PropertyValue value = default;
            if (store.GetValue(PropertyKey.FriendlyName, &value) >= 0 && value.Type == PropertyValue.Text) name = new((char*)value.Content);
            PropertyValue.Clear(&value);
            if (store.GetValue(PropertyKey.FormFactor, &value) >= 0) form = (uint)value.Content;
            PropertyValue.Clear(&value);
            CoreAudio.Release(store);
        }
        const uint headphones = 3, headset = 5, display = 9, speakers = 1;
        var kind = form switch
        {
            headphones or headset => SoundDeviceKind.Headphones,
            display => SoundDeviceKind.Monitor,
            speakers when HasBattery => SoundDeviceKind.Laptop,
            _ => SoundDeviceKind.Speakers,
        };
        return new(IdOf(device), name, kind);
    }

    static bool HasBattery => PInvoke.GetSystemPowerStatus(out var status) && status.BatteryFlag is not (128 or 255); // 128 — батареи нет, 255 — неизвестно

    static void SetMain(string id)
    {
        Guid client = new("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9"), iid = new("F8679F50-850A-41CF-9C72-430F290290C8");
        void* instance = null;
        if (PInvoke.CoCreateInstance(&client, null, CLSCTX.CLSCTX_INPROC_SERVER, &iid, &instance).Failed) return;
        nint policy = (nint)instance;
        fixed (char* text = id)
            foreach (var role in (ReadOnlySpan<Role>)[Role.Console, Role.Multimedia, Role.Communications])
                ((delegate* unmanaged<nint, char*, Role, int>)RawCom.Table(policy)[13])(policy, text, role); // SetDefaultEndpoint
        RawCom.Release(ref policy);
    }
}
