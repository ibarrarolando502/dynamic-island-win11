using Island.Core.Dock;

namespace Island.Core.Tests;

public class TaskbarPinsTests
{
    [Fact]
    public void Updated_program_keeps_its_place_on_the_taskbar()
    {
        const string old = @"{7C5A40EF}\Hotspot Shield\12.18.0\bin\hsscp.exe", now = @"{7C5A40EF}\Hotspot Shield\13.1\bin\hsscp.exe", start = AppCategories.Start;
        var pins = new TaskbarPins([], null);
        pins.Add(new("MSEdge", "Edge", start + "MSEdge"));
        pins.Add(new(old, "Shield", start + old, @"C:\Programs\Hotspot Shield\12.18.0\bin\hsscp.exe"));
        pins.Add(new("Valve.Steam.Client", "Steam", @"C:\Pins\Steam.lnk"));
        Found[] before = [new(FoundKind.App, "Edge", start + "MSEdge"), new(FoundKind.App, "Shield", start + old)], after = [before[0], new(FoundKind.App, "Shield", start + now, @"C:\Programs\Hotspot Shield\13.1\bin\hsscp.exe")];
        Assert.False(pins.Renew(before[..1], Launches.Of(before), _ => false)); // её как раз обновляют
        Assert.False(pins.Renew(after, Launches.Of(before), _ => true)); // прежняя версия на месте, и обе живут рядом
        Assert.True(pins.Renew(after, Launches.Of(before), _ => false));
        Assert.Equal([(old, now)], pins.Renewed);
        Assert.False(pins.Renew(after, Launches.Of(before), _ => false));
        Assert.Equal(["MSEdge", now, "Valve.Steam.Client"], pins.Items.Select(its => its.Id));
        Assert.Equal((start + now, @"C:\Programs\Hotspot Shield\13.1\bin\hsscp.exe"), (pins.Items[1].Launch, pins.Items[1].File));
        Assert.Equal(pins.Items, new TaskbarPins(pins.Lines, null).Items);
    }

    [Fact]
    public void New_version_pinned_here_by_hand_takes_the_place_of_the_old_one()
    {
        TaskbarPin At(string version) => new($@"{{G}}\Tool\{version}\tool.exe", "Tool", $@"C:\Tool\{version}\tool.exe");
        var pins = new TaskbarPins([], null);
        pins.Meet([At("1.0"), Pin("edge")]);
        pins.Add(At("1.1")); // программа обновилась, а её новое окно закрепили раньше, чем об этом узнали
        Assert.Equal(3, pins.Items.Count);
        Assert.True(pins.Meet([At("1.1"), Pin("edge")]));
        Assert.Equal([At("1.1").Id, "edge"], pins.Items.Select(its => its.Id));
        Assert.Equal([(At("1.0").Id, At("1.1").Id)], pins.Renewed);
    }

    [Fact]
    public void Shortcut_left_from_the_old_version_is_not_launched()
    {
        const string old = @"{G}\Tool\1.0.0\tool.exe", now = @"{G}\Tool\2.0.0\tool.exe", link = @"C:\Pins\Tool.lnk";
        Found[] programs = [new(FoundKind.App, "Tool", AppCategories.Start + now, @"C:\Tool\2.0.0\tool.exe")];
        foreach (string file in (string[])[@"C:\Tool\1.0.0\tool.exe", ""])
        {
            var pins = new TaskbarPins([], null);
            pins.Add(new(old, "Tool", link, file));
            Assert.True(pins.Renew(programs, new HashSet<string>(), _ => false));
            Assert.Equal(file.Length > 0 ? AppCategories.Start + now : link, pins.Items[0].Launch); // без файла — ярлык с параметрами, и заменить его нечем
        }
    }

