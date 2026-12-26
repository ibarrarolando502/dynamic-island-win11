using System.Globalization;

namespace Island.Core.Phrases;

/// <summary>Что остров понял из фразы.</summary>
/// <param name="Start">Местное время.</param>
/// <param name="End">У события на весь день — полночь после последнего дня.</param>
/// <param name="Rule">Повторение в записи iCalendar; null, если событие разовое.</param>
/// <param name="Leads">За сколько минут до начала напомнить. У события на весь день счёт идёт от полуночи, и −540 означает девять утра.</param>
public sealed record EventPlan(string Title, DateTime Start, DateTime End, bool IsAllDay, string? Rule, IReadOnlyList<int> Leads)
{
    /// <summary>Места фразы, в которых названы время, повторение и напоминание: с какого знака и до какого.</summary>
    public IReadOnlyList<(int From, int To)> Marks { get; init; } = [];
}

/// <summary>
/// Понимает события, записанные обычными словами: «послезавтра в 17:00 — встреча с коллегами». По образцам находит во фразе всё, что похоже
/// на день, часы, длительность, повторение и напоминание, из нескольких похожих берёт самое вероятное, а остальное считает названием.
/// </summary>
public sealed partial class EventPhrase
{
    const int Hour = 60, WholeDay = 24 * Hour, Morning = 9 * Hour;

    enum Kind { Day, Clock, Moment, Part, Length, Lead, Rule, Zone, Not }

    /// <summary>
    /// Как понимать часы: просто «в 5», точное «17:00» или «в 5 вечера». «В 3:30» записано точно, но обычно это половина четвёртого дня.
    /// </summary>
    enum Half { Bare, Exact, Short, Morning, Day, Evening, Night }

    /// <param name="Minute">От полуночи.</param>
    readonly record struct Clock(int Minute, Half Half = Half.Bare);

    /// <summary>Найденное место фразы: части от From до To, не включая последнюю.</summary>
    /// <param name="Weight">Насколько это похоже на ответ «когда»: «завтра» вернее, чем «к 8 марта», а ноль годится, только если другого нет.</param>
    sealed record Match(Kind Kind, int From, int To, int Weight = 0)
    {
        public DateTime Date { get; init; }
        /// <summary>Последний день промежутка.</summary>
        public DateTime? Last { get; init; }
        /// <summary>Назван день недели: если он сегодня, а время прошло, речь о следующей неделе.</summary>
        public DayOfWeek? Name { get; init; }
        /// <summary>Понедельник недели, если назвали только её: сам день бывает назван в другом месте фразы.</summary>
        public DateTime? Week { get; init; }
        /// <summary>Назван день месяца: «25 декабря в час ночи» — это час ночи самого 25-го.</summary>
        public bool IsByNumber { get; init; }
        /// <summary>Месяц при этом не назван: «на 22-е».</summary>
        public bool IsMonthless { get; init; }
        /// <summary>«На выходных»: оба дня, если не названы часы.</summary>
        public bool IsWeekend { get; init; }
        /// <summary>«До 10 января»: рядом с повторением это его последний день.</summary>
        public bool IsDeadline { get; init; }
        /// <summary>Из названия эти слова не уходят: «поздравить с 8 марта».</summary>
        public bool IsKept { get; init; }
        public Clock Clock { get; init; }
        public Clock? Until { get; init; }
        public int Minutes { get; init; }
        public int Days { get; init; }
        public string? Rule { get; init; }
        /// <summary>За сколько минут напомнить; пустой — не напоминать.</summary>
        public int[] Leads { get; init; } = [];
        /// <summary>Другое прочтение тех же слов: 9.10 — девятое октября, но рядом с «завтра» это уже 9:10.</summary>
        public Match? Other { get; init; }
    }

    readonly PhraseText _words;
    List<Match> _found = [];
    /// <summary>См. <see cref="EnglishPhrase.IsTask"/>.</summary>
    bool IsTask { get; init; }
    bool _isMoscow; // часы названы по Москве
    readonly DateTime _instant, _now, _today; // до секунды, до минуты и до дня
    DateTime? _day;

    EventPhrase(string text, DateTime now, DateTime? day)
    {
        _words = new(text);
        _instant = now.AddTicks(-(now.Ticks % TimeSpan.TicksPerSecond));
        (_now, _today, _day) = (_instant.AddSeconds(-_instant.Second), now.Date, day?.Date);
    }

