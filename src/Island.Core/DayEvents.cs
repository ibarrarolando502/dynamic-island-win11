using Island.Core.Calendars;

namespace Island.Core;

/// <summary>
/// События дней, которые сейчас показывает календарь. Служба считает их в фоне, и ответ приходит чуть позже вопроса;
/// до него остаются прежние.
/// </summary>
/// <param name="refresh">Пришёл ответ, и страницу пора обновить.</param>
public sealed class DayEvents(ICalendarService calendar, Action refresh)
{
    (DateTime From, DateTime To, object? Source) _asked;
    DateTime _from;
    List<CalendarEvent>[] _days = [];

    /// <summary>Спрашивает о днях от from до to, не включая последний. Повторный вопрос доходит до службы, только если изменился сам календарь.</summary>
    public async void Ask(DateTime from, DateTime to)
    {
        var question = (from, to, (object?)calendar.Events);
        if (question == _asked) return;
        _asked = question;
        var answer = calendar.Between(from, to);
        bool isLate = !answer.IsCompleted;
        var events = await answer;
        if (question != _asked) return; // тем временем спросили о другом
        _from = from;
        _days = [.. Enumerable.Range(0, (to - from).Days).Select(_ => new List<CalendarEvent>())];
        foreach (var item in events)
            for (var day = item.Start.Date < from ? from : item.Start.Date; day < to && CalendarFile.IsOn(item, day); day = day.AddDays(1)) _days[(day - from).Days].Add(item);
        if (isLate) refresh();
    }

    /// <returns>null, пока о таком дне служба не ответила.</returns>
    public IReadOnlyList<CalendarEvent>? On(DateTime day) => (day - _from).Days is var index and >= 0 && index < _days.Length ? _days[index] : null;
}
