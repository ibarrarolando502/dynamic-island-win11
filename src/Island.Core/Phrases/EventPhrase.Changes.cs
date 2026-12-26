using Island.Core.Calendars;

namespace Island.Core.Phrases;

// Каким событие станет после просьбы.
public sealed partial class EventPhrase
{
    static readonly TimeSpan s_hour = TimeSpan.FromHours(1);

    EventEdit? Build(Act act, Wish wish, Candidate candidate, bool isShown)
    {
        var item = candidate.Item;
        var own = item.Own!;
        bool isSeries = IsAboutAll(act, wish, candidate, isShown);

        // «Не напоминай про таблетки»: событие, которое само лишь напоминание, без него ни к чему.
        bool isReminder = item.End == item.Start;
        // «Убери напоминания у планёрки» — только их, а «убери напоминалку оплатить интернет» — её саму.
        bool isOff = wish.Has(Act.Delete) && (_words.Has(["напоминания ", "напоминаний ", "напоминалки "]) || _words.Has(["напоминан", "напоминал", "ремайндер"]) && !own.Title.Split(' ')[0].EndsWith("ть", StringComparison.Ordinal));
        if (act == Act.Remind && wish.IsSilent && isReminder) act = Act.Delete;
        else if (act == Act.Delete && isOff && !isReminder) (act, wish.IsSilent) = (Act.Remind, true);

        if (act == Act.Delete)
        {
            // «Удали все тренировки на следующей неделе»
            if (own.Rule is not null && candidate.IsDayNamed && wish.IsAll && wish.Found.Find(match => match is { Kind: Kind.Day, Week: not null } or { Kind: Kind.Day, Last: not null }) is { } range
                && new OwnCalendar(own).Between(SpanOf(range).From, SpanOf(range).To).ToList() is { Count: > 1 } several) return new(EditKind.Delete, several);
            // «Отмени тренировку во вторник и в четверг»
            if (wish.Found.Find(IsSeveral) is { } named && SpansOf(named, wish).SelectMany(span => new OwnCalendar(own).Between(span.From, span.To)).Where(other => CalendarFile.LeavesAt(other) > _instant).ToList() is { Count: > 1 } each) return new(EditKind.Delete, each);
            var single = new EventEdit(EditKind.Delete, [item], isSeries);
            return own.Rule is null ? single : single with { Other = single with { IsSeries = !isSeries } };
        }

        var edit = Change(isSeries);
        if (edit is null || own.Rule is null || act == Act.Repeat) return edit ?? new(EditKind.Ask, [item]) { Question = EditQuestion.How };
        return edit with { Other = Change(!isSeries) };

        EventEdit? Change(bool isAll)
        {
            // Серия меняется с ближайшего повторения: прошедшие уже не изменить.
            var first = isAll && own.Rule is not null ? (wish.Since is { } since && since > _instant ? new OwnCalendar(own).Between(since, since + s_far).FirstOrDefault(other => other.Start >= since) : Upcoming(own)) ?? item : item;
            var current = new EventPlan(own.Title, first.Start, first.End, first.IsAllDay, isAll ? own.Rule : null, own.Leads);
            var after = act switch
            {
                Act.Rename => (wish.Name ?? Swapped(current.Title, wish)) is { } name ? current with { Title = name } : null,
                Act.Remind => current with { Leads = LeadsFor(first, wish) },
                Act.Repeat => Repeated(current, wish),
                Act.Stretch => Stretched(current, wish),
                _ => Moved(current, wish, candidate.Target),
            };
            if (after is null) return null;
            if (isAll && act == Act.Move && own.Rule is not null)
            {
                if (after.Start.Date != first.Start.Date)
                {
                    if (ShiftRule(own.Rule, first.Start, after.Start) is not { } rule) return null;
                    after = after with { Rule = rule };
                }
                // Новые часы сегодня могли уже пройти: тогда по-новому пойдёт со следующего раза.
                if (after.Start <= _now && new OwnCalendar(own).Between(first.Start.AddMinutes(1), first.Start + s_far).FirstOrDefault(other => other.Start > first.Start) is { } next)
                {
                    var delta = next.Start.Date - first.Start.Date;
                    (first, after) = (next, after with { Start = after.Start + delta, End = after.End + delta });
                }
            }
            bool isSame = after.Title == current.Title && after.Start == current.Start && after.End == current.End && after.IsAllDay == current.IsAllDay && after.Rule == current.Rule && after.Leads.SequenceEqual(current.Leads);
            return isSame ? null : new(EditKind.Change, [first], isAll, after);
        }
    }