    /// <summary>В английской фразе «1/5» — пятое января, как в США, а не первое мая.</summary>
    public static bool IsMonthFirst { get => EnglishPhrase.IsMonthFirst; set => EnglishPhrase.IsMonthFirst = value; }
    /// <summary>В английской фразе «6:30» бывает и вечером: в регионе пишут 6:30 PM, а не 18:30.</summary>
    public static bool IsTwelveHour { get => EnglishPhrase.IsTwelveHour; set => EnglishPhrase.IsTwelveHour = value; }

    /// <param name="now">Местное время.</param>
    /// <param name="day">День, выбранный в календаре: он подразумевается, если во фразе другого нет.</param>
    /// <param name="toLocal">Переводит всемирное время в местное: часы бывают названы по Москве.</param>
    /// <returns>null, если во фразе не сказано когда.</returns>
    public static EventPlan? Parse(string text, DateTime now, DateTime? day, Func<DateTime, DateTime> toLocal) =>
        EnglishPhrase.Read(text, now.Date) is { } english ? ParseRussian(english.Text, now, day, toLocal) is { } plan ? plan with { Title = english.Restore(plan.Title), Marks = english.Back(plan.Marks) } : null : ParseRussian(text, now, day, toLocal);

    static EventPlan? ParseRussian(string text, DateTime now, DateTime? day, Func<DateTime, DateTime> toLocal)
    {
        var phrase = new EventPhrase(text, now, day);
        var plan = phrase.Plan();
        if (plan is null || !phrase._isMoscow) return plan;
        DateTime ToLocal(DateTime moscow) => toLocal(moscow.AddHours(-3)); // летнего времени в Москве нет
        // И «сейчас», от которого отсчитано ближайшее такое время, тоже должно быть московским.
        plan = new EventPhrase(text, now + (now - ToLocal(now)), day).Plan()!;
        return plan with { Start = ToLocal(plan.Start), End = ToLocal(plan.End) };
    }

    /// <param name="taken">Слова, которые уже поняты иначе.</param>
    List<Match> Find(bool[]? taken = null)
    {
        bool isReminder = Enumerable.Range(0, _words.Count).Any(i => _words.Is(i, s_reminding));
        var found = new List<Match>();
        for (int i = 0; i < _words.Count;)
        {
            var match = _words[i].IsQuoted || IsInsideNumber(i) || taken?[i] == true ? null : Read(i, found.LastOrDefault(match => match.To == i || match.To == i - 1 && _words.Is(i - 1, ",")));
            // «Не в 10, а в 12»: отвергнутое время уходит вместе с самим отрицанием.
            if (match is { Kind: Kind.Day or Kind.Clock } && _words.Is(i - 1, "не") && (_words.Is(match.To, ",") ? match.To + 1 : match.To) is var but && _words.Is(but, "а")) match = new(Kind.Not, i - 1, but + 1) { Other = match };
            if (match is not null)
            {
                Correct(match);
                found.Add(match);
            }
            i = match?.To ?? i + 1;
        }
        return found;

        // «В пятницу в три, ой, вру, в четверг», «в шесть, хотя нет, давай в семь»: сказанное позже отменяет прежнее.
        void Correct(Match match)
        {
            int from = match.From;
            while (IsLoose(from - 1) || _words.Is(from - 1, "ой", "нет", "то", "есть", "вернее", "точнее", "вру", "лучше", "хотя", "давай")) from--;
            if (!Enumerable.Range(from, match.From - from).Any(i => _words.Is(i, "ой", "нет", "вернее", "точнее", "вру"))) return;
            int before = found.FindLastIndex(other => other.Kind == match.Kind && match.Kind is Kind.Day or Kind.Clock or Kind.Moment);
            if (before < 0) return;
            found[before] = found[before] with { Kind = Kind.Not };
            found.Add(new(Kind.Not, from, match.From));
        }

        Match? Read(int i, Match? before)
        {
            if (before is null && _words.Is(i, "вт", "пт") && _words[i - 1].Number >= 0) return null; // «лампочка 60 Вт», «шрифт 14 пт»
            // «Каждый день в 8, кроме воскресенья»: исключение стоит и после часов.
            if (found.FindIndex(match => match.Kind == Kind.Rule) is >= 0 and var at && ReadExcept(i, found[at].Rule) is var (rest, to))
            {
                found[at] = found[at] with { Rule = rest };
                return new(Kind.Not, i, to);
            }
            bool isAfterDay = before is { Kind: Kind.Day or Kind.Rule };
            return ReadLead(i, hasClock: found.Exists(match => match.Kind == Kind.Clock)) ?? ReadRule(i) ?? ReadDays(i) ?? ReadHours(i, isAfterDay) ?? ReadAfter(i) ?? ReadDay(i)
                ?? ReadLength(i, before) ?? ReadClock(i, isAfterDay) ?? ReadPart(i, isAfterDay) ?? ReadZone(i, before is { Kind: Kind.Clock })
                // «Напомни о встрече завтра в 18:00 за 2 часа»
                ?? (isReminder && before is { Kind: Kind.Day or Kind.Clock or Kind.Part } ? ReadLeads(i, i) : null);
        }
    }

