using Island.Core.Dock;
using Island.Interop;
using Device = Windows.Devices.Radios;

namespace Island.Dock;

/// <summary>Wi-Fi и Bluetooth. Спрашивают о них, только когда вот-вот откроют карточку, а дальше Windows сообщает о переменах сама.</summary>
sealed class RadioService : IRadioService, IDisposable
{
    readonly SynchronizationContext _ui = SynchronizationContext.Current!;
    readonly Dictionary<RadioKind, bool> _wanted = []; // о чём попросили, а Windows ещё не ответила
    (RadioKind Kind, Device.Radio Its)[] _radios = [];
    bool _isLoading, _isDisposed;

    public IReadOnlyList<RadioStatus> Items { get; private set; } = [];
    public event Action? Changed;

    public async void Load()
    {
        if (_isLoading || _isDisposed) return;
        _isLoading = true;
        var found = await Task.Run(FindAsync);
        _isLoading = false;
        if (_isDisposed || found is null) return; // служба не ответила: остаётся то, что было
        Listen(false);
        _radios = found;
        Listen(true);
        Publish();
    }

    static async Task<(RadioKind, Device.Radio)[]?> FindAsync()
    {
        try
        {
            var all = await AllAsync();
            return [.. all.Where(radio => radio.Kind is Device.RadioKind.WiFi or Device.RadioKind.Bluetooth).Select(radio => (radio.Kind == Device.RadioKind.WiFi ? RadioKind.Wifi : RadioKind.Bluetooth, radio)).DistinctBy(its => its.Item1).OrderBy(its => its.Item1)];
        }
        catch (Exception e)
        {
            Log.Write("панель", $"о Wi-Fi и Bluetooth Windows не говорит: {Log.Code(e)}");
            return null;
        }
    }

    /// <summary>Все передатчики компьютера, вместе с сотовым.</summary>
    public static async Task<Device.Radio[]> AllAsync() => [.. (await Device.Radio.GetRadiosAsync()).Where(radio => radio.Kind is Device.RadioKind.WiFi or Device.RadioKind.Bluetooth or Device.RadioKind.MobileBroadband)];

    // Модуль могли вынуть, а службу Windows перезапустить. Отвечает он тогда ошибкой, но острову из-за неё падать незачем.
    void Listen(bool isOn)
    {
        foreach (var (kind, radio) in _radios)
        {
            try
            {
                if (isOn) radio.StateChanged += OnStateChanged;
                else radio.StateChanged -= OnStateChanged;
            }
            catch (Exception e) { Log.Write("панель", $"{kind} не отвечает: {Log.Code(e)}"); }
        }
    }

    public static bool IsOn(Device.Radio radio)
    {
        try { return radio.State == Device.RadioState.On; }
        catch (Exception) { return false; }
    }

    void OnStateChanged(Device.Radio sender, object args) => _ui.Post(_ => Publish(), null);

    void Publish()
    {
        if (_isDisposed) return;
        RadioStatus[] items = [.. _radios.Select(radio => _wanted.TryGetValue(radio.Kind, out bool isWanted) ? new RadioStatus(radio.Kind, isWanted, IsBusy: true) : new(radio.Kind, IsOn(radio.Its), IsBusy: false))];
        if (items.AsSpan().SequenceEqual([.. Items])) return;
        Items = items;
        Changed?.Invoke();
    }

    public async void Set(RadioKind kind, bool isOn)
    {
        if (Array.Find(_radios, its => its.Kind == kind).Its is not { } radio || !_wanted.TryAdd(kind, isOn)) return;
        Publish();
        string answer = await Task.Run(() => AskAsync(radio, isOn));
        Log.Write("панель", $"{kind}: {(isOn ? "включить" : "выключить")}, ответ: {answer}");
        _wanted.Remove(kind);
        Publish(); // если Windows отказала, переключатель вернётся на место
    }

    /// <returns>Что ответила Windows.</returns>
    public static async Task<string> AskAsync(Device.Radio radio, bool isOn)
    {
        try
        {
            await Device.Radio.RequestAccessAsync();
            return $"{await radio.SetStateAsync(isOn ? Device.RadioState.On : Device.RadioState.Off)}";
        }
        catch (Exception e) { return Log.Code(e); }
    }

    public void Dispose()
    {
        _isDisposed = true;
        Listen(false);
        _radios = [];
    }
}