    /// <summary>Обо всех ли повторениях просьба, если событие повторяется.</summary>
    bool IsAboutAll(Act act, Wish wish, Candidate candidate, bool isShown)
    {
        if (candidate.Item.Own!.Rule is not { } rule) return false;
        if (act == Act.Repeat || wish.IsEvery || act == Act.Move && !wish.IsOne && rule.StartsWith("FREQ=YEARLY", StringComparison.Ordinal)) return true;
        if (wish.IsOne || candidate.IsDayNamed) return false;
        if (wish.IsNow || wish.IsAll || act is Act.Rename or Act.Remind || act == Act.Stretch && wish.IsImplicit) return true;
        if (isShown || _day is { } chosen && CalendarFile.IsOn(candidate.Item, chosen)) return false;
        return rule.StartsWith("FREQ=YEARLY", StringComparison.Ordinal) || rule.StartsWith("FREQ=DAILY", StringComparison.Ordinal);
    }

    /// <summary>Название, в котором одно слово заменили другим.</summary>
    string? Swapped(string title, Wish wish)
    {
        if (wish.Swap is not var (old, fresh)) return null;
        string[] words = title.Split(' ');
        int at = Array.FindIndex(words, word => EventNames.WordsOf(word).Any(plain => EventNames.Likeness(Word(old), plain) >= EventNames.Similar));
        if (at < 0) return null;
        words[at] = char.IsUpper(words[at][0]) ? fresh : char.ToLower(fresh[0], System.Globalization.CultureInfo.CurrentCulture) + fresh[1..];
        return string.Join(' ', words);
    }

    // ---- Перенос ----

    EventPlan? Moved(EventPlan plan, Wish wish, Match? target)
    {
        var length = LengthOf(wish, plan.IsAllDay) ?? plan.End - plan.Start;
        if (wish.Shift is { } shift)
        {
            if (plan.IsAllDay && !shift.IsWhole) return null;
            // «На воскресенье и на час раньше»
            var from = target is null ? plan.Start : DayFor(target, plan.Start, hasClock: true) + plan.Start.TimeOfDay;
            var shifted = shift.From(from);
            // «На день раньше, в 6:40»
            if (shift.IsWhole && ClockOf(wish) is { } exact) return Timed(plan, shifted.Date.AddMinutes(MinuteFor(exact, null, plan)), plan.IsAllDay ? s_hour : length);
            return plan with { Start = shifted, End = shifted + length };
        }
        if (wish.Found.Find(match => match.Kind == Kind.Moment) is { } moment) return Timed(plan, _instant.AddMinutes(moment.Minutes), plan.IsAllDay ? s_hour : length);

        var (clock, part) = (ClockOf(wish), wish.Found.Find(match => match.Kind == Kind.Part));
        if (target is null && !wish.IsHere && clock is null && part is null) return null;
        bool hasClock = clock is not null || part is not null;
        var day = wish.IsHere ? _day : target is null ? plan.Start.Date : DayFor(target, plan.Start, hasClock);
        if (day is not { } date) return null;
        if (!hasClock)
        {
            var start = date + plan.Start.TimeOfDay;
            // «Перенеси отпуск на 12–20 апреля»
            return target is { Last: { } last, IsWeekend: false } && plan.IsAllDay ? plan with { Start = start, End = last.AddDays(1) } : plan with { Start = start, End = start + length };
        }
        var begins = date.AddMinutes(MinuteFor(clock, part, plan));
        // «Перенеси на 9» без десяти десять: девять утра сегодня уже прошло.
        if (begins <= _now && target is null && !wish.IsHere)
        {
            if (clock is { Clock.Half: Half.Bare or Half.Short, Until: null } && begins.Hour < 12 && begins.AddHours(12) > _now) begins = begins.AddHours(12);
            else if (plan.Rule is null && date == _today) begins = begins.AddDays(1);
        }
        return Timed(plan, begins, clock?.Until is { } until ? EndAt(begins, until) - begins : plan.IsAllDay ? s_hour : length);
    }

    /// <summary>Событие с часами. Если было на весь день, напоминание в девять утра ему больше не подходит.</summary>
    static EventPlan Timed(EventPlan plan, DateTime start, TimeSpan length) =>
        plan with { Start = start, End = start + length, IsAllDay = false, Leads = plan.IsAllDay ? [.. plan.Leads.Select(lead => lead + Morning).Where(lead => lead > 0), 10, 0] : plan.Leads };

    TimeSpan? LengthOf(Wish wish, bool isAllDay)
    {
        if (wish.Length is { } said) return TimeSpan.FromMinutes(said.Minutes + said.Days * WholeDay);
        return !isAllDay && wish.Found.Find(match => match.Kind == Kind.Length) is { } length ? TimeSpan.FromMinutes(length.Minutes + length.Days * WholeDay) : null;
    }

