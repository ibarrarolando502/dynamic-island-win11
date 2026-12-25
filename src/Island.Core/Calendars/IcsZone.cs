namespace Island.Core.Calendars;

/// <summary>
/// Часовой пояс, на который ссылаются времена файла. Описан он обычно там же, но иногда ниже самих событий, а иногда и не описан вовсе.
/// </summary>
sealed class IcsZone
{
    /// <summary>Перевод часов.</summary>
    /// <param name="Time">По часам, которые шли до перевода.</param>
    public readonly record struct Shift(DateTime Time, TimeSpan Before, TimeSpan After);

    public static readonly IcsZone Utc = new() { _shifts = [default] };

    Shift[] _shifts = [];
    TimeZoneInfo? _system;

    /// <summary>Время неизвестного пояса считается местным.</summary>
    public bool IsKnown => _shifts.Length > 0 || _system is not null;

    /// <summary>Описание из самого файла.</summary>
    public void Define(List<Shift> shifts)
    {
        shifts.Sort((a, b) => a.Time.CompareTo(b.Time));
        _shifts = [.. shifts];
    }

    /// <summary>Описания в файле не нашлось: Outlook называет пояса так же, как Windows.</summary>
    public void Find(string name)
    {
        if (!IsKnown) TimeZoneInfo.TryFindSystemTimeZoneById(name, out _system);
    }

    /// <summary>
    /// Разница со всемирным временем. Часы, пропущенные весной, считаются по прежней разнице, а из повторённых осенью берутся первые:
    /// в обоих случаях перевода как будто ещё не было.
    /// </summary>
    public TimeSpan Offset(DateTime time, bool isUtc)
    {
        if (_system is { } system)
        {
            if (isUtc) return system.GetUtcOffset(DateTime.SpecifyKind(time, DateTimeKind.Utc));
            return system.IsAmbiguousTime(time) ? system.GetAmbiguousTimeOffsets(time).Max() : system.GetUtcOffset(time);
        }
        for (int i = _shifts.Length - 1; i >= 0; i--)
        {
            var (shift, before, after) = _shifts[i];
            if (isUtc) shift -= before;
            else if (after > before) shift += after - before;
            if (time >= shift) return after;
        }
        return _shifts[0].Before;
    }
}
