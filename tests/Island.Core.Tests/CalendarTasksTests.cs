using System.Text;
using Island.Core.Calendars;

namespace Island.Core.Tests;

/// <summary>Задачи (VTODO). Полдень понедельника, 21 декабря 2026 года.</summary>
public class CalendarTasksTests : CalendarTests
{
    static string Task(string lines, string title = "Купить молоко") => $"BEGIN:VTODO\nUID:{title}\nSUMMARY:{title}\n{lines}\nEND:VTODO";

    static CalendarFile File(params string[] items) => Read(Encoding.UTF8.GetBytes(Wrap(string.Join('\n', items))), Now)!;

    static string Titles(IEnumerable<CalendarEvent> events) => string.Join(", ", events.Select(item => $"{item.Start:dd.MM} {item.Title}"));

    /// <summary>«22.12, 24.12 срок», а у задач с часами «24.12 18:00 срок».</summary>
    static string Days(IEnumerable<CalendarEvent> events) => string.Join(", ", events.Select(item =>
        item.Start.ToString(item.IsAllDay ? "dd.MM" : "dd.MM HH:mm") + item.Task switch { TaskDay.Planned => "", TaskDay.Deadline => " срок", _ => " не задача" }));

    // Ровно так отдаёт задачи сценарий из docs/google-tasks.md: назначенный день, крайний срок или то и другое.
    [Fact]
    public void Tasks_of_the_script_stand_on_their_days()
    {
        const string answer = "BEGIN:VCALENDAR\r\nVERSION:2.0\r\nPRODID:-//Dynamic Island//Google Tasks//EN\r\n"
            + "BEGIN:VTODO\r\nUID:MTA\r\nDTSTART;VALUE=DATE:20261222\r\nSUMMARY:Молоко\\, хлеб\\; 2\\\\3\r\nEND:VTODO\r\n"
            + "BEGIN:VTODO\r\nUID:MTB\r\nDTSTART;VALUE=DATE:20261221\r\nDUE;VALUE=DATE:20261231\r\nSUMMARY:Отчёт\r\nEND:VTODO\r\n"
            + "BEGIN:VTODO\r\nUID:MTC\r\nDUE;VALUE=DATE:20261230\r\nSUMMARY:\r\nEND:VTODO\r\nEND:VCALENDAR\r\n";
        var events = Read(Encoding.UTF8.GetBytes(answer), Now)!.Events(Now);
        Assert.Equal("21.12 Отчёт, 22.12 Молоко, хлеб; 2\\3, 30.12 Без названия, 31.12 Отчёт", Titles(events));
        Assert.Equal("21.12, 22.12, 30.12 срок, 31.12 срок", Days(events));
        Assert.All(events, item => Assert.True(item is { IsDayTask: true, Own: null, Leads.Count: 0 } && item.End == item.Start.AddDays(1)));
    }

    [Theory]
    [InlineData("DUE;VALUE=DATE:20261224", "24.12 срок")]
    [InlineData("DUE:20261224", "24.12 срок")]
    [InlineData("DUE:20261224T150000Z", "24.12 18:00 срок")]
    [InlineData("DTSTART;VALUE=DATE:20261224", "24.12")]
    [InlineData("DTSTART;VALUE=DATE:20261222\nDUE;VALUE=DATE:20261224", "22.12, 24.12 срок")]
    [InlineData("DUE;VALUE=DATE:20261224\nDTSTART;VALUE=DATE:20261222", "22.12, 24.12 срок")]
    [InlineData("DTSTART;VALUE=DATE:20261224\nDUE;VALUE=DATE:20261224", "24.12 срок")] // дважды на одном дне задача не стоит
    [InlineData("DTSTART;VALUE=DATE:20261224\nDUE;VALUE=DATE:20261222", "22.12 срок, 24.12")] // перенесли, а срок остался прежним
    [InlineData("DTSTART;VALUE=DATE:20261222\nDURATION:P2D", "22.12, 24.12 срок")]
    [InlineData("DTSTART:20261224T100000\nDURATION:PT2H", "24.12 12:00 срок")]
    [InlineData("DTSTART:20261222T100000\nDUE:20261224T120000", "22.12 10:00, 24.12 12:00 срок")]
    [InlineData("DTSTART:20261223T213000Z\nDUE:20261224T080000Z", "24.12 11:00 срок")] // по всемирному времени дни разные, а по московскому это один
    [InlineData("DTSTART:20261224T190000Z\nDUE:20261224T220000Z", "24.12 22:00, 25.12 01:00 срок")] // и наоборот
    [InlineData("DTSTART;VALUE=DATE:20261224\nSTATUS:NEEDS-ACTION", "24.12")]
    [InlineData("DUE;VALUE=DATE:20261224\nBEGIN:VALARM\nTRIGGER:-PT15M\nSTATUS:COMPLETED\nEND:VALARM", "24.12 срок")]
    [InlineData("DUE;VALUE=DATE:20261224\nSTATUS:COMPLETED", "")]
    [InlineData("DUE;VALUE=DATE:20261224\nCOMPLETED:20261220T100000Z", "")]
    [InlineData("DUE;VALUE=DATE:20261224\nCOMPLETED:20261220T100000Z\nSTATUS:IN-PROCESS", "")]
    [InlineData("DUE;VALUE=DATE:20261224\nSTATUS:CANCELLED", "")]
    [InlineData("STATUS:NEEDS-ACTION", "")] // без дня в календаре стоять негде
    [InlineData("DURATION:P2D", "")]
    [InlineData("DUE:завтра", "")]
    public void Task_stands_on_its_day_and_on_its_deadline(string lines, string expected) => Assert.Equal(expected, Days(Events(Task(lines))));

