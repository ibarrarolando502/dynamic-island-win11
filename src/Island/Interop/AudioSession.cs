using System.Runtime.InteropServices;
using Windows.Win32.System.Com;

namespace Island.Interop;

/// <summary>
/// Звук одной программы на одном устройстве: строка в микшере громкости Windows. Держит ссылку на чужой объект, поэтому освобождать её нужно сразу.
/// Методы зовутся по номерам: строк бывает десяток на каждое устройство, и обёртка для каждой заняла бы больше, чем сама работа.
/// </summary>
sealed unsafe class AudioSession : IDisposable
{
    static readonly Guid s_control = new("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), s_volume = new("87CE5498-68D6-44E5-9215-6DA47EF883D8"); // IAudioSessionControl2, ISimpleAudioVolume

    nint _volume;

    AudioSession(nint volume, uint process, bool isSystem, bool isSounding, bool isOnMain) => (_volume, Process, IsSystem, IsSounding, IsOnMain) = (volume, process, isSystem, isSounding, isOnMain);

    public uint Process { get; }
    /// <summary>Звуки самой Windows: звонок уведомления, щелчок окна с вопросом.</summary>
    public bool IsSystem { get; }
    public bool IsSounding { get; }
    /// <summary>На основном устройстве.</summary>
    public bool IsOnMain { get; }

    /// <summary>Во сколько раз тише она звучит, 0..1. Это простой множитель, а не место на шкале, см. <see cref="Core.LoudnessScale"/>.</summary>
    public float Factor
    {
        get
        {
            float factor = 0;
            ((delegate* unmanaged<nint, float*, int>)RawCom.Table(_volume)[4])(_volume, &factor);
            return factor;
        }
        set => ((delegate* unmanaged<nint, float, Guid*, int>)RawCom.Table(_volume)[3])(_volume, value, null);
    }

    public bool IsMuted
    {
        get
        {
            int isMuted = 0;
            ((delegate* unmanaged<nint, int*, int>)RawCom.Table(_volume)[6])(_volume, &isMuted);
            return isMuted != 0;
        }
        set => ((delegate* unmanaged<nint, int, Guid*, int>)RawCom.Table(_volume)[5])(_volume, value ? 1 : 0, null);
    }

    public void Dispose() => RawCom.Release(ref _volume);

    /// <summary>Все программы, у которых сейчас есть звук, на всех устройствах. Самого острова здесь нет: ради визуализатора он слушает устройство, и в микшере стоит среди звучащих.</summary>
    /// <param name="withSystem">И системные звуки.</param>
    public static List<AudioSession> All(bool withSystem = false)
    {
        const uint active = 1;
        var all = new List<AudioSession>();
        if (CoreAudio.CreateEnumerator() is not { } enumerator) return all;
        string main = "";
        if (enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console, out var its) >= 0 && its is not null)
        {
            main = its.Id;
            CoreAudio.Release(its);
        }
        if (enumerator.EnumAudioEndpoints(DataFlow.Render, active, out var devices) >= 0 && devices is not null)
        {
            devices.GetCount(out uint count);
            for (uint i = 0; i < count; i++)
            {
                if (devices.Item(i, out var device) < 0 || device is null) continue;
                Add(all, device, device.Id == main, withSystem);
                CoreAudio.Release(device);
            }
            CoreAudio.Release(devices);
        }
        CoreAudio.Release(enumerator);
        return all;
    }

    static void Add(List<AudioSession> all, IMMDevice device, bool isOnMain, bool withSystem)
    {
        var type = new Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"); // IAudioSessionManager2
        if (device.Activate(type, (uint)CLSCTX.CLSCTX_INPROC_SERVER, 0, out nint manager) < 0 || manager == 0) return;
        nint sessions = 0;
        if (((delegate* unmanaged<nint, nint*, int>)RawCom.Table(manager)[5])(manager, &sessions) >= 0) // GetSessionEnumerator
        {
            int count = 0;
            ((delegate* unmanaged<nint, int*, int>)RawCom.Table(sessions)[3])(sessions, &count);
            for (int i = 0; i < count; i++)
            {
                nint session = 0;
                if (((delegate* unmanaged<nint, int, nint*, int>)RawCom.Table(sessions)[4])(sessions, i, &session) < 0) continue;
                if (Marshal.QueryInterface(session, in s_control, out nint control) >= 0)
                {
                    const int sounding = 1, expired = 2;
                    int state = 0;
                    uint process = 0;
                    ((delegate* unmanaged<nint, int*, int>)RawCom.Table(control)[3])(control, &state);
                    ((delegate* unmanaged<nint, uint*, int>)RawCom.Table(control)[14])(control, &process);
                    bool isSystem = ((delegate* unmanaged<nint, int>)RawCom.Table(control)[15])(control) == 0;
                    bool isWanted = isSystem ? withSystem : process != 0 && process != Environment.ProcessId;
                    if (isWanted && state != expired && Marshal.QueryInterface(session, in s_volume, out nint volume) >= 0) all.Add(new(volume, process, isSystem, state == sounding, isOnMain));
                    RawCom.Release(ref control);
                }
                RawCom.Release(ref session);
            }
            RawCom.Release(ref sessions);
        }
        RawCom.Release(ref manager);
    }
}
