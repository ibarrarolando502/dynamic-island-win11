using Island.Core.Dock;

namespace Island.Core.Tests;

public class StartTests
{
    static Found App(string name, string launch = "") => new(FoundKind.App, name, launch.Length > 0 ? launch : "app:" + name, CanElevate: true);
    static string Told(IEnumerable<StartLetter> letters) => string.Join(' ', letters.Select(its => $"{its.Letter}:{string.Join(',', its.Items.Select(app => app.Name))}"));

    [Fact]
    public void Programs_stand_under_their_letters()
    {
        var letters = StartList.Group([App("Блокнот"), App("steam"), App("7-Zip"), App("Ёлка"), App("Едок"), App("Discord"), App("Steam Link"), App("Елена"), App(".NET"), App("discord canary")]);
        Assert.Equal("#:.NET,7-Zip D:Discord,discord canary S:steam,Steam Link Б:Блокнот Е:Едок,Елена,Ёлка", Told(letters));
    }

    [Fact]
    public void The_same_program_is_listed_once() => Assert.Equal("P:Paint", Told(StartList.Group([App("Paint", "app:p"), App("Paint", "APP:P")])));

    [Fact]
    public void Nameless_program_does_not_break_the_list() => Assert.Equal('#', StartList.LetterOf(""));

    [Fact]
    public void Pins_keep_their_order_and_survive_a_restart()
    {
        var pins = new StartPins([]);
        foreach (string name in (string[])["Paint", "Steam", "Chrome", "Discord"]) Assert.True(pins.Add(App(name)));
        Assert.False(pins.Add(App("Steam", "APP:steam")));
        Assert.True(pins.Move(App("Discord"), 0));
        Assert.False(pins.Move(App("Discord"), -5));
        Assert.True(pins.Move(App("Discord"), 99));
        Assert.False(pins.Move(App("Нет такой"), 1));
        Assert.True(pins.Move(App("Discord"), 1));
        Assert.True(pins.Remove(App("Chrome")));
        Assert.Equal("Paint|Discord|Steam", string.Join('|', new StartPins([.. pins.Lines, "мусор"]).Items.Select(its => its.Name)));
        Assert.All(new StartPins(pins.Lines).Items, its => Assert.True(its.CanElevate));
    }

    [Fact]
    public void Renamed_program_keeps_its_place()
    {
        var pins = new StartPins([]);
        pins.Add(App("Параметры", "app:settings"));
        pins.Add(App("Steam"));
        Assert.True(pins.Renew([App("Настройки", "app:settings"), App("Steam"), App("Paint")]));
        Assert.False(pins.Renew([App("Настройки", "app:settings")]));
        Assert.Equal("Настройки|Steam", string.Join('|', pins.Items.Select(its => its.Name)));
    }
}