    [Fact]
    public void Program_updated_in_Windows_is_neither_unpinned_nor_pinned_again()
    {
        TaskbarPin At(string name, string version) => new($@"{{G}}\{name}\{version}\its.exe", name, $@"C:\Pins\{name}.lnk", $@"C:\{name}\{version}\its.exe");
        var pins = new TaskbarPins([], null);
        pins.Meet([At("Shield", "1.0"), Pin("edge"), At("Cut", "3.1")]);
        pins.Remove(At("Cut", "3.1").Id); // открепили только здесь
        pins.Learn("window.of.shield", @"C:\Shield\1.0\its.exe", []);
        Assert.True(pins.Meet([At("Shield", "1.1"), Pin("edge"), At("Cut", "3.2")]));
        Assert.Equal([At("Shield", "1.1").Id, "edge"], pins.Items.Select(its => its.Id)); // место прежнее, а откреплённая не вернулась
        Assert.Equal(("window.of.shield", @"C:\Shield\1.1\its.exe"), (pins.Items[0].Alias, pins.Items[0].File));
        Assert.False(pins.Meet([At("Shield", "1.1"), Pin("edge"), At("Cut", "3.2")]));
        Assert.Empty(pins.Renewed);
        Assert.True(pins.Meet([At("Shield", "1.1"), Pin("edge")])); // а теперь её открепили и в Windows
        Assert.True(pins.Meet([At("Shield", "1.1"), Pin("edge"), At("Cut", "3.2")]));
        Assert.Equal(3, pins.Items.Count); // закрепили снова
    }

    static TaskbarPin Pin(string id) => new(id, id.ToUpperInvariant(), $@"shell:AppsFolder\{id}");
    static string Names(TaskbarPins pins) => string.Join('|', pins.Items.Select(pin => pin.Id));

    [Fact]
    public void Own_list_starts_with_that_of_Windows()
    {
        var pins = new TaskbarPins([], null);
        Assert.True(pins.Meet([Pin("edge"), Pin("explorer")]));
        Assert.Equal("edge|explorer", Names(pins));
        Assert.False(pins.Meet([Pin("explorer"), Pin("edge")])); // переставили — это не новое
    }

    [Fact]
    public void Only_changes_come_from_Windows_later()
    {
        var pins = new TaskbarPins([], null);
        pins.Meet([Pin("edge"), Pin("explorer"), Pin("store")]);
        Assert.True(pins.Remove("Store"));
        Assert.True(pins.Add(Pin("steam")));
        Assert.False(pins.Meet([Pin("edge"), Pin("explorer"), Pin("store")])); // открепили здесь, а в Windows он остался: не возвращается
        Assert.True(pins.Meet([Pin("explorer"), Pin("store"), Pin("paint")]));
        Assert.Equal("explorer|steam|paint", Names(pins));
    }

    [Fact]
    public void Order_on_the_taskbar_is_remembered()
    {
        var pins = new TaskbarPins([], null);
        pins.Meet([Pin("edge"), Pin("explorer"), Pin("store")]);
        Assert.False(pins.Arrange(["game", "edge", "explorer", "notes", "store"])); // между ними стоят открытые, но сами они на местах
        Assert.True(pins.Arrange(["STORE", "game", "edge", "explorer"]));
        Assert.Equal("store|edge|explorer", Names(new(pins.Lines, pins.Seen)));
        Assert.True(pins.Add(Pin("game")));
        Assert.True(pins.Arrange(["store", "game", "edge", "explorer"])); // закрепили ту, что стояла среди них
        Assert.Equal("store|game|edge|explorer", Names(pins));
        Assert.False(pins.Meet([Pin("edge"), Pin("explorer"), Pin("store")])); // Windows о новом порядке не знает и вернуть прежний не может
        Assert.True(pins.Arrange(["explorer"])); // чего на панели не видно, то остаётся позади в прежнем порядке
        Assert.Equal("explorer|store|game|edge", Names(pins));
    }

    [Fact]
    public void Program_known_by_two_names_is_moved_by_either()
    {
        var pins = new TaskbarPins(["{GUID}\\steam.exe\tSteam\ta.lnk\tC:\\steam.exe\tValve.Steam.Client", "edge\tEdge\tb.lnk"], null);
        Assert.True(pins.Arrange(["edge", "Valve.Steam.Client"]));
        Assert.Equal("edge", pins.Items[0].Id);
    }

    [Fact]
    public void List_survives_a_restart()
    {
        var pins = new TaskbarPins([], null);
        pins.Meet([Pin("edge")]);
        pins.Add(new("a b", "Имя\tс чертой", @"C:\Мои программы\a.exe"));
        var again = new TaskbarPins([.. pins.Lines, "мусор", "\t\t", pins.Lines[0]], pins.Seen);
        Assert.Equal("edge|a b", Names(again));
        Assert.Equal("Имя с чертой", again.Items[1].Name);
        Assert.False(again.Meet([Pin("EDGE")]));
    }

