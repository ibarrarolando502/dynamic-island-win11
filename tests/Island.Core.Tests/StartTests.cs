using Island.Core.Dock;

namespace Island.Core.Tests;

public class StartTests
{
    static readonly HashSet<string> s_none = [];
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
        Assert.True(pins.Renew([App("Настройки", "app:settings"), App("Steam"), App("Paint")], s_none));
        Assert.False(pins.Renew([App("Настройки", "app:settings")], s_none));
        Assert.Equal("Настройки|Steam", string.Join('|', pins.Items.Select(its => its.Name)));
    }

    [Fact]
    public void Updated_program_keeps_its_place()
    {
        const string cut = @"shell:AppsFolder\c:.users.me.appdata.local.capcut.apps.{0}.capcut.exe", shield = @"shell:AppsFolder\{{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}}\Hotspot Shield\{0}\bin\hsscp.exe", java = @"shell:AppsFolder\{{6D809377}}\Java\jre{0}\bin\javacpl.exe";
        var pins = new StartPins([]);
        foreach (var its in (Found[])[App("CapCut", string.Format(cut, "9.0.0.3858")), App("Steam"), App("Shield", string.Format(shield, "12.18.0")), App("Java", string.Format(java, "1.8.0_501"))]) pins.Add(its);
        Found[] now = [App("CapCut", string.Format(cut, "9.1.0.4000")), App("Steam"), App("Shield", string.Format(shield, "13.0")), App("Java", string.Format(java, "1.8.0_511"))];
        var before = Launches.Of(pins.Items);
        Assert.True(pins.Renew(now, before));
        Assert.False(pins.Renew(now, before));
        Assert.Equal(now.Select(its => its.Launch), pins.Items.Select(its => its.Launch));
        Assert.False(pins.Renew([], before)); // список прочитать не вышло
        Assert.False(pins.Renew([App("Steam")], before)); // остальные как раз обновляются: место за ними остаётся
        Assert.Equal(4, pins.Items.Count);
    }

    [Fact]
    public void Another_version_beside_is_not_an_heir()
    {
        Found[] both = [App("Python 3.13", @"C:\Python\core-3.13-64\python.exe"), App("Python 3.14", @"C:\Python\core-3.14-64\python.exe")];
        Assert.Null(Launches.Heir(@"C:\Python\core-3.12-64\python.exe", both, s_none)); // которая из двух, не угадать
        Assert.Equal(both[1], Launches.Heir(@"C:\Python\core-3.12-64\python.exe", both[1..], s_none));
        Assert.Null(Launches.Heir(@"C:\Tools\x64\tool.exe", [App("Tool", @"C:\Tools\x86\tool.exe")], s_none)); // это не номер версии
        Assert.Null(Launches.Heir("app:steam", both, s_none));
        // Одну из двух как раз обновляют: соседка стояла рядом и раньше, и место ей не отдают.
        Assert.Null(Launches.Heir(both[0].Launch, both[1..], Launches.Of(both)));
        Assert.Equal(both[1], Launches.Heir(both[0].Launch, both[1..], Launches.Of(both[1..]))); // а если её нет уже не первый раз, она не вернётся
    }
}
