namespace Island.Core;

/// <summary>Слова о событии: как оно повторяется, когда о нём напомнят и сколько до него осталось.</summary>
public static class EventText
{
    const int Hour = 60, Day = 24 * Hour, Morning = 9 * Hour;

    // Понедельник первым, как в правилах повторения.
    static readonly string[] s_days = ["MO", "TU", "WE", "TH", "FR", "SA", "SU"];
    static readonly string[] s_every = ["каждый", "каждый", "каждую", "каждый", "каждую", "каждую", "каждое"];
    static readonly string[] s_names = ["понедельник", "вторник", "среду", "четверг", "пятницу", "субботу", "воскресенье"];
    /// <summary>Каждый первый понедельник, каждую последнюю пятницу.</summary>
    static readonly string[][] s_places = [["первый", "первую", "первое"], ["второй", "вторую", "второе"], ["третий", "третью", "третье"], ["четвёртый", "четвёртую", "четвёртое"], ["последний", "последнюю", "последнее"]];
    static readonly string[] s_on = ["понедельникам", "вторникам", "средам", "четвергам", "пятницам", "субботам", "воскресеньям"];
    static readonly string[] s_brief = ["пн", "вт", "ср", "чт", "пт", "сб", "вс"];
    static readonly string[] s_englishDays = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"], s_englishPlaces = ["first", "second", "third", "fourth", "last"];
    static readonly string[] s_englishMonths = ["January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December"];
    static readonly string[] s_months = ["января", "февраля", "марта", "апреля", "мая", "июня", "июля", "августа", "сентября", "октября", "ноября", "декабря"];

    /// <summary>«Каждый понедельник», «По будням», «Каждые 2 недели по пятницам», «Каждый день до 10 января», «5 дней подряд».</summary>
    /// <param name="rule">Правило, которое составил <see cref="Phrases.EventPhrase"/>. В файле может оказаться и чужое, посложнее: о таком сказано только главное.</param>
    /// <param name="isShort">Для узкого места: «По пн, ср и пт».</param>
    public static string Repeat(string rule, bool isShort = false)
    {
        var parts = new Dictionary<string, string>();
        foreach (string part in rule.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) parts[part.Split('=')[0].Trim()] = part.Split('=')[^1].Trim();
        int interval = parts.TryGetValue("INTERVAL", out string? step) ? int.Parse(step) : 1;
        string[] names = parts.TryGetValue("BYDAY", out string? list) ? list.Split(',', StringSplitOptions.TrimEntries) : [];
        int[] days = [.. names.Select(name => Array.IndexOf(s_days, name[^2..]))], places = [.. names.Select(name => name.Length > 2 ? int.Parse(name[..^2]) : 0)];
        int[] numbers = parts.TryGetValue("BYMONTHDAY", out string? dates) ? [.. dates.Split(',').Select(int.Parse)] : [];
        bool isOwn = parts.Keys.All(key => key is "FREQ" or "INTERVAL" or "BYDAY" or "BYMONTHDAY" or "COUNT" or "UNTIL")
            && (numbers.All(number => number > 0) || numbers is [-1] && interval == 1) && (numbers.Length == 0 || days.Length == 0 && parts["FREQ"] == "MONTHLY")
            && (places.All(place => place == 0) || places is [>= -1 and <= 4] && interval == 1 && parts["FREQ"] == "MONTHLY") && (interval == 1 || !parts.ContainsKey("COUNT"))
            && (!parts.TryGetValue("COUNT", out string? times) || (days.Length > 0 ? times == $"{days.Length}" : rule.StartsWith("FREQ=DAILY;COUNT", StringComparison.Ordinal)));
        if (IsEnglish) return InEnglish();
        string every = parts["FREQ"] switch
        {
            "DAILY" => Every("каждый день", "день", "дня", "дней"),
            "WEEKLY" => Every("каждую неделю", "неделю", "недели", "недель"),
            "MONTHLY" => Every("каждый месяц", "месяц", "месяца", "месяцев"),
            _ => Every("каждый год", "год", "года", "лет"),
        };
        string text = !isOwn ? every
            : parts.TryGetValue("COUNT", out string? count)
                ? days.Length > 0 ? Join([.. days.Select(day => (day == 1 ? "во " : "в ") + s_names[day])]) : $"{DayText.Count(int.Parse(count))} подряд"
            : numbers is [-1] ? "каждый последний день месяца"
            : numbers.Length > 0 ? $"{every} {Join([.. numbers.Select(number => $"{number}-го")])} числа"
            : days.Length == 0 ? every
            : places[0] != 0 ? $"{s_every[days[0]]} {PlaceOf(places[0], days[0])} {(isShort ? s_brief : s_names)[days[0]]} месяца" // без «месяца» каждый второй понедельник — это раз в две недели
            : interval > 1 ? $"{every} {On()}"
            : days.Length > 1 ? On()
            : $"{s_every[days[0]]} {s_names[days[0]]}";
        if (parts.TryGetValue("UNTIL", out string? until)) text += $" до {int.Parse(until[6..8])} {s_months[int.Parse(until[4..6]) - 1]}";
        return char.ToUpperInvariant(text[0]) + text[1..];

        string Every(string single, string one, string few, string many) =>
            interval == 1 ? single : (DayText.IsOne(interval) ? single.Split(' ')[0] : "каждые") + $" {DayText.Count(interval, one, few, many)}";

        string On() => days switch
        {
            [0, 1, 2, 3, 4] => "по будням",
            [5, 6] => "по выходным",
            _ => "по " + Join([.. days.Select(day => isShort ? s_brief[day] : s_on[day])]),
        };

        // Every Monday, On weekdays, Every 2 weeks on Fridays, On the first Monday of every month, Every day until January 10, 5 days in a row.
        string InEnglish()
        {
            string unit = parts["FREQ"] switch { "DAILY" => "day", "WEEKLY" => "week", "MONTHLY" => "month", _ => "year" }, every = interval == 1 ? $"every {unit}" : $"every {interval} {unit}s";
            string text = !isOwn ? every
                : parts.TryGetValue("COUNT", out string? count)
                    ? days.Length > 0 ? "on " + Join([.. days.Select(day => s_englishDays[day])]) : DayText.Count(int.Parse(count)) + " in a row"
                : numbers is [-1] ? "on the last day of every month"
                : numbers.Length > 0 ? $"{every} on the {Join([.. numbers.Select(Nth)])}"
                : days.Length == 0 ? every
                : places[0] != 0 ? $"on the {s_englishPlaces[places[0] > 0 ? places[0] - 1 : ^1]} {s_englishDays[days[0]]} of every month"
                : interval > 1 ? $"{every} {On()}"
                : days.Length > 1 ? On()
                : $"every {s_englishDays[days[0]]}";
            if (parts.TryGetValue("UNTIL", out string? until)) text += $" until {s_englishMonths[int.Parse(until[4..6]) - 1]} {int.Parse(until[6..8])}";
            return char.ToUpperInvariant(text[0]) + text[1..];

            string On() => days switch
            {
                [0, 1, 2, 3, 4] => "on weekdays",
                [5, 6] => "on weekends",
                _ => "on " + Join([.. days.Select(day => isShort && days.Length > 1 ? s_englishDays[day][..3] : s_englishDays[day] + "s")]),
            };
        }

        static string Nth(int number) => number + (number % 100 is >= 11 and <= 13 ? "th" : (number % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });
    }

