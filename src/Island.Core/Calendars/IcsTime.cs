using System.Globalization;

namespace Island.Core.Calendars;

/// <summary>Время из файла и часы, по которым оно записано.</summary>
/// <param name="Zone">null у дат и у «плавающего» времени: оно одинаково на часах в любом поясе.</param>
readonly record struct IcsTime(DateTime Value, IcsZone? Zone, bool IsDate)
{
    // Годами вроде 0001 и 9999 пишут «всегда». С границами поближе вычисления не выйдут за пределы DateTime; раньше 1601 года не считает и Windows.
    static readonly DateTime s_earliest = new(1601, 1, 1), s_latest = new(2200, 1, 1);

    /// <summary>20261224, 20261224T153000 или, по всемирному времени, 20261224T153000Z.</summary>
    /// <returns>null, если записано не время.</returns>
    public static IcsTime? Parse(ReadOnlySpan<char> text, IcsZone? zone)
    {
        text = text.Trim();
        if (text.EndsWith('Z'))
        {
            text = text[..^1];
            zone = IcsZone.Utc;
        }
        bool isDate = text.Length == 8;
        if (!DateTime.TryParseExact(text, isDate ? "yyyyMMdd" : "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var value)) return null;
        value = value < s_earliest ? s_earliest : value > s_latest ? s_latest : value;
        return new(value, isDate ? null : zone, isDate);
    }

    /// <summary>P1DT2H30M, PT45M, P2W. Знак не учитывается: длительности меньше нуля не бывает.</summary>
    public static TimeSpan ParseDuration(ReadOnlySpan<char> text)
    {
        const long longest = 100L * 365 * 24 * 3600;
        long seconds = 0, number = 0;
        foreach (char letter in text)
        {
            if (char.IsAsciiDigit(letter)) number = Math.Min(10 * number + letter - '0', longest);
            else (seconds, number) = (seconds + number * letter switch { 'W' => 7 * 24 * 3600, 'D' => 24 * 3600, 'H' => 3600, 'M' => 60, 'S' => 1, _ => 0 }, 0);
        }
        return TimeSpan.FromSeconds(Math.Min(seconds, longest));
    }

    /// <summary>То же мгновение по другим часам; null — по местным.</summary>
    public DateTime In(IcsZone? zone, Func<DateTime, DateTime> toLocal)
    {
        if (Zone is not { IsKnown: true } || Zone == zone) return Value;
        var utc = Value - Zone.Offset(Value, isUtc: false);
        return zone is { IsKnown: true } ? utc + zone.Offset(utc, isUtc: true) : toLocal(utc);
    }
}
