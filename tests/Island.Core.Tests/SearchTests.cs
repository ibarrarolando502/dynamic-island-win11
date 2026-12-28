using Island.Core.Dock;

namespace Island.Core.Tests;

public class SearchTests
{
    static string Order(string text, params string[] names) => string.Join('|', names.Select(name => (name, score: new SearchQuery(text).Score(name))).Where(its => its.score > 0).OrderByDescending(its => its.score).Select(its => its.name));

    [Theory]
    [InlineData("paint", "Paint|Paint 3D|Corel Painter")]
    [InlineData("pai", "Paint|Paint 3D|Corel Painter")]
    [InlineData("3d", "Paint 3D")]
    [InlineData("ainte", "Corel Painter")]
    public void Name_that_starts_with_it_goes_first(string text, string expected) => Assert.Equal(expected, Order(text, "Corel Painter", "Notepad", "Paint 3D", "Paint"));

    [Theory]
    [InlineData("shell", "Windows PowerShell")]
    [InlineData("vs", "Visual Studio Code")]
    [InlineData("vsc", "Visual Studio Code")]
    [InlineData("code studio", "Visual Studio Code")]
    [InlineData("c++", "Visual C++ 2015")]
    [InlineData("2015", "Visual C++ 2015")]
    [InlineData("елка", "Ёлка.png")]
    public void Finds(string text, string name) => Assert.True(new SearchQuery(text).Score(name) > 0);

    [Theory]
    [InlineData("in", "Paint")] // две буквы в середине слова — это ещё не совпадение
    [InlineData("paint zzz", "Paint")]
    [InlineData("vs", "Visual C++")]
    [InlineData("  ", "Paint")]
    [InlineData("", "Paint")]
    public void Does_not_find(string text, string name) => Assert.Equal(0, new SearchQuery(text).Score(name));

    [Theory]
    [InlineData("зфште", "Paint")]
    [InlineData("gfhfvtnhs", "Параметры")]
    [InlineData("ЗФШТЕ", "Paint")]
    [InlineData("lbcgtnxth", "Диспетчер задач")]
    public void Wrong_layout_is_understood(string text, string name) => Assert.True(new SearchQuery(text).Score(name) > 0);

    [Fact]
    public void Exact_words_win_over_a_guess() => Assert.True(new SearchQuery("paint").Score("Paint") > new SearchQuery("зфште").Score("Paint"));

    [Fact]
    public void Hidden_words_and_file_names_help_but_the_name_is_stronger()
    {
        var query = new SearchQuery("яркость");
        int byName = query.Score("Яркость экрана"), byWord = query.Score("Дисплей", hidden: "экран яркость монитор");
        Assert.True(byName > byWord && byWord > 0);
        Assert.True(new SearchQuery("mspaint").Score("Paint", file: "mspaint") > 0);
        Assert.Equal(0, new SearchQuery("mspaint").Score("Paint"));
    }

    [Theory]
    [InlineData("ghbdtn", "привет")]
    [InlineData("руддщ", "hello")]
    [InlineData("123", "123")]
    [InlineData("Ghbdtn, vbh", "Приветб мир")]
    public void Layouts_swap(string text, string swapped) => Assert.Equal(swapped, Layouts.Swap(text));

