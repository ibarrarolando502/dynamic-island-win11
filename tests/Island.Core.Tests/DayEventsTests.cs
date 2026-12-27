using Island.Core.Calendars;
using Island.Core.Phrases;

namespace Island.Core.Tests;

public class DayEventsTests
{
    static readonly DateTime s_december = new(2026, 12, 1);

    /// <summary>Служба, которая отвечает, когда велят.</summary>
    sealed class Service : ICalendarService
    {
        public List<TaskCompletionSource<IReadOnlyList<CalendarEvent>>> Questions { get; } = [];
        public IReadOnlyList<CalendarEvent> Events { get; set; } = [];

        public Task<IReadOnlyList<CalendarEvent>> Between(DateTime from, DateTime to)
        {
            Questions.Add(new());
            return Questions[^1].Task;
        }

        public LinkState? StateOf(CalendarLink link) => new(IsLoaded: true, IsEmpty: false, Problem: null);
        public IReadOnlyList<CalendarEvent> Overdue => [];
        public bool CanRestore => false;
        public bool IsSaved => true;
        public event Action? Changed { add { } remove { } }
        public bool Knows(DateTime day) => true;
        public OwnCalendar Own { get; } = new();
        public void Apply(EventEdit edit) => throw new NotSupportedException();
        public void Add(EventPlan plan) { }
        public void Remove(CalendarEvent item, bool isSeries) { }
        public void Restore() { }
        public LinkAnswer Connect(string link) => LinkAnswer.NotLink;
        public void Disconnect(CalendarLink link) { }
        public void Refresh() { }
        public void Reload() { }
    }

    readonly Service _service = new();
    readonly DayEvents _events;
    int _refreshes;

    public DayEventsTests() => _events = new(_service, () => _refreshes++);

    void Ask(DateTime from, DateTime to)
    {
        // Без этого xunit ждал бы ответа на каждый вопрос, а здесь есть и такие, на которые не отвечают. Ответ же доходит сразу, в том же потоке.
        SynchronizationContext.SetSynchronizationContext(null);
        _events.Ask(from, to);
    }

    static CalendarEvent Item(DateTime start, double hours) => new("Встреча", "", start, start.AddHours(hours), false);

    [Fact]
    public void Day_is_unknown_until_the_answer()
    {
        Ask(s_december, s_december.AddMonths(1));
        Assert.Null(_events.On(s_december.AddDays(9))); // не «событий нет»
        _service.Questions[0].SetResult([Item(s_december.AddDays(9).AddHours(10), 1)]);
        Assert.Single(_events.On(s_december.AddDays(9))!);
        Assert.Empty(_events.On(s_december.AddDays(10))!);
        Assert.Null(_events.On(s_december.AddMonths(1)));
        Assert.Equal(1, _refreshes);
    }

    [Fact]
    public void Event_is_put_into_every_day_it_takes()
    {
        Ask(s_december, s_december.AddDays(5));
        _service.Questions[0].SetResult([Item(s_december.AddDays(-3), 24 * 5), Item(s_december.AddMinutes(-1), 0), Item(s_december.AddDays(1).AddHours(22), 2), Item(s_december.AddDays(3).AddHours(22), 24 * 30)]);
        Assert.Equal([1, 2, 0, 1, 1], Enumerable.Range(0, 5).Select(i => _events.On(s_december.AddDays(i))!.Count));
    }

    [Fact]
    public void Next_month_is_ready_before_the_new_answer()
    {
        Ask(s_december.AddMonths(-1), s_december.AddMonths(2));
        _service.Questions[0].SetResult([Item(s_december.AddMonths(1).AddHours(10), 1)]);
        Ask(s_december, s_december.AddMonths(3)); // перелистнули на январь
        Assert.Single(_events.On(s_december.AddMonths(1))!);
    }

    [Fact]
    public void Late_answer_to_an_old_question_is_dropped()
    {
        Ask(s_december, s_december.AddMonths(1));
        Ask(s_december.AddMonths(1), s_december.AddMonths(2));
        _service.Questions[1].SetResult([Item(s_december.AddMonths(1), 1)]);
        _service.Questions[0].SetResult([]);
        Assert.Single(_events.On(s_december.AddMonths(1))!);
        Assert.Equal(1, _refreshes);
    }

    [Fact]
    public void Asks_again_only_when_the_calendar_changed()
    {
        for (int i = 0; i < 3; i++) Ask(s_december, s_december.AddMonths(1));
        Assert.Single(_service.Questions);
        _service.Events = [Item(s_december, 1)];
        Ask(s_december, s_december.AddMonths(1));
        Assert.Equal(2, _service.Questions.Count);
    }
}
