using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Windows.Win32;
using Windows.Win32.System.Com;

namespace Island.Interop;

internal enum DataFlow { Render, Capture }

internal enum Role { Console, Multimedia, Communications }

// Методы вида «void Имя();» не вызываются: они только занимают свои места в таблице COM-интерфейса.
// Коды ошибок возвращаются как есть: пропавшее устройство — обычное дело, а не исключение.

[GeneratedComInterface, Guid(Iid)]
internal partial interface IMMDeviceEnumerator
{
    const string Iid = "A95664D2-9614-4F35-A746-DE8DB63617E6";

    [PreserveSig] int EnumAudioEndpoints(DataFlow flow, uint states, [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IMMDeviceCollection>))] out IMMDeviceCollection? devices);
    [PreserveSig] int GetDefaultAudioEndpoint(DataFlow flow, Role role, [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IMMDevice>))] out IMMDevice? device);
    [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IMMDevice>))] out IMMDevice? device);
    [PreserveSig] int RegisterEndpointNotificationCallback(IMMNotificationClient client);
    [PreserveSig] int UnregisterEndpointNotificationCallback(IMMNotificationClient client);
}

[GeneratedComInterface, Guid(Iid)]
internal partial interface IMMDevice
{
    const string Iid = "D666063F-1587-4E43-81F1-B948E807363F";

    [PreserveSig] int Activate(in Guid iid, uint context, nint parameters, out nint instance);
    [PreserveSig] int OpenPropertyStore(uint access, [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IPropertyStore>))] out IPropertyStore? store);
    [PreserveSig] int GetId(out nint id);
}

[GeneratedComInterface, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E")]
internal partial interface IMMDeviceCollection
{
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int Item(uint index, [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IMMDevice>))] out IMMDevice? device);
}