    /// <summary>Середина числа 1,5, номера 8-800 или названия «1С»: здесь ничего не начинается.</summary>
    bool IsInsideNumber(int i) => _words.IsGlued(i) && (_words[i].Number >= 0 ? _words.IsMark(i - 1) && _words.IsGlued(i - 1) && _words[i - 2].Number >= 0 : _words.IsWord(i) && _words[i - 1].Number >= 0);

    EventPlan? Plan()
    {
        if (Enumerable.Range(0, _words.Count).All(_words.IsMark)) return null;
        var found = _found = Find();
        // «Перенесли с 15 на 22 марта»: верно новое.
        if (_words.Has(["перенес", "перенос", "сдвин"]))
            found = [.. found.Where(match => !(match.Kind is Kind.Day or Kind.Clock && _words.Is(match.From, "с", "со") && found.Exists(other => other.Kind == match.Kind && other.From == match.To && _words.Is(other.From, "на"))))];
        var used = new List<Match?>();
        Match? Best(Kind kind) => found.Where(match => match.Kind == kind).MaxBy(match => match.Weight);

        var rule = JoinRules(found, used);
        var (clock, moment, length, lead) = (Best(Kind.Clock), Best(Kind.Moment), Best(Kind.Length), Best(Kind.Lead));
        var deadline = rule is null ? null : found.Find(match => match.IsDeadline);
        if (deadline is not null && _day > deadline.Date) _day = null; // «каждый день до 10 января», а выбрано 28-е: значит, начинается не с него
        var day = PickDay(found.FindAll(match => match != deadline), used);
        if (day is { Weight: Vague } && found.Exists(match => match.Kind is Kind.Clock or Kind.Part or Kind.Moment)) day = null; // «в 10 обсудить отпуск в июле»
        // «Завтра к 9.10 в школу»: день уже назван, поэтому это не девятое октября, а часы.
        if (clock is null && moment is null && found.Find(match => match is { Kind: Kind.Day, Other.Kind: Kind.Clock }) is { } dotted && PickDay(found.FindAll(match => match != dotted && match != deadline), used) is { } plain && plain.Date != dotted.Date)
            (day, clock) = (plain, dotted.Other);

        // «Завтра забрать посылку, в пятницу в 10 врач»: это часы другого дня.
        bool IsNear(Match some, Match other) => some.To == other.From || other.To == some.From || some.To + 1 == other.From && _words.Is(some.To, ",");
        bool IsForeign(Match time) => day is not null && !IsNear(day, time) && found.Exists(match => match.Kind == Kind.Day && match.Date != default && match.Date != day.Date && !used.Contains(match) && IsNear(match, time));
        if (clock is not null && IsForeign(clock)) clock = found.Where(match => match.Kind == Kind.Clock && !IsForeign(match)).MaxBy(match => match.Weight);

        // «Сб-вс на даче»: без часов это не расписание, а ближайшие дни.
        if (rule?.Other is { } row && clock is null && day is null && !found.Exists(match => match.Kind == Kind.Part)) (day, rule) = (row, null);

        if (day is { IsWeekend: true } && (clock is not null || found.Exists(match => match.Kind == Kind.Part))) day = day with { Last = null };

        // «Девятого мая с утра на парад, а в десять вечера салют»: часы относятся уже к другому делу.
        bool Suits(Match match) => match is { Kind: Kind.Part, Weight: >= 0 } && (IsTogether(match.From, match.To, clock) || match.From < clock.From && Fits(clock.Clock, match.Clock.Half));
        if (clock is not null && !found.Exists(Suits) && found.Find(match => match is { Kind: Kind.Part, Weight: 0 } && match.From < clock.From) is not null) clock = null;
        var part = (clock is null ? Best(Kind.Part) : found.Find(Suits)) ?? (rule is { Clock.Half: not Half.Bare } ? rule : null);
        if (part is { Weight: > 0 }) day = part; // «в ночь на субботу» называет сразу и день

        if (moment?.Other is { } limit && (day ?? clock) is not null) (moment, length) = (null, limit); // «завтра интервью в течение 40 минут»
        if (day is not null && clock is not null) moment = null; // «завтра в 10 созвон, через час обед»
        // «Таймер на 10 минут»: длительность отсчитывается от этого мгновения.
        if (moment is null && day is null && clock is null && part is null && rule is null && length is { Days: 0 } && _words.Has(["таймер"])) (moment, length) = (length, null);
        if (moment is not null) (day, clock, part) = (null, null, null);
        else if (clock is null && part is null)
        {
            if (length?.Other is { } hours) (clock, length) = (hours, null); // «завтра 10ч врач»
            // «Завтра на 2 часа»: сразу за днём это не длительность, а само время.
            else if (length is { Weight: > 0, Days: 0, Minutes: <= WholeDay } && length.Minutes % Hour == 0 && found.Exists(match => match.Kind is Kind.Day or Kind.Rule && (match.To == length.From || match.From == length.To)))
                (clock, length) = (length with { Clock = new(length.Minutes) }, null);
            else if (length is { Days: 0 }) length = null;
        }
        if (clock?.Until is not null || clock is not null && length is not null && _words.Is(length.To - 2, "весь", "целый", "течение")) length = null;

        // «Отпуск до 20 января» начинается с выбранного дня, а если его нет, с сегодняшнего.
        if (day is { IsDeadline: true } && rule is null && clock is null && part is null && _words.Starts(0, PhraseWords.Lasting) && (_day ?? _today) is var since)
        {
            var last = day.Date;
            while (day.Name is not null && last < since) last = last.AddDays(7);
            if ((last - since).Days is > 0 and < 100) day = day with { Date = since, Last = last, Name = null };
        }

        var zone = clock is null ? null : Best(Kind.Zone);
        _isMoscow = zone is not null;

        // «Завтра, 11 марта»: второй раз названный день названию тоже ни к чему.
        if (day is { Last: null, Rule: null }) used.AddRange(found.Where(match => match is { Kind: Kind.Day, Last: null, Rule: null, Week: null } && match.Date == day.Date));
        used.AddRange([day, clock, moment, part, length, lead, rule, deadline, zone]);
        used.AddRange(found.Where(match => match.Kind == Kind.Not));
        var (title, isReminder) = Name(used);
        if (lead is not null) isReminder = false; // «напомни за час о встрече»: это уже не просьба, а событие
        DateTime start, end;
        bool isAllDay = moment is null && clock is null && part is null;
        string? repeat = rule?.Rule ?? day?.Rule;
        if (rule?.Rule == "FREQ=WEEKLY" && day?.Rule is { } days) repeat = days[..days.IndexOf(";COUNT", StringComparison.Ordinal)]; // «каждую неделю во вторник и четверг»
        if (repeat is null && isAllDay && IsAnniversary(title) && (day is { IsByNumber: true, IsKept: false } || day is null && _day is not null)) repeat = "FREQ=YEARLY";
        if (moment is not null) start = _instant.AddMinutes(moment.Minutes); // «через пять минут» — это ровно через пять
        else if (!isAllDay) start = At(clock, part, day, repeat, isEvening: PhraseWords.Evening.Any(name => $"{title} ".StartsWith(name, StringComparison.CurrentCultureIgnoreCase)));
        else if ((day?.Date ?? _day ?? (rule is not null ? _today : null)) is { } date) start = FirstOf(repeat, date == _today && day is { Name: not null } ? date.AddDays(7) : date, _today);
        else return null;

        var lastDay = deadline?.Date ?? day?.Last;
        if (rule is not null)
        {
            if (length is { Days: > 0 } && lastDay is null) (lastDay, length) = (start.Date.AddDays(length.Days - 1), null); // «каждый день в 9 таблетки на неделю»
            if (lastDay < start.Date) (repeat, lastDay) = (null, null); // до срока не повторится уже ни разу
            if (lastDay is { } to) repeat += isAllDay ? $";UNTIL={to:yyyyMMdd}" : $";UNTIL={to:yyyyMMdd}T235959"; // стандарт велит писать конец так же, как начало
        }
        // «С понедельника по пятницу с 9 до 18»: занят не весь этот срок, а часы каждого дня.
        else if (!isAllDay && lastDay is { } to) repeat = $"FREQ=DAILY;COUNT={(to - start.Date).Days + 1}";

        if (isAllDay) end = rule is null && lastDay is { } last ? last.AddDays(1) : start.AddDays(Math.Max(1, length?.Days ?? 1));
        else if (clock?.Until is { } until) end = After(start, until, clock.Clock);
        else end = start.AddMinutes(length is not null ? length.Minutes + length.Days * WholeDay : isReminder ? 0 : Hour);

        return new(title, start, end, isAllDay, repeat, LeadsOf(lead, start, isAllDay, isReminder))
        {
            Marks = [.. used.OfType<Match>().Where(match => !match.IsKept).Select(match => _words.Place(match.From, match.To)).Distinct().OrderBy(place => place.From)],
        };
    }