    /// <summary>Новый день. «На вторник» и «на 22-е» отсчитывают от самого события: вылет в апреле «на вторник» переносят внутри его недели.</summary>
    DateTime DayFor(Match target, DateTime start, bool hasClock)
    {
        var from = start.Date >= _today ? start.Date : _today;
        if (target.Week is { } week && target.Date is var date && (date == week || date == default))
        {
            var same = week.AddDays(IndexOf(start.DayOfWeek));
            return same == start.Date && !hasClock ? same.AddDays(7) : same;
        }
        if (target.Name is { } name)
        {
            var day = from.AddDays(IndexOf(name) - IndexOf(from.DayOfWeek));
            while (day < _today || day == start.Date && !hasClock) day = day.AddDays(7);
            return day;
        }
        if (target.IsMonthless && IsValid(from.Year, from.Month, target.Date.Day) && new DateTime(from.Year, from.Month, target.Date.Day) is var near && near >= _today) return near;
        return target.Date;
    }

    /// <summary>Часы без уточнения подсказывает само событие: кино в половине седьмого вечера переносят на восемь вечера, а не утра.</summary>
    int MinuteFor(Match? clock, Match? part, EventPlan plan)
    {
        if (clock is null) return MinuteOf(part!.Clock.Minute, Half.Exact);
        var (minute, half) = clock.Clock;
        if (part is not null && half is Half.Bare or Half.Short) return MinuteOf(minute, part.Clock.Half);
        if (half is not (Half.Bare or Half.Short or Half.Exact) || minute >= 12 * Hour) return MinuteOf(minute, half);
        int hour = minute / Hour, was = plan.IsAllDay ? 12 * Hour : (int)plan.Start.TimeOfDay.TotalMinutes;
        bool isEarly = was < 9 * Hour, isEvening = was >= 17 * Hour;
        if (half == Half.Exact) return isEvening && hour is >= 5 and <= 9 && IsOneDigit(clock) ? minute + 12 * Hour : minute; // «кино перенеси на 7:30»
        if (isEarly && hour is >= 3 and <= 7) return minute;
        if (isEvening && hour is 8 or 9 || was >= 20 * Hour && hour is 10 or 11) return minute + 12 * Hour;
        return MinuteOf(minute, half == Half.Short ? Half.Day : Half.Bare);

        bool IsOneDigit(Match match) => Enumerable.Range(match.From, match.To - match.From).FirstOrDefault(i => _words[i].Number >= 0, -1) is >= 0 and var i && Word(i).Length == 1;
    }

    /// <summary>Ближайший такой час после начала: у «до 5» и «до 5:30» годятся обе половины суток.</summary>
    static DateTime EndAt(DateTime start, Clock until)
    {
        bool isAny = until.Half is Half.Bare or Half.Short or Half.Exact && until.Minute is >= Hour and < 13 * Hour;
        int step = isAny ? 12 * Hour : WholeDay, minute = isAny ? until.Minute : MinuteOf(until.Minute, until.Half);
        var end = start.Date.AddMinutes(minute % step);
        while (end <= start) end = end.AddMinutes(step);
        return end;
    }

    // ---- Длительность ----

    EventPlan? Stretched(EventPlan plan, Wish wish)
    {
        var end = plan.End;
        if (UntilOf(wish) is { } until)
        {
            if (until.Kind != Kind.Day) end = EndAt(plan.Start, until.Clock);
            else if (plan.IsAllDay || plan.End - plan.Start >= TimeSpan.FromDays(1)) end = DayFor(until, plan.End.AddDays(-1), hasClock: true).AddDays(1);
            else return null;
            if (plan.IsAllDay && until.Kind != Kind.Day) return null;
        }
        else if (LengthOf(wish, plan.IsAllDay) is { } length)
        {
            if (plan.IsAllDay && length < TimeSpan.FromDays(1)) return null;
            end = plan.Start + length;
        }
        else if (wish.Longer is { } longer && (!plan.IsAllDay || longer.IsWhole)) end = longer.From(plan.End);
        return end > plan.Start ? plan with { End = end } : null;
    }

    // ---- Напоминания ----

    IReadOnlyList<int> LeadsFor(CalendarEvent item, Wish wish)
    {
        if (wish.IsSilent && wish.Leads.Count == 0) return [];
        // «Накануне в 18:00»
        if (_words.Has(["накануне "]) && ClockOf(wish) is { } clock) wish.Leads = [.. wish.Leads.Where(lead => lead != WholeDay && lead != EveningBefore), (int)item.Start.TimeOfDay.TotalMinutes + WholeDay - MinuteOf(clock.Clock.Minute, clock.Clock.Half)];
        int[] leads = item.IsAllDay && _words.Has(["накануне "]) && ClockOf(wish) is not null ? [.. wish.Leads, -Morning] : LeadsOf(new(Kind.Lead, 0, 0) { Leads = [.. wish.Leads] }, item.Start, item.IsAllDay, isReminder: false);
        bool isMore = wish.IsMore || _words.Has(["добав"]);
        return [.. leads.Concat(isMore ? item.Own!.Leads : []).Distinct().OrderDescending()];
    }

