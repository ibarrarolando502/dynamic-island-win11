using Island.Core;
using Island.Interop;

namespace Island.Services;

/// <summary>
/// Windows различает микрофон по умолчанию и микрофон для связи. Звонки слушают второй, остальные программы первый,
/// поэтому «выключен» означает, что выключены оба. Обычно это одно устройство, и тогда всё просто делается дважды.
/// </summary>
internal sealed class MicrophoneService : IMicrophoneService, IDisposable
{
    readonly EndpointVolume[] _inputs = [new(DataFlow.Capture, Role.Console), new(DataFlow.Capture, Role.Communications)];

    public bool IsAvailable { get; private set; }
    public bool IsMuted { get; private set; }
    public event Action? Changed;

    public MicrophoneService()
    {
        foreach (var input in _inputs)
        {
            input.Changed += Update;
            input.DeviceChanged += Update;
        }
    }

    public void ToggleMute()
    {
        bool isMuted = !IsMuted;
        foreach (var input in _inputs) input.SetMute(isMuted);
    }

    public void Dispose()
    {
        foreach (var input in _inputs) input.Dispose();
    }

    void Update()
    {
        bool isAvailable = _inputs.Any(input => input.IsAvailable);
        bool isMuted = isAvailable && _inputs.All(input => input.IsMuted || !input.IsAvailable);
        if (isAvailable == IsAvailable && isMuted == IsMuted) return;
        (IsAvailable, IsMuted) = (isAvailable, isMuted);
        Changed?.Invoke();
    }
}