    [Fact]
    public void Done_is_said_only_of_tasks() => Assert.Equal("24.12 10:00-10:00", Times(Events(Event("DTSTART:20261224T100000\nSTATUS:COMPLETED"))));

    [Fact]
    public void Deadline_of_a_task_does_not_reach_the_next_event() =>
        Assert.Equal("23.12 10:00-11:00, 24.12 00:00-00:00", Times(Events($"{Task("DUE;VALUE=DATE:20261224")}\nEND:VTODO\n{Event("DTSTART:20261223T100000\nDTEND:20261223T110000")}")));

    // Правило и исключения отсчитаны от начала, а срок у каждого повторения свой.
    [Theory]
    [InlineData("DTSTART;VALUE=DATE:20261221\nDUE;VALUE=DATE:20261221\nRRULE:FREQ=WEEKLY;COUNT=3", "21.12 срок, 28.12 срок, 04.01 срок")]
    [InlineData("DTSTART;VALUE=DATE:20261221\nDUE;VALUE=DATE:20261223\nRRULE:FREQ=WEEKLY;BYDAY=MO;COUNT=2", "21.12, 23.12 срок, 28.12, 30.12 срок")]
    [InlineData("DTSTART;VALUE=DATE:20261222\nRRULE:FREQ=DAILY;COUNT=2", "22.12, 23.12")]
    [InlineData("DUE;VALUE=DATE:20261222\nRRULE:FREQ=DAILY;COUNT=2", "22.12 срок, 23.12 срок")]
    [InlineData("DTSTART;VALUE=DATE:20261221\nRRULE:FREQ=WEEKLY;COUNT=3\nEXDATE;VALUE=DATE:20261228", "21.12, 04.01")]
    public void Tasks_repeat_from_their_start(string lines, string expected) => Assert.Equal(expected, Days(Events(Task(lines))));

    [Fact]
    public void Done_repetition_leaves_the_series()
    {
        const string series = "DTSTART;VALUE=DATE:20261221\nDUE;VALUE=DATE:20261221\nRRULE:FREQ=DAILY;COUNT=3", done = "DTSTART;VALUE=DATE:20261222\nDUE;VALUE=DATE:20261222\nRECURRENCE-ID;VALUE=DATE:20261222\nSTATUS:COMPLETED";
        Assert.Equal("21.12 срок, 23.12 срок", Days(Events($"{Task(done)}\n{Task(series)}")));
    }

    // У событий есть часы, а задачу можно сделать когда угодно до конца дня.
    [Fact]
    public void Tasks_stand_after_the_events_of_their_day()
    {
        var file = File(Task("DUE;VALUE=DATE:20261222", "Б"), Task("DTSTART;VALUE=DATE:20261222", "А"), Task("DTSTART;VALUE=DATE:20261223", "Завтра"), Task("DUE:20261222T120000", "В полдень"),
            Event("DTSTART:20261222T230000\nDTEND:20261223T010000"), Event("DTSTART;VALUE=DATE:20261222").Replace("Встреча", "Весь день"));
        Assert.Equal("22.12 Весь день, 22.12 В полдень, 22.12 Встреча, 22.12 А, 22.12 Б, 23.12 Завтра", Titles(file.Events(Now)));
    }