    [Fact]
    public void Lost_answer_unpins_nothing()
    {
        var pins = new TaskbarPins([], null);
        pins.Meet([Pin("edge"), Pin("explorer")]);
        Assert.False(pins.Meet([]));
        Assert.Equal("edge|explorer", Names(pins));
        Assert.False(pins.Meet([Pin("edge"), Pin("explorer")]));
    }

    [Fact]
    public void Program_without_launch_cannot_be_pinned()
    {
        var pins = new TaskbarPins([], null);
        Assert.False(pins.Add(new("окно", "Окно", "")));
        Assert.True(pins.Add(Pin("edge")));
        Assert.False(pins.Add(Pin("Edge")));
        Assert.False(pins.Remove("нет такой"));
    }
}

public class WinTapTests
{
    const int Win = WinTap.LeftWin, Right = WinTap.RightWin, S = WinTap.S, E = 0x45, L = 0x4C, W = 0x57, Shift = 0xA0;

    /// <summary>То же, что делает ловушка: S спрашивают раньше Windows, остальное — когда клавиша до неё дошла.</summary>
    static (string Wishes, string Eaten) Play(params (int Key, bool IsUp, uint Time)[] steps) => Play(_ => false, steps);

    /// <param name="isTaken">Забрала ли клавишу себе другая программа, раньше Windows.</param>
    static (string Wishes, string Eaten) Play(Func<int, bool> isTaken, params (int Key, bool IsUp, uint Time)[] steps)
    {
        var tap = new WinTap();
        var held = new HashSet<int>();
        List<string> wishes = [], eaten = [];
        foreach (var (key, isUp, time) in steps)
        {
            bool hasOthers = held.Contains(Shift);
            var (wish, isEaten) = key == S ? tap.TakeS(isUp, time, held.Contains(Win) || held.Contains(Right), hasOthers) : default;
            if (isEaten) eaten.Add($"{key:X}{(isUp ? '-' : '+')}");
            else if (!isTaken(key))
            {
                if (tap.Take(key, isUp, hasOthers) is var other && other != WinWish.None) wish = other;
                if (isUp) held.Remove(key);
                else held.Add(key);
            }
            if (wish != WinWish.None) wishes.Add($"{wish}");
        }
        return (string.Join(' ', wishes), string.Join(' ', eaten));
    }

    [Fact]
    public void Lone_Win_opens_Start() => Assert.Equal(("Start Start", ""), Play((Win, false, 0), (Win, true, 80), (Right, false, 900), (Right, true, 980)));

    [Fact]
    public void Held_Win_repeats_and_is_still_alone() => Assert.Equal(("Start", ""), Play((Win, false, 0), (Win, false, 500), (Win, false, 530), (Win, true, 560)));

    [Theory]
    [InlineData(E)]
    [InlineData(L)]
    [InlineData(0x09)]
    public void Other_combinations_pass_untouched(int key) => Assert.Equal(("", ""), Play((Win, false, 0), (key, false, 50), (key, true, 90), (Win, true, 120)));

    [Fact]
    public void Win_with_Ctrl_or_Shift_is_not_alone()
    {
        Assert.Equal(("", ""), Play((Shift, false, 0), (Win, false, 50), (Win, true, 90), (Shift, true, 200)));
        Assert.Equal(("", ""), Play((Win, false, 0), (Shift, false, 50), (Shift, true, 90), (Win, true, 200)));
    }

    /// <summary>Бежали в игре и нажали Win: Windows смотрит только на то, что было между нажатием и отпусканием.</summary>
    [Fact]
    public void Key_held_before_Win_does_not_matter_until_it_moves()
    {
        Assert.Equal(("Start", ""), Play((W, false, 0), (Win, false, 50), (Win, true, 130), (W, true, 300)));
        Assert.Equal(("", ""), Play((W, false, 0), (Win, false, 50), (W, true, 90), (Win, true, 130)));
    }

    /// <summary>До 31.12.2026 ловушка этого не знала, и открывалось меню Windows.</summary>
    [Theory]
    [InlineData(W)]
    [InlineData(Shift)]
    public void Held_Win_is_alone_again_once_it_repeats(int key) => Assert.Equal(("Start", ""), Play((key, false, 0), (Win, false, 50), (key, true, 90), (Win, false, 550), (Win, false, 580), (Win, true, 600)));

    [Fact]
    public void First_of_two_Win_keys_opens_Start() => Assert.Equal(("Start", ""), Play((Win, false, 0), (Right, false, 20), (Right, true, 60), (Win, true, 90)));

