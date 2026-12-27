using System.Text;
using Island.Core.Calendars;

namespace Island.Core.Tests;

public class CalendarFileTests : CalendarTests
{
    // ---- Строки файла ----

    [Theory]
    [InlineData("SUMMARY:Встреча с Анной", "Встреча с Анной")]
    [InlineData("SUMMARY:Встреча\r\n  с Анной", "Встреча с Анной")]
    [InlineData("SUMMARY:Встреча\r\n\t с Анной", "Встреча с Анной")]
    [InlineData("SUM\r\n MARY:Встре\r\n ч\r\n а", "Встреча")]
    [InlineData("summary:Встреча", "Встреча")]
    [InlineData("SUMMARY;LANGUAGE=ru-RU:Встреча", "Встреча")]
    [InlineData("SUMMARY;ALTREP=\"http://a.b/;x:y\";X=1:Встреча: 12:30; зал", "Встреча: 12:30; зал")]
    [InlineData("SUMMARY:Чай\\, кофе\\; \\\\о\\/ \\\"да\\\"", "Чай, кофе; \\о/ \"да\"")]
    [InlineData("SUMMARY:Первая\\nВторая\\N\\n Третья \\n", "Первая, Вторая, Третья")]
    [InlineData("SUMMARY:  Встреча  ", "Встреча")]
    [InlineData("SUMMARY:Встреча\\", "Встреча\\")]
    [InlineData("SUMMARY:🎄 Ёлка", "🎄 Ёлка")]
    [InlineData("SUMMARY:", "Без названия")]
    [InlineData("SUMMARY: \\n ", "Без названия")]
    [InlineData("SUMMARY", "Без названия")]
    [InlineData("SUMMARY;LANGUAGE=\"ru:Встреча", "Без названия")] // кавычка не закрыта
    [InlineData("X-SUMMARY:Не то", "Без названия")]
    public void Reads_text(string line, string expected)
    {
        string text = $"BEGIN:VEVENT\nDTSTART:20261224T100000\n{line}\nEND:VEVENT";
        Assert.Equal(expected, Assert.Single(Events(text)).Title);
    }