    /// <summary>Выбирает день. Неделю и день в ней называют и порознь: «на следующей неделе встреча в среду».</summary>
    static Match? PickDay(List<Match> found, List<Match?> used)
    {
        var days = found.FindAll(match => match.Kind == Kind.Day);
        if (days.Find(match => match.Week is not null) is { } week && days.Find(match => match.Name is not null || match.IsByNumber && (match.Date - week.Week!.Value).Days is >= 0 and < 7) is { } inside)
        {
            used.Add(week);
            return inside.Name is { } name ? inside with { Date = week.Week!.Value.AddDays(IndexOf(name)), Name = null } : inside;
        }
        // «Во вторник и четверг на следующей неделе»
        if (days.Find(match => match.Week is not null) is { } later && days.Find(match => match.Rule is not null) is { } several)
        {
            used.Add(later);
            return several with { Date = later.Week!.Value };
        }
        return days.Where(match => match.Date != default).MaxBy(match => match.Weight);
    }

    /// <summary>Относятся ли эти слова и часы к одному делу. «Вечером встреча в 8» — да, «в 10 врач, вечером кино» — нет.</summary>
    bool IsTogether(int from, int to, Match clock)
    {
        (from, to) = from < clock.From ? (to, clock.From) : (clock.To, from);
        int[] between = [.. Enumerable.Range(from, Math.Max(0, to - from)).Where(i => !_found.Exists(match => match.From <= i && i < match.To))];
        bool IsBreak(int i) => _words.IsMark(i) || _words.Is(i, "и", "а", "но", "потом", "затем");
        return between.All(IsBreak) || !between.Any(IsBreak);
    }

