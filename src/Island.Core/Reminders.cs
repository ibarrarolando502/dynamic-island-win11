namespace Island.Core;

/// <summary>
/// Напоминает о событиях, когда просят они сами: обычно за десять минут и в момент начала. О каждом разе говорит однажды, а если пора сказать
/// о нескольких событиях сразу, называет их по очереди.
/// </summary>
public sealed class Reminders
{
    /// <summary>Столько после начала о событии из чужого календаря ещё стоит сказать: компьютер мог спать, а раскрытая панель — занимать место.</summary>
    static readonly TimeSpan s_late = TimeSpan.FromMinutes(5);
    /// <summary>О своём событии просили напомнить сам остров, и промолчать о нём нельзя, даже если компьютер всё это время был выключен.</summary>
    public static readonly TimeSpan OwnLate = TimeSpan.FromHours(12);

    readonly List<(CalendarEvent Event, DateTime At)> _waiting = []; // о них сказать пора, но пока негде
    DateTime _seen; // всё, что должно было прозвучать до этого момента, уже прозвучало или ждёт очереди

    /// <param name="mark">Прежняя отметка, см. <see cref="Mark"/>.</param>
    public Reminders(DateTime mark) => _seen = mark;

    /// <summary>Обо всём, что было до этого момента, уже сказано. С него нужно продолжить после перезапуска.</summary>
    public DateTime Mark => _waiting.Count == 0 ? _seen : _waiting.Min(item => item.At).AddTicks(-1);

    /// <summary>Замечает события, о которых уже пора сказать.</summary>
    public void Collect(IReadOnlyList<CalendarEvent> events, DateTime now)
    {
        // Пока событие ждёт, его могут удалить, а само оно может и закончиться.
        _waiting.RemoveAll(item => DueAt(item.Event, now) is null || !events.Any(other => IsSame(other, item.Event)));
        foreach (var item in events)
            if (DueAt(item, now) is { } at && at > _seen && !IsWaitingFor(item)) _waiting.Add((item, at));
        // Часы ушли далеко назад (сменили пояс, исправили неверную дату): с прежней отметкой остров молчал бы, пока они её не догонят. После мелкой поправки повторяться незачем.
        if (now > _seen || _seen - now > s_late) _seen = now;
    }

    /// <summary>Кому-то пора напомнить, но пока негде.</summary>
    public bool IsWaiting => _waiting.Count > 0;

    bool IsWaitingFor(CalendarEvent item) => _waiting.Exists(other => IsSame(other.Event, item));

    /// <summary>Одно ли это событие. Своё после правки или перечитанного файла — уже другой предмет, хотя речь о том же.</summary>
    static bool IsSame(CalendarEvent a, CalendarEvent b) => a.Own is { } own ? own.Id == b.Own?.Id && a.Start == b.Start : a == b;

    /// <summary>Следующее событие, о котором пора сказать, или null.</summary>
    public CalendarEvent? Take()
    {
        if (_waiting.Count == 0) return null;
        var item = _waiting[0].Event;
        _waiting.RemoveAt(0);
        return item;
    }

    /// <summary>Скажет о событии ещё раз: прежнее напоминание никто не видел.</summary>
    public void Repeat(CalendarEvent item)
    {
        if (!IsWaitingFor(item)) _waiting.Add((item, _seen));
    }

    /// <summary>Когда проверить снова; null, если ждать нечего.</summary>
    public static DateTime? Next(IReadOnlyList<CalendarEvent> events, DateTime now)
    {
        DateTime? next = null;
        foreach (var item in events)
            foreach (int lead in item.Leads)
                if (item.Start.AddMinutes(-lead) is var at && at > now && !(at >= next)) next = at;
        return next;
    }

    /// <summary>Когда о событии должны были сказать в последний раз; null, если ещё рано или уже поздно.</summary>
    static DateTime? DueAt(CalendarEvent item, DateTime now)
    {
        DateTime? last = null;
        foreach (int lead in item.Leads)
            if (item.Start.AddMinutes(-lead) is var at && at <= now && !(at <= last)) last = at;
        if (last is not { } due) return null;
        var since = due > item.Start ? due : item.Start; // о событии на весь день говорят, когда оно уже началось
        return now - since < (item.Own is null ? s_late : OwnLate) ? due : null;
    }
}