    // ---- Повторения ----

    EventPlan? Repeated(EventPlan plan, Wish wish)
    {
        if (wish.IsOnce) return plan with { Rule = null };
        if (wish.Rule is not { } rule) return null;
        if (plan.Rule is { } old && DaysIn(old) is { } before && DaysIn(rule) is { } said)
        {
            if (wish.IsMore) rule = WithDays(old, before.Concat(said));
            // «Не по средам, а по четвергам»
            else if (wish.Refused.Find(match => match.Rule is not null)?.Rule is { } refused && DaysIn(refused) is { } wrong && wrong.All(before.Contains)) rule = WithDays(old, before.Except(wrong).Concat(said));
            // «Тренировки по четвергам переехали на пятницу»: остальные дни прежние.
            else if (wish.Has(Act.Move) && wish.Found.Find(match => match is { Kind: Kind.Day, Name: not null }) is { } day && said.All(before.Contains)) rule = WithDays(old, before.Except(said).Append(NameOf(day.Name!.Value)));
        }
        rule = Complete(rule, plan.Start);
        var clock = ClockOf(wish);
        var part = wish.Found.Find(match => match.Kind == Kind.Part);
        var length = plan.End - plan.Start;
        var time = plan.Start.TimeOfDay;
        bool isTimed = clock is not null || part is not null;
        if (isTimed) time = TimeSpan.FromMinutes(MinuteFor(clock, part, plan));
        if (plan.IsAllDay && isTimed) (plan, length) = (Timed(plan, plan.Start, s_hour), s_hour);
        // Разовое событие начинает повторяться со своего дня, а повторяющееся меняется с сегодняшнего.
        var start = FirstOf(rule, (plan.Rule is null && plan.Start.Date > _today ? plan.Start.Date : _today) + time, plan.IsAllDay ? _today : _now);
        return plan with { Start = start, End = clock?.Until is { } until ? EndAt(start, until) : start + length, Rule = rule };
    }

    /// <summary>«Каждую неделю» — это в тот же день недели, что и само событие: так правило понятнее и на экране, и другим календарям.</summary>
    static string Complete(string rule, DateTime start) => rule.Contains(";BY", StringComparison.Ordinal) ? rule
        : rule.StartsWith("FREQ=WEEKLY", StringComparison.Ordinal) ? $"{rule};BYDAY={NameOf(start.DayOfWeek)}"
        : rule.StartsWith("FREQ=MONTHLY", StringComparison.Ordinal) ? $"{rule};BYMONTHDAY={start.Day}"
        : rule;

    static string[]? DaysIn(string rule) => rule.StartsWith("FREQ=WEEKLY", StringComparison.Ordinal) && rule.Split(';').FirstOrDefault(part => part.StartsWith("BYDAY=", StringComparison.Ordinal)) is { } days ? days["BYDAY=".Length..].Split(',') : null;

    static readonly string[] s_week = ["MO", "TU", "WE", "TH", "FR", "SA", "SU"];

    static string WithDays(string rule, IEnumerable<string> days) =>
        string.Join(';', rule.Split(';').Where(part => !part.StartsWith("BYDAY=", StringComparison.Ordinal)).Append($"BYDAY={string.Join(',', days.Distinct().OrderBy(day => Array.IndexOf(s_week, day)))}"));

    /// <summary>Правило после переноса на другой день: вместо понедельников вторники, вместо 15-го числа 20-е.</summary>
    /// <returns>null, если так перенести нельзя: ежедневное и «второй понедельник месяца».</returns>
    static string? ShiftRule(string rule, DateTime from, DateTime to)
    {
        if (rule.StartsWith("FREQ=YEARLY", StringComparison.Ordinal)) return rule.Contains(";BY", StringComparison.Ordinal) ? null : rule;
        if (rule.StartsWith("FREQ=WEEKLY", StringComparison.Ordinal))
            return DaysIn(rule) is not { } days ? rule : WithDays(rule, days.Select(day => day == NameOf(from.DayOfWeek) ? NameOf(to.DayOfWeek) : day));
        if (!rule.StartsWith("FREQ=MONTHLY", StringComparison.Ordinal) || rule.Contains("BYDAY=", StringComparison.Ordinal)) return null;
        return string.Join(';', rule.Split(';').Select(part => part.StartsWith("BYMONTHDAY=", StringComparison.Ordinal)
            ? "BYMONTHDAY=" + string.Join(',', part["BYMONTHDAY=".Length..].Split(',').Select(day => day == $"{from.Day}" ? $"{to.Day}" : day)) : part));
    }
}
