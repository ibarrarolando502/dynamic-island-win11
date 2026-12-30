using Island.Core.Dock;
using Island.Interop;
using Island.Settings;
using Microsoft.Win32;
using Windows.Networking.Connectivity;
using Windows.Networking.NetworkOperators;
using Device = Windows.Devices.Radios;

namespace Island.Dock;

/// <summary>
/// Место, где плитка встречается с Windows. На каждый переключатель такое одно, и всё, что известно о системе, лежит в нём: ожидание ответа, очередь просьб и вид плитки у всех общие, см. <see cref="QuickSwitches"/>.
/// Чтобы добавить переключатель, нужны три вещи: имя в <see cref="QuickItem"/>, такая связь и строка с ней в <see cref="QuickSwitches"/>. Зовут её в фоне, по одному вызову за раз; ошибки Windows ловить не нужно.
/// </summary>
interface ISwitchLink
{
    /// <returns>Включено ли; null — на этом компьютере такого нет.</returns>
    bool? Read();
    void Write(bool isOn);
}

/// <summary>Переключатели, у которых нет своей службы. Спрашивают о них, когда вот-вот откроют карточку, и между этим служба не держит ничего, кроме последних ответов.</summary>
sealed class QuickSwitches : IQuickSwitches, IDisposable
{
    readonly SynchronizationContext _ui = SynchronizationContext.Current!;
    readonly Dictionary<QuickItem, Line> _lines;
    bool _isDisposed;

    public QuickSwitches() => _lines = new()
    {
        [QuickItem.Airplane] = new(new AirplaneLink()),
        [QuickItem.NightLight] = new(new NightLightLink()),
        [QuickItem.Hotspot] = new(new HotspotLink()),
    };

    public SwitchState? this[QuickItem item] => _lines.GetValueOrDefault(item)?.State;
    public event Action? Changed;

    public void Load(IEnumerable<QuickItem> items)
    {
        foreach (var item in items) if (_lines.ContainsKey(item)) Run(item, null);
    }

    public void Set(QuickItem item, bool isOn)
    {
        if (!_lines.TryGetValue(item, out var line)) return;
        line.Asked++;
        Tell(line, new(isOn, IsBusy: true)); // плитка не должна ждать ответа
        Run(item, isOn);
    }

    void Tell(Line line, SwitchState? state)
    {
        if (_isDisposed || state == line.State) return;
        line.State = state;
        Changed?.Invoke();
    }

    /// <summary>Спрашивает, а если просили — сначала переключает. Не вышло — плитка вернётся на место: верят не просьбе, а тому, что ответила Windows.</summary>
    void Run(QuickItem item, bool? wanted)
    {
        var line = _lines[item];
        int asked = line.Asked;
        line.Background = line.Background.ContinueWith(_ =>
        {
            if (wanted is { } its) Try(() => line.Link.Write(its));
            Try(() => line.Known = line.Link.Read()); // и после неудачи: плитка покажет то, что есть
            var known = line.Known; // а если Windows не ответила вовсе — то, что она сказала в прошлый раз: пропадать из-за этого плитке незачем
            if (wanted is not null) Log.Write("панель", $"{item}: просили {wanted}, стало {known}");
            _ui.Post(_ => { if (asked == line.Asked) Tell(line, known is { } now ? new(now, IsBusy: false) : null); }, null); // ответ на прежнюю просьбу плитку дёргать не должен
        }, TaskScheduler.Default);

        void Try(Action act)
        {
            try { act(); }
            catch (Exception e) { Log.Write("панель", $"{item} не отвечает: {Log.Code(e)}"); }
        }
    }

    public void Dispose() => _isDisposed = true;

    sealed class Line(ISwitchLink link)
    {
        public ISwitchLink Link => link;
        public SwitchState? State { get; set; }
        /// <summary>Что Windows ответила в прошлый раз. Трогают его только в фоне.</summary>
        public bool? Known { get; set; }
        public Task Background { get; set; } = Task.CompletedTask;
        /// <summary>Сколько раз просили переключить.</summary>
        public int Asked { get; set; }
    }
}

/// <summary>Режим полёта, см. <see cref="AirplaneMode"/>. Помнит он в настройках: остров могут закрыть и посреди полёта.</summary>
sealed class AirplaneLink : ISwitchLink
{
    readonly AirplaneMode _mode;

    public AirplaneLink()
    {
        var settings = new AppSettings();
        _mode = new(All, () => settings.SilencedRadios, its => settings.SilencedRadios = its, Thread.Sleep);
    }

    public bool? Read() => _mode.Read();
    public void Write(bool isOn) => _mode.Write(isOn);

    static IReadOnlyList<ITransmitter> All() => [.. RadioService.AllAsync().Result.GroupBy(radio => $"{radio.Kind} {radio.Name}").SelectMany(same => same.Select((radio, i) => new Transmitter(radio, i == 0 ? same.Key : $"{same.Key} {i + 1}")))];

    sealed class Transmitter(Device.Radio radio, string name) : ITransmitter
    {
        public string Name => name;
        public bool IsOn => RadioService.IsOn(radio);

        public bool Turn(bool isOn)
        {
            string answer = RadioService.AskAsync(radio, isOn).Result;
            Log.Write("панель", $"{radio.Kind}: {(isOn ? "включить" : "выключить")}, ответ: {answer}");
            return answer == $"{Device.RadioAccessStatus.Allowed}";
        }
    }
}

/// <summary>Ночной свет. Включён ли он, Windows держит в реестре и сама следит за этой записью: стоит её сменить, и меняется экран. Как она устроена, см. <see cref="NightLight"/>.</summary>
sealed class NightLightLink : ISwitchLink
{
    const string Name = "windows.data.bluelightreduction.bluelightreductionstate", Value = "Data";
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\CloudStore\Store\DefaultAccount\Current\default$" + Name + @"\" + Name;

    public bool? Read()
    {
        using var key = Registry.CurrentUser.OpenSubKey(Key);
        return key?.GetValue(Value) is byte[] record ? NightLight.IsOn(record) : null;
    }

    public void Write(bool isOn)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Key, writable: true);
        if (key?.GetValue(Value) is not byte[] before || NightLight.IsOn(before) is not { } now || now == isOn) return; // записи нет или она незнакомая: портить её нельзя
        key.SetValue(Value, NightLight.Write(isOn, DateTimeOffset.Now, before), RegistryValueKind.Binary);
    }
}

/// <summary>Мобильный хот-спот: компьютер раздаёт тот интернет, который есть у него самого. Нет интернета — нечего и раздавать.</summary>
sealed class HotspotLink : ISwitchLink
{
    static NetworkOperatorTetheringManager? Manager =>
        NetworkInformation.GetInternetConnectionProfile() is { } profile && NetworkOperatorTetheringManager.GetTetheringCapabilityFromConnectionProfile(profile) == TetheringCapability.Enabled ? NetworkOperatorTetheringManager.CreateFromConnectionProfile(profile) : null;

    public bool? Read() => Manager?.TetheringOperationalState switch { TetheringOperationalState.On => true, TetheringOperationalState.InTransition => true, TetheringOperationalState.Off => false, _ => null };

    public void Write(bool isOn)
    {
        if (Manager is not { } manager) return;
        var answer = (isOn ? manager.StartTetheringAsync() : manager.StopTetheringAsync()).AsTask().Result;
        Log.Write("панель", $"хот-спот: {answer.Status}");
    }
}
