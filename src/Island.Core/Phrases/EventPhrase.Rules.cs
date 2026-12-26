namespace Island.Core.Phrases;

// Повторения и напоминания: «каждый понедельник», «по будням», «раз в две недели», «напомни за час».
public sealed partial class EventPhrase
{
    const string Workdays = "FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR", Weekend = "FREQ=WEEKLY;BYDAY=SA,SU";

    /// <summary>«Каждое утро по будням», «по четвергам раз в две недели»: одно повторение, названное в двух местах.</summary>
    static Match? JoinRules(List<Match> found, List<Match?> used)
    {
        var rules = found.FindAll(match => match.Kind == Kind.Rule);
        var main = rules.Find(match => match.Rule!.Contains(";BY", StringComparison.Ordinal)) ?? rules.FirstOrDefault();
        foreach (var other in rules)
        {
            if (other == main) continue;
            used.Add(other);
            if (main!.Clock.Half == Half.Bare) main = main with { Clock = other.Clock };
            string[] parts = main.Rule!.Split(';', 2);
            if (parts.Length > 1 && !main.Rule.Contains("INTERVAL", StringComparison.Ordinal) && other.Rule!.StartsWith(parts[0] + ";INTERVAL", StringComparison.Ordinal)) main = main with { Rule = $"{other.Rule.Split(";BY")[0]};{parts[1]}" };
        }
        return main;
    }

    Match? ReadRule(int i)
    {
        if (ReadRepeat(i) is not { Rule: { } rule } found) return null;
        return ReadExcept(_words.Is(found.To, ",") ? found.To + 1 : found.To, rule) is var (rest, to) ? found with { To = to, Rule = rest } : found;
    }

    /// <summary>«Каждый день, кроме воскресенья»: по каким дням дело всё-таки повторяется.</summary>
    (string Rule, int To)? ReadExcept(int i, string? rule)
    {
        if (!_words.Is(i, "кроме") || rule is not ("FREQ=DAILY" or Workdays) || (_words.Is(i + 1, "выходных") ? new("BYDAY=SA,SU", i + 2, 2) : ReadWeekdays(i + 1)) is not { } except) return null;
        string[] days = rule == Workdays ? ["MO", "TU", "WE", "TH", "FR"] : ["MO", "TU", "WE", "TH", "FR", "SA", "SU"];
        string rest = string.Join(',', days.Except(DaysOf(except.Rule)));
        return rest.Length > 0 ? ("FREQ=WEEKLY;BYDAY=" + rest, except.To) : null;
    }