    [Fact]
    public void Key_taken_by_another_program_is_unknown_to_Windows()
    {
        Assert.Equal(("Start", ""), Play(key => key == E, (Win, false, 0), (E, false, 50), (E, true, 90), (Win, true, 120)));
        Assert.Equal(("", ""), Play(key => key == Win, (Win, false, 0), (Win, true, 80))); // нажатие ушло в виртуальную машину
    }

    [Fact]
    public void Release_without_a_press_opens_nothing() => Assert.Equal(("", ""), Play((Win, true, 0)));

    [Fact]
    public void Win_S_opens_search_once_and_hides_S() => Assert.Equal(("Search", "53+ 53+ 53-"), Play((Win, false, 0), (S, false, 60), (S, false, 560), (S, true, 600), (Win, true, 700)));

    [Fact]
    public void S_released_after_Win_is_hidden_too() => Assert.Equal(("Search", "53+ 53+ 53-"), Play((Win, false, 0), (S, false, 60), (Win, true, 100), (S, false, 560), (S, true, 600)));

    [Fact]
    public void S_still_held_after_a_combination_nobody_heard_is_not_typed()
    {
        var tap = new WinTap();
        tap.HideS(1000);
        Assert.Equal((WinWish.None, true), tap.TakeS(isUp: false, 1400, isWinDown: false, hasOthers: false));
        Assert.Equal((WinWish.None, true), tap.TakeS(isUp: true, 1430, isWinDown: false, hasOthers: false));
        Assert.Equal((WinWish.None, false), tap.TakeS(isUp: false, 1600, isWinDown: false, hasOthers: false)); // а это уже обычная буква
    }

    [Fact]
    public void Plain_S_and_Win_Shift_S_pass() => Assert.Equal(("", ""), Play((S, false, 0), (S, true, 40), (Win, false, 100), (Shift, false, 120), (S, false, 150), (S, true, 190), (Shift, true, 200), (Win, true, 250)));

    [Fact]
    public void Lost_release_does_not_spoil_the_next_press()
    {
        Assert.Equal(("Start", ""), Play((Win, false, 0), (L, false, 50), (Win, false, 60000), (Win, true, 60080)));
        Assert.Equal(("Search", "53+"), Play((Win, false, 0), (S, false, 60), (Win, true, 90), (S, false, 9000), (S, true, 9050))); // обычная «s» через девять секунд
    }

    [Fact]
    public void Clock_may_start_over() => Assert.Equal(("Search", "53+ 53-"), Play((Win, false, uint.MaxValue - 40), (S, false, uint.MaxValue - 20), (S, true, 60), (Win, true, 90)));
}

public class PinnedByFileTests
{
    const string Steam = @"C:\Program Files (x86)\Steam\steam.exe", ByPath = @"{7C5A40EF-A0FB-4BFC-874A-C0F2E0B9FA8E}\Steam\Steam.exe", Own = "Valve.Steam.Client";
    static readonly TaskbarPin s_link = new(ByPath, "Steam", $@"shell:AppsFolder\{ByPath}", Steam), s_window = new(Own, "Steam", Steam, Steam), s_edge = new("MSEdge", "Edge", @"shell:AppsFolder\MSEdge", @"C:\Edge\msedge.exe");

    static TaskbarPins Pins(params TaskbarPin[] items)
    {
        var pins = new TaskbarPins([], null);
        foreach (var pin in items) Assert.True(pins.Add(pin));
        return pins;
    }

    [Fact]
    public void Window_with_an_own_name_belongs_to_the_pinned_program()
    {
        var pins = Pins(s_link);
        Assert.Equal(ByPath, pins.Learn(Own, @"c:\program files (x86)\steam\STEAM.EXE", [Own]));
        Assert.Null(pins.Learn(Own, Steam, [Own])); // второй раз узнавать нечего
        Assert.Equal((Own, Own, null), (pins.ShownOf(ByPath), pins.ShownOf(Own), pins.ShownOf("MSEdge"))); // окошко запуска зовут по файлу, но значок у них общий
        var again = Assert.Single(new TaskbarPins(pins.Lines, null).Items);
        Assert.Equal((ByPath, Own, Own), (again.Id, again.Alias, again.Shown));
    }

