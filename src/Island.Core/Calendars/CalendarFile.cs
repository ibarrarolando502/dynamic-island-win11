namespace Island.Core.Calendars;

/// <summary>
/// Календарь из файла iCalendar (RFC 5545). Хранит только то, что ещё понадобится, прошлый месяц и год вперёд, и пересчитывает события
/// на любой момент без повторного чтения файла. После чтения не меняется, поэтому спрашивать его можно из любых потоков.
/// </summary>
public sealed class CalendarFile
{
    /// <summary>Больше показать всё равно негде.</summary>
    internal const int MaxEvents = 1000;

    readonly DateTime _from, _to;
    readonly Func<DateTime, DateTime> _toLocal;
    readonly List<IcsEvent> _events;

    CalendarFile(DateTime from, DateTime to, Func<DateTime, DateTime> toLocal, List<IcsEvent> events) => (_from, _to, _toLocal, _events) = (from, to, toLocal, events);

    /// <param name="read">Заполняет массив с начала и говорит, сколько прочитано; ноль — файл кончился.</param>
    /// <param name="now">Местное время.</param>
    /// <param name="toLocal">Переводит всемирное время в местное. Понадобится и после чтения.</param>
    /// <returns>null, если это не календарь.</returns>
    /// <exception cref="EndOfStreamException">Файл оборвался на середине.</exception>
    public static CalendarFile? Read(Func<byte[], int> read, DateTime now, Func<DateTime, DateTime> toLocal)
    {
        var (from, to) = Range(now);
        return new IcsParser(new IcsReader(read), from, to, toLocal).Parse() is { } events ? new(from, to, toLocal, events) : null;
    }

    /// <summary>
    /// Прошлый месяц, нынешний и двенадцать следующих. На экране месяц занимает шесть недель, поэтому перед первым нужны ещё шесть дней,
    /// а после последнего — четырнадцать.
    /// </summary>
    static (DateTime From, DateTime To) Range(DateTime now)
    {
        var month = new DateTime(now.Year, now.Month, 1);
        return (month.AddMonths(-1).AddDays(-6), month.AddMonths(13).AddDays(14));
    }

    /// <summary>
    /// Хватит ли прочитанного на этот момент. Нет, если начался другой месяц или перевели сами часы компьютера: тогда файл нужен заново,
    /// даже если на сервере он не менялся.
    /// </summary>
    public bool Covers(DateTime now) => Range(now) == (_from, _to);

    /// <summary>Известны ли события этого дня: остальные при чтении отброшены.</summary>
    public bool Knows(DateTime day) => day >= _from && day < _to;

    /// <summary>События, которые ещё не закончились, на два месяца вперёд, по времени начала.</summary>
    public List<CalendarEvent> Events(DateTime now) => Nearest(Between(now, LastDay(now)));

    /// <summary>
    /// События, которые к from ещё не закончились, а начинаются раньше to, по времени начала. Неизвестные дни остаются пустыми:
    /// без этого там были бы видны одни повторяющиеся события, как будто других нет.
    /// </summary>
    public List<CalendarEvent> Between(DateTime from, DateTime to)
    {
        if (from < _from) from = _from;
        if (to > _to) to = _to;
        return Arrange(_events.SelectMany(item => item.Between(from, to, _toLocal)));
    }

    /// <summary>Задачи, которые не сделали вовремя; недавние первыми.</summary>
    public List<CalendarEvent> Overdue(DateTime now) =>
        [.. _events.Select(item => item.Overdue(_from, now.Date, _toLocal)).OfType<CalendarEvent>()
            .OrderByDescending(task => task.Start).ThenBy(task => task.Title, StringComparer.Ordinal).ThenBy(task => task.Id, StringComparer.Ordinal).Take(MaxEvents)];

    /// <summary>Собирает события в один список по времени начала. Задачи на день стоят после его событий: у тех есть часы.</summary>
    public static List<CalendarEvent> Arrange(IEnumerable<CalendarEvent> items)
    {
        // Нелепый файл может дать и миллионы повторений.
        var events = items.Take(10 * MaxEvents).ToList();
        events.Sort(Compare);
        return events;
    }

    /// <summary>То же для списка ближайших. Дни месяца так обрезать нельзя: последние выглядели бы свободными.</summary>
    public static List<CalendarEvent> Nearest(IEnumerable<CalendarEvent> items)
    {
        var events = Arrange(items);
        if (events.Count > MaxEvents) events.RemoveRange(MaxEvents, events.Count - MaxEvents);
        return events;
    }

    /// <summary>Порядок полный, чтобы одинаковые наборы событий и в списке стояли одинаково.</summary>
    static int Compare(CalendarEvent a, CalendarEvent b)
    {
        int order = PlaceOf(a).CompareTo(PlaceOf(b));
        if (order == 0) order = a.End.CompareTo(b.End);
        if (order == 0) order = string.CompareOrdinal(a.Title, b.Title);
        if (order == 0) order = string.CompareOrdinal(a.Place, b.Place);
        return order != 0 ? order : string.CompareOrdinal(a.Id, b.Id);

        static DateTime PlaceOf(CalendarEvent item) => item.IsDayTask ? item.Start.AddDays(1).AddTicks(-1) : item.Start;
    }

    /// <summary>
    /// Когда событие уходит из списка. Событие без длительности остаётся ещё на пять минут: столько ждёт своей очереди напоминание о его начале.
    /// </summary>
    public static DateTime LeavesAt(CalendarEvent item) => item.End > item.Start ? item.End : item.Start.AddMinutes(5);

    /// <summary>Идёт ли событие в этот день хоть часть времени.</summary>
    public static bool IsOn(CalendarEvent item, DateTime day) => item.Start < day.AddDays(1) && (item.Start >= day || item.End > day);

    /// <summary>До какого дня нужны ближайшие события.</summary>
    public static DateTime LastDay(DateTime now) => now.Date.AddMonths(2);
}