    Match? ReadRepeat(int i)
    {
        Match Every(int to, string rule, Clock clock = default) => new(Kind.Rule, i, to) { Rule = rule, Clock = clock };

        if (_words.Is(i, "ежедневно")) return Every(i + 1, "FREQ=DAILY");
        if (_words.Is(i, "еженедельно")) return ReadOn(i + 1) is var (days, to) ? Every(to, days) : Every(i + 1, "FREQ=WEEKLY");
        if (_words.Is(i, "ежемесячно")) return ReadMonthDay(i + 1) is var (number, end) ? Every(end, number) : Every(i + 1, "FREQ=MONTHLY");
        if (_words.Is(i, "ежегодно")) return Every(i + 1, "FREQ=YEARLY");
        if (_words.Is(i, "по"))
        {
            if (_words.Is(i + 1, "утрам")) return Every(i + 2, "FREQ=DAILY", new(9 * Hour, Half.Morning));
            if (_words.Is(i + 1, "вечерам")) return Every(i + 2, "FREQ=DAILY", new(19 * Hour, Half.Evening));
            return ReadOn(i) is var (on, after) ? Every(after, on) : null;
        }
        if (_words.Is(i, "в") && _words.Is(i + 1, "будни")) return Every(i + 2, Workdays);
        if (_words.Is(i, "в") && _words.Is(i + 1, "будние", "рабочие") && _words.Is(i + 2, "дни")) return Every(i + 3, Workdays);
        if (ReadTimetable(i) is { } listed) return listed;
        // «Уколы пять дней подряд»
        int days1 = i;
        if (ReadNumber(ref days1) is { } several and > 1 and < 1000 && _words.Is(days1, "дня", "дней") && _words.Is(days1 + 1, "подряд")) return Every(days1 + 2, $"FREQ=DAILY;COUNT={several}");
        // «Капли 3 раза в день до 6 августа»: сколько раз, говорит само название.
        if (_words[i].Number is > 0 and < 10 && _words.Is(i + 1, "раз", "раза") && _words.Is(i + 2, "в") && _words.Is(i + 3, "день", "сутки")) return Every(i + 4, "FREQ=DAILY") with { IsKept = true };

        // «5 числа каждого месяца», «1 и 15 числа каждого месяца», «квартплата до 10 каждый месяц»
        int k = i;
        if (ReadMonthDays(ref k) is { } numbers)
        {
            if (_words.Is(k, "каждого", "каждый") && _words.Is(k + 1, "месяца", "месяц")) return Every(k + 2, numbers);
            if (_words.Is(k, "ежемесячно")) return Every(k + 1, numbers);
        }
        k = _words.Is(i, "в", "во", "к", "каждый", "каждую", "каждое") ? i + 1 : i;
        if (ReadPlaced(k, isInMonth: false) is var (placed, next)) return Every(next, placed);
        // «В конце каждого месяца», «каждый последний день месяца»
        int? edge = Word(k) switch { "начале" => 1, "середине" => 15, "конце" or "концу" => -1, "последний" when _words.Is(k + 1, "день") => -1, _ => null };
        if (edge is { } date)
        {
            k += _words.Is(k, "последний") ? 2 : 1;
            if (_words.Is(k, "каждого") && _words.Is(k + 1, "месяца") || _words.Is(i, "каждый") && _words.Is(k, "месяца")) return Every(_words.Is(k, "каждого") ? k + 2 : k + 1, $"FREQ=MONTHLY;BYMONTHDAY={date}");
        }

        int j;
        if (_words.Is(i, "раз") && _words.Is(i + 1, "в")) j = i + 2;
        else if (_words.Is(i, "каждый", "каждую", "каждое", "каждые", "каждого")) j = i + 1;
        else return null;
        if (_words.Is(j, "будний", "рабочий") && _words.Is(j + 1, "день")) return Every(j + 2, Workdays);
        if (_words.Is(j, "будни")) return Every(j + 1, Workdays);
        if (_words.Is(j, "выходные")) return Every(j + 1, Weekend);
        if (_words.Is(j, "утро")) return Every(j + 1, "FREQ=DAILY", new(9 * Hour, Half.Morning));
        if (_words.Is(j, "вечер")) return Every(j + 1, "FREQ=DAILY", new(19 * Hour, Half.Evening));
        if (_words.Is(j, "ночь")) return Every(j + 1, "FREQ=DAILY", new(23 * Hour, Half.Night));
        if (_words.Is(j, "квартал")) return Every(j + 1, "FREQ=MONTHLY;INTERVAL=3");
        if (ReadWeekdays(j) is { } weekdays) return Every(weekdays.To, weekdays.Rule);
        if (PhraseWords.Place(Word(j)) == 2 && WeekdayAt(j + 1) is { } second) return Every(j + 2, $"FREQ=WEEKLY;INTERVAL=2;BYDAY={NameOf(second)}"); // «каждую вторую пятницу»
        k = j;
        if (ReadMonthDays(ref k) is { } dates) return Every(k, dates);
        if (ReadAmount(j) is not { Minutes: 0 } amount) return null; // чаще раза в день остров не повторяет
        if (amount is { Months: 1, Days: 0 } && ReadMonthDay(amount.To) is var (of, over)) return Every(over, of);
        string rule = amount switch
        {
            { Months: >= 12 } => "FREQ=YEARLY" + Interval(amount.Months / 12),
            { Months: > 0 } => "FREQ=MONTHLY" + Interval(amount.Months),
            { Days: > 0 } when amount.Days % 7 == 0 => "FREQ=WEEKLY" + Interval(amount.Days / 7),
            _ => "FREQ=DAILY" + Interval(amount.Days),
        };
        // «Раз в две недели по вторникам и четвергам»
        if (rule.StartsWith("FREQ=WEEKLY", StringComparison.Ordinal) && ReadOn(amount.To) is var (names, until)) return Every(until, rule + names["FREQ=WEEKLY".Length..]);
        return Every(amount.To, rule);

        static string Interval(int count) => count > 1 ? $";INTERVAL={count}" : "";
    }

