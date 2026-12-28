using System.Globalization;
using System.Runtime.InteropServices;
using Island.Interop;
using Windows.Win32;
using Windows.Win32.Devices.Bluetooth;
using Windows.Win32.Foundation;

namespace Island.Dock;

/// <summary>Подключает и отключает устройства Bluetooth. Готового вызова у Windows для этого нет. У наушников и колонок о том же просят драйвер их звука, как это делает и она сама.</summary>
static unsafe class BluetoothLink
{
    /// <summary>KSPROPERTY.</summary>
    [StructLayout(LayoutKind.Sequential)]
    struct Request
    {
        public Guid Set;
        public uint Id, Flags;
    }

    static readonly Guid s_audio = new("7FA06C40-B8F6-4C7E-8556-E8C33A12E54D"); // KSPROPSETID_BtAudio
    const uint Reconnect = 0, Disconnect = 1, Get = 1;
    const string Topology = "2A07407E-6497-4A18-9787-32F79BD0D98F", Control = "28F54685-06FD-11D2-B27A-00A0C9223196"; // IDeviceTopology, IKsControl

    /// <summary>Просит драйвер звука. Частей у наушников несколько, музыка и разговор отдельно, и просят каждую. Ответ значит лишь, что драйвер попробует.</summary>
    /// <param name="container">Чьи это части, см. <see cref="PropertyKey.Container"/>.</param>
    /// <returns>false, если звука у этого устройства нет.</returns>
    public static bool Ask(Guid container, bool isConnected)
    {
        const uint any = 0xF; // и отключённые: подключать нужно именно их
        var enumerator = CoreAudio.CreateEnumerator();
        if (enumerator is null) return false;
        HashSet<string> asked = [];
        bool isAsked = false;
        try
        {
            foreach (var flow in (ReadOnlySpan<DataFlow>)[DataFlow.Render, DataFlow.Capture])
            {
                if (enumerator.EnumAudioEndpoints(flow, any, out var devices) < 0 || devices is null) continue;
                devices.GetCount(out uint count);
                for (uint i = 0; i < count; i++)
                {
                    if (devices.Item(i, out var device) < 0 || device is null) continue;
                    if (ContainerOf(device) == container && DriverOf(device) is { } id && (id.StartsWith(@"{2}.\\?\bth", StringComparison.OrdinalIgnoreCase) || id.StartsWith(@"{2}.\\?\apxenum", StringComparison.OrdinalIgnoreCase)) && asked.Add(id)
                        && enumerator.GetDevice(id, out var driver) >= 0 && driver is not null)
                    {
                        isAsked |= Send(driver, isConnected ? Reconnect : Disconnect);
                        CoreAudio.Release(driver);
                    }
                    CoreAudio.Release(device);
                }
                CoreAudio.Release(devices);
            }
        }
        finally { CoreAudio.Release(enumerator); }
        return isAsked;
    }

    static Guid ContainerOf(IMMDevice device)
    {
        if (device.OpenPropertyStore(0, out var store) < 0 || store is null) return default;
        PropertyValue value = default;
        var container = store.GetValue(PropertyKey.Container, &value) >= 0 && value.Type == PropertyValue.Id && value.Content != 0 ? *(Guid*)value.Content : default;
        PropertyValue.Clear(&value);
        CoreAudio.Release(store);
        return container;
    }

    /// <summary>К чему выход звука присоединён с другой стороны: у беспроводных наушников это их драйвер.</summary>
    static string? DriverOf(IMMDevice device)
    {
        const uint context = 1; // CLSCTX_INPROC_SERVER
        const int getConnector = 4, getDeviceIdConnectedTo = 10;
        if (device.Activate(new Guid(Topology), context, 0, out nint topology) < 0 || topology == 0) return null;
        nint connector = 0;
        char* id = null;
        string? found = null;
        if (((delegate* unmanaged<nint, uint, nint*, int>)RawCom.Table(topology)[getConnector])(topology, 0, &connector) >= 0 && connector != 0
            && ((delegate* unmanaged<nint, char**, int>)RawCom.Table(connector)[getDeviceIdConnectedTo])(connector, &id) >= 0 && id is not null)
        {
            found = new(id);
            Marshal.FreeCoTaskMem((nint)id);
        }
        RawCom.Release(ref connector);
        RawCom.Release(ref topology);
        return found;
    }

    static bool Send(IMMDevice driver, uint what)
    {
        const uint context = 1;
        const int ksProperty = 3;
        if (driver.Activate(new Guid(Control), context, 0, out nint control) < 0 || control == 0) return false;
        var request = new Request { Set = s_audio, Id = what, Flags = Get };
        uint returned;
        int result = ((delegate* unmanaged<nint, Request*, uint, void*, uint, uint*, int>)RawCom.Table(control)[ksProperty])(control, &request, (uint)sizeof(Request), null, 0, &returned);
        RawCom.Release(ref control);
        return result >= 0;
    }

    /// <summary>Обрывает связь целиком: так отключают то, у чего звука нет, например геймпад. Подключается оно потом само, когда его включат.</summary>
    /// <param name="address">«a1:b2:c3:d4:e5:f6».</param>
    public static bool Cut(string address)
    {
        const uint disconnect = 0x41000C; // IOCTL_BTH_DISCONNECT_DEVICE
        if (!ulong.TryParse(address.Replace(":", ""), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong number) || number == 0) return false;
        var search = new BLUETOOTH_FIND_RADIO_PARAMS { dwSize = (uint)sizeof(BLUETOOTH_FIND_RADIO_PARAMS) };
        HANDLE radio;
        var found = PInvoke.BluetoothFindFirstRadio(&search, &radio);
        if (found.IsNull) return false;
        uint returned;
        bool isCut = PInvoke.DeviceIoControl(radio, disconnect, &number, sizeof(ulong), null, 0, &returned, null);
        PInvoke.CloseHandle(radio);
        PInvoke.BluetoothFindRadioClose(found);
        return isCut;
    }
}
