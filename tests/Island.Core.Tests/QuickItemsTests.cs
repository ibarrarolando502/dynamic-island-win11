using Island.Core.Dock;

namespace Island.Core.Tests;

public class QuickItemsTests
{
    static string Told(QuickChoice choice) => $"{string.Join(' ', choice.Tiles)} | {string.Join(' ', Enum.GetValues<QuickItem>().Where(item => !QuickChoice.IsTile(item) && choice[item]))}";

    [Fact]
    public void Everything_usual_is_shown_and_the_rest_waits()
    {
        var choice = new QuickChoice([]);
        Assert.Equal("Wifi Bluetooth | Brightness Volume Battery", Told(choice));
        Assert.False(choice.IsChanged);
        Assert.Empty(choice.Lines);
        Assert.Empty(choice.OlderLines);
    }

    [Fact]
    public void Added_tile_stands_last_and_order_survives_a_restart()
    {
        var choice = new QuickChoice([]) { [QuickItem.NightLight] = true, [QuickItem.Airplane] = true, [QuickItem.Battery] = false };
        Assert.Equal("Wifi Bluetooth NightLight Airplane | Brightness Volume", Told(choice));
        Assert.True(choice.Move(QuickItem.Airplane, QuickItem.Wifi));
        Assert.True(choice.Move(QuickItem.Wifi, QuickItem.NightLight)); // вперёд — тоже на место другой
        Assert.Equal("Airplane Bluetooth NightLight Wifi | Brightness Volume", Told(choice));
        Assert.Equal(Told(choice), Told(new(choice.Lines)));
        Assert.True(new QuickChoice(choice.Lines).IsChanged);
    }

    [Fact]
    public void Tile_cannot_be_moved_to_what_is_not_there()
    {
        var choice = new QuickChoice([]);
        Assert.False(choice.Move(QuickItem.Cast, QuickItem.Wifi));
        Assert.False(choice.Move(QuickItem.Wifi, QuickItem.Cast));
        Assert.False(choice.Move(QuickItem.Wifi, QuickItem.Wifi));
        Assert.False(choice.IsChanged);
    }

    [Fact]
    public void Strips_keep_their_own_order()
    {
        var choice = new QuickChoice(["Battery", "Volume", "Wifi"]);
        Assert.Equal("Wifi Bluetooth | Brightness Volume Battery", Told(choice)); // о Bluetooth и яркости запись не говорит: они придут сами
        choice[QuickItem.Brightness] = false;
        choice[QuickItem.Brightness] = true;
        Assert.Equal("Wifi Bluetooth | Brightness Volume Battery", Told(choice));
    }

    [Fact]
    public void Reset_brings_everything_back()
    {
        var choice = new QuickChoice(["Cast", "-Wifi", "-Volume"]);
        Assert.Equal("Cast Bluetooth | Brightness Battery", Told(choice));
        choice.Reset();
        Assert.False(choice.IsChanged);
        Assert.Equal("Wifi Bluetooth | Brightness Volume Battery", Told(choice));
        Assert.Empty(choice.Lines);
    }

    [Fact]
    public void Everything_can_be_removed()
    {
        var choice = new QuickChoice([]);
        foreach (var item in Enum.GetValues<QuickItem>()) choice[item] = false;
        Assert.Equal(" | ", Told(new(choice.Lines))); // и пустая карточка остаётся пустой
    }

    [Fact]
    public void Stale_and_broken_lines_are_skipped()
    {
        var choice = new QuickChoice(["Teleport", "Bluetooth", "", "-", "--Wifi", "Bluetooth", "-Bluetooth", "5", "77", "wifi", "Quiet=1", "Microphone"]);
        Assert.Equal("Bluetooth Microphone | Brightness Volume Battery", Told(choice)); // первое слово верно, повтор ничего не меняет
    }

    [Fact]
    public void Choice_made_in_an_older_version_is_kept()
    {
        var choice = new QuickChoice([], ["Quiet=1", "Microphone=1", "Battery=0", "Mixer=1", "Volume=2"]);
        Assert.Equal("Wifi Bluetooth Quiet Microphone | Brightness Volume", Told(choice));
        Assert.Equal(["Quiet=1", "Microphone=1", "Battery=0"], choice.OlderLines);
        Assert.Equal(Told(choice), Told(new(choice.Lines, choice.OlderLines)));
    }