    /// <summary>«По будням», «по выходным», «по вторникам и четвергам», «по пн-пт».</summary>
    (string Rule, int To)? ReadOn(int i)
    {
        if (!_words.Is(i, "по")) return null;
        if (_words.Is(i + 1, "будням")) return (Workdays, i + 2);
        if (_words.Is(i + 1, "будним", "рабочим") && _words.Is(i + 2, "дням")) return (Workdays, i + 3);
        if (_words.Is(i + 1, "выходным")) return (Weekend, _words.Is(i + 2, "дням") ? i + 3 : i + 2);
        if (Word(i + 1) is not ([.., 'а' or 'я', 'м'] or { Length: <= 4 })) return null; // «по пятницу» — это срок
        return ReadTimetable(i + 1) is { Rule: { } rule } listed ? (rule, listed.To) : ReadWeekdays(i + 1);
    }

    /// <summary>«Каждый месяц 5 числа», «каждый месяц в первый понедельник»: день относится к повторению.</summary>
    (string Rule, int To)? ReadMonthDay(int i) =>
        ReadMonthDays(ref i) is { } days ? (days, i) : ReadPlaced(_words.Is(i, "в", "во") ? i + 1 : i, isInMonth: true);

    /// <summary>«5 числа», «1 и 15 числа», «20-25 числа»: у промежутка важно начало.</summary>
    string? ReadMonthDays(ref int i)
    {
        bool isDeadline = _words.Is(i, "до", "к");
        int j = isDeadline ? i + 1 : i;
        if (ReadDayNumber(ref j, isIn: false, isAfterPreposition: true) is not { HasMonth: false } first) return null;
        bool isPair = _words.Is(j, "и");
        if (!isPair && !IsDash(j))
        {
            if (!first.IsMarked && !isDeadline) return null;
            i = j;
            return $"FREQ=MONTHLY;BYMONTHDAY={first.Day}";
        }
        j++;
        if (ReadDayNumber(ref j, isIn: false) is not { HasMonth: false, IsMarked: true } second) return null;
        i = j;
        return $"FREQ=MONTHLY;BYMONTHDAY={first.Day}" + (isPair && second.Day != first.Day ? $",{second.Day}" : "");
    }

    /// <summary>«Первый понедельник месяца», «последнюю пятницу каждого месяца».</summary>
    /// <param name="isInMonth">Месяц уже назван: «каждый месяц в первый понедельник».</param>
    (string Rule, int To)? ReadPlaced(int i, bool isInMonth)
    {
        if (PhraseWords.Place(Word(i)) is not { } place || WeekdayAt(i + 1) is not { } day) return null;
        string rule = $"FREQ=MONTHLY;BYDAY={place}{NameOf(day)}";
        if (isInMonth) return (rule, i + 2);
        int to = _words.Is(i + 2, "каждого") ? i + 3 : i + 2;
        return _words.Is(to, "месяца") ? (rule, to + 1) : null;
    }

