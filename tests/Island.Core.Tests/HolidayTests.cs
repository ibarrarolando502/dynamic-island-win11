using System.Text;
using Island.Core.Holidays;

namespace Island.Core.Tests;

public class HolidayTests
{
    static readonly DateTime s_now = new(2026, 12, 25, 13, 30, 0);

    static HolidayBook? Parse(string text, string country = "IT")
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text.ReplaceLineEndings("\r\n")));
        return HolidayBook.Parse(buffer => stream.Read(buffer), country, s_now);
    }

    static string Event(string day, string name, string about = "Public holiday", string? end = null) =>
        $"BEGIN:VEVENT\nDTSTART;VALUE=DATE:{day}\n{(end is null ? "" : $"DTEND;VALUE=DATE:{end}\n")}DESCRIPTION:{about}\nSUMMARY:{name}\nEND:VEVENT\n";

    static HolidayBook Book(params string[] events) => Parse($"BEGIN:VCALENDAR\nX-WR-CALNAME:Праздники\n{string.Concat(events)}END:VCALENDAR\n")!;

    static Holiday Only(string name, string about = "Public holiday", string country = "IT") =>
        Assert.Single(Parse($"BEGIN:VCALENDAR\n{Event("20270101", name, about)}END:VCALENDAR\n", country)!.Items);

    [Theory]
    [InlineData("New Year's Day", "Новый год")]
    [InlineData("Presidents’ Day", "День президентов")]                        // апостроф бывает и типографский
    [InlineData("Christmas Day observed", "Рождество (перенос выходного)")]
    [InlineData("Day off for Christmas Day", "Рождество (перенос выходного)")]
    [InlineData("Independence Day (substitute)", "День независимости (перенос выходного)")]
    [InlineData("Eid al-Fitr Holiday (tentative)", "Рамадан-байрам (выходной)")]
    [InlineData("Eid al-Fitr (tentative)", "Рамадан-байрам")]
    [InlineData("Summer Bank Holiday (regional holiday)", "Летний банковский выходной")] // а не «Summer Bank» и «выходной»
    [InlineData("Новый Год", "Новый год")]                                       // так его пишет сам календарь
    [InlineData("Pождество", "Рождество")]                                       // с латинской «P»
    [InlineData("День России перенесенный выходной день", "День России (перенос выходного)")]
    [InlineData("наурыз мейрамы", "Наурыз мейрамы")]
    [InlineData("Vodoun Festival", "Vodoun Festival")]                           // незнакомое остаётся как есть
    public void Names_are_russian(string name, string expected) => Assert.Equal(expected, Only(name).Name);

    [Fact]
    public void Knows_which_days_are_not_for_everyone()
    {
        Assert.Equal(HolidayKind.National, Only("Christmas Day").Kind);
        Assert.Equal(HolidayKind.Regional, Only("Epiphany (regional holiday)", "Public holiday in Bavaria\\, Saxony-Anhalt").Kind);
        Assert.Equal(HolidayKind.Regional, Only("Labour Day (Victoria)", "Public holiday in Victoria").Kind);
        Assert.Equal(HolidayKind.Short, Only("New Year's Eve (half-day)", "Public holiday\\nThis is a half-day holiday.").Kind);
        var moon = Only("Курбан айт (предположительно)", "Государственный праздник\\nДата плавающая и может измениться.");
        Assert.Equal(HolidayKind.Tentative, moon.Kind);
        Assert.True(moon.IsDayOff);
        Assert.False(Only("Epiphany (regional holiday)").IsDayOff);
        Assert.False(Only("Christmas Eve (half-day)").IsDayOff);
        Assert.Contains("может измениться", moon.Note);
    }

    /// <summary>В Канаде и Швейцарии выходные объявляют края, и календарь зовёт местным даже Рождество.</summary>
    [Fact]
    public void Everybody_rests_on_Christmas_in_federations()
    {
        Assert.True(Only("Christmas Day (regional holiday)", "Public holiday in Manitoba\\, Yukon", "CA").IsDayOff);
        Assert.True(Only("Good Friday (regional holiday)", "Public holiday in Zürich", "CH").IsDayOff);
        Assert.False(Only("Easter Monday (regional holiday)", "Public holiday in Yukon", "CA").IsDayOff);
        Assert.False(Only("Christmas Day (regional holiday)", "Public holiday in Bavaria", "DE").IsDayOff);
    }

    [Fact]
    public void Finds_holidays_by_day()
    {
        var book = Book(Event("20280101", "New Year's Day"), Event("20261225", "Christmas Day", end: "20261226"), Event("20261226", "St. Stephen's Day"), Event("20261226", "Republic Day"), Event("20270101", "New Year's Day"));
        Assert.Equal("Рождество", Assert.Single(book.On(new DateTime(2026, 12, 25, 18, 0, 0)).ToArray()).Name);
        Assert.Equal(2, book.On(new(2026, 12, 26)).Length);
        Assert.True(book.On(new(2026, 12, 27)).IsEmpty);
        Assert.True(book.On(new(2020, 1, 1)).IsEmpty);
        Assert.True(book.On(new(2030, 1, 1)).IsEmpty);
        // Год сменился, а праздники нового уже здесь.
        Assert.False(book.On(new(2027, 1, 1)).IsEmpty);
        Assert.Equal(2028, book.LastYear);
    }

    [Fact]
    public void Finds_the_next_day_off()
    {
        var book = Book(Event("20261224", "Christmas Eve (half-day)"), Event("20261225", "Christmas Day"), Event("20270106", "Epiphany (regional holiday)"), Event("20270425", "Liberation Day"));
        Assert.Equal(new(2026, 12, 25), book.After(new(2026, 12, 20), 21)!.Day); // сокращённый день не выходной
        Assert.Null(book.After(new(2026, 12, 25, 9, 0, 0), 21));                 // сегодняшний уже идёт, а местный не для всех
        Assert.Equal(new(2027, 4, 25), book.After(new(2027, 4, 24, 23, 59, 0), 1)!.Day);
        Assert.Null(book.After(new(2027, 4, 25), 3000));
    }

    [Fact]
    public void Long_holidays_take_every_day()
    {
        var book = Book(Event("20270206", "Chinese New Year", end: "20270209"), Event("20270206", "Chinese New Year"));
        Assert.Equal([new(2027, 2, 6), new(2027, 2, 7), new(2027, 2, 8)], book.Items.Select(item => item.Day));
    }

    [Theory]
    [InlineData("")]
    [InlineData("<!DOCTYPE html><html>")]
    [InlineData("BEGIN:VCALENDAR\nEND:VCALENDAR\n")]                                   // пустой
    [InlineData("BEGIN:VCALENDAR\nBEGIN:VEVENT\nDTSTART;VALUE=DATE:20270101\nSUMMARY:New Year's Day\nEND:VEVENT\n")] // оборвался: часть праздников хуже, чем прежние все
    public void Broken_answers_are_ignored(string text) => Assert.Null(Parse(text));

    [Fact]
    public void Survives_the_disk()
    {
        var book = Book(Event("20261225", "Christmas Day"), Event("20261224", "Christmas Eve (half-day)"), Event("20270310", "Eid al-Fitr (tentative)"));
        var read = HolidayBook.Read(book.Write())!;
        Assert.Equal(book.Items, read.Items);
        Assert.Equal(("IT", s_now), (read.Country, read.Fetched));
    }

    [Theory]
    [InlineData("")]
    [InlineData("holidays 1\tIT\t2026-12-25 13:30\n")]
    [InlineData("holidays 0\tIT\t2026-12-25 13:30\n20270101\t0\tНовый год\n")]
    [InlineData("holidays 1\tIT\tвчера\n20270101\t0\tНовый год\n")]
    [InlineData("holidays 1\tIT\t2026-12-25 13:30\n20270101\t0\tНовый год\n202704")]
    [InlineData("holidays 1\tIT\t2026-12-25 13:30\n20271301\t0\tНовый год\n")]
    public void Broken_files_are_loaded_again(string text) => Assert.Null(HolidayBook.Read(text));

    [Fact]
    public void Gets_stale()
    {
        HolidayBook Fetched(DateTime at, int year) => new("IT", at, [new(new(year, 12, 25), "Рождество", HolidayKind.National)]);
        Assert.False(Fetched(s_now.AddDays(-29), 2030).IsStale(s_now));
        Assert.True(Fetched(s_now.AddDays(-31), 2030).IsStale(s_now));
        Assert.True(Fetched(s_now.AddDays(5), 2030).IsStale(s_now)); // часы стояли неверно
        // Следующий год ещё неизвестен: спрашиваем каждый день, но не чаще.
        Assert.True(Fetched(s_now.AddDays(-2), 2026).IsStale(s_now));
        Assert.False(Fetched(s_now.AddHours(-2), 2026).IsStale(s_now));
    }

    [Fact]
    public void Knows_countries()
    {
        Assert.True(HolidayCountries.All.Length > 220);
        Assert.Equal(HolidayCountries.All.Length, HolidayCountries.All.Distinct().Count());
        foreach (string country in (string[])["IT", "RU", "US", "KZ"]) Assert.True(HolidayCountries.IsKnown(country));
        foreach (string country in (string[])["", "it", "001", "ZZ", "D A", "E "]) Assert.False(HolidayCountries.IsKnown(country));
        Assert.Contains("/ru.italian.official%23holiday%40group", HolidayCountries.LinkFor("IT").AbsoluteUri);
        Assert.Contains("/ru.kz.official%23holiday%40group", HolidayCountries.LinkFor("KZ").AbsoluteUri);
    }
}