    static readonly DateTime s_now = new(2026, 12, 28, 12, 0, 0);
    static Found File(string name, FoundKind kind = FoundKind.Document, int days = 400) => new(kind, name, @"C:\" + name, @"C:\" + name, At: s_now.AddDays(-days));

    [Fact]
    public void Everything_together_keeps_room_for_programs_and_a_few_files()
    {
        var files = Enumerable.Range(0, 20).Select(i => (File($"paint {i}.txt"), 700));
        var all = SearchList.Arrange([.. files, (new(FoundKind.App, "Paint", "app:paint"), 990), (new(FoundKind.App, "Paint", "APP:PAINT"), 990)], SearchSection.All, s_now);
        Assert.Equal(("Paint", 7), (all[0].Name, all.Count)); // одно и то же дважды не показывают
        Assert.Equal(20, SearchList.Arrange(files, SearchSection.Documents, s_now).Count);
        Assert.Empty(SearchList.Arrange(files, SearchSection.Folders, s_now));
    }

    [Fact]
    public void Of_equal_ones_the_recent_goes_first()
    {
        var all = SearchList.Arrange([(File("отчёт 1.docx"), 700), (File("отчёт 2.docx", days: 0), 700)], SearchSection.All, s_now);
        Assert.Equal("отчёт 2.docx", all[0].Name);
    }

    [Fact]
    public void Sections_take_their_own()
    {
        Assert.True(File("a", FoundKind.Video).IsIn(SearchSection.Documents));
        Assert.True(File("a", FoundKind.Picture).IsIn(SearchSection.Pictures));
        Assert.False(File("a", FoundKind.Picture).IsIn(SearchSection.Documents));
        Assert.False(new Found(FoundKind.Web, "a", "a").IsFile);
    }

    [Fact]
    public void History_remembers_what_was_opened_and_survives_a_restart()
    {
        var history = new SearchHistory([]);
        history.Add(new(FoundKind.App, "Paint", "app:paint", "C:\\paint.exe", CanElevate: true), s_now.AddHours(-3));
        history.Add(File("a\tb.txt"), s_now.AddHours(-2));
        history.Add(new(FoundKind.App, "Paint", "APP:PAINT"), s_now.AddHours(-1));
        var again = new SearchHistory([.. history.Lines, "мусор", "App\tбез остального"]).With([new(FoundKind.App, "Edge", "app:edge", At: s_now.AddMinutes(-90)), new(FoundKind.App, "Paint", "app:paint", At: s_now.AddDays(-9))]);
        Assert.Equal("Paint|Edge|a b.txt", string.Join('|', again.Select(its => its.Name)));
        Assert.Equal(s_now.AddHours(-1), again[0].At);
        history.Remove(new(FoundKind.App, "paint", @"C:\Start\Paint.lnk")); // та же программа, хоть и открыта иначе
        Assert.Single(history.Lines);
    }

    [Fact]
    public void History_does_not_grow_forever()
    {
        var history = new SearchHistory([]);
        for (int i = 0; i < 100; i++) history.Add(File($"{i}"), s_now.AddMinutes(i));
        Assert.Equal(30, history.Lines.Length);
        Assert.Equal(11, history.With([]).Count);
        Assert.Equal("99", history.With([])[0].Name);
    }

    [Fact]
    public void Exact_file_name_beats_a_word_of_another_name()
    {
        var query = new SearchQuery("cmd");
        Assert.True(query.Score("Командная строка", "", "cmd") > query.Score("Git CMD", "", "git-cmd"));
        Assert.True(query.Score("cmd") > query.Score("Командная строка", "", "cmd"));
    }

    [Fact]
    public void Time_of_opening_is_told_in_words()
    {
        var now = new DateTime(2026, 12, 28, 14, 5, 0);
        Assert.Equal("только что|5 мин назад|3 ч назад|вчера|3 дня назад|12 дек|30 дек 2025|29 дек", string.Join('|', new[] { now.AddSeconds(-20), now.AddMinutes(-5), now.AddHours(-3), now.AddHours(-15), now.AddDays(-3), now.AddDays(-16), new(2025, 12, 30), now.AddDays(1) }.Select(at => AgoText.Of(at, now))));
        Assert.Equal("сегодня, 09:07|вчера, 23:00|1 мая, 08:30|1 мая 2024, 08:30", string.Join('|', new[] { now.Date.AddHours(9).AddMinutes(7), now.Date.AddHours(-1), new(2026, 5, 1, 8, 30, 0), new DateTime(2024, 5, 1, 8, 30, 0) }.Select(at => AgoText.Exact(at, now))));
    }

    [Theory]
    [InlineData(@"C:\Users\Me\Desktop\a.txt", "Рабочий стол")]
    [InlineData(@"C:\Users\Me\Documents\Работа\a.txt", "Документы › Работа")]
    [InlineData(@"C:\Users\Me\Downloads\a\b\c\d.txt", "Загрузки › … › c")]
    [InlineData(@"C:\Users\Me\a.txt", "Папка пользователя")]
    [InlineData(@"C:\Users\Meg\a.txt", "C: › Users › Meg")]
    [InlineData(@"D:\a.txt", "D:")]
    [InlineData(@"D:\Игры\Сохранения\2026\осень\a.sav", "D: › … › осень")]
    [InlineData(@"\\server\share\a.txt", "server › share")]
    public void Place_is_told_by_folders(string path, string place) => Assert.Equal(place, PlaceText.Of(path, @"C:\Users\Me"));

    [Theory]
    [InlineData(0, "1 КБ")]
    [InlineData(900, "1 КБ")]
    [InlineData(48_000, "47 КБ")]
    [InlineData(1_300_000, "1,2 МБ")]
    [InlineData(5_400_000_000, "5,0 ГБ")]
    public void Size_is_short(long bytes, string text) => Assert.Equal(text, UnitText.Bytes(bytes));

    [Fact]
    public void A_program_is_listed_once_however_it_is_opened()
    {
        var history = new SearchHistory([]);
        history.Add(new(FoundKind.App, "Google Chrome", @"C:\Start\Chrome.lnk"), s_now.AddDays(-1));
        history.Add(new(FoundKind.App, "Google Chrome", @"shell:AppsFolder\Chrome"), s_now);
        Assert.Single(history.Lines);
        Assert.Equal("Google Chrome|Paint", string.Join('|', history.With([new(FoundKind.App, "Google Chrome", @"C:\Start\Chrome.lnk", At: s_now.AddHours(-5)), new(FoundKind.App, "Paint", @"C:\Start\Paint.lnk", At: s_now.AddHours(-6))]).Select(its => its.Name)));
    }

    [Theory]
    [InlineData(@"C:\Users\Me\Desktop\a.txt", "Рабочий стол")]
    [InlineData(@"C:\Users\Me\Documents\Работа\a.txt", "Работа")]
    [InlineData(@"C:\Users\Me\a.txt", "Me")]
    [InlineData(@"D:\Desktop\a.txt", "Desktop")]
    [InlineData(@"D:\a.txt", "D:")]
    public void Nearest_folder_is_named(string path, string name) => Assert.Equal(name, PlaceText.Nearest(path, @"C:\Users\Me"));

    [Theory]
    [InlineData("хром", "Google Chrome")]
    [InlineData("гугл хром", "Google Chrome")]
    [InlineData("стим", "Steam")]
    [InlineData("дискорд", "Discord")]
    [InlineData("телеграм", "Telegram Desktop")]
    [InlineData("телег", "Telegram")]
    [InlineData("дискорт", "Discord")]
    [InlineData("центр", "MSI Center")]
    [InlineData("питон", "Python 3.14")]
    [InlineData("пайтон", "Python 3.14")]
    [InlineData("клод", "Claude")]
    [InlineData("курсор", "Cursor")]
    [InlineData("эксплорер", "Explorer")]
    [InlineData("нотпад", "Notepad")]
    [InlineData("ютуб", "YouTube")]
    [InlineData("нода", "Node.js")]
    [InlineData("макс", "MAX")]
    [InlineData("мси афтербернер", "MSI Afterburner")]
    [InlineData("хп смарт", "HP Smart")]
    [InlineData("ворд", "Word")]
    [InlineData("эксель", "Excel")]
    [InlineData("фотошоп", "Adobe Photoshop 2026")]
    [InlineData("ватсап", "WhatsApp")]
    [InlineData("вацап", "WhatsApp")]
    [InlineData("вайбер", "Viber")]
    [InlineData("скайп", "Skype")]
    [InlineData("спотифай", "Spotify")]
    [InlineData("файрфокс", "Firefox")]
    [InlineData("опера", "Opera")]
    [InlineData("эдж", "Microsoft Edge")]
    [InlineData("майнкрафт", "Minecraft Launcher")]
    [InlineData("роблокс", "Roblox Player")]
    [InlineData("эпик геймс", "Epic Games Launcher")]
    [InlineData("визуал студио", "Visual Studio 2026")]
    [InlineData("блендер", "Blender 5.1")]
    [InlineData("нвидиа", "NVIDIA App")]
    [InlineData("аутлук", "Outlook")]
    [InlineData("паинт", "Paint")]
    [InlineData("зум", "Zoom")]
    [InlineData("гит", "Git GUI")]
    [InlineData("дота", "Dota 2")]
    [InlineData("винрар", "WinRAR")]
    [InlineData("гитхаб", "GitHub Desktop")]
    [InlineData("логитек", "Logitech G HUB")]
    [InlineData("kalkulyator", "Калькулятор")]
    [InlineData("bloknot", "Блокнот")]
    public void Programs_are_found_by_sound(string typed, string name) => Assert.True(new SearchQuery(typed).ScoreBySound(name) > 0);

    [Theory]
    [InlineData("опера", "Epic Games Launcher")]
    [InlineData("стол", "Steam")]
    [InlineData("да", "Dota 2")]
    [InlineData("файл", "Firefox")]
    [InlineData("корзина", "Chrome")]
    [InlineData("звук", "Zoom")]
    [InlineData("обои", "OBS Studio")]
    [InlineData("стул", "SteelSeries GG")]
    [InlineData("сталь", "SteelSeries GG")]
    [InlineData("понт", "Paint")]
    [InlineData("пинта", "Paint")]
    [InlineData("канат", "NVIDIA Control Panel")]
    [InlineData("масса", "MSI Center")]
    [InlineData("ваза", "Developer PowerShell for VS 2022")]
    [InlineData("вино", "WinSCP")]
    [InlineData("колода", "Claude")]
    [InlineData("парус", "Parsec")]
    [InlineData("нога", "chiaki-ng")]
    [InlineData("питание", "Python 3.14")]
    [InlineData("тема", "Time Launcher")]
    [InlineData("копейка", "CapCut")]
    [InlineData("чек", "Check For Updates")]
    [InlineData("chrome", "Google Chrome Canary")]
    public void Sound_does_not_match_everything(string typed, string name) => Assert.InRange(new SearchQuery(typed).ScoreBySound(name), 0, typed == "chrome" ? 1000 : 0);

    [Fact]
    public void Sound_is_weaker_than_letters() => Assert.True(new SearchQuery("ворд").ScoreBySound("Word") < new SearchQuery("ворд").Score("Вордпад"));

    [Fact]
    public void Russian_word_with_a_letter_that_is_a_sign_in_the_other_layout_is_russian()
    {
        Assert.Empty(new SearchQuery("эдж").Swapped);
        Assert.Equal(0, new SearchQuery("эдж").Score("Little Big Mouse"));
        Assert.Equal(["paint"], new SearchQuery("зфште").Swapped);
        Assert.Equal(["блокнот"], new SearchQuery(",kjryjn").Swapped);
        Assert.Equal(["report", "pdf"], new SearchQuery("кузщкеюзва").Swapped);
        Assert.Empty(new SearchQuery("июнь").Swapped);
        Assert.Equal(0, new SearchQuery(string.Join(' ', Enumerable.Repeat("слово", 5000))).ScoreBySound("Google Chrome"));
    }

    [Fact]
    public void Program_whose_first_words_are_typed_beats_a_same_named_folder() =>
        Assert.True(new SearchQuery("minecraft").Score("Minecraft Launcher") + 80 > new SearchQuery("minecraft").Score("minecraft") - 90 + 45);

    [Fact]
    public void Idle_words_are_left_out()
    {
        Assert.Equal(["обои"], new SearchQuery("как поменять обои").Bare!.Words);
        Assert.Equal(["телеграм"], new SearchQuery("телеграм десктоп").Bare!.Words);
        Assert.Equal(["браузер"], new SearchQuery("открыть браузер").Bare!.Words);
        Assert.Equal(["настройки"], new SearchQuery("открыть настройки").Bare!.Words);
        Assert.Equal(["хром"], new SearchQuery("открыть браузер хром").Bare!.Words);
        Assert.Null(new SearchQuery("настройки").Bare);
        Assert.Null(new SearchQuery("мой").Bare);
        Assert.Null(new SearchQuery("панель управления").Bare);
    }

    [Fact]
    public void Glued_words_and_snap_ins()
    {
        Assert.True(new SearchQuery("nodejs").Score("Node.js") > 600);
        Assert.True(new SearchQuery("gpuz").Score("TechPowerUp GPU-Z") > 600);
        Assert.True(new SearchQuery("services.msc").Score("Службы", "", "services") >= 850);
        Assert.Equal(0, new SearchQuery("чат").Score("Управление печатью"));
        Assert.Equal(0, new SearchQuery("мина").Score("Терминал"));
        Assert.True(new SearchQuery("ghub").Score("LGHUB") > 0);
    }

    [Theory]
    [InlineData("калкулятор", "Калькулятор", true)]
    [InlineData("калькулятр", "Калькулятор", true)]
    [InlineData("блакнот", "Блокнот", true)]
    [InlineData("реестор", "Редактор реестра", true)]
    [InlineData("steem", "Steam", true)]
    [InlineData("discrod", "Discord", true)]
    [InlineData("блокнотт", "Блокнот", true)]
    [InlineData("панель", "Танки", false)]
    [InlineData("стол", "Стул", false)]
    [InlineData("отчет", "Счет", false)]
    [InlineData("логин", "Логитек", false)]
    [InlineData("перец", "Переход", false)]
    public void One_wrong_letter_is_forgiven(string typed, string name, bool isFound) => Assert.Equal(isFound, new SearchQuery(typed).ScoreByTypo(name) > 0);

    [Fact]
    public void The_same_thing_stays_where_its_best_score_puts_it()
    {
        Found disk = new(FoundKind.Folder, "Диск D", @"D:\", @"D:\"), app = new(FoundKind.App, "Discord", "app:discord");
        Assert.Equal("Диск D|Discord", string.Join('|', SearchList.Arrange([(disk, 857), (app, 877), (disk with { Name = "Диск D" }, 1900)], SearchSection.All, s_now).Select(its => its.Name)));
    }

    [Fact]
    public void Doubled_letter_is_not_initials()
    {
        Assert.Equal(0, new SearchQuery("pp").Score("Paint"));
        Assert.True(new SearchQuery("vsc").Score("Visual Studio Code") > 600);
    }

    [Fact]
    public void Program_named_by_sound_beats_the_start_of_a_nickname() => Assert.True(new SearchQuery("опера").ScoreBySound("Opera Browser") + 80 > new SearchQuery("опера").Score("оперативная память") - 40 + 40);

    static DockApp Program(string name, int windows, string launch = "") => new(new(name, name, launch.Length > 0 ? launch : "app:" + name, null), false, [.. Enumerable.Range(1, windows).Select(i => new AppWindow(100 * name[0] + i, name))]);
    static string Names(IEnumerable<Found> items) => string.Join('|', items.Select(its => its.Name));

    static readonly Func<nint, bool> s_gone = _ => false;

    [Fact]
    public void Closed_programs_become_recent_and_running_ones_do_not()
    {
        var used = new UsedPrograms([]);
        Assert.False(used.Look([Program("Chrome", 2), Program("Paint", 1), Program("Steam", 0)], s_now, s_gone));
        Assert.Empty(used.Closed);
        Assert.False(used.Look([Program("Chrome", 1), Program("Paint", 1), Program("Steam", 0)], s_now, s_gone)); // закрыли одно окно из двух
        Assert.True(used.Look([Program("Chrome", 1), Program("Paint", 0)], s_now.AddMinutes(1), s_gone));
        Assert.Equal("Paint", Names(used.Closed));
        Assert.True(used.Look([], s_now.AddMinutes(2), s_gone));
        Assert.Equal("Chrome|Paint", Names(used.Closed.OrderByDescending(its => its.At)));
        Assert.False(used.Look([Program("Paint", 1)], s_now.AddMinutes(3), s_gone)); // открыли снова: теперь она на панели
        Assert.Equal("Chrome", Names(used.Closed));
        Assert.Equal("Chrome|Paint", Names(new UsedPrograms(used.Lines).Closed));
    }

    [Fact]
    public void Windows_of_another_desktop_are_not_closed()
    {
        var used = new UsedPrograms([]);
        used.Look([Program("Chrome", 1)], s_now, s_gone);
        Assert.False(used.Look([], s_now.AddMinutes(1), _ => true)); // ушли на другой рабочий стол
        Assert.Empty(used.Closed);
        Assert.True(used.Look([], s_now.AddMinutes(2), s_gone)); // а вот теперь закрыли
        Assert.Equal("Chrome", Names(used.Closed));
    }

    [Fact]
    public void Program_that_was_recognised_later_is_not_closed()
    {
        var used = new UsedPrograms([]);
        AppWindow window = new(77, "Новая вкладка");
        used.Look([new(new(@"C:\chrome.exe", "chrome", @"C:\chrome.exe", null), false, [window])], s_now, _ => true);
        Assert.False(used.Look([new(new("Chrome", "Google Chrome", "app:chrome", null), false, [window])], s_now.AddSeconds(2), _ => true));
        used.Look([], s_now.AddMinutes(1), s_gone);
        Assert.Equal("Google Chrome", Names(used.Closed));
    }

    [Fact]
    public void Installers_are_not_remembered_and_running_programs_are_on_leaving()
    {
        var used = new UsedPrograms([]);
        used.Look([Program("Setup", 1, @"C:\Users\Me\AppData\Local\Temp\is-1\setup.exe") with { Windows = [new(9, "Setup")] }, Program("Chrome", 1)], s_now, s_gone);
        Assert.True(used.Leave(s_now));
        Assert.Equal("Chrome", Names(new UsedPrograms(used.Lines).Closed));
    }

    [Fact]
    public void What_windows_knows_fills_the_list_but_does_not_replace_ours()
    {
        var used = new UsedPrograms([]);
        used.Look([Program("Paint", 1)], s_now, s_gone);
        used.Look([], s_now, s_gone);
        used.Fill([new(FoundKind.App, "Paint", "x", At: s_now.AddDays(-3)), new(FoundKind.App, "Steam", "y", At: s_now.AddDays(-1)), new(FoundKind.App, "Без времени", "z")]);
        Assert.Equal("Paint|Steam", Names(new SearchHistory([]).With(used.Closed)));
        Assert.Equal(s_now, used.Closed.First(its => its.Name == "Paint").At);
    }

    [Fact]
    public void Closing_a_program_does_not_forget_what_was_known_about_it()
    {
        var history = new SearchHistory([]);
        history.Add(new(FoundKind.App, "Терминал", @"shell:AppsFolder\Terminal", @"C:\wt.exe", CanElevate: true), s_now.AddHours(-2));
        var its = Assert.Single(history.With([new(FoundKind.App, "Терминал", @"C:\Start\Terminal.lnk", At: s_now)]));
        Assert.Equal((s_now, true, @"C:\wt.exe"), (its.At, its.CanElevate, its.Path));
        history.Add(new(FoundKind.App, "Терминал", @"C:\Start\Terminal.lnk"), s_now);
        Assert.True(history.Items[0].CanElevate);
        Assert.Equal(@"C:\Start\Terminal.lnk", history.Items[0].Launch); // открывать нужно тем, чем открывали последним
    }
}