    /// <summary>Как в расписании: «пн-пт», «пн ср пт», «вторник, четверг». Один день без предлога — ещё не повторение.</summary>
    Match? ReadTimetable(int i)
    {
        if (WeekdayAt(i) is not { } first || _words.Is(i - 1, "с", "со")) return null;
        Weekdays listed;
        if (IsDash(i + 1) && WeekdayAt(i + 2) is { } last && last != first)
        {
            int length = (last - first + 7) % 7 + 1;
            listed = new(RuleOf(Enumerable.Range(0, length).Select(day => (IndexOf(first) + day) % 7)), i + 3, length);
        }
        else if (ReadWeekdays(i) is { Count: > 1 } several) listed = several;
        else return null;
        // «Сб-вс на даче»: без часов это не расписание, а ближайшие дни.
        bool isRow = listed.Rule != Workdays && DaysOf(listed.Rule).ToHashSet().SetEquals(Enumerable.Range(0, listed.Count).Select(shift => NameOf((DayOfWeek)(((int)first + shift) % 7))));
        return new(Kind.Rule, i, listed.To) { Rule = listed.Rule, Other = isRow ? new(Kind.Day, i, listed.To, 4) { Date = Ahead(first), Last = Ahead(first).AddDays(listed.Count - 1) } : null };
    }

    static string[] DaysOf(string rule) => rule[(rule.IndexOf("BYDAY=", StringComparison.Ordinal) + "BYDAY=".Length)..].Split(',');

    static string RuleOf(IEnumerable<int> days) => $"FREQ=WEEKLY;BYDAY={string.Join(',', days.Order().Distinct().Select(day => NameOf((DayOfWeek)((day + 1) % 7))))}";

    readonly record struct Weekdays(string Rule, int To, int Count)
    {
        public static implicit operator (string, int)(Weekdays days) => (days.Rule, days.To);
    }

    /// <summary>«Понедельник», «вторникам и четвергам», «пн, ср, пт».</summary>
    Weekdays? ReadWeekdays(int i)
    {
        var days = new List<int>();
        int to = i;
        for (int j = i; WeekdayAt(j) is { } day;)
        {
            days.Add(IndexOf(day));
            to = j + 1;
            j = _words.Is(to, ",") ? to + 1 : to;
            if (_words.Is(j, "и")) j++;
            if (_words.Is(j, "по", "каждый", "каждую", "каждое") && WeekdayAt(j + 1) is not null) j++;
        }
        return days.Count == 0 ? null : new(RuleOf(days), to, days.Distinct().Count());
    }

    // ---- Напоминания ----

    /// <summary>«Накануне вечером»: за сколько это минут, станет ясно, когда известно начало.</summary>
    const int EveningBefore = -1;

    /// <summary>«Напомни за час», «с напоминанием за 15 минут», «за 10 минут напомни», «без напоминания», а после названных часов и «напомни в 14».</summary>
    /// <param name="hasClock">Часы самого события уже названы.</param>
    Match? ReadLead(int i, bool hasClock)
    {
        if (_words.Is(i, "без") && _words.Is(i + 1, "напоминания", "напоминаний") || _words.Is(i, "не") && _words.Is(i + 1, "напоминай", "напоминать")) return new(Kind.Lead, i, i + 2);
        if (_words.Is(i, "напоминать") && _words.Is(i + 1, "не") && _words.Is(i + 2, "надо", "нужно")) return new(Kind.Lead, i, i + 3);
        if (_words.Is(i, "за") && ReadLeads(i, i) is { } early && _words.Is(early.To, "напомни", "напомните", "напомнить")) return early with { To = early.To + 1 };
        int j = i;
        if (_words.Is(j, "и", "с", ",")) j++;
        if (!_words.Is(j, "напомни", "напомните", "напомнить", "напоминание", "напоминанием", "напоминания", "напоминаниями", "напоминай", "напоминать", "предупреди", "предупредить", "предупредите", "уведоми", "уведомить")) return null;
        if (_words.Is(j, "предупредите") && j > 0) return null; // «если не сможете прийти, предупредите за сутки»: просят не остров
        j++;
        if (_words.Is(j, "мне", "меня", "нам")) j++;
        // «Напомни за неделю до 8 марта купить билеты»: день названного дня только отсчитан, а само напоминание раньше.
        if (_words.Is(j, "за") && ReadAmount(j + 1) is { Minutes: 0 } amount && _words.Is(amount.To, "до") && ReadDay(amount.To) is { Kind: Kind.Day } day)
            return day with { From = i, Weight = 6, Date = day.Date.AddMonths(-amount.Months).AddDays(-amount.Days), IsDeadline = false };
        if (ReadLeads(i, j) is { } leads) return leads;
        // «Завтра в 15 врач, напомни в 14»
        if (!hasClock) return null;
        // «Завтра в 10 врач, напомни сегодня вечером»
        var on = ReadDay(j) is { Kind: Kind.Day, Rule: null, Last: null } said ? said : null;
        var clock = ReadClock(on?.To ?? j, isAfterDay: on is not null) ?? ReadPart(on?.To ?? j, isAfterDay: on is not null);
        if (clock is null && on is null || clock is { Until: not null }) return null;
        return new(Kind.Lead, i, clock?.To ?? on!.To) { Clock = clock?.Clock ?? new(Morning, Half.Exact), Date = on?.Date ?? default, Leads = [0] };
    }