    [Fact]
    public void Program_with_an_own_name_is_not_mixed_up_with_its_neighbours()
    {
        var pins = Pins(s_edge);
        Assert.Null(pins.Learn("MSEdge.App", s_edge.File, [])); // страница, установленная как программа, — тот же файл, но не сам Edge
        Assert.Null(pins.Learn("matplotlib", "", [])); // чем её запускать, окно не сказало
        Assert.Equal("MSEdge", Assert.Single(pins.Items).Shown);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Known_by_two_names_it_is_pinned_once(bool isLinkFirst)
    {
        var pins = Pins(isLinkFirst ? s_link : s_window);
        Assert.True(pins.Add(isLinkFirst ? s_window : s_link)); // узнали второе имя
        Assert.False(pins.Add(s_link));
        Assert.False(pins.Add(s_window));
        var its = Assert.Single(pins.Items);
        Assert.Equal((ByPath, Own), (its.Id, its.Shown));
        Assert.True(pins.Remove(isLinkFirst ? ByPath : Own));
        Assert.Empty(pins.Items);
    }

    [Fact]
    public void Shortcut_with_arguments_is_another_program()
    {
        const string cmd = @"C:\Windows\System32\cmd.exe";
        var pins = Pins(new TaskbarPin("Microsoft.AutoGenerated.{1}", "Node.js command prompt", "a.lnk")); // файл такому не записывают
        Assert.True(pins.Add(new(@"{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\cmd.exe", "Командная строка", "b", cmd)));
        Assert.Equal(2, pins.Items.Count);
    }

    [Fact]
    public void Unpinned_in_windows_it_leaves_here_under_either_name()
    {
        var pins = new TaskbarPins([], null);
        Assert.True(pins.Meet([s_edge, s_link]));
        pins.Learn(Own, Steam, []);
        Assert.True(pins.Meet([s_edge]));
        Assert.Equal("MSEdge", Assert.Single(pins.Items).Id);
        Assert.True(pins.Meet([s_edge, s_link])); // закрепили снова
        Assert.Equal(2, pins.Items.Count);
    }

    [Fact]
    public void Name_does_not_jump_between_two_open_windows()
    {
        var pins = Pins(s_link);
        pins.Learn(Own, Steam, [Own, "Valve.Steam.Other"]);
        Assert.Null(pins.Learn("Valve.Steam.Other", Steam, [Own, "Valve.Steam.Other"]));
        Assert.Equal(Own, pins.Learn("Valve.Steam.Other", Steam, ["Valve.Steam.Other"])); // а в новом выпуске программа могла назвать себя иначе
        Assert.Equal("Valve.Steam.Other", pins.ShownOf(ByPath));
    }

    [Fact]
    public void Pinned_again_by_its_window_it_still_leaves_with_windows()
    {
        var pins = new TaskbarPins([], null);
        pins.Meet([s_edge, s_link]);
        pins.Remove(ByPath);
        Assert.False(pins.Meet([s_edge, s_link])); // открепили здесь, и сама она не вернётся
        pins.Add(s_window);
        Assert.True(pins.Meet([s_edge, s_link])); // узнали второе имя
        Assert.Equal(2, pins.Items.Count);
        Assert.False(pins.Meet([s_edge, s_link]));
        Assert.True(pins.Meet([s_edge]));
        Assert.Equal("MSEdge", Assert.Single(pins.Items).Id);
    }

    [Fact]
    public void Another_name_in_windows_is_not_unpinning()
    {
        var pins = new TaskbarPins([], null);
        pins.Meet([s_link, s_edge]);
        Assert.True(pins.Meet([s_window, s_edge]));
        Assert.Equal([Own, "MSEdge"], pins.Items.Select(pin => pin.Shown)); // и место прежнее
        Assert.True(pins.Meet([s_edge]));
        Assert.Single(pins.Items);
    }

    [Theory]
    [InlineData(ByPath, true)]
    [InlineData(@"D:\Tools\x.exe", true)]
    [InlineData("MSEdge", false)]
    [InlineData("Microsoft.WindowsTerminal_8wekyb3d8bbwe!App", false)]
    [InlineData("Microsoft.AutoGenerated.{A49227EA-5AF0-D494-A3F1-0918A278ED71}", false)]
    public void Name_made_of_a_path_is_known(string id, bool isByPath) => Assert.Equal(isByPath, TaskbarPins.IsByPath(id));

    [Fact]
    public void Older_lines_without_a_file_are_still_read() => Assert.Equal("", Assert.Single(new TaskbarPins(["edge\tEdge\tshell:AppsFolder\\MSEdge"], null).Items).File);
}