    static string PlaceOf(int number, int day) => s_places[number > 0 ? number - 1 : ^1][s_every[day] switch { "каждый" => 0, "каждую" => 1, _ => 2 }];

    static string Join(string[] items) => items.Length == 1 ? items[0] : string.Join(", ", items[..^1]) + L(" и ", " and ") + items[^1];

    /// <summary>«Напомню за 10 минут и в момент начала».</summary>
    /// <param name="leads">За сколько минут до начала; у события на весь день счёт идёт от полуночи.</param>
    /// <param name="hasLength">false, если это не событие, а просьба напомнить.</param>
    /// <param name="morning">Как назвать девять часов утра.</param>
    public static string Reminder(IReadOnlyList<int> leads, bool isAllDay, bool hasLength, string morning)
    {
        if (leads.Count == 0) return L("Без напоминания", "No reminder");
        if (IsEnglish) return "Reminder " + Join([.. leads.Select(lead => isAllDay
            ? lead <= 0 ? $"in the morning, at {morning}" : lead + Morning == Day ? "the day before" : $"{Length(lead + Morning)} before"
            : lead > 0 ? $"{Length(lead)} before" : hasLength ? "at the start" : "at that time")]);
        return "Напомню " + Join([.. leads.Select(lead => isAllDay
            ? lead <= 0 ? $"утром, в {morning}" : lead + Morning == Day ? "накануне" : $"за {Length(lead + Morning)}"
            : lead > 0 ? $"за {Length(lead)}" : hasLength ? "в момент начала" : "в это время")]);
    }

    /// <summary>«10 минут», «час», «1 час 30 минут», «2 дня»: в том падеже, который нужен после «за» и «через».</summary>
    public static string Length(int minutes)
    {
        if (minutes == Hour) return L("час", "1 hour");
        if (minutes == Day) return L("день", "1 day");
        if (minutes % Day == 0) return DayText.Count(minutes / Day);
        string hours = DayText.Count(minutes / Hour, "час", "часа", "часов", "hour", "hours"), rest = DayText.Count(minutes % Hour, "минуту", "минуты", "минут", "minute", "minutes");
        return minutes < Hour ? rest : minutes % Hour == 0 ? hours : $"{hours} {rest}";
    }

    /// <summary>Что сказать о времени события в самом напоминании: «Через 10 минут», «Завтра», «Началось». Сами часы стоят рядом, крупно.</summary>
    public static string When(CalendarEvent item, DateTime now)
    {
        int minutes = (int)Math.Ceiling((item.Start - now).TotalMinutes); // не Round: за полминуты до начала он дал бы «Начинается сейчас», а потом то же прозвучало бы ещё раз
        if (item.IsAllDay || minutes > 12 * Hour) return DayText.Distance(item.Start, now);
        if (minutes > 0) return L("Через ", "In ") + Length(minutes);
        bool hasLength = item.End > item.Start;
        if (minutes == 0) return hasLength ? L("Начинается сейчас", "Starting now") : L("Сейчас", "Now");
        return (hasLength ? L("Началось", "Started") : L("Было", "It was")) + (item.Start.Date < now.Date ? L(" вчера", " yesterday") : "");
    }
}