    [Fact]
    public void Joins_a_letter_cut_in_two_by_the_line_fold()
    {
        byte[] file = Encoding.UTF8.GetBytes(Wrap("BEGIN:VEVENT\nDTSTART:20261224T100000\nSUMMARY:Щука 🎄\nEND:VEVENT"));
        int start = file.AsSpan().IndexOf("SUMMARY:"u8) + 8;
        // Перенос вставлен после каждого байта, в том числе внутри букв.
        var folded = file[..start].Concat(file[start..(start + 14)].SelectMany(value => (byte[])[value, (byte)'\r', (byte)'\n', (byte)' '])).Concat(file[(start + 14)..]);
        Assert.Equal("Щука 🎄", Assert.Single(Read(folded.ToArray(), Now)!.Events(Now)).Title);
    }

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r\n\r\n")]
    public void Line_endings_do_not_matter(string ending)
    {
        string text = Wrap(Event("DTSTART:20261224T100000\nDTEND:20261224T110000")).ReplaceLineEndings(ending);
        Assert.Equal("24.12 10:00-11:00", Times(Read(Encoding.UTF8.GetBytes(text), Now)!.Events(Now)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(7)]
    [InlineData(8191)]
    public void Portions_of_the_file_do_not_matter(int portion)
    {
        var file = new MemoryStream(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(Wrap(Event("DTSTART:20261224T1000\r\n 00\nLOCATION:Ёлка\\, 1")))).ToArray());
        var item = Assert.Single(CalendarFile.Read(buffer => file.Read(buffer, 0, Math.Min(portion, buffer.Length)), Now, utc => utc)!.Events(Now));
        Assert.Equal(("Встреча", "Ёлка, 1", new DateTime(2026, 12, 24, 10, 0, 0)), (item.Title, item.Place, item.Start));
    }

    [Fact]
    public void Long_values_are_cut()
    {
        var item = Assert.Single(Events($"BEGIN:VEVENT\nSUMMARY:{new string('я', 100_000)}\nLOCATION:{new string('м', 299)}\nDTSTART:20261224T100000\nEND:VEVENT"));
        Assert.Equal((new string('я', 300), new string('м', 299)), (item.Title, item.Place));
    }

    // ---- Начало и конец ----

    [Theory]
    [InlineData("DTSTART:20261224T070000Z\nDTEND:20261224T080000Z", "24.12 10:00-11:00")]
    [InlineData("DTSTART;TZID=Asia/Nowhere:20261224T070000Z\nDTEND:20261224T080000Z", "24.12 10:00-11:00")] // Z важнее пояса
    [InlineData("DTSTART:20261224T100000\nDTEND:20261224T110000", "24.12 10:00-11:00")]
    [InlineData("DTSTART;VALUE=DATE-TIME:20261224T100000\nDURATION:PT1H", "24.12 10:00-11:00")]
    [InlineData("DTSTART:20261224T100000\nDURATION:P1DT2H30M", "24.12 10:00-12:30")]
    [InlineData("DTSTART:20261224T100000\nDURATION:P0DT1H0M0S", "24.12 10:00-11:00")]
    [InlineData("DTSTART:20261224T100000\nDURATION:P2W", "24.12 10:00-10:00")]
    [InlineData("DTSTART:20261224T100000", "24.12 10:00-10:00")]
    [InlineData("DTSTART:20261224T100000\nDURATION:неделя", "24.12 10:00-10:00")]
    [InlineData("DTSTART:20261224T100000\nDTEND:20261224T090000", "24.12 10:00-10:00")]
    [InlineData("DTSTART:20261224T100000\nDTEND:завтра", "24.12 10:00-10:00")]
    public void Reads_start_and_end(string lines, string expected) => Assert.Equal(expected, Times(Events(Event(lines))));

    [Theory]
    [InlineData("DTSTART;VALUE=DATE:20261224\nDTEND;VALUE=DATE:20261226", 2)]
    [InlineData("DTSTART;VALUE=DATE:20261224", 1)]
    [InlineData("DTSTART;VALUE=DATE:20261224\nDTEND;VALUE=DATE:20261224", 1)]
    [InlineData("DTSTART;VALUE=DATE:20261224\nDURATION:P3D", 3)]
    [InlineData("DTSTART;VALUE=DATE:20261224\nDURATION:PT1H", 1)]
    [InlineData("DTSTART:20261224\nDTEND:20261225", 1)]
    [InlineData("DTSTART;VALUE=DATE;TZID=America/New_York:20261224", 1)]
    public void All_day_events_keep_their_dates_in_any_zone(string lines, int days)
    {
        foreach (string zone in (string[])[Moscow, NewYork])
            Assert.Equal([new("Встреча", "", new(2026, 12, 24), new DateTime(2026, 12, 24).AddDays(days), true)], Events($"{NewYorkZone}\n{Event(lines)}", Now, zone));
    }

    [Fact]
    public void Flight_ends_by_the_clock_of_the_other_city()
    {
        var events = Events($"{NewYorkZone}\n{Event("DTSTART;TZID=Russian Standard Time:20261224T100000\nDTEND;TZID=America/New_York:20261224T120000")}");
        Assert.Equal("24.12 10:00-20:00", Times(events));
    }

    // ---- Что попадает в список ----

    [Fact]
    public void Finished_events_leave_and_new_ones_come_without_reading_again()
    {
        var file = Read(Encoding.UTF8.GetBytes(Wrap(Event("DTSTART:20261221T110000\nDTEND:20261221T130000\nRRULE:FREQ=MONTHLY"))), Now)!;
        Assert.Equal("21.12 11:00-13:00, 21.01 11:00-13:00", Times(file.Events(Now)));
        Assert.Equal("21.12 11:00-13:00, 21.01 11:00-13:00", Times(file.Events(Now.AddHours(1).AddTicks(-1))));
        Assert.Equal("21.01 11:00-13:00", Times(file.Events(Now.AddHours(1))));
        Assert.Equal("21.01 11:00-13:00, 21.02 11:00-13:00", Times(file.Events(Now.Date.AddDays(1))));
        Assert.Equal("21.09 11:00-13:00, 21.10 11:00-13:00", Times(file.Events(new(2027, 9, 1))));
    }

    [Fact]
    public void Event_without_duration_stays_until_its_reminder()
    {
        var file = Read(Encoding.UTF8.GetBytes(Wrap(Event("DTSTART:20261221T130000"))), Now)!;
        var start = new DateTime(2026, 12, 21, 13, 0, 0);
        var item = Assert.Single(file.Events(start.AddMinutes(4)));
        Assert.Equal(start.AddMinutes(5), CalendarFile.LeavesAt(item));
        Assert.Empty(file.Events(start.AddMinutes(5)));
    }

    [Fact]
    public void Long_event_is_shown_until_it_ends()
    {
        string trip = Event("DTSTART;VALUE=DATE:20260901\nDTEND;VALUE=DATE:20270201");
        Assert.Equal(new DateTime(2026, 9, 1), Assert.Single(Events(trip)).Start);
        Assert.Empty(Events(trip, new(2027, 2, 1)));
    }

    [Fact]
    public void Endless_event_is_shown() =>
        Assert.True(Assert.Single(Events(Event("DTSTART:00010101T000000Z\nDTEND:99991231T235959Z"))).End.Year >= 2200);

    [Fact]
    public void Events_are_sorted_and_equal_when_nothing_changed()
    {
        string a = Event("DTSTART:20261224T100000"), b = Event("DTSTART:20261223T100000"), c = Event("DTSTART;VALUE=DATE:20261224").Replace("Встреча", "А");
        var events = Events($"{a}\n{b}\n{c}");
        Assert.Equal([23, 24, 24], events.Select(item => item.Start.Day));
        Assert.True(events[1].IsAllDay);
        Assert.Equal(events, Events($"{c}\n{b}\n{a}"));
    }

    [Fact]
    public void Too_many_events_leave_the_nearest()
    {
        var text = new StringBuilder();
        for (int i = 3000; i > 0; i--) text.AppendLine(Event($"DTSTART:{Now.AddMinutes(i * 10):yyyyMMdd'T'HHmmss}"));
        var events = Events(text.ToString());
        Assert.Equal(1000, events.Count);
        Assert.Equal(Now.AddMinutes(10), events[0].Start);
        Assert.Equal(Now.AddMinutes(10_000), events[^1].Start);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(-1, true)]     // уехали в другой пояс
    [InlineData(-20, true)]    // 1 декабря
    [InlineData(10, true)]     // 31 декабря
    [InlineData(-21, false)]   // часы компьютера шли неверно, и их поправили
    [InlineData(11, false)]    // начался январь: год вперёд теперь кончается позже
    [InlineData(365, false)]
    public void Knows_for_how_long_the_file_is_enough(int days, bool expected) =>
        Assert.Equal(expected, Read(Encoding.UTF8.GetBytes(Wrap("")), Now)!.Covers(Now.AddDays(days)));

    // ---- Другие месяцы ----

    static CalendarFile File(params string[] events) => Read(Encoding.UTF8.GetBytes(Wrap(string.Join('\n', events))), Now)!;

    [Fact]
    public void Previous_month_and_a_year_ahead_are_remembered()
    {
        var file = File(
            Event("DTSTART:20261025T100000\nDTEND:20261025T110000"),
            Event("DTSTART:20261026T100000\nDTEND:20261026T110000"), // виден на экране вместе с ноябрём
            Event("DTSTART:20261130T100000\nDTEND:20261130T110000"),
            Event("DTSTART:20271001T100000\nDTEND:20271001T110000"));
        Assert.Equal("26.10 10:00-11:00, 30.11 10:00-11:00", Times(file.Between(new(2026, 10, 1), new(2026, 12, 1))));
        Assert.Equal("01.10 10:00-11:00", Times(file.Between(new(2027, 9, 27), new(2027, 11, 8))));
        Assert.Empty(file.Events(Now)); // в списке ближайших прошедшим не место

        Assert.False(file.Knows(new(2026, 10, 25)));
        Assert.True(file.Knows(new(2026, 10, 26)));
        Assert.True(file.Knows(new(2028, 1, 14)));
        Assert.False(file.Knows(new(2028, 1, 15)));
    }

    [Theory]
    [InlineData(23, "")]
    [InlineData(24, "24.12 00:00-00:00, 24.12 22:00-06:00")]
    [InlineData(25, "24.12 00:00-00:00, 24.12 22:00-06:00")] // ночная смена кончается уже завтра
    [InlineData(26, "24.12 00:00-00:00")]
    [InlineData(27, "")]                                      // конец у событий на весь день не включается
    public void Day_has_everything_that_touches_it(int day, string expected)
    {
        var file = File(Event("DTSTART:20261224T220000\nDTEND:20261225T060000"), Event("DTSTART;VALUE=DATE:20261224\nDTEND;VALUE=DATE:20261227"));
        var date = new DateTime(2026, 12, day);
        Assert.Equal(expected, Times(file.Between(date, date.AddDays(1))));
    }

    [Fact]
    public void Series_in_the_previous_month_keeps_its_exceptions()
    {
        var file = File(
            Event("DTSTART:20261110T100000\nDTEND:20261110T110000\nRRULE:FREQ=DAILY;COUNT=5\nEXDATE:20261112T100000"),
            Event("DTSTART:20261113T150000\nDTEND:20261113T160000\nRECURRENCE-ID:20261113T100000"));
        Assert.Equal("10.11 10:00-11:00, 11.11 10:00-11:00, 13.11 15:00-16:00, 14.11 10:00-11:00", Times(file.Between(new(2026, 11, 1), new(2026, 12, 1))));
    }

    // ---- Повторения ----

    const string Daily = "DTSTART:20261220T100000\nDTEND:20261220T110000\nRRULE:FREQ=DAILY;UNTIL=20261226T100000";

    [Theory]
    [InlineData("EXDATE:20261223T100000", "22.12, 24.12, 25.12, 26.12")]
    [InlineData("EXDATE:20261223T100000,20261225T100000\nEXDATE:20261226T100000", "22.12, 24.12")]
    [InlineData("EXDATE:20261223T070000Z", "22.12, 24.12, 25.12, 26.12")]
    [InlineData("EXDATE;VALUE=DATE:20261223", "22.12, 24.12, 25.12, 26.12")]
    [InlineData("EXDATE:20261223T110000", "22.12, 23.12, 24.12, 25.12, 26.12")]
    [InlineData("EXDATE:,,мусор,20261223T100000", "22.12, 24.12, 25.12, 26.12")]
    [InlineData("RDATE:20261228T100000", "22.12, 23.12, 24.12, 25.12, 26.12, 28.12")]
    [InlineData("RDATE:20261223T100000,20261220T100000", "22.12, 23.12, 24.12, 25.12, 26.12")]
    [InlineData("EXDATE:20261223T100000\nRDATE:20261223T100000", "22.12, 24.12, 25.12, 26.12")]
    public void Dates_are_added_and_removed(string lines, string expected) =>
        Assert.Equal(expected, string.Join(", ", Events(Event($"{Daily}\n{lines}")).Select(item => $"{item.Start:dd.MM}")));

    [Fact]
    public void Separate_dates_may_have_their_own_length()
    {
        var events = Events(Event("""
            DTSTART;TZID="Russian Standard Time":20261224T100000
            DTEND;TZID="Russian Standard Time":20261224T110000
            RDATE;TZID="Russian Standard Time";VALUE=PERIOD:20261225T100000/20261225T1
             23000,20261226T100000/PT15M
            RDATE:20261227T070000Z
            """));
        Assert.Equal("24.12 10:00-11:00, 25.12 10:00-12:30, 26.12 10:00-10:15, 27.12 10:00-11:00", Times(events));
    }

    [Theory]
    [InlineData("RECURRENCE-ID:20261223T100000")]
    [InlineData("RECURRENCE-ID:20261223T070000Z")]
    [InlineData("RECURRENCE-ID;TZID=Russian Standard Time:20261223T100000")]
    [InlineData("RECURRENCE-ID;TZID=W. Europe Standard Time:20261223T080000")]
    [InlineData("RECURRENCE-ID;VALUE=DATE:20261223")]
    [InlineData("RECURRENCE-ID:20261223T000000")] // так день иногда записывает Exchange
    [InlineData("RRULE:FREQ=DAILY\nRECURRENCE-ID:20261223T100000")] // а iCloud оставляет копию правила всего ряда
    [InlineData("RECURRENCE-ID;RANGE=THISANDFUTURE:20261223T100000")]
    public void Moved_occurrence_replaces_the_original(string id)
    {
        string series = Event(Daily), moved = Event($"{id}\nDTSTART:20261224T150000\nDTEND:20261224T160000").Replace("Встреча", "Перенос");
        // Перенесённое повторение может стоять в файле и раньше самого события.
        foreach (string text in (string[])[$"{series}\n{moved}", $"{moved}\n{series}"])
        {
            var events = Events(text);
            Assert.Equal("22.12 10:00-11:00, 24.12 10:00-11:00, 24.12 15:00-16:00, 25.12 10:00-11:00, 26.12 10:00-11:00", Times(events));
            Assert.Equal("Перенос", events[2].Title);
        }
    }

    [Fact]
    public void Moved_occurrence_with_dates_of_its_own_does_not_replace_the_series()
    {
        string moved = Event("RECURRENCE-ID:20261223T100000\nDTSTART:20261223T180000\nRDATE:20261224T180000").Replace("Встреча", "Перенос");
        foreach (string text in (string[])[$"{Event(Daily)}\n{moved}", $"{moved}\n{Event(Daily)}"])
            Assert.Equal("22.12 10:00-11:00, 23.12 18:00-18:00, 24.12 10:00-11:00, 24.12 18:00-18:00, 25.12 10:00-11:00, 26.12 10:00-11:00", Times(Events(text)));
    }

    [Fact]
    public void Series_renewed_under_the_same_identifier_keeps_its_exceptions() // так Exchange продлевает ряд на новый срок
    {
        string renewed = Event("DTSTART:20261228T100000\nDTEND:20261228T110000\nRRULE:FREQ=DAILY;COUNT=2");
        string moved = Event("RECURRENCE-ID:20261223T100000\nDTSTART:20261224T150000\nDTEND:20261224T160000");
        foreach (string text in (string[])[$"{Event(Daily)}\n{moved}\n{renewed}", $"{renewed}\n{moved}\n{Event(Daily)}"])
            Assert.Equal([22, 24, 24, 25, 26, 28, 29], Events(text).Select(item => item.Start.Day));
    }

    [Fact]
    public void Occurrence_moved_into_the_past_disappears()
    {
        string moved = Event("RECURRENCE-ID:20261223T100000\nDTSTART:20261101T150000\nDTEND:20261101T160000");
        Assert.Equal([22, 24, 25, 26], Events($"{Event(Daily)}\n{moved}").Select(item => item.Start.Day));
    }

    [Fact]
    public void Cancelled_things_disappear()
    {
        string occurrence = Event("RECURRENCE-ID:20261223T100000\nDTSTART:20261223T100000\nSTATUS:CANCELLED");
        Assert.Equal([22, 24, 25, 26], Events($"{Event(Daily)}\n{occurrence}").Select(item => item.Start.Day));
        Assert.Empty(Events(Event($"{Daily}\nSTATUS:cancelled")));
        Assert.Equal(5, Events(Event($"{Daily}\nSTATUS:Confirmed")).Count);
    }

    [Fact]
    public void Occurrence_without_its_series_is_an_ordinary_event() => // пригласили только на одну встречу из ряда
        Assert.Equal("24.12 15:00-15:00", Times(Events(Event("RECURRENCE-ID:20261223T100000\nDTSTART:20261224T150000"))));

    [Fact]
    public void Series_with_other_identifiers_are_not_touched()
    {
        string moved = Event("RECURRENCE-ID:20261223T100000\nDTSTART:20261224T150000").Replace("UID:1", "UID:2");
        Assert.Equal(6, Events($"{Event(Daily)}\n{moved}").Count);
    }

    [Fact]
    public void Series_that_ended_before_it_began_is_empty() => // так Google оставляет ряд, удалённый с первого же дня
        Assert.Empty(Events(Event("DTSTART:20261224T100000\nRRULE:FREQ=DAILY;UNTIL=20261223T235959Z")));

    [Theory]
    [InlineData("EXDATE;VALUE=DATE:20261224")]
    [InlineData("EXDATE:20261224T000000")]
    [InlineData("EXDATE;TZID=America/New_York:20261224T000000")]
    [InlineData("EXDATE:20261223T210000Z")] // полночь по Москве
    [InlineData("RRULE:FREQ=DAILY;UNTIL=20261223T210000Z\nRRULE:FREQ=DAILY;UNTIL=20261223")]
    public void All_day_series_understands_exclusions(string line)
    {
        var events = Events($"{NewYorkZone}\n{Event($"DTSTART;VALUE=DATE:20261223\nRRULE:FREQ=DAILY;UNTIL=20261225T120000Z\n{line}")}");
        Assert.DoesNotContain(events, item => item.Start.Day == 24);
        Assert.Contains(events, item => item.Start.Day == 23);
    }

    [Theory]
    [InlineData("20261224T210000Z")] // полночь по Москве
    [InlineData("20261224T230000Z")] // по Берлину
    [InlineData("20261225T050000Z")] // по Нью-Йорку
    [InlineData("20261224T120000Z")] // на Камчатке
    [InlineData("20261225T235959Z")]
    [InlineData("20261225T205959Z")]
    [InlineData("20261225")]
    [InlineData("20261225T000000")]
    public void Last_day_of_an_all_day_series_does_not_depend_on_the_computer(string until)
    {
        byte[] file = Encoding.UTF8.GetBytes(Wrap(Event($"DTSTART;VALUE=DATE:20261220\nRRULE:FREQ=DAILY;UNTIL={until}")));
        for (double offset = -10; offset <= 13; offset += 0.5)
        {
            var source = new MemoryStream(file);
            var events = CalendarFile.Read(buffer => source.Read(buffer), Now, utc => utc.AddHours(offset))!.Events(Now);
            Assert.Equal(new DateTime(2026, 12, 25), events[^1].Start);
        }
    }

    // ---- Чужой файл ----

    [Theory]
    [InlineData("")]
    [InlineData("\r\n\r\n")]
    [InlineData("<!DOCTYPE html>\r\n<html><body>BEGIN:VCALENDAR\r\nEND:VCALENDAR</body></html>")]
    [InlineData("{\"error\": \"not found\"}")]
    [InlineData("BEGIN:VCARD\r\nEND:VCARD\r\n")]
    [InlineData("BEGIN")]
    public void Other_files_are_not_calendars(string text) => Assert.Null(Read(Encoding.UTF8.GetBytes(text), Now));

    [Fact]
    public void Broken_off_file_is_not_a_shorter_calendar()
    {
        byte[] file = Encoding.UTF8.GetBytes(Wrap(Event("DTSTART:20261224T100000")));
        for (int length = 17; length < file.Length - 4; length++) Assert.Throws<EndOfStreamException>(() => Read(file[..length], Now));
    }

    [Theory]
    [InlineData("BEGIN:VEVENT\nSUMMARY:Без начала\nEND:VEVENT")]
    [InlineData("BEGIN:VEVENT\nDTSTART:сегодня\nEND:VEVENT")]
    [InlineData("BEGIN:VEVENT\nDTSTART:20261324T100000\nEND:VEVENT")]
    [InlineData("BEGIN:VEVENT\nDTSTART:20260229T100000\nEND:VEVENT")]
    [InlineData("BEGIN:VEVENT\nDTSTART:2026-12-24T10:00:00\nEND:VEVENT")]
    [InlineData("BEGIN:VEVENT\nDTSTART;TZID=\"Europe:20261224T100000\nEND:VEVENT")]
    [InlineData("BEGIN:VEVENT\nDTSTART:20261224T100000")] // раздел не закрыт
    [InlineData("BEGIN:VEVENT\nBEGIN:VALARM\nDTSTART:20261224T100000\nEND:VALARM\nEND:VEVENT")]
    [InlineData("BEGIN:VEVENT\nEND:VEVENT\nEND:VEVENT\nEND:VALARM")]
    [InlineData("BEGIN:VTODO\nDTSTART:20261224T100000\nSTATUS:COMPLETED\nBEGIN:VALARM\nEND:VALARM\nEND:VTODO")]
    [InlineData("BEGIN:VJOURNAL\nDTSTART:20261224T100000\nEND:VJOURNAL")]
    [InlineData("BEGIN:VTODO\nBEGIN:VALARM\nEND:VTODO")]
    [InlineData("BEGIN:VTIMEZONE\nTZID:Moscow\nBEGIN:STANDARD\nEND:VTIMEZONE")]
    [InlineData(":\n;\n;;;:::\nпросто текст\n=\n\"")]
    public void Broken_parts_do_not_hide_the_rest(string broken)
    {
        string good = Event("DTSTART:20261225T100000\nDTEND:20261225T110000");
        foreach (string text in (string[])[$"{broken}\n{good}", $"{good}\n{broken}\n{good.Replace("UID:1", "UID:2")}"])
            Assert.All(Events(text), item => Assert.Equal(("Встреча", 25), (item.Title, item.Start.Day)));
        Assert.Equal("25.12 10:00-11:00", Times(Events($"{broken}\n{good}")));
    }

    [Fact]
    public void Lost_end_of_a_reminder_does_not_hide_its_event() =>
        Assert.Equal("24.12 10:00-10:00, 25.12 10:00-10:00",
            Times(Events($"{Event("DTSTART:20261224T100000\nBEGIN:VALARM\nTRIGGER:-PT15M")}\n{Event("DTSTART:20261225T100000")}")));

    [Fact]
    public void Several_calendars_in_one_file_are_read_together()
    {
        string file = Wrap(Event("DTSTART:20261224T100000")) + Wrap(Event("DTSTART:20261225T100000")) + "X-COMMENT:Cached\r\n";
        Assert.Equal([24, 25], Read(Encoding.UTF8.GetBytes(file), Now)!.Events(Now).Select(item => item.Start.Day));
    }

    // Разовые события за пределами срока отброшены, и одни повторяющиеся выглядели бы там как полный список.
    [Fact]
    public void Unknown_days_are_empty()
    {
        var file = Read(Encoding.UTF8.GetBytes(Wrap(Event("DTSTART:20250106T100000\nRRULE:FREQ=WEEKLY"))), Now)!;
        Assert.Empty(file.Between(new(2026, 10, 1), new(2026, 10, 26)));
        Assert.Equal(6, file.Between(new(2026, 10, 1), new(2026, 12, 1)).Count);
        Assert.Empty(file.Between(new(2028, 1, 15), new(2028, 2, 15)));
    }

    [Theory]
    [InlineData("2026-12-24 10:00", "2026-12-24 11:00", "24")]
    [InlineData("2026-12-24 23:58", "2026-12-24 23:58", "24")] // без длительности: в следующий день не заходит
    [InlineData("2026-12-24 23:00", "2026-12-25 00:00", "24")]
    [InlineData("2026-12-24 00:00", "2026-12-24 00:00", "24")]
    [InlineData("2026-12-23 22:00", "2026-12-25 01:00", "23 24 25")]
    public void Event_belongs_to_the_days_it_lasts(string start, string end, string expected)
    {
        var item = new CalendarEvent("", "", DateTime.Parse(start), DateTime.Parse(end), false);
        Assert.Equal(expected, string.Join(' ', Enumerable.Range(20, 10).Where(day => CalendarFile.IsOn(item, new(2026, 12, day)))));
    }

    [Fact]
    public void Absurd_files_do_not_hang()
    {
        string[] rules =
        [
            "DTSTART:19500101T100000\nRRULE:FREQ=DAILY;COUNT=2147483647",
            "DTSTART:00010101T000000\nRRULE:FREQ=DAILY;COUNT=999999;BYMONTHDAY=31;BYMONTH=2",
            "DTSTART:00010101T000000Z\nDTEND:99991231T000000Z\nRRULE:FREQ=DAILY",
            "DTSTART:20261224T100000\nRRULE:FREQ=YEARLY;BYMONTH=2;BYMONTHDAY=30",
            "DTSTART:20261224T100000\nDURATION:P99999999999999999999999W\nRRULE:FREQ=DAILY;INTERVAL=1000",
            "DTSTART:99991231T235959Z\nRRULE:FREQ=YEARLY;INTERVAL=1000",
            "DTSTART:20261224T100000\nRRULE:FREQ=SECONDLY",
        ];
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var events = Events(string.Join('\n', Enumerable.Range(0, 700).Select(i => Event(rules[i % rules.Length]))));
        Assert.InRange(events.Count, 1, 1000);
        Assert.InRange(watch.Elapsed.TotalSeconds, 0, 5);
    }

    [Fact]
    public void Damaged_files_never_throw()
    {
        var random = new Random(5545);
        byte[] file = Encoding.UTF8.GetBytes(Wrap($"{NewYorkZone}\n{Event("""
            DTSTART;TZID=America/New_York:20260301T100000
            DTEND;TZID=America/New_York:20260301T110000
            RRULE:FREQ=MONTHLY;INTERVAL=2;UNTIL=20271224T000000Z;BYDAY=1SU,-1SU;BYSETPOS=-1;WKST=SU
            EXDATE;TZID=America/New_York:20261101T100000,20270103T100000
            RDATE;VALUE=PERIOD:20261224T100000/PT1H30M,20261225T100000Z/20261225T110000Z
            LOCATION:Кафе\, 1
            """)}"));
        byte[] pieces = "0123456789;:,=-+TZPMDWHS/\\\"\r\n "u8.ToArray();
        for (int i = 0; i < 5000; i++)
        {
            byte[] damaged = [.. file];
            for (int damage = random.Next(1, 6); damage > 0; damage--)
            {
                int place = random.Next(17, damaged.Length - 17);
                switch (random.Next(4))
                {
                    case 0: damaged[place] = pieces[random.Next(pieces.Length)]; break;
                    case 1: damaged[place] = (byte)random.Next(256); break;
                    case 2: damaged = [.. damaged[..place], .. damaged[(place + random.Next(1, 16))..]]; break;
                    case 3: damaged = [.. damaged[..place], .. damaged[random.Next(17, place + 1)..place], .. damaged[place..]]; break;
                }
            }
            // Любой результат годится, лишь бы без исключений; оборванный файл узнаётся по своему.
            try { Read(damaged, Now)?.Events(Now); }
            catch (EndOfStreamException) { }
        }
    }
}
