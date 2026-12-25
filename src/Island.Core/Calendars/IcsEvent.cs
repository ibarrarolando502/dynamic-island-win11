namespace Island.Core.Calendars;

/// <summary>Событие файла вместе с повторениями.</summary>
/// <param name="dates">Отдельные повторения (RDATE); у некоторых своя длительность.</param>
sealed class IcsEvent(IcsTime start, IcsTime? end, TimeSpan duration, Recurrence? rule, (IcsTime Start, TimeSpan? Length)[] dates)
{
    /// <summary>Часы события отличаются от местных самое большее на сутки с небольшим.</summary>
    static readonly TimeSpan s_zoneGap = TimeSpan.FromDays(2);

    public required string Title { get; init; }
    public required string Place { get; init; }

    /// <summary>Повторения, которые отменили или вместо которых в файле стоят отдельные события. Вторые известны, только когда он прочитан весь.</summary>
    public required IcsTime[] Excluded { get; set; }

    /// <summary>Событие, записанное в самом острове; null у событий из чужого календаря.</summary>
    public OwnEvent? Own { get; init; }

    /// <summary>Застанет ли хоть одно повторение этот промежуток местного времени. Пояса при этом могут быть ещё неизвестны.</summary>
    public bool IsWithin(DateTime from, DateTime to, Func<DateTime, DateTime> toLocal) => Occurrences(from - s_zoneGap, to + s_zoneGap, toLocal, s_zoneGap).Any();

    /// <summary>Повторения, которые к <paramref name="from"/> ещё не закончились, а начинаются раньше <paramref name="to"/>. Время местное.</summary>
    public IEnumerable<CalendarEvent> Between(DateTime from, DateTime to, Func<DateTime, DateTime> toLocal)
    {
        foreach (var (value, length) in Occurrences(from - s_zoneGap, to + s_zoneGap, toLocal))
        {
            // Конец тоже отсчитан по часам события: ночная смена кончается в одно и то же время и в ночь перевода часов.
            var begins = (start with { Value = value }).In(null, toLocal);
            var ends = (start with { Value = value + length }).In(null, toLocal);
            var item = new CalendarEvent(Title, Place, begins, ends > begins ? ends : begins, start.IsDate, Own);
            if (begins < to && CalendarFile.LeavesAt(item) > from) yield return item;
        }
    }

    /// <summary>Повторения по часам самого события.</summary>
    /// <param name="untilGap">На сколько мог сдвинуться срок повторений: пока пояс события неизвестен, срок пересчитан по местным часам.</param>
    IEnumerable<(DateTime Start, TimeSpan Length)> Occurrences(DateTime from, DateTime to, Func<DateTime, DateTime> toLocal, TimeSpan untilGap = default)
    {
        var length = end is { } time ? time.In(start.Zone, toLocal) - start.Value : duration;
        if (start.IsDate) length = TimeSpan.FromDays(Math.Max(1, length.Days)); // событие без конца занимает один день
        else if (length < TimeSpan.Zero) length = TimeSpan.Zero;

        var last = rule?.Until is { } until ? OnOwnClock(until, toLocal) + untilGap : to;
        var values = rule?.Between(start.Value, from - length, last < to ? last : to) ?? [start.Value];
        // Полночь вместо времени начала означает весь день: так Exchange иногда называет изменённое повторение.
        // Сюда же попадает всё выданное: дата из RDATE может совпасть с повторением по правилу.
        var skipped = Excluded.Length + dates.Length == 0 ? null : Excluded.Select(excluded => OnOwnClock(excluded, toLocal))
            .Select(time => time.TimeOfDay == default ? time + start.Value.TimeOfDay : time).ToHashSet();
        foreach (var value in values)
            if (value + length >= from && value <= to && skipped?.Add(value) != false) yield return (value, length);
        foreach (var date in dates)
        {
            var value = OnOwnClock(date.Start, toLocal);
            if (value + (date.Length ?? length) >= from && value <= to && skipped!.Add(value)) yield return (value, date.Length ?? length);
        }
    }

    /// <summary>Исключения и срок повторений бывают записаны по другим часам, чем само событие, или одной датой.</summary>
    DateTime OnOwnClock(IcsTime time, Func<DateTime, DateTime> toLocal)
    {
        if (start.IsDate) return (time.Zone != IcsZone.Utc ? time.Value : (time.Value.Minute % 15) switch
        {
            // День отмерен по часам календаря, а у компьютера они бывают другие. Полночь и последняя минута дня узнаются и так: пояса расходятся на целые четверти часа.
            0 => time.Value.AddHours(13), // 25 декабря по Москве Exchange пишет как 24-е, 21:00
            14 => time.Value.AddHours(-10.5),
            _ => toLocal(time.Value),
        }).Date;
        return time.IsDate ? time.Value + start.Value.TimeOfDay : time.In(start.Zone, toLocal);
    }
}