    /// <summary>Часть дня стоит перед часами или сразу за ними, пусть и через другие слова о времени: «в 8:30 завтра вечером».</summary>
    bool IsBeside(Match part, Match clock) => part.From < clock.From || Enumerable.Range(clock.To, Math.Max(0, part.From - clock.To)).All(i => _found.Exists(match => match.From <= i && i < match.To));

    /// <summary>Бывают ли такие часы в этой части дня: «вечером ужин, в 8», но не «с утра врач, в 3 созвон».</summary>
    static bool Fits(Clock clock, Half part)
    {
        bool Is(int hour) => (part, hour) is (Half.Morning, >= 4 and <= 11) or (Half.Day, >= 12 and <= 17) or (Half.Evening, >= 16 and <= 23) or (Half.Night, >= 22 or <= 5);
        int hour = MinuteOf(clock.Minute, clock.Half == Half.Bare ? Half.Exact : clock.Half) / Hour;
        return Is(hour) || clock.Half == Half.Bare && hour < 12 && Is(hour + 12);
    }

    /// <summary>«День рождения Кати», «у мамы день рождения», «ДР Лёши», но не «купить торт на день рождения».</summary>
    static bool IsAnniversary(string title)
    {
        string plain = $" {string.Concat(title.ToLowerInvariant().Replace('ё', 'е').Select(letter => char.IsLetterOrDigit(letter) ? letter : ' '))} ";
        if ((plain.EndsWith(" birthday ", StringComparison.Ordinal) || plain.EndsWith(" bday ", StringComparison.Ordinal) || plain.EndsWith(" anniversary ", StringComparison.Ordinal) || plain.Contains(" birthday of ", StringComparison.Ordinal)) && !plain.Contains(" for ", StringComparison.Ordinal)) return true; // по-английски он в конце: «Anna's birthday», а «birthday party» — раз
        foreach (string name in PhraseWords.Anniversaries)
        {
            if (plain.IndexOf($" {name} ", StringComparison.Ordinal) is not (>= 0 and var at)) continue;
            string[] before = plain[..at].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (before.Length <= 4 && !before.Any(word => word.EndsWith("ть", StringComparison.Ordinal)) && before.LastOrDefault() is not ("на" or "в" or "к" or "ко" or "с" or "за" or "про")) return true;
        }
        return false;
    }

    // ---- Мгновение начала ----

