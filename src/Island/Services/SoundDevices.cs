using Island.Core;
using Island.Interop;
using Island.Settings;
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
    readonly AppSettings _settings;
    SoundDevice[] _devices = [];
    Task _background = Task.CompletedTask;
    bool _isAsked, _isDisposed;

    /// <param name="volume">Он узнаёт от Windows, что выбрано другое устройство или какое-то подключили либо отключили.</param>
    public SoundDevices(EndpointVolume volume, AppSettings settings)
    {
        (_volume, _settings) = (volume, settings);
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

    public void Mark(SoundDevice device, bool isHeadphones) => Run(() =>
    {
        // Вернули то, что остров думает и сам: отметка больше не нужна. Иначе он не узнал бы здесь наушники, воткнутые потом.
        bool isGuess = Look().Found.Exists(its => its.Id == device.Id && its.Traits.LooksLikeHeadphones == isHeadphones);
        var others = _settings.SoundKinds.Where(line => !line.StartsWith(device.Id + "="));
        _settings.SoundKinds = isGuess ? [.. others] : [.. others, $"{device.Id}={(isHeadphones ? SoundDeviceKind.Headphones : SoundDeviceKind.Speakers)}"];
    }, isAnswered: false);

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

    (SoundDevice[] Devices, string Current) Ask()
    {
        var (found, current) = Look();
        string[] told = _settings.SoundKinds;
        return ([.. found.Where(its => !its.Traits.IsTechnical || its.Id == current).Select(its =>
        {
            bool? isHeadphones = Array.Find(told, line => line.StartsWith(its.Id + "=")) is { } line ? line.EndsWith($"={SoundDeviceKind.Headphones}") : null;
            var kind = its.Traits.Kind(HasBattery, isHeadphones);
            return new SoundDevice(its.Id, its.Traits.NameAs(kind), kind);
        })], current);
    }

    static (List<(string Id, SoundTraits Traits)> Found, string Current) Look()
    {
        if (CoreAudio.CreateEnumerator() is not { } enumerator) return ([], "");
        string current = "";
        if (enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console, out var main) >= 0 && main is not null)
        {
            current = IdOf(main);
            CoreAudio.Release(main);
        }
        // Карты, в гнездо которых воткнут микрофон.
        string[] talking = [.. All(DataFlow.Capture, device => AudioJack.Of(device).IsPlugged ? new SoundDevice("", Text(device, PropertyKey.FriendlyName), default).Parts.Whose : "").Where(card => card.Length > 0)];
        var found = All(DataFlow.Render, device =>
        {
            string name = Text(device, PropertyKey.FriendlyName);
            var (isPlugged, isInFront) = AudioJack.Of(device);
            bool hasMicrophone = isPlugged && talking.Contains(new SoundDevice("", name, default).Parts.Whose);
            return (IdOf(device), new SoundTraits(name, Number(device, PropertyKey.FormFactor), Text(device, PropertyKey.Icon), isInFront, hasMicrophone));
        });
        CoreAudio.Release(enumerator);
        return (found, current);

        List<T> All<T>(DataFlow flow, Func<IMMDevice, T> describe)
        {
            const uint active = 1;
            var found = new List<T>();
            if (enumerator.EnumAudioEndpoints(flow, active, out var all) < 0 || all is null) return found;
            all.GetCount(out uint count);
            for (uint i = 0; i < count; i++)
            {
                if (all.Item(i, out var device) < 0 || device is null) continue;
                found.Add(describe(device));
                CoreAudio.Release(device);
            }
            CoreAudio.Release(all);
            return found;
        }
    }

    static string IdOf(IMMDevice device)
    {
        if (device.GetId(out nint text) < 0) return "";
        string id = new((char*)text);
        PInvoke.CoTaskMemFree((void*)text);
        return id;
    }

    static string Text(IMMDevice device, in PropertyKey key) => Read(device, key, static value => value.Type == PropertyValue.Text ? new string((char*)value.Content) : "") ?? "";
    static uint Number(IMMDevice device, in PropertyKey key) => Read(device, key, static value => (uint)value.Content);

    static T? Read<T>(IMMDevice device, in PropertyKey key, Func<PropertyValue, T> read)
    {
        if (device.OpenPropertyStore(0, out var store) < 0 || store is null) return default;
        PropertyValue value = default;
        var its = store.GetValue(key, &value) >= 0 ? read(value) : default;
        PropertyValue.Clear(&value);
        CoreAudio.Release(store);
        return its;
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
