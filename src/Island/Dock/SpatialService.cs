using Island.Core.Dock;
using Island.Interop;
using Windows.Media.Audio;

namespace Island.Dock;

/// <summary>
/// Пространственный звук. По документации выбрать формат вправе только программа, которой он принадлежит, но на деле Windows (сборка 26300) проверяет это лишь у программ из магазина.
/// Поэтому отказ здесь — обычный ответ: выбранная плитка тогда просто возвращается на место.
/// </summary>
sealed class SpatialService : ISpatialService, IDisposable
{
    /// <summary>Имена от самой Windows длиннее плитки: «Windows Sonic для наушников».</summary>
    static readonly Dictionary<Guid, string> s_names = new()
    {
        [new("B53D940C-B846-4831-9F76-D102B9B725A0")] = "Windows Sonic",
        [new("1459AC38-3875-49BF-BB59-0FE80F4D395D")] = "Dolby Atmos",
        [new("4444ACB0-8DC0-4C2C-A0D8-2C76DB470F86")] = "DTS Headphone:X",
        [new("ADAFD3C6-AC4C-404A-836A-9615E9060564")] = "DTS Virtual:X",
    };

    readonly SynchronizationContext _ui = SynchronizationContext.Current!;
    Task _background = Task.CompletedTask;
    string _device = "";
    int _asked; // ответ на прежний вопрос плитки дёргать не должен
    bool _isDisposed;

    public IReadOnlyList<SpatialFormat> Items { get; private set; } = [];
    public string Current { get; private set; } = "";
    public event Action? Changed;

    public void Load(string device)
    {
        if (device != _device) Tell([], ""); // плитки прежнего устройства меняли бы его, а не это
        _device = device;
        Run(null);
    }

    public void Choose(string format)
    {
        if (format == Current) return;
        Tell(Items, format); // новое видно сразу, не дожидаясь ответа
        Run(format);
    }

    void Tell(IReadOnlyList<SpatialFormat> items, string current)
    {
        if (_isDisposed || current == Current && items.SequenceEqual(Items)) return;
        (Items, Current) = (items, current);
        Changed?.Invoke();
    }

    void Run(string? wanted)
    {
        int asked = ++_asked;
        string device = _device;
        _background = _background.ContinueWith(async _ =>
        {
            SpatialFormat[] items = [];
            string current = "";
            try
            {
                if (wanted is not null)
                {
                    string answer = await SetAsync(device, wanted);
                    Log.Write("звук", $"пространственный: просили {(wanted.Length > 0 ? wanted : "выключить")}, ответ: {answer}");
                }
                if (device.Length > 0) (items, current) = Ask(device);
            }
            catch (Exception e) { Log.Write("звук", $"пространственный не отвечает: {Log.Code(e)}"); } // устройство могли отключить как раз сейчас
            _ui.Post(_ => { if (asked == _asked) Tell(items, current); }, null);
        }, TaskScheduler.Default).Unwrap();
    }

    public void Dispose() => _isDisposed = true;

    // ---- Фон ----

    /// <summary>Устройство здесь называют не так, как в остальном звуке. На короткое имя Windows отвечает не ошибкой, а «не умеет».</summary>
    static SpatialAudioDeviceConfiguration Of(string device) => SpatialAudioDeviceConfiguration.GetForDeviceId($@"\\?\SWD#MMDEVAPI#{device}#{{e6327cad-dcec-4949-ae8a-991e976a79d2}}");

    /// <summary>«Выключен» у Windows — номер из одних нулей.</summary>
    static async Task<string> SetAsync(string device, string format) => $"{(await Of(device).SetDefaultSpatialAudioFormatAsync(format.Length > 0 ? format : $"{Guid.Empty:B}")).Status}";

    static (SpatialFormat[] Items, string Current) Ask(string device)
    {
        var its = Of(device);
        if (!its.IsSpatialAudioSupported) return ([], "");
        var current = Guid.TryParse(its.DefaultSpatialAudioFormat, out var format) ? format : default;
        return ([.. FormatsOf(device).Where(its => its.IsReady || its.Id == current).Select(its => new SpatialFormat($"{its.Id:B}", s_names.GetValueOrDefault(its.Id) ?? its.Name))], current == default ? "" : $"{current:B}");
    }

    /// <summary>
    /// Форматы, которые Windows держит в свойствах устройства. Готов только тот, чья программа установлена и куплена: на вопрос «умеет ли» Windows отвечает «да» и об остальных.
    /// Описания этих свойств нет; сверены они на сборке 26300, и всё незнакомое пропускается.
    /// </summary>
    static unsafe List<(Guid Id, string Name, bool IsReady)> FormatsOf(string device)
    {
        const int nameAt = 0, idAt = 0x300, readyAt = 0x310, size = 0x342;
        const uint first = 2;
        var found = new List<(Guid, string, bool)>();
        if (CoreAudio.CreateEnumerator() is not { } enumerator) return found;
        if (enumerator.GetDevice(device, out var its) >= 0 && its is not null)
        {
            if (its.OpenPropertyStore(0, out var store) >= 0 && store is not null)
            {
                PropertyValue value = default;
                int count = store.GetValue(new PropertyKey { Format = new("913BC9A7-624B-4A30-96AC-5064A9FC6589"), Id = first }, &value) >= 0 && value.Type == PropertyValue.Short ? (short)value.Content : 0;
                PropertyValue.Clear(&value);
                for (uint i = 0; i < count; i++)
                {
                    value = default;
                    if (store.GetValue(new PropertyKey { Format = new("A45429A4-AA63-4480-B7F8-3F2552DAEE93"), Id = first + i }, &value) >= 0 && value.Type == PropertyValue.Blob && (uint)value.Content >= size)
                    {
                        byte* format = (byte*)value.Data;
                        found.Add((*(Guid*)(format + idAt), new string((char*)(format + nameAt)), *(int*)(format + readyAt) != 0));
                    }
                    PropertyValue.Clear(&value);
                }
                CoreAudio.Release(store);
            }
            CoreAudio.Release(its);
        }
        CoreAudio.Release(enumerator);
        return found;
    }
}