    /// <summary>Когда это по названным часам и дню.</summary>
    /// <param name="isEvening">С вечернего дела начинается само название: «ужин в 7:30» — всё-таки вечером, хотя минуты обычно пишут у точного времени.</param>
    DateTime At(Match? clock, Match? part, Match? day, string? rule, bool isEvening)
    {
        var time = clock?.Clock ?? part!.Clock;
        var half = clock is null ? Half.Exact
            : time is { Half: Half.Exact or Half.Short, Minute: >= 4 * Hour and < 9 * Hour } && clock.Until is null && isEvening ? Half.Evening
            : time.Half == Half.Short ? part?.Clock.Half ?? (_words.Has(PhraseWords.Nightly) ? Half.Exact : Half.Day)
            // «Завтра вечером в 7:30»: минуты минутами, а половина суток сказана. Но «завтра в 9:30 врач вечером кино» — это два дела.
            : time.Half == Half.Exact && time.Minute < 12 * Hour && part is not null && IsBeside(part, clock!) && !Fits(time, part.Clock.Half) && Fits(time with { Minute = time.Minute + 12 * Hour }, part.Clock.Half) ? part.Clock.Half
            : time.Half != Half.Bare ? time.Half
            : part?.Clock.Half ?? Guess(clock, time.Minute / Hour);
        bool isDayGiven = day is not null || (_day is not null && _day != _today);
        int minute = MinuteOf(time.Minute, half);
        // «Завтра в 2 ночи» — это завтрашнее число, а «завтра ночью в 2» — уже следующее.
        if (clock is not null && part?.Clock.Half == Half.Night && minute < 6 * Hour && day is { IsByNumber: false } && day.Date > _today) minute += WholeDay;

        if (!isDayGiven)
        {
            var nearest = _today.AddMinutes(minute % WholeDay);
            if (rule is not null || nearest > _now) return FirstOf(rule, nearest, _now);
            if (clock is null) return Soon(part!.Clock.Half) ?? nearest.AddDays(1);
            // «Созвон в 10» в половине десятого вечера — это через полчаса, а не завтра утром. Но в 11 вечера созваниваются редко, а врач вечером не принимает.
            if (half == Half.Bare && clock.Until is null && !_words.Has(PhraseWords.Daytime))
            {
                bool isParty = _today is { Month: 12, Day: 31 };
                if (minute < 12 * Hour && (minute < 11 * Hour || _now.Hour >= 19 || isParty) && nearest.AddHours(12) > _now) return nearest.AddHours(12);
                if (minute / Hour == 12 && (_now.Hour >= 22 || isParty)) return nearest.AddHours(12); // «в 12 лечь спать»
            }
            return nearest.AddDays(1);
        }

        var at = (day?.Date ?? _day!.Value).AddMinutes(minute);
        if (half == Half.Exact && minute == 0 && at is { Month: 12, Day: 31 }) at = at.AddDays(1); // бой курантов
        if (day is not null && day.Date == _today && at <= _now && day.Rule is null)
        {
            if (day.Name is not null) at = at.AddDays(7);
            // «Сегодня с 9 до 18» в половине одиннадцатого: оно уже идёт.
            else if (half == Half.Bare && at.Hour <= 12 && at.AddHours(12) > _now && (clock!.Until is not { } until || After(at, until, time) <= _now)) at = at.AddHours(12);
            else if (minute < 6 * Hour && half is Half.Night or Half.Exact && (half == Half.Night || minute == 0)) at = at.AddDays(1); // «сегодня в 2 ночи»
            else if (clock is null) at = Soon(part!.Clock.Half) ?? at;
        }
        return FirstOf(rule, at, _now);
    }

    /// <summary>«Вечером», когда вечер уже идёт: ближайший целый час.</summary>
    DateTime? Soon(Half half) => half is Half.Evening or Half.Night && _now.AddMinutes(69) is var later && (later.Date == _today || half == Half.Night) ? later.Date.AddHours(later.Hour) : null;

    /// <summary>Час без уточнения поясняет само дело: ужин в восемь — вечером, пробежка в семь — утром.</summary>
    Half Guess(Match clock, int hour)
    {
        bool Has(string[] stems) => !_words.Has(PhraseWords.Errands) && Enumerable.Range(0, _words.Count).Any(i => _words.Starts(i, stems) && IsTogether(i, i + 1, clock));
        // «Работа с 7 до 4»: конец раньше начала, значит, с утра и за полдень. А «вечеринка с 7 до 2» и «ночная смена с 7 до 4» — с вечера.
        bool isOverNoon = hour is >= 5 and <= 7 && clock.Until is { Half: Half.Bare } until && until.Minute % (12 * Hour) <= clock.Clock.Minute && !_words.Has(PhraseWords.Evening) && !_words.Has(["ночн"]);
        return hour is >= 4 and <= 7 && Has(PhraseWords.Morning) || hour is 6 or 7 && IsGoingToWork() || isOverNoon ? Half.Morning
            : hour is >= 8 and <= 10 && Has(hour == 10 ? PhraseWords.Late : PhraseWords.Evening) ? Half.Evening
            : Half.Bare;
    }

