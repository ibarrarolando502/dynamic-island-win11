using System.Globalization;

namespace Island.Core.Calendars;

/// <summary>
/// Правило повторения (RRULE) от ежедневного до ежегодного. Считает в часах самого события и о поясах не знает,
/// поэтому перевод часов время суток не сдвигает.
/// </summary>
sealed class Recurrence
{
    enum Unit { Day, Week, Month, Year }

    /// <summary>С большими шагами вычисления вышли бы за пределы DateTime.</summary>
    const int LongestInterval = 1000;

    static readonly string[] s_dayNames = ["SU", "MO", "TU", "WE", "TH", "FR", "SA"]; // в порядке DayOfWeek

    Unit _unit;
    int _interval = 1, _count;
    int[] _months = [], _monthDays = [], _positions = [];
    (int Number, DayOfWeek Day)[] _weekDays = []; // номер 0 — каждый такой день, 2 — второй, -1 — последний
    DayOfWeek _weekStart = DayOfWeek.Monday;

    /// <summary>Последнее допустимое начало; null, если правило бессрочное или ограничено числом повторений.</summary>
    public IcsTime? Until { get; private set; }

    /// <param name="text">Заглавными буквами.</param>
    /// <returns>null, если правило испорчено или слишком необычное: чаще раза в день, по номерам недель или дней года, не по григорианскому календарю.</returns>
    public static Recurrence? Parse(ReadOnlySpan<char> text)
    {
        var rule = new Recurrence();
        bool hasUnit = false;
        foreach (string part in text.ToString().Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.Split('=') is not [var name, var value]) return null;
            bool isValid = true;
            switch (name)
            {
                case "FREQ":
                    int unit = Array.IndexOf(["DAILY", "WEEKLY", "MONTHLY", "YEARLY"], value);
                    hasUnit = isValid = unit >= 0;
                    rule._unit = (Unit)unit;
                    break;
                case "INTERVAL": isValid = TryRead(value, 1, LongestInterval, out rule._interval); break;
                case "COUNT": isValid = TryRead(value, 1, int.MaxValue, out rule._count); break;
                case "UNTIL": isValid = (rule.Until = IcsTime.Parse(value, null)) is not null; break;
                case "BYMONTH": isValid = TryReadList(value, 1, 12, out rule._months); break;
                case "BYMONTHDAY": isValid = TryReadList(value, -31, 31, out rule._monthDays); break;
                case "BYSETPOS": isValid = TryReadList(value, -366, 366, out rule._positions); break;
                case "BYDAY": isValid = TryReadDays(value, out rule._weekDays); break;
                case "WKST":
                    isValid = TryReadDays(value, out var start) && start.Length == 1;
                    if (isValid) rule._weekStart = start[0].Day;
                    break;
                case "RSCALE": isValid = value == "GREGORIAN"; break;
                case "BYSECOND" or "BYMINUTE" or "BYHOUR" or "BYYEARDAY" or "BYWEEKNO": return null;
            }
            if (!isValid) return null;
        }
        return hasUnit ? rule : null;
    }

    static bool TryRead(string text, int min, int max, out int value) =>
        int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value) && value >= min && value <= max;

    static bool TryReadList(string text, int min, int max, out int[] values)
    {
        var parts = text.Split(',', StringSplitOptions.TrimEntries);
        values = new int[parts.Length];
        for (int i = 0; i < parts.Length; i++)
            if (!TryRead(parts[i], min, max, out values[i]) || values[i] == 0) return false;
        return true;
    }

    static bool TryReadDays(string text, out (int Number, DayOfWeek Day)[] days)
    {
        var parts = text.Split(',', StringSplitOptions.TrimEntries); // Exchange пишет «MO, TU, WE»
        days = new (int, DayOfWeek)[parts.Length];
        for (int i = 0; i < parts.Length; i++)
        {
            string part = parts[i];
            int number = 0, day = part.Length < 2 ? -1 : Array.IndexOf(s_dayNames, part[^2..]);
            if (day < 0 || (part.Length > 2 && !TryRead(part[..^2], -53, 53, out number))) return false;
            days[i] = (number, (DayOfWeek)day);
        }
        return true;
    }

    /// <summary>
    /// Начала повторений от <paramref name="from"/> до <paramref name="to"/> включительно, по порядку. Первым всегда идёт
    /// само <paramref name="start"/>, даже если под правило оно не подходит. <see cref="Until"/> учитывает вызывающий: оно может быть записано по другим часам.
    /// </summary>
    public IEnumerable<DateTime> Between(DateTime start, DateTime from, DateTime to)
    {
        if (start >= from && start <= to) yield return start;
        int left = _count - 1;
        // Если повторения не нужно считать, прошлые можно не перебирать.
        for (int index = _count > 0 || from <= start ? 0 : IndexOf(start, from) / _interval * _interval; ; index += _interval)
        {
            var first = Period(start, index);
            if (first > to) yield break;
            int length = (Period(start, index + 1) - first).Days;
            int total = _positions.Length > 0 ? CountMatches(first, length, start) : 0;
            for (int i = 0, position = 0; i < length; i++)
            {
                var day = first.AddDays(i);
                if (!MatchesMonth(day, start))
                {
                    i += DateTime.DaysInMonth(day.Year, day.Month) - day.Day; // сразу к следующему месяцу
                    continue;
                }
                if (!Matches(day, start)) continue;
                position++;
                if (_positions.Length > 0 && !_positions.Contains(position) && !_positions.Contains(position - total - 1)) continue;

                var time = day + start.TimeOfDay;
                if (time <= start) continue;
                if (time > to || (_count > 0 && left-- == 0)) yield break;
                if (time >= from) yield return time;
            }
        }
    }

    /// <summary>Начало дня, недели, месяца или года, отстоящего от начала события на <paramref name="index"/> таких же.</summary>
    DateTime Period(DateTime start, int index) => _unit switch
    {
        Unit.Day => start.Date.AddDays(index),
        Unit.Week => start.Date.AddDays(7 * index - (start.DayOfWeek - _weekStart + 7) % 7),
        Unit.Month => new DateTime(start.Year, start.Month, 1).AddMonths(index),
        _ => new DateTime(start.Year + index, 1, 1),
    };

    int IndexOf(DateTime start, DateTime time) => _unit switch
    {
        Unit.Day => (time - Period(start, 0)).Days,
        Unit.Week => (time - Period(start, 0)).Days / 7,
        Unit.Month => (time.Year - start.Year) * 12 + time.Month - start.Month,
        _ => time.Year - start.Year,
    };

    int CountMatches(DateTime first, int length, DateTime start)
    {
        int count = 0;
        for (int i = 0; i < length; i++)
            if (Matches(first.AddDays(i), start)) count++;
        return count;
    }

    // Чего нет в правиле, берётся из начала события. Ежегодное правило только с днями недели говорит обо всех таких днях года.
    bool MatchesMonth(DateTime day, DateTime start) =>
        _months.Length > 0 ? _months.Contains(day.Month) : _unit != Unit.Year || (_weekDays.Length > 0 && _monthDays.Length == 0) || day.Month == start.Month;

    bool Matches(DateTime day, DateTime start)
    {
        if (!MatchesMonth(day, start)) return false;
        int monthLength = DateTime.DaysInMonth(day.Year, day.Month);
        if (_monthDays.Length > 0 && !_monthDays.Contains(day.Day) && !_monthDays.Contains(day.Day - monthLength - 1)) return false;
        if (_weekDays.Length == 0) return _monthDays.Length > 0 || _unit == Unit.Day || (_unit == Unit.Week ? day.DayOfWeek == start.DayOfWeek : day.Day == start.Day);

        // «Второй понедельник» бывает у месяца, а в ежегодном правиле без месяцев — у года.
        var (index, length) = _unit == Unit.Year && _months.Length == 0
            ? (day.DayOfYear - 1, DateTime.IsLeapYear(day.Year) ? 366 : 365)
            : (day.Day - 1, monthLength);
        foreach (var (number, weekDay) in _weekDays)
        {
            if (day.DayOfWeek != weekDay) continue;
            if (number == 0 || _unit < Unit.Month || number == index / 7 + 1 || number == -((length - 1 - index) / 7 + 1)) return true;
        }
        return false;
    }
}