    [Fact]
    public void Card_edited_after_going_back_to_an_older_version_is_kept()
    {
        var choice = new QuickChoice([]) { [QuickItem.NightLight] = true, [QuickItem.Battery] = false, [QuickItem.Quiet] = true };
        choice.Move(QuickItem.NightLight, QuickItem.Wifi);
        Assert.Equal("NightLight Wifi Bluetooth Quiet | Brightness Volume", Told(new(choice.Lines, choice.OlderLines)));
        Assert.Equal("NightLight Wifi Bluetooth Microphone | Brightness Volume Battery", Told(new(choice.Lines, ["Microphone=1"]))); // вернул заряд, поменял «Не беспокоить» на микрофон
        Assert.Equal("NightLight Wifi Bluetooth | Brightness Volume Battery", Told(new(choice.Lines, []))); // нажал «Как было»: новых плиток и порядка прежний выпуск не знает
    }

    [Fact]
    public void Older_version_finds_what_it_knows()
    {
        var choice = new QuickChoice([]) { [QuickItem.NightLight] = true, [QuickItem.Wifi] = false, [QuickItem.Quiet] = true };
        Assert.Equal(["Wifi=0", "Quiet=1"], choice.OlderLines);
        foreach (var item in (QuickItem[])[QuickItem.NightLight, QuickItem.Quiet]) choice[item] = false;
        choice[QuickItem.Wifi] = true;
        choice.Move(QuickItem.Wifi, QuickItem.Bluetooth);
        Assert.Empty(choice.Lines); // всё как было, и в прежней записи тоже ничего: иначе убранное вернулось бы
        Assert.Empty(choice.OlderLines);
    }
}

public class NightLightTests
{
    static byte[] Bytes(string hex) => System.Convert.FromHexString(hex.Replace(" ", ""));

    // Настоящие записи: ни разу не включали, включён, выключен.
    const string Fresh = "43 42 01 00 0A 02 01 00 2A 2A 00 00 00";
    const string On = "43 42 01 00 0A 02 01 00 2A 06 C7 A2 C3 8A 06 2A 2B 0E 15 43 42 01 00 10 00 D0 0A 02 C6 14 F2 BC E8 D2 DD 94 FD EC 01 00 00 00 00";
    const string Off = "43 42 01 00 0A 02 01 00 2A 06 C7 A2 C3 8A 06 2A 2B 0E 13 43 42 01 00 D0 0A 02 C6 14 F2 BC E8 D2 DD 94 FD EC 01 00 00 00 00";

    [Theory]
    [InlineData(Fresh, false)]
    [InlineData(On, true)]
    [InlineData(Off, false)]
    [InlineData("", null)]
    [InlineData("43 42 02 00 0A", null)]
    [InlineData("43 42 01 00 2A 2B 0E 15 43 42", null)] // оборвано
    public void State_is_read(string record, bool? isOn) => Assert.Equal(isOn, NightLight.IsOn(Bytes(record)));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Own_record_is_the_same_as_that_of_Windows(bool isOn)
    {
        var sample = Bytes(isOn ? On : Off);
        long time = 0; // время переключения из образца: девять байтов по семь бит
        for (int i = 0, at = sample.Length - 13; i < 9; i++) time |= (long)(sample[at + i] & 0x7F) << 7 * i;
        var own = NightLight.Write(isOn, DateTimeOffset.FromFileTime(time));
        Assert.Equal(sample.Length, own.Length);
        Assert.Equal(isOn, NightLight.IsOn(own));
        Assert.Equal(sample[..10], own[..10]);
        Assert.Equal(sample[15..], own[15..]); // между ними время самой записи
    }

    [Fact]
    public void Newer_record_is_always_later()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        byte[] first = NightLight.Write(true, now, Bytes(Off)), second = NightLight.Write(false, now, first), third = NightLight.Write(true, now.AddDays(-400), second); // двойной щелчок, а потом часы перевели назад
        Assert.Equal([1_800_000_000, 1_800_000_002, 1_800_000_004], ((byte[][])[first, second, third]).Select(Time));
        Assert.Equal([true, false, true], ((byte[][])[first, second, third]).Select(its => NightLight.IsOn(its)!.Value));
        Assert.Equal(1_800_000_000, Time(NightLight.Write(true, now, Bytes(Fresh)))); // в этой записи времени нет

        static long Time(byte[] record) => Enumerable.Range(0, 5).Sum(i => (long)(record[10 + i] & 0x7F) << 7 * i);
    }
}