[GeneratedComInterface, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
internal unsafe partial interface IPropertyStore
{
    void GetCount();
    void GetAt();
    [PreserveSig] int GetValue(in PropertyKey key, PropertyValue* value);
}

[GeneratedComInterface, Guid("7991EEC9-7E89-4D85-8390-6C703CEC60C0")]
internal partial interface IMMNotificationClient
{
    void OnDeviceStateChanged(nint id, uint state);
    void OnDeviceAdded(nint id);
    void OnDeviceRemoved(nint id);
    void OnDefaultDeviceChanged(DataFlow flow, Role role, nint id);
    void OnPropertyValueChanged(nint id, PropertyKey key);
}

[StructLayout(LayoutKind.Sequential)]
internal struct PropertyKey
{
    public static readonly PropertyKey FriendlyName = new() { Format = new("A45C254E-DF1C-4EFD-8020-67D146A850E0"), Id = 14 };
    public static readonly PropertyKey FormFactor = new() { Format = new("1DA5D803-D492-4EDD-8C23-E0C0FFEE7F0E"), Id = 0 };
    public static readonly PropertyKey Icon = new() { Format = new("259ABFFC-50A7-47CE-AF08-68C9A7D73366"), Id = 12 };
    /// <summary>Какому предмету устройство принадлежит: у наушников с микрофоном он один на всё.</summary>
    public static readonly PropertyKey Container = new() { Format = new("8C7ED206-3F8A-4827-B3AB-AE9E1FAEFC6C"), Id = 2 };

    public Guid Format;
    public uint Id;
}

/// <summary>PROPVARIANT: остров читает из него только строки, числа и куски памяти.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe partial struct PropertyValue
{
    /// <summary>VT_CLSID: в <see cref="Content"/> адрес самого GUID.</summary>
    public const ushort Id = 72;
    /// <summary>VT_LPWSTR, VT_I2 и VT_BLOB. У куска памяти в <see cref="Content"/> длина, а лежит он там, куда показывает <see cref="Data"/>.</summary>
    public const ushort Text = 31, Short = 2, Blob = 65;

    public ushort Type;
    readonly ushort _a, _b, _c;
    public nint Content, Data;

    [LibraryImport("ole32.dll", EntryPoint = "PropVariantClear")]
    public static partial int Clear(PropertyValue* value);
}

[GeneratedComInterface, Guid(Iid)]
internal partial interface IAudioEndpointVolume
{
    const string Iid = "5CDF2C82-841E-4546-9722-0CF74078229A";

    [PreserveSig] int RegisterControlChangeNotify(IAudioEndpointVolumeCallback callback);
    [PreserveSig] int UnregisterControlChangeNotify(IAudioEndpointVolumeCallback callback);
    void GetChannelCount();
    void SetMasterVolumeLevel();
    [PreserveSig] int SetMasterVolumeLevelScalar(float level, nint context);
    void GetMasterVolumeLevel();
    [PreserveSig] int GetMasterVolumeLevelScalar(out float level);
    void SetChannelVolumeLevel();
    void SetChannelVolumeLevelScalar();
    void GetChannelVolumeLevel();
    void GetChannelVolumeLevelScalar();
    [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool isMuted, nint context);
    [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool isMuted);
}

[GeneratedComInterface, Guid("657804FA-D6AD-4496-8A60-352752AF4F89")]
internal partial interface IAudioEndpointVolumeCallback
{
    void OnNotify(nint data);
}

[GeneratedComInterface, Guid(Iid)]
internal unsafe partial interface IAudioClient
{
    const string Iid = "1CB9AD4C-DBFA-4C32-B178-C2F568A703B2";

    /// <summary>Режим AUDCLNT_SHAREMODE_SHARED.</summary>
    const int Shared = 0;
    /// <summary>AUDCLNT_STREAMFLAGS_LOOPBACK: запись того, что звучит на устройстве вывода.</summary>
    const uint Loopback = 0x00020000;

    [PreserveSig] int Initialize(int shareMode, uint flags, long duration, long period, WaveFormat* format, Guid* session);
    void GetBufferSize();
    void GetStreamLatency();
    void GetCurrentPadding();
    void IsFormatSupported();
    [PreserveSig] int GetMixFormat(out WaveFormat* format);
    void GetDevicePeriod();
    [PreserveSig] int Start();
    [PreserveSig] int Stop();
    void Reset();
    void SetEventHandle();
    [PreserveSig] int GetService(in Guid iid, out nint service);
}

[GeneratedComInterface, Guid(Iid)]
internal unsafe partial interface IAudioCaptureClient
{
    const string Iid = "C8ADBD64-E71E-48A0-A4DE-185C395CD317";

    /// <summary>AUDCLNT_BUFFERFLAGS_SILENT: содержимое буфера не заполнено, вместо него тишина.</summary>
    const uint Silent = 2;

    [PreserveSig] int GetBuffer(out byte* data, out uint frames, out uint flags, ulong* devicePosition, ulong* time);
    [PreserveSig] int ReleaseBuffer(uint frames);
    [PreserveSig] int GetNextPacketSize(out uint frames);
}

/// <summary>WAVEFORMATEXTENSIBLE. Поля после <see cref="ExtraSize"/> есть, только если Tag равен <see cref="Extensible"/>.</summary>
[StructLayout(LayoutKind.Sequential, Pack = 1)]
internal struct WaveFormat
{
    public const uint Pcm = 1, Float = 3, Extensible = 0xFFFE;

    public ushort Tag, Channels;
    public uint SampleRate, BytesPerSecond;
    public ushort BlockAlign, BitsPerSample, ExtraSize;
    public ushort ValidBits;
    public uint ChannelMask;
    /// <summary>Первое поле GUID подформата: те же значения, что у Tag.</summary>
    public uint SubFormat;
}

internal static unsafe class CoreAudio
{
    /// <summary>E_NOTFOUND: в системе нет ни одного подходящего устройства.</summary>
    public const int NotFound = unchecked((int)0x80070490);

    public static IMMDeviceEnumerator? CreateEnumerator()
    {
        Guid enumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E"), iid = new(IMMDeviceEnumerator.Iid);
        void* instance = null;
        PInvoke.CoCreateInstance(&enumerator, null, CLSCTX.CLSCTX_INPROC_SERVER, &iid, &instance);
        return Wrap<IMMDeviceEnumerator>((nint)instance);
    }

    public static T? Activate<T>(this IMMDevice device, string iid) where T : class
    {
        device.Activate(new Guid(iid), (uint)CLSCTX.CLSCTX_INPROC_SERVER, 0, out nint instance);
        return Wrap<T>(instance);
    }

    /// <summary>
    /// Забирает ссылку на COM-объект. Обёртка не общая, а отдельная: только такую можно освободить сразу,
    /// общие ждут сборщика мусора, а он в спокойном приложении может не запускаться часами.
    /// </summary>
    public static T? Wrap<T>(nint instance) where T : class
    {
        if (instance == 0) return null;
        var wrapper = UniqueComInterfaceMarshaller<T>.ConvertToManaged((void*)instance);
        Marshal.Release(instance);
        return wrapper;
    }

    public static void Release(object? wrapper) => ((ComObject?)wrapper)?.FinalRelease();

    extension(IMMDevice device)
    {
        /// <summary>Имя, под которым Windows знает само устройство; пусто, если оно как раз пропало.</summary>
        public string Id
        {
            get
            {
                if (device.GetId(out nint text) < 0) return "";
                string id = new((char*)text);
                PInvoke.CoTaskMemFree((void*)text);
                return id;
            }
        }
    }
}

/// <summary>Гнездо, в которое воткнуто устройство. Знает о нём драйвер, а дорога к нему идёт через описание самой звуковой карты.</summary>
static unsafe class AudioJack
{
    static readonly Guid s_topology = new("2A07407E-6497-4A18-9787-32F79BD0D98F"), s_part = new("AE2DE0E4-5BCA-4F2D-AA46-5D13F8FDB3A9"), s_jacks = new("4509F757-2D46-4637-8E62-CE7DB944F57B");

    /// <summary>KSJACK_DESCRIPTION</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct Description
    {
        public uint Channels, Color, Connection, Side, Case, Port;
        public int IsConnected;
    }

    /// <summary>Воткнуто ли что-нибудь обычным круглым штекером и спереди ли. У встроенных динамиков, USB и Bluetooth такого гнезда нет.</summary>
    public static (bool IsPlugged, bool IsInFront) Of(IMMDevice device)
    {
        const uint inProcess = (uint)CLSCTX.CLSCTX_INPROC_SERVER, everywhere = 0x17; // CLSCTX_ALL
        const uint round = 1, front = 2; // eConnType3Point5mm, eGeoLocFront
        nint connector = 0, card = 0, part = 0, jacks = 0;
        bool isPlugged = false, isInFront = false;
        if (device.Activate(s_topology, inProcess, 0, out nint topology) < 0 || topology == 0) return default;
        fixed (Guid* partId = &s_part, jacksId = &s_jacks)
        {
            if (((delegate* unmanaged<nint, uint, nint*, int>)RawCom.Table(topology)[4])(topology, 0, &connector) >= 0 // GetConnector
                && ((delegate* unmanaged<nint, nint*, int>)RawCom.Table(connector)[8])(connector, &card) >= 0 // GetConnectedTo
                && ((delegate* unmanaged<nint, Guid*, nint*, int>)RawCom.Table(card)[0])(card, partId, &part) >= 0
                && ((delegate* unmanaged<nint, uint, Guid*, nint*, int>)RawCom.Table(part)[13])(part, everywhere, jacksId, &jacks) >= 0) // Activate
            {
                uint count = 0;
                ((delegate* unmanaged<nint, uint*, int>)RawCom.Table(jacks)[3])(jacks, &count);
                for (uint i = 0; i < count; i++)
                {
                    Description its = default;
                    if (((delegate* unmanaged<nint, uint, Description*, int>)RawCom.Table(jacks)[4])(jacks, i, &its) < 0 || its.IsConnected == 0 || its.Connection != round) continue;
                    (isPlugged, isInFront) = (true, isInFront || its.Side == front);
                }
            }
        }
        foreach (nint its in (ReadOnlySpan<nint>)[jacks, part, card, connector, topology]) if (its != 0) Marshal.Release(its);
        return (isPlugged, isInFront);
    }
}

/// <summary>
/// Устройство по умолчанию и слежение за тем, что выбрано другое. Подписка раньше запроса, поэтому смена не теряется.
/// Открывается и освобождается в фоновом потоке: это занимает миллисекунды.
/// </summary>
[GeneratedComClass]
internal sealed partial class DefaultDevice : IMMNotificationClient, IDisposable
{
    readonly IMMDeviceEnumerator _enumerator;
    readonly DataFlow _flow;
    readonly Role _role;
    readonly Action _changed;
    readonly Action? _listed;

    /// <summary>null, если устройств нет: тогда остаётся ждать, когда появится.</summary>
    public IMMDevice? Device { get; private set; }

    DefaultDevice(IMMDeviceEnumerator enumerator, DataFlow flow, Role role, Action changed, Action? listed) =>
        (_enumerator, _flow, _role, _changed, _listed) = (enumerator, flow, role, changed, listed);

    /// <param name="changed">Вызывается в чужом потоке. Освобождать устройство прямо из него нельзя: система зависнет.</param>
    /// <param name="listed">Подключили или отключили какое-то устройство, пусть и не основное. Вызывается так же, и не по одному разу.</param>
    /// <returns>null, если служба звука не отвечает.</returns>
    public static DefaultDevice? Open(DataFlow flow, Role role, Action changed, Action? listed = null)
    {
        if (CoreAudio.CreateEnumerator() is not { } enumerator) return null;
        var result = new DefaultDevice(enumerator, flow, role, changed, listed);
        if (enumerator.RegisterEndpointNotificationCallback(result) < 0)
        {
            CoreAudio.Release(enumerator);
            return null;
        }
        int error = enumerator.GetDefaultAudioEndpoint(flow, role, out var device);
        result.Device = device;
        if (error >= 0 || error == CoreAudio.NotFound) return result;
        result.Dispose();
        return null;
    }

    public void Dispose()
    {
        _enumerator.UnregisterEndpointNotificationCallback(this);
        CoreAudio.Release(Device);
        CoreAudio.Release(_enumerator);
    }

    void IMMNotificationClient.OnDefaultDeviceChanged(DataFlow flow, Role role, nint id)
    {
        if (flow == _flow && role == _role) _changed();
    }

    void IMMNotificationClient.OnDeviceStateChanged(nint id, uint state) => _listed?.Invoke();
    void IMMNotificationClient.OnDeviceAdded(nint id) => _listed?.Invoke();
    void IMMNotificationClient.OnDeviceRemoved(nint id) => _listed?.Invoke();
    void IMMNotificationClient.OnPropertyValueChanged(nint id, PropertyKey key) { }
}