    /// <summary>«На работу», «в школу»: туда едут к семи утра.</summary>
    bool IsGoingToWork() => Enumerable.Range(0, _words.Count).Any(i =>
        _words.Is(i, "на") && _words.Is(i + 1, "работу", "смену", "учебу", "завод") || _words.Is(i, "в") && _words.Is(i + 1, "школу", "садик", "сад", "универ", "университет", "институт", "колледж"));

    /// <summary>Минута по двадцатичетырёхчасовым часам. Больше суток — это уже следующий день.</summary>
    static int MinuteOf(int minute, Half half) => (half, minute / Hour) switch
    {
        (Half.Bare or Half.Day, >= 1 and <= 7) => minute + 12 * Hour,
        (Half.Evening, <= 12) => minute + 12 * Hour, // двенадцать вечера — полночь
        (Half.Night, >= 6 and <= 12) => minute + 12 * Hour,
        _ => minute,
    };

    /// <summary>Ближайшие такие часы после начала. Если начало названо по двенадцатичасовым часам, годятся обе половины суток: «с 10 до 12» вечера кончается в полночь.</summary>
    /// <param name="from">Как было названо начало.</param>
    static DateTime After(DateTime start, Clock until, Clock from)
    {
        bool isAny = from.Minute < 13 * Hour && until.Minute < 13 * Hour && (until.Half is Half.Bare or Half.Short || until.Half == Half.Exact && from.Half != Half.Exact);
        int step = isAny ? 12 * Hour : WholeDay, minute = isAny || until.Half == Half.Bare ? until.Minute : MinuteOf(until.Minute, until.Half);
        var end = start.Date.AddMinutes(minute % step);
        while (end <= start) end = end.AddMinutes(step);
        return end;
    }

    /// <summary>Первое повторение, которое ещё впереди.</summary>
    static DateTime FirstOf(string? rule, DateTime start, DateTime now)
    {
        if (rule is null) return start;
        var parts = rule.Split(';').Select(part => part.Split('=')).ToDictionary(part => part[0], part => part[1]);
        string[] days = parts.TryGetValue("BYDAY", out string? names) ? names.Split(',') : [];
        int[] numbers = parts.TryGetValue("BYMONTHDAY", out string? dates) ? [.. dates.Split(',').Select(date => int.Parse(date, CultureInfo.InvariantCulture))] : [];
        for (int i = 0; i < 400; i++)
            if (start.AddDays(i) is var at && at >= now && (days.Length == 0 || days.Any(day => IsNamed(at, day))) && (numbers.Length == 0 || numbers.Contains(at.Day) || numbers.Contains(at.Day - DateTime.DaysInMonth(at.Year, at.Month) - 1))) return at;
        return start;

        // MO — любой понедельник, 1MO — первый в месяце, -1FR — последняя пятница. Числа с минусом тоже считают с конца месяца.
        static bool IsNamed(DateTime at, string name) => name.EndsWith(NameOf(at.DayOfWeek), StringComparison.Ordinal) && (name.Length == 2 || IsPlaced(at, int.Parse(name[..^2], CultureInfo.InvariantCulture)));
    }

    /// <summary>Первый ли это такой день недели в месяце, второй или последний.</summary>
    static bool IsPlaced(DateTime at, int place) => place < 0 ? at.Day > DateTime.DaysInMonth(at.Year, at.Month) - 7 : (at.Day - 1) / 7 + 1 == place;

    static string NameOf(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "MO", DayOfWeek.Tuesday => "TU", DayOfWeek.Wednesday => "WE", DayOfWeek.Thursday => "TH", DayOfWeek.Friday => "FR", DayOfWeek.Saturday => "SA", _ => "SU",
    };

    // ---- Числа и длительности ----

    string Word(int index) => _words[index].Text;

    // Последнее слово, может быть, ещё набирают, и узнать его лучше заранее: иначе ответ прыгал бы от буквы к букве.
    int? MonthAt(int index) => PhraseWords.Month(Word(index)) ?? (index == _words.Count - 1 && _words.IsWord(index) ? PhraseWords.UnfinishedMonth(Word(index)) : null);

    DayOfWeek? WeekdayAt(int index) => PhraseWords.Weekday(Word(index))
        ?? (index == _words.Count - 1 && _words.Is(index - 1, "в", "во", "на", "к", "ко", "до", "по", "каждый", "каждую", "каждое") ? PhraseWords.UnfinishedWeekday(Word(index)) : null);

