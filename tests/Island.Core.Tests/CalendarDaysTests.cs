using System.Text;
using Island.Core.Calendars;

namespace Island.Core.Tests;

/// <summary>События отдельных дней: в том числе прошедшие и в месяцах, до которых список ближайших не достаёт.</summary>
public class CalendarDaysTests : CalendarTests
{
    static readonly DateTime s_first = new(2026, 10, 26); // первая клетка ноября, а сейчас полдень 21 декабря

    static CalendarFile File(string lines, DateTime? now = null, string zone = Moscow) => Read(Encoding.UTF8.GetBytes(Wrap(lines)), now ?? Now, zone)!;

    /// <summary>Дни, на которые приходятся события: «10.12, 11.12».</summary>
    static string Days(CalendarFile file, int count = 100)
    {
        var events = file.Between(s_first, s_first.AddDays(count));
        return string.Join(", ", Enumerable.Range(0, count).Select(i => s_first.AddDays(i)).Where(day => events.Exists(item => CalendarFile.IsOn(item, day))).Select(day => $"{day:dd.MM}"));
    }

    [Theory]
    [InlineData("DTSTART:20261210T220000\nDTEND:20261211T060000", "10.12, 11.12")]
    [InlineData("DTSTART:20261210T220000\nDTEND:20261211T000000", "10.12")]
    [InlineData("DTSTART:20261210T235900\nDTEND:20261210T235900", "10.12")] // срок сдачи: напоминание ждёт до 00:04, но день один
    [InlineData("DTSTART:20261210T100000\nDTEND:20261212T180000", "10.12, 11.12, 12.12")]
    [InlineData("DTSTART:20261210T210000Z\nDTEND:20261210T220000Z", "11.12")] // в Москве уже полночь
    [InlineData("DTSTART;VALUE=DATE:20261230\nDTEND;VALUE=DATE:20270102", "30.12, 31.12, 01.01")]
    public void Event_marks_every_day_it_takes(string lines, string expected) => Assert.Equal(expected, Days(File(Event(lines))));

    const string Past = "DTSTART:20261207T100000\nDTEND:20261207T110000\nRRULE:FREQ=DAILY;UNTIL=20261211T100000";

    [Theory]
    [InlineData("", "07.12, 08.12, 09.12, 10.12, 11.12")]
    [InlineData("EXDATE:20261209T100000", "07.12, 08.12, 10.12, 11.12")]
    [InlineData("EXDATE:20261209T070000Z\nEXDATE;VALUE=DATE:20261210", "07.12, 08.12, 11.12")]
    [InlineData("RDATE:20261214T100000", "07.12, 08.12, 09.12, 10.12, 11.12, 14.12")]
    [InlineData("RDATE;VALUE=PERIOD:20261214T100000/P2D", "07.12, 08.12, 09.12, 10.12, 11.12, 14.12, 15.12, 16.12")]
    public void Finished_series_is_known_day_by_day(string lines, string expected) => Assert.Equal(expected, Days(File(Event($"{Past}\n{lines}"))));

    [Theory]
    [InlineData("DTSTART:20261215T150000", "07.12, 08.12, 10.12, 11.12, 15.12")]
    [InlineData("DTSTART:20261102T150000", "02.11, 07.12, 08.12, 10.12, 11.12")] // перенесли назад
    [InlineData("DTSTART:20260102T150000", "07.12, 08.12, 10.12, 11.12")]        // так далеко остров уже не помнит
    [InlineData("DTSTART:20261209T100000\nSTATUS:CANCELLED", "07.12, 08.12, 10.12, 11.12")]
    public void Moved_occurrence_leaves_its_past_day(string lines, string expected)
    {
        string series = Event(Past), moved = Event($"RECURRENCE-ID:20261209T100000\n{lines}");
        foreach (string text in (string[])[$"{series}\n{moved}", $"{moved}\n{series}"]) Assert.Equal(expected, Days(File(text)));
    }

