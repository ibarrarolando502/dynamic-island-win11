using System.Runtime.InteropServices.Marshalling;
using Island.Core;
using Island.Interop;

namespace Island.Services;

/// <summary>
/// Громкость устройства по умолчанию. Когда выбирают другое устройство или прежнее отключают, переходит на новое само.
/// Открытие и закрытие идут в фоне по очереди, состояние меняется только в потоке интерфейса.
/// </summary>
internal sealed partial class EndpointVolume : IVolumeService, IDisposable
{
    static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(2), LastRetry = TimeSpan.FromMinutes(5);

    readonly DataFlow _flow;
    readonly Role _role;
    readonly SynchronizationContext _ui = SynchronizationContext.Current!;
    readonly Timer _retry;

    Task _background = Task.CompletedTask;
    Connection? _connection;
    TimeSpan _retryDelay = FirstRetry;
    float _wantedLevel;
    double _steppedAt = double.NegativeInfinity;
    int _refreshPosted, _setPosted, _listPosted, _unmutes;
    bool _disposed;

    /// <summary>false, пока устройство открывается и когда его нет.</summary>
    public bool IsAvailable { get; private set; }
    public float Level { get; private set; }
    public bool IsMuted { get; private set; }

    /// <summary>Громкость или отключение звука изменились на том же устройстве.</summary>
    public event Action? Changed;

    /// <summary>Устройство открыто, сменилось или пропало.</summary>
    public event Action? DeviceChanged;

    /// <summary>Подключили или отключили какое-то устройство, не обязательно это.</summary>
    public event Action? ListChanged;

    public EndpointVolume(DataFlow flow, Role role)
    {
        (_flow, _role) = (flow, role);
        _retry = new Timer(_ => PostOpen());
        Open();
    }

    public void SetLevel(float level) => SetLevel(level, unmutes: true);

    void SetLevel(float level, bool unmutes)
    {
        if (_connection?.Volume is not { } volume) return;
        Volatile.Write(ref _wantedLevel, Math.Clamp(level, 0, 1));
        if (unmutes) Volatile.Write(ref _unmutes, 1);
        // Ползунок ведут быстрее, чем устройство отвечает: одного вызова в очереди достаточно, он возьмёт последнее значение.
        if (Interlocked.Exchange(ref _setPosted, 1) == 0) RunInBackground(() =>
        {
            Interlocked.Exchange(ref _setPosted, 0);
            // Звук включается вторым, иначе на мгновение прозвучала бы прежняя громкость.
            if (volume.SetMasterVolumeLevelScalar(Volatile.Read(ref _wantedLevel), 0) < 0 || Interlocked.Exchange(ref _unmutes, 0) == 1 && volume.SetMute(false, 0) < 0) PostOpen();
        });
    }

    public void Step(float by)
    {
        if (_connection?.Volume is null || !IsAvailable) return;
        // Клавишу держат, и новые нажатия приходят раньше, чем устройство ответит на прежние: пока ответа нет, счёт идёт от того, что просили.
        double now = Clock.Now;
        float from = now - _steppedAt < 0.3 ? _wantedLevel : Level;
        _steppedAt = now;
        SetLevel(MathF.Round((from + by) * 100) / 100, unmutes: by > 0);
    }

    public void ToggleMute() => SetMute(!IsMuted);

    public void SetMute(bool isMuted)
    {
        // Новое значение придёт уведомлением, как и при изменении извне.
        if (_connection?.Volume is { } volume)
            RunInBackground(() => { if (volume.SetMute(isMuted, 0) < 0) PostOpen(); });
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _retry.Dispose();
        Close(_connection);
        _connection = null;
    }

    void PostOpen() => _ui.Post(_ => Open(), null);

    void PostRefresh()
    {
        // Пока громкость ведут мышью, уведомления идут потоком; интерфейсу достаточно последнего.
        if (Interlocked.Exchange(ref _refreshPosted, 1) == 0) _ui.Post(_ => Refresh(), null);
    }