    /// <summary>«За час», «за день и за час до начала», «накануне».</summary>
    /// <param name="from">Откуда начинается всё место вместе с просьбой напомнить.</param>
    Match? ReadLeads(int from, int i)
    {
        if (_words.Is(i, "накануне")) return _words.Is(i + 1, "вечером") ? new(Kind.Lead, from, i + 2) { Leads = [EveningBefore] } : new(Kind.Lead, from, i + 1) { Leads = [WholeDay] };
        var leads = new List<int>();
        int to = i;
        while (_words.Is(i, "за") && ReadAmount(i + 1) is { } amount)
        {
            leads.Add(amount.Minutes + (amount.Days + 30 * amount.Months) * WholeDay);
            i = to = amount.To;
            if (_words.Is(i, "и", ",")) i++;
        }
        if (leads.Count == 0) return null;
        // «Напомни за час до начала», но «напомни за час до встречи с врачом»: там названо само дело.
        if (_words.Is(to, "до")) to += _words.Is(to + 1, "начала", "события", "этого", "него", "нее") || (_words.Is(to + 1, "встречи") && !_words.IsWord(to + 2)) ? 2 : 1;
        return new(Kind.Lead, from, to) { Leads = [.. leads] };
    }

    /// <summary>За сколько минут до начала напомнить. Если не сказано, об обычном событии — за десять минут и в начале, а о том, что просили напомнить, только в срок.</summary>
    static int[] LeadsOf(Match? lead, DateTime start, bool isAllDay, bool isReminder)
    {
        if (lead is null) return isAllDay ? [-Morning] : isReminder ? [0] : [10, 0];
        if (lead.Leads.Length == 0) return [];
        // О событии на весь день напоминают в девять утра: в его начале или за столько же дней.
        if (isAllDay) return [.. lead.Leads.Select(minutes => minutes == EveningBefore ? WholeDay : (minutes + WholeDay - 1) / WholeDay * WholeDay).Where(minutes => minutes > 0).Select(minutes => minutes - Morning), -Morning];
        int minute = (int)start.TimeOfDay.TotalMinutes;
        if (lead.Date != default) return (int)(start - lead.Date.AddMinutes(MinuteOf(lead.Clock.Minute, lead.Clock.Half))).TotalMinutes is > 0 and var early ? [early, 0] : [10, 0];
        if (lead.Clock != default)
        {
            // Из двух половин суток та, что ближе к началу, но раньше него.
            int at = MinuteOf(lead.Clock.Minute, lead.Clock.Half is Half.Bare ? Half.Exact : lead.Clock.Half) % WholeDay;
            if (lead.Clock.Half == Half.Bare && at < 12 * Hour && at + 12 * Hour < minute) at += 12 * Hour;
            return at < minute ? [minute - at, 0] : [10, 0];
        }
        return [.. lead.Leads.Select(minutes => minutes == EveningBefore ? minute + 5 * Hour : minutes).Where(minutes => minutes > 0), 0];
    }
}