    /// <summary>Месяц на экране — шесть недель. Без запаса по краям первые дни прошлого месяца и последние дни через год выглядели бы свободными.</summary>
    [Fact]
    public void Knows_every_day_shown_with_the_months_from_the_previous_to_the_same_a_year_later()
    {
        for (var month = new DateTime(2026, 1, 1); month.Year < 2032; month = month.AddMonths(1))
        {
            var file = File("", month.AddDays(20));
            foreach (var first in Enum.GetValues<DayOfWeek>())
            {
                Assert.True(file.Knows(MonthGrid.For(month.AddMonths(-1), first).First));
                Assert.True(file.Knows(MonthGrid.For(month.AddMonths(12), first).End.AddDays(-1)));
            }
        }
    }

    [Fact]
    public void Edges_do_not_depend_on_whether_the_event_repeats()
    {
        string single = string.Join('\n', Enumerable.Range(-10, 480).Select(i => Event($"DTSTART:{s_first.AddDays(i):yyyyMMdd}T100000\nDURATION:PT1H")));
        string daily = Event("DTSTART:20200101T100000\nDURATION:PT1H\nRRULE:FREQ=DAILY");
        Assert.Equal(Days(File(daily), 480), Days(File(single), 480));
    }

    [Fact]
    public void Crowded_month_is_complete_to_its_last_day()
    {
        string text = string.Join('\n', Enumerable.Range(0, 42 * 30).Select(i => Event($"DTSTART:{new DateTime(2026, 11, 30).AddMinutes(48 * i):yyyyMMdd'T'HHmmss}\nDURATION:PT30M")));
        var events = File(text).Between(new(2026, 11, 30), new(2027, 1, 11));
        Assert.Equal(42 * 30, events.Count);
        Assert.Equal(new DateTime(2027, 1, 10), events[^1].Start.Date);
    }

    [Fact]
    public void Days_follow_the_clock_of_the_computer_without_reading_again()
    {
        // Ночной созвон: в Москве 25-го, в Берлине ещё 24-го. День рождения и событие без пояса остаются на своих днях.
        string lines = string.Join('\n', Event("DTSTART:20261224T220000Z\nDTEND:20261224T223000Z"), Event("DTSTART;VALUE=DATE:20261228"), Event("DTSTART:20261230T233000\nDTEND:20261230T234500"),
            Event("DTSTART;TZID=Russian Standard Time:20261201T013000\nDTEND;TZID=Russian Standard Time:20261201T020000\nRRULE:FREQ=DAILY;COUNT=2"));
        var stream = new MemoryStream(Encoding.UTF8.GetBytes(Wrap(lines)));
        var local = TimeZoneInfo.FindSystemTimeZoneById(Moscow);
        var file = CalendarFile.Read(buffer => stream.Read(buffer), Now, utc => TimeZoneInfo.ConvertTimeFromUtc(utc, local))!;
        Assert.Equal("01.12, 02.12, 25.12, 28.12, 30.12", Days(file));
        foreach (string zone in (string[])[Berlin, NewYork])
        {
            local = TimeZoneInfo.FindSystemTimeZoneById(zone);
            Assert.Equal("30.11, 01.12, 24.12, 28.12, 30.12", Days(file));
        }
    }

    /// <summary>Список ближайших обновляется в фоне, а дни месяца считаются рядом, не дожидаясь его.</summary>
    [Fact]
    public void Several_threads_may_ask_at_once()
    {
        var file = File(string.Join('\n', NewYorkZone, Event("DTSTART;TZID=America/New_York:20250101T190000\nDURATION:PT8H\nRRULE:FREQ=WEEKLY;BYDAY=MO,WE,FR;COUNT=600\nEXDATE;TZID=America/New_York:20261209T190000"),
            Event("RECURRENCE-ID:20261212T000000Z\nDTSTART:20261212T100000Z\nDTEND:20261212T110000Z"), Event("DTSTART;TZID=W. Europe Standard Time:20260131T100000\nRRULE:FREQ=MONTHLY;BYDAY=-1FR")));
        var nearest = file.Events(Now);
        var months = Enumerable.Range(0, 12).Select(i => file.Between(s_first.AddDays(30 * i), s_first.AddDays(30 * i + 42))).ToArray();
        Parallel.For(0, 2000, i =>
        {
            Assert.Equal(months[i % 12], file.Between(s_first.AddDays(30 * (i % 12)), s_first.AddDays(30 * (i % 12) + 42)));
            if (i % 10 == 0) Assert.Equal(nearest, file.Events(Now));
        });
    }
}
