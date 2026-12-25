using System.Text;
using Island.Core.Calendars;
using Island.Core.Phrases;

namespace Island.Core.Tests;

public class OwnCalendarTests
{
    static readonly DateTime s_day = new(2026, 12, 28); // понедельник
    static readonly DateTime s_written = new(2026, 12, 24, 18, 30, 0);

    static EventPlan Plan(string title, DateTime start, double hours = 1, string? rule = null, params int[] leads) => new(title, start, start.AddHours(hours), false, rule, leads);

    static OwnCalendar Reread(OwnCalendar calendar) => ReadText(calendar.Write(s_written))!;

    static OwnCalendar? ReadText(string text)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
        return OwnCalendar.Read(buffer => stream.Read(buffer));
    }

    static List<CalendarEvent> Next(OwnCalendar calendar, int days) => CalendarFile.Arrange(calendar.Between(s_day, s_day.AddDays(days)));

    [Fact]
    public void WhatIsWrittenIsReadBack()
    {
        var calendar = new OwnCalendar()
            .With(Plan("Встреча, кабинет 5; \"Б\" \\ второй этаж", s_day.AddHours(17), 1.5, null, 10, 0))
            .With(Plan("Планёрка", s_day.AddHours(10), 1, "FREQ=WEEKLY;BYDAY=MO", 60, 0))
            .With(Plan("Выключить духовку", s_day.AddHours(18), 0, null, 0))
            .With(new("Отпуск", s_day, s_day.AddDays(5), true, null, [-540]))
            .With(Plan("Без напоминания", s_day.AddHours(20)))
            .With(Plan(string.Concat(Enumerable.Repeat("Очень длинное название с ёлкой 🎄, ", 20)), s_day.AddHours(21), 1, null, 10, 0));
        calendar = calendar.Without(Next(calendar, 14).Last(item => item.Title == "Планёрка"), isSeries: false);

        var read = Reread(calendar);
        Assert.Equal(6, read.Items.Count);
        foreach (var (expected, actual) in calendar.Items.Zip(read.Items))
        {
            Assert.Equal(expected with { Leads = actual.Leads, Skipped = actual.Skipped }, actual);
            Assert.Equal(expected.Leads, actual.Leads);
            Assert.Equal(expected.Skipped, actual.Skipped);
        }
        Assert.Equal([s_day.AddDays(7).AddHours(10)], read.Items[1].Skipped);
    }

    [Fact]
    public void FileFollowsTheStandard()
    {
        string text = new OwnCalendar()
            .With(Plan("Встреча с очень длинным названием, которое не помещается в одну строку", s_day.AddHours(17), 1, "FREQ=DAILY", 10, 0))
            .With(Plan("Духовка", s_day.AddHours(18), 0, null, 0))
            .Write(s_written);
        Assert.EndsWith("END:VCALENDAR\r\n", text);
        string[] lines = text.Split("\r\n");
        Assert.All(lines, line => Assert.InRange(Encoding.UTF8.GetByteCount(line), 0, 75));
        Assert.Contains("DTSTART:20261228T170000", lines);
        Assert.Contains("DTEND:20261228T180000", lines);
        Assert.Contains("DTSTAMP:20261224T183000Z", lines);
        Assert.Contains("TRIGGER:-PT10M", lines);
        Assert.Contains("TRIGGER:PT0M", lines);
        Assert.Equal(1, lines.Count(line => line.StartsWith("DTEND"))); // у события без длительности конца быть не должно
    }

    // Тот же файл должен понять и разбор чужих календарей: значит, его поймут и другие программы.
    [Fact]
    public void OtherCalendarsReadIt()
    {
        var calendar = new OwnCalendar()
            .With(Plan("Планёрка", s_day.AddHours(10), 1, "FREQ=WEEKLY;BYDAY=MO", 10, 0))
            .With(new("Отпуск, наконец", s_day.AddDays(2), s_day.AddDays(5), true, null, [-540]));
        calendar = calendar.Without(Next(calendar, 10).Last(item => item.Title == "Планёрка"), isSeries: false);
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(calendar.Write(s_written)));
        var foreign = CalendarFile.Read(buffer => stream.Read(buffer), s_day, time => time)!;
        Assert.Equal(Next(calendar, 30).Select(item => item with { Own = null }), foreign.Between(s_day, s_day.AddDays(30)));
    }

    // «Паспорт кончается 10 сентября, напомни за полгода»: само событие далеко, а сказать о нём пора уже скоро.
    [Theory]
    [InlineData(30)]
    [InlineData(60)]
    [InlineData(180)]
    [InlineData(365)]
    public void ReminderAskedLongBeforeIsSaid(int days)
    {
        var start = s_day.AddDays(300).AddHours(10);
        var calendar = new OwnCalendar().With(Plan("Паспорт", start, 1, null, days * 24 * 60, 0));
        var now = s_day.AddDays(-120);
        var reminders = new Reminders(now);
        List<DateTime> said = [];
        for (; now < start.AddDays(1); now = now.AddHours(1))
        {
            // Так список собирает и служба: на два месяца вперёд.
            reminders.Collect(CalendarFile.Nearest(calendar.Upcoming(now - Reminders.OwnLate, CalendarFile.LastDay(now))), now);
            if (reminders.Take() is not null) said.Add(now);
        }
        Assert.Equal([start.AddDays(-days), start], said);
    }

    [Fact]
    public void FarEventsStayOutOfTheListUntilTheyAreNeeded()
    {
        var calendar = new OwnCalendar().With(Plan("Скоро", s_day.AddDays(3), 1, null, 10, 0)).With(Plan("Нескоро", s_day.AddDays(200), 1, null, 10, 0)).With(Plan("Зарядка", s_day.AddHours(7), 1, "FREQ=DAILY", 1440, 0));
        var events = CalendarFile.Nearest(calendar.Upcoming(s_day, s_day.AddDays(7)));
        Assert.Equal(1, events.Count(item => item.Title == "Скоро"));
        Assert.DoesNotContain(events, item => item.Title == "Нескоро");
        Assert.Equal(8, events.Count(item => item.Title == "Зарядка")); // и та, о которой напомнят в последний из этих дней
    }

    // Запись в файле могли размножить, не сменив её имени.
    [Fact]
    public void TwinsAreRemovedSeparately()
    {
        const string twin = "BEGIN:VEVENT\r\nUID:abc\r\nDTSTART:20261228T1{0}0000\r\nSUMMARY:{1}\r\nEND:VEVENT\r\n";
        var calendar = ReadText("BEGIN:VCALENDAR\r\n" + string.Format(twin, 0, "Врач") + string.Format(twin, 2, "Стоматолог") + "END:VCALENDAR\r\n")!;
        Assert.Equal(["Стоматолог"], calendar.Without(Next(calendar, 1)[0], isSeries: true).Items.Select(item => item.Title));
    }

    [Fact]
    public void SeriesRepeatsAndKnowsItsEvent()
    {
        var calendar = new OwnCalendar().With(Plan("Зарядка", s_day.AddHours(7), 0.5, "FREQ=DAILY", 0));
        var events = Next(calendar, 3);
        Assert.Equal([s_day.AddHours(7), s_day.AddHours(31), s_day.AddHours(55)], events.Select(item => item.Start));
        Assert.All(events, item => Assert.Same(calendar.Items[0], item.Own));
        Assert.All(events, item => Assert.Equal([0], item.Leads));
    }

    [Fact]
    public void OneRepetitionOrAllOfThemCanBeRemoved()
    {
        var calendar = new OwnCalendar().With(Plan("Зарядка", s_day.AddHours(7), 0.5, "FREQ=DAILY")).With(Plan("Врач", s_day.AddHours(9)));
        var first = Next(calendar, 3)[0];
        Assert.Equal([s_day.AddHours(9), s_day.AddHours(31), s_day.AddHours(55)], Next(calendar.Without(first, isSeries: false), 3).Select(item => item.Start));
        Assert.Equal(["Врач"], Next(calendar.Without(first, isSeries: true), 3).Select(item => item.Title));
        Assert.Equal(4, Next(calendar, 3).Count); // прежний календарь не изменился, и к нему можно вернуться
    }

    [Fact]
    public void EventOfAForeignCalendarIsNotTouched()
    {
        var calendar = new OwnCalendar().With(Plan("Врач", s_day.AddHours(9)));
        Assert.Same(calendar, calendar.Without(new("Врач", "", s_day.AddHours(9), s_day.AddHours(10), false), isSeries: true));
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html>")]
    public void NotACalendarIsNotRead(string text) => Assert.Null(ReadText(text));

    // Файл могли поправить и вручную.
    [Fact]
    public void SpoiltPartsAreSkipped()
    {
        var calendar = ReadText("""
            BEGIN:VCALENDAR
            BEGIN:VEVENT
            SUMMARY:Без времени
            END:VEVENT
            BEGIN:VEVENT
            DTSTART:20261228T100000
            RRULE:FREQ=ИНОГДА
            SUMMARY:Встреча
            BEGIN:VALARM
            TRIGGER:-P1D
            END:VALARM
            END:VEVENT
            END:VCALENDAR
            """)!;
        var item = Assert.Single(calendar.Items);
        Assert.Equal(("Встреча", s_day.AddHours(10), s_day.AddHours(10), null), (item.Title, item.Start, item.End, item.Rule));
        Assert.Equal([1440], item.Leads);
        Assert.NotEmpty(item.Id);
    }
}