    [Fact]
    public void Overdue_are_the_tasks_of_past_days_and_recent_ones_come_first()
    {
        var file = File(Task("DTSTART;VALUE=DATE:20261220", "Вчера"), Task("DTSTART;VALUE=DATE:20261221", "Сегодня"), Task("DUE:20261221T090000", "Утром"), Task("DUE;VALUE=DATE:20261202", "Давно"),
            Task("DUE:20261220T210000Z", "Сегодня в полночь"), Task("DUE;VALUE=DATE:20261220", "Вчера ещё"), Task("DUE;VALUE=DATE:20261219\nSTATUS:COMPLETED", "Сделано"), Task("DUE;VALUE=DATE:20260301", "Весной"),
            Event("DTSTART:20261219T100000\nDTEND:20261219T110000"));
        Assert.Equal("20.12 Вчера, 20.12 Вчера ещё, 02.12 Давно", Titles(file.Overdue(Now)));
        Assert.Equal("20.12, 20.12 срок, 02.12 срок", Days(file.Overdue(Now)));
        Assert.Equal("21.12 Сегодня", Titles(file.Events(Now))); // пропущенное среди ближайших не повторяется
        Assert.Equal("20.12 Вчера, 20.12 Вчера ещё", Titles(file.Between(new(2026, 12, 20), new(2026, 12, 21)))); // а на своём дне остаётся
        Assert.Equal("21.12 Утром, 21.12 Сегодня, 21.12 Сегодня в полночь, 20.12 Вчера, 20.12 Вчера ещё, 02.12 Давно", Titles(file.Overdue(Now.AddDays(1))));
    }

    // Назначена на прошлую неделю, а сдать нужно к пятнице: опоздания ещё нет.
    [Fact]
    public void Task_is_not_overdue_until_its_deadline()
    {
        var file = File(Task("DTSTART;VALUE=DATE:20261214\nDUE;VALUE=DATE:20261225"));
        Assert.Empty(file.Overdue(Now));
        Assert.Equal("25.12 срок", Days(file.Events(Now)));
        Assert.Empty(file.Overdue(new(2026, 12, 25, 23, 0, 0)));
        Assert.Equal("25.12 срок", Days(file.Overdue(new(2026, 12, 26))));
    }

    // Срок пропустили и задачу перенесли: пока её новый день не прошёл, она не пропущена.
    [Fact]
    public void Moved_task_waits_for_its_new_day()
    {
        var file = File(Task("DTSTART;VALUE=DATE:20261224\nDUE;VALUE=DATE:20261217"));
        Assert.Empty(file.Overdue(Now));
        Assert.Equal("24.12", Days(file.Events(Now)));
        Assert.Equal("17.12 срок", Days(file.Between(new(2026, 12, 17), new(2026, 12, 18))));
        Assert.Equal("24.12", Days(file.Overdue(new(2026, 12, 25))));
    }

    [Fact]
    public void Repeating_task_is_overdue_once()
    {
        var file = File(Task("DTSTART;VALUE=DATE:20261201\nRRULE:FREQ=DAILY"));
        Assert.Equal("20.12", Days(file.Overdue(Now)));
        Assert.Equal(21, file.Events(Now)[0].Start.Day);
        Assert.Equal("17.12 срок", Days(File(Task("DTSTART;VALUE=DATE:20261201\nDUE;VALUE=DATE:20261203\nRRULE:FREQ=WEEKLY")).Overdue(Now)));
    }

    // «Таблетки» утром и вечером: часов Google не сообщает, и от двух задач остаются два одинаковых названия.
    [Fact]
    public void Tasks_with_the_same_name_are_different()
    {
        string first = Task("DTSTART;VALUE=DATE:20261221", "Таблетки"), second = first.Replace("UID:Таблетки", "UID:Вечером");
        var events = File(first, second).Events(Now);
        Assert.Equal("21.12 Таблетки, 21.12 Таблетки", Titles(events));
        Assert.NotEqual(events[0], events[1]);
        Assert.Equal(events, File(second, first).Events(Now)); // в каком бы порядке их ни прислали
    }
}