    bool IsDash(int index) => _words.Is(index, "-", "–", "—");

    /// <summary>Число цифрами или словами: 25, двадцать пять, 10-ти.</summary>
    int? ReadNumber(ref int i)
    {
        if (_words[i].Number is >= 0 and var written)
        {
            i++;
            int ending = _words.Is(i, "-") && _words.IsGlued(i) ? i + 1 : i;
            if (_words.IsGlued(ending) && _words.Is(ending, "ти", "ми", "ть", "мь", "и", "х", "ух", "ех")) i = ending + 1;
            return written;
        }
        if (PhraseWords.Number(Word(i)) is not { } number) return null;
        i++;
        if (number is >= 20 and <= 50 && number % 10 == 0 && PhraseWords.Number(Word(i)) is { } unit and >= 1 and <= 9)
        {
            i++;
            number += unit;
        }
        return number;
    }

    readonly record struct Amount(int Minutes, int Days, int Months, int To);

    /// <summary>«5 часов», «полтора часа», «час двадцать», «2 недели», «неделю».</summary>
    Amount? ReadAmount(int i)
    {
        if (_words.Is(i, "полчаса", "получаса", "полчасика")) return new(30, 0, 0, i + 1);
        if (_words.Is(i, "пол") && (_words.Is(i + 1, "-") ? i + 2 : i + 1) is var tail && _words.Is(tail, "часа", "часика")) return new(30, 0, 0, tail + 1);
        if (_words.Is(i, "четверть") && _words.Is(i + 1, "часа")) return new(15, 0, 0, i + 2);
        if (_words.Is(i, "полгода")) return new(0, 0, 6, i + 1);
        int minutes = 0, days = 0, months = 0;
        bool isRead = false;
        for (; ; isRead = true)
        {
            int j = i;
            if (isRead && _words.Is(j, "и")) j++;
            double number = 1;
            bool isNumbered = true;
            if (_words.Is(j, "полтора", "полторы", "полутора")) (number, j) = (1.5, j + 1);
            else if (ReadNumber(ref j) is { } whole)
            {
                number = whole;
                int next = j + 1;
                if (_words.IsGlued(j) && _words.IsGlued(j + 1) && _words[j + 1].Number >= 0 && _words.Is(j, ",", ".")) (number, j) = (number + double.Parse("0." + Word(j + 1), CultureInfo.InvariantCulture), j + 2);
                else if (IsDash(j) && ReadNumber(ref next) is not null && PhraseWords.Unit(Word(next)) is not null) j = next; // «через 2-3 часа», «через два-три дня»: раньше вернее
                if (_words.Is(j, "с") && _words.Is(j + 1, "половиной")) (number, j) = (number + 0.5, j + 2);
            }
            else isNumbered = false;

            var known = PhraseWords.Unit(Word(j)) ?? (minutes >= Hour && _words.Is(j, "м") ? (1, 0, 0) : null); // «1ч 15м»
            if (known is not { } unit || (!isNumbered && !_words.Is(j, "час", "часик", "часок", "часочек", "минуту", "минутку", "минуточку", "день", "денек", "неделю", "недельку", "месяц", "год", "сутки")))
            {
                // «Час двадцать»: минуты после часов называют и без единицы.
                int k = i;
                if (isRead && minutes >= Hour && days == 0 && ReadNumber(ref k) is { } rest and >= 10 and <= 59 && MonthAt(k) is null && !_words.Is(k, ":", ".", "-")) (minutes, i) = (minutes + rest, k);
                break;
            }
            const int farthest = 40_000; // дальше ста лет не заглядываем
            if (number > 1_000_000 || minutes / WholeDay + days + 30 * months + number * (unit.Minutes / (double)WholeDay + unit.Days + 30 * unit.Months) > farthest) return null;
            minutes += (int)Math.Round(number * unit.Minutes);
            if (unit.Days == 1 && number % 1 != 0) minutes += (int)(number * WholeDay);
            else days += (int)Math.Round(number * unit.Days);
            months += (int)(number * unit.Months);
            if (unit.Months == 1 && number % 1 != 0) days += 15;
            i = j + 1;
            if (_words.Is(i, ".") && _words.IsGlued(i) && _words.Is(j, "мин", "ч", "дн", "нед", "мес", "м")) i++;
            // «Час-полтора», «день-два»
            int second = i + 1;
            if (IsDash(i) && (_words.Is(second, "полтора") ? ++second : ReadNumber(ref second) is not null ? second : 0) is > 0 and var over && PhraseWords.Unit(Word(over)) is null) i = over;
        }
        return isRead ? new(minutes, days, months, i) : null;
    }
}
