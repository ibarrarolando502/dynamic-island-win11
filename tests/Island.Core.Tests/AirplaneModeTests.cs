using Island.Core.Dock;

namespace Island.Core.Tests;

public class AirplaneModeTests
{
    /// <summary>Передатчик, который слушается не сразу.</summary>
    sealed class Radio(string name, bool isOn) : ITransmitter
    {
        public string Name => name;
        public bool IsOn { get; private set; } = isOn;
        public bool IsStubborn { get; init; }
        public int WakesAfter { get; set; } // столько раз Windows откажется его включить
        public int Delay { get; init; } // через столько взглядов он сделает то, о чём попросили
        public (bool IsOn, int After)? Coming { get; set; } // о чём его уже просили раньше

        public bool Turn(bool isOn)
        {
            if (IsStubborn || isOn && WakesAfter-- > 0) return false;
            Coming = (isOn, Delay);
            if (Delay == 0) Look();
            return true;
        }

        public void Look()
        {
            if (Coming is not var (isOn, after)) return;
            if (after > 0) Coming = (isOn, after - 1);
            else (IsOn, Coming) = (isOn, null);
        }
    }

    readonly List<Radio> _radios = [];
    string[]? _saved;
    int _waited;

    AirplaneMode Mode => new(() => [.. _radios], () => _saved, its => _saved = its, step => // каждый раз новый: остров могли и перезапустить
    {
        _waited += step;
        foreach (var radio in _radios) radio.Look();
    });

    string On => string.Join(' ', _radios.Where(its => its.IsOn).Select(its => its.Name));

    [Fact]
    public void Only_what_was_on_comes_back()
    {
        _radios.AddRange([new("WiFi 1", true), new("WiFi 2", false), new("Bluetooth", true)]);
        Assert.False(Mode.Read());
        Mode.Write(true);
        Assert.Equal("", On);
        Assert.True(Mode.Read());
        Assert.InRange(_waited, 1, 1500);
        Mode.Write(false);
        Assert.Equal("WiFi 1 Bluetooth", On); // второй Wi-Fi был выключен и до полёта
        Assert.False(Mode.Read());
        Assert.Null(_saved);
    }

    [Fact]
    public void Radio_that_was_waking_up_is_silenced_too()
    {
        // Bluetooth только что включили, и сам он об этом ещё не говорит.
        _radios.AddRange([new("WiFi", true) { Delay = 2 }, new("Bluetooth", false) { Coming = (true, 3) }]);
        Mode.Write(true);
        Assert.Equal("", On);
        Assert.True(Mode.Read());
        Mode.Write(false);
        foreach (var radio in _radios) for (int i = 0; i < 4; i++) radio.Look();
        Assert.Equal("WiFi Bluetooth", On);
        Assert.False(Mode.Read());
    }

    [Fact]
    public void Refusal_brings_the_rest_back()
    {
        _radios.AddRange([new("Bluetooth", true), new("WiFi", true) { IsStubborn = true }]);
        Mode.Write(true);
        Assert.Equal("Bluetooth WiFi", On);
        Assert.False(Mode.Read());
        Assert.Null(_saved);
    }

    [Fact]
    public void Mode_ends_when_something_is_turned_on_without_it()
    {
        _radios.AddRange([new("WiFi", true), new("Bluetooth", false)]);
        Mode.Write(true);
        _radios[1].Turn(true);
        Assert.False(Mode.Read());
        Assert.Null(_saved);
        Assert.Equal("Bluetooth", On);
    }

    [Fact]
    public void Unplugged_adapter_is_awaited()
    {
        Radio usb = new("WiFi USB", true), bluetooth = new("Bluetooth", true);
        _radios.AddRange([usb, bluetooth]);
        Mode.Write(true);
        _radios.Remove(usb);
        Mode.Write(false);
        Assert.Equal("Bluetooth", On);
        Assert.False(Mode.Read());
        Mode.Write(true); // ещё один полёт, а адаптера всё нет
        Assert.True(Mode.Read());
        Mode.Write(false);
        Assert.False(Mode.Read());
        _radios.Add(usb);
        Assert.False(Mode.Read());
        Assert.Equal("Bluetooth WiFi USB", On); // вернулся, и о нём вспомнили
        Assert.Null(_saved);
        usb.Turn(false);
        Assert.False(Mode.Read());
        Assert.False(usb.IsOn); // а выключенный потом рукой уже ничей
    }

    [Fact]
    public void Unplugged_adapter_is_awaited_even_if_the_flight_was_cut_short()
    {
        Radio usb = new("WiFi USB", true), bluetooth = new("Bluetooth", true);
        _radios.AddRange([usb, bluetooth]);
        Mode.Write(true);
        _radios.Remove(usb);
        bluetooth.Turn(true); // включили без него
        Assert.False(Mode.Read());
        _radios.Add(usb);
        Assert.False(Mode.Read());
        Assert.Equal("Bluetooth WiFi USB", On);
        Assert.Null(_saved);
    }

    [Fact]
    public void Flight_with_nobody_to_silence_is_a_flight_too()
    {
        Radio usb = new("WiFi USB", true), bluetooth = new("Bluetooth", false);
        _radios.AddRange([usb, bluetooth]);
        Mode.Write(true);
        _radios.Remove(usb);
        Mode.Write(false); // его ещё ждут
        Mode.Write(true); // а выключать больше нечего
        Assert.True(Mode.Read());
        _radios.Add(usb);
        Assert.True(Mode.Read()); // в полёте не включают и того, кто вернулся
        Assert.Equal("", On);
        Mode.Write(false);
        Assert.Equal("WiFi USB", On);
        Assert.Null(_saved);
    }

    [Fact]
    public void Failed_start_forgets_nobody()
    {
        Radio wifi = new("WiFi", true) { WakesAfter = 1 }, bluetooth = new("Bluetooth", true) { IsStubborn = true };
        _radios.AddRange([wifi, bluetooth]);
        Mode.Write(true); // Bluetooth не послушался, а Wi-Fi с первого раза не вернулся
        Assert.Equal("Bluetooth", On);
        Assert.False(Mode.Read());
        Assert.Equal("WiFi Bluetooth", On);
        Assert.Null(_saved);
    }

    [Fact]
    public void Silent_Windows_forgets_nobody()
    {
        Radio wifi = new("WiFi", true);
        _radios.Add(wifi);
        int looks = 0;
        var mode = new AirplaneMode(() => looks++ > 0 ? throw new InvalidOperationException() : [.. _radios], () => _saved, its => _saved = its, _ => { });
        Assert.Throws<InvalidOperationException>(() => mode.Write(true));
        Assert.True(wifi.IsOn);
        Assert.Null(_saved);
    }

    [Fact]
    public void Nothing_is_lost_when_all_refuse_to_wake()
    {
        _radios.Add(new("WiFi", true));
        Mode.Write(true);
        _radios[0] = new("WiFi", false) { IsStubborn = true };
        Mode.Write(false);
        Assert.True(Mode.Read()); // режим остался, и просьбу можно повторить
        _radios[0] = new("WiFi", false);
        Mode.Write(false);
        Assert.Equal("WiFi", On);
    }

    [Fact]
    public void Without_radios_there_is_no_mode()
    {
        Assert.Null(Mode.Read());
        _radios.Add(new("WiFi", false));
        Mode.Write(true); // выключать нечего, а режим есть
        Assert.True(Mode.Read());
        Mode.Write(false);
        Assert.False(Mode.Read());
        Assert.Equal("", On);
    }
}