    void PostListChange()
    {
        // Одни наушники — это сразу несколько устройств, и Windows сообщает о каждом.
        if (Interlocked.Exchange(ref _listPosted, 1) == 0) _ui.Post(_ =>
        {
            Interlocked.Exchange(ref _listPosted, 0);
            if (!_disposed) ListChanged?.Invoke();
        }, null);
    }

    void Open()
    {
        if (!_disposed) RunInBackground(() =>
        {
            var next = Connection.Open(this);
            _ui.Post(_ => Opened(next), null);
        });
    }

    void Opened(Connection? next)
    {
        if (_disposed)
        {
            Close(next);
            return;
        }
        Close(_connection);
        _connection = next;
        _steppedAt = double.NegativeInfinity; // у другого устройства своя громкость, и считать нужно от неё

        // Чтение здесь, а не при открытии: всё, что изменится позже, придёт уведомлением и не потеряется.
        float level = 0;
        bool isMuted = false;
        IsAvailable = next?.Volume is { } volume && Read(volume, out level, out isMuted);
        (Level, IsMuted) = (level, isMuted);

        // Отсутствие устройства — не ошибка, о появлении сообщит система. Повторы нужны, только если что-то сломалось.
        bool isBroken = !IsAvailable && next is not { HasDevice: false };
        _retry.Change(isBroken ? _retryDelay : Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _retryDelay = !isBroken ? FirstRetry : _retryDelay < LastRetry ? _retryDelay * 2 : _retryDelay;
        DeviceChanged?.Invoke();
    }

    void Refresh()
    {
        Interlocked.Exchange(ref _refreshPosted, 0);
        if (_disposed || !IsAvailable || !Read(_connection!.Volume!, out float level, out bool isMuted)) return;
        if (level == Level && isMuted == IsMuted) return;
        (Level, IsMuted) = (level, isMuted);
        Changed?.Invoke();
    }

    static bool Read(IAudioEndpointVolume volume, out float level, out bool isMuted)
    {
        isMuted = false;
        return volume.GetMasterVolumeLevelScalar(out level) >= 0 && volume.GetMute(out isMuted) >= 0;
    }

    void Close(Connection? connection)
    {
        if (connection is not null) RunInBackground(connection.Dispose);
    }

    /// <summary>Строго по очереди: иначе объект можно освободить, пока другой поток ещё внутри него.</summary>
    void RunInBackground(Action action) =>
        _background = _background.ContinueWith(static (_, state) => ((Action)state!)(), action, TaskScheduler.Default);

    [GeneratedComClass]
    sealed partial class Connection : IAudioEndpointVolumeCallback, IDisposable
    {
        readonly EndpointVolume _owner;
        readonly DefaultDevice _device;

        public IAudioEndpointVolume? Volume { get; }
        public bool HasDevice => _device.Device is not null;

        Connection(EndpointVolume owner, DefaultDevice device)
        {
            (_owner, _device) = (owner, device);
            Volume = device.Device?.Activate<IAudioEndpointVolume>(IAudioEndpointVolume.Iid);
            if (Volume?.RegisterControlChangeNotify(this) >= 0) return;
            CoreAudio.Release(Volume); // без уведомлений громкость бесполезна, владелец попробует снова
            Volume = null;
        }

        public static Connection? Open(EndpointVolume owner) =>
            DefaultDevice.Open(owner._flow, owner._role, owner.PostOpen, owner.PostListChange) is { } device ? new(owner, device) : null;

        public void Dispose()
        {
            Volume?.UnregisterControlChangeNotify(this);
            CoreAudio.Release(Volume);
            _device.Dispose();
        }

        // Данные уведомления не нужны: Refresh читает свежие и не зависит от порядка, в котором пришли сообщения.
        void IAudioEndpointVolumeCallback.OnNotify(nint data) => _owner.PostRefresh();
    }
}
