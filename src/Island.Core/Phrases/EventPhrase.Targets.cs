using Island.Core.Calendars;

namespace Island.Core.Phrases;

// О каком событии просьба. Называют его и частью имени, и днём, и часами, а бывает, и никак: открыта его карточка.
public sealed partial class EventPhrase
{
    /// <summary>Просьбы, которые обращены к самому острову: если такого события нет, об этом стоит сказать.</summary>
    static readonly string[] s_firm = ["удал", "удл", "убер", "убир", "отмен", "отмет", "сотр", "перенес", "перенос", "перен", "перин", "сдвин", "сдвиг", "передвин", "передвиг", "подвин", "отодвин", "перекин", "переимен", "перимен", "переимн", "назов", "кэнс", "закэнс", "закан", "дроп"];

    /// <summary>Вводные слова: запятые вокруг них предложение на части не делят.</summary>
    static readonly string[] s_asides = ["пожалуйста", "плиз", "слушай", "короче", "кстати", "оказывается", "кажется", "наверное", "вроде", "будь", "будьте", "добр", "добры"];

    /// <summary>Так кончаются глаголы, а названия дел — редко.</summary>
    static readonly string[] s_verbEndings = ["ает", "яет", "ует", "ается", "яется", "уется", "ится", "ется", "утся", "ются", "атся", "ятся", "имся", "емся", "лись", "лась", "лось", "лся", "ился", "ила", "ала", "али", "или"];

    /// <summary>Сравнивает сказанное с названиями событий.</summary>
    sealed class Names
    {
        /// <param name="Own">null у чужого события.</param>
        public sealed record Title(string Text, OwnEvent? Own, string[] Words);

        /// <param name="Matched">Сколько слов фразы узнано в названии.</param>
        /// <param name="Strange">Сколько рядом с ними слов, которых в названии нет: «встреча с Мариной» — это не «Встреча с Олегом».</param>
        /// <param name="Places">Узнанные слова.</param>
        public sealed record Guess(Title Title, double Score, double Share, int Matched, int Strange, List<int> Places);

        readonly EventPhrase _phrase;
        readonly PhraseText _words;
        readonly Title[] _titles;
        readonly int[] _clauses;

        public Names(EventPhrase phrase, OwnCalendar own, IReadOnlyList<CalendarEvent> known)
        {
            (_phrase, _words) = (phrase, phrase._words);
            _titles = [.. own.Items.Select(item => new Title(item.Title, item, EventNames.WordsOf(item.Title))), .. known.Where(item => item.Own is null).Select(item => item.Title).Distinct().Select(title => new Title(title, null, EventNames.WordsOf(title)))];
            _clauses = new int[_words.Count];
            for (int i = 0, clause = 0; i < _clauses.Length; i++)
            {
                bool isGlued = _words.IsGlued(i) && _words.IsGlued(i + 1);
                bool isAside = _words.Is(i, ",") && (_words.Is(i + 1, s_asides) || _words.Is(i - 1, s_asides) && !_words.Is(i + 1, "я", "мы", "он", "она", "они", "там", "у", "уже"));
                if (!_words[i].IsQuoted && !isAside && (_words.Is(i, ",", ";", "!", "?", "—", "–", ":", "…") || _words.Is(i, ".", "-") && !isGlued || _words.Is(i, ".") && _words.Is(i + 1, "."))) clause++;
                _clauses[i] = clause;
            }
        }

        bool IsIdle(int i)
        {
            string word = _words[i].Text;
            return _words[i].Number >= 0 || !_words[i].IsQuoted && (word.Length < 2 || PhraseWords.Number(word) is not null || word is "полтора" or "полчаса" || s_idle.Contains(word) || EventNames.IsSmallEnglish(word) || PhraseWords.Month(word) is not null
                || word.EndsWith("те", StringComparison.Ordinal) && s_idle.Contains(word[..^2]) // «исправьте»
                || word.Length >= 6 && Array.Exists(s_verbEndings, ending => word.EndsWith(ending, StringComparison.Ordinal))); // «дизайнер опаздывает»
        }

        /// <summary>Называют ли эти слова хоть что-нибудь.</summary>
        public bool IsNaming(int i) => !_words.IsMark(i) && !IsIdle(i);

        public int ClauseOf(int i) => _clauses[i];

        /// <param name="isNear">Часть предложения, в которой просят: лишние слова в остальных ничего не значат.</param>
        /// <param name="isStrict">Лишние слова рядом с названием не прощаются.</param>
        Guess Compare(Title title, IReadOnlyList<int> places, Func<int, bool> isNear, bool isStrict = true)
        {
            HashSet<int> matched = [], similar = []; // «зуб прошёл» рядом со стоматологом — тоже о нём
            double score = 0, whole = 0;
            bool isCertain = false; // узнано не по одному «встреча» или «оплатить»
            foreach (string word in title.Words)
            {
                double weight = EventNames.WeightOf(word), best = 0;
                int at = -1;
                foreach (int i in places)
                {
                    if (_words.IsMark(i)) continue;
                    foreach (string said in EventNames.Expand(_words[i].Text))
                    {
                        double likeness = EventNames.Likeness(said, word, isUnfinished: i == _words.Count - 1);
                        if (likeness >= EventNames.Similar) similar.Add(i);
                        if (likeness > best) (best, at) = (likeness, i);
                    }
                }
                whole += weight;
                if (best < EventNames.Similar) continue;
                score += weight * best;
                matched.Add(at);
                isCertain |= weight == 1;
            }
            var named = matched.Where(i => !IsIdle(i)).ToList();
            var clauses = named.Select(i => _clauses[i]).ToHashSet();
            // «К Олегу в пятницу ехать через весь город, напомни за час»: в пояснении лишние слова не мешают.
            int strange = places.Count(i => IsNaming(i) && !similar.Contains(i) && (isNear(_clauses[i]) || (isStrict || !isCertain) && clauses.Contains(_clauses[i])) && !EventNames.IsCommon(_words[i].Text));
            double share = whole > 0 ? score / whole : 0;
            // Названо всё событие целиком: «отпуск» — это скорее «Отпуск», чем «Оформить отпуск».
            return new(title, named.Count == 0 ? 0 : score + (matched.Count > 0 && share > 0.75 ? 0.2 : 0) - 0.25 * strange, share, named.Count, strange, [.. matched]);
        }

        // Если событие названо целиком, лишнее слово рядом не мешает: «таблетки больше пить не надо».
        static bool Fits(Guess guess, bool isStrict) => guess.Matched > 0 && (isStrict ? guess.Strange == 0 && guess.Share >= 0.3 : guess.Strange < guess.Matched || guess.Share > 0.75 && guess.Strange == guess.Matched);

        /// <summary>Насколько эти слова похожи на название какого-нибудь события.</summary>
        public double ScoreOf(IEnumerable<int> places)
        {
            int[] all = [.. places];
            return _titles.Select(title => Compare(title, all, _ => false)).Where(guess => Fits(guess, isStrict: false)).Select(guess => guess.Score).DefaultIfEmpty().Max();
        }

        public bool IsLike(CalendarEvent item, IEnumerable<int> places) => Compare(new(item.Title, item.Own, EventNames.WordsOf(item.Title)), [.. places], _ => false).Matched > 0;

        /// <summary>События, о которых может быть речь: все одинаково похожие.</summary>
        /// <param name="isStrict">Лишних слов быть не должно.</param>
        public List<Guess> Best(IReadOnlyList<int> places, Func<int, bool> isNear, bool isStrict)
        {
            var guesses = _titles.Select(title => Compare(title, places, isNear, isStrict)).Where(guess => Fits(guess, isStrict)).ToList();
            double top = guesses.Select(guess => guess.Score).DefaultIfEmpty().Max();
            return guesses.FindAll(guess => guess.Score > top - 0.01);
        }

        /// <summary>Несколько событий, названных подряд: «отмени стоматолога и парикмахера». Каждое — целиком и своими словами.</summary>
        public List<Guess> Several(IReadOnlyList<int> places)
        {
            var several = new List<Guess>();
            foreach (var guess in _titles.Select(title => Compare(title, places, _ => false)).Where(guess => guess is { Matched: > 0, Share: > 0.75, Title.Own: not null }).OrderByDescending(guess => guess.Score))
                if (!several.Exists(other => other.Places.Intersect(guess.Places).Any(i => !EventNames.IsCommon(_words[i].Text)))) several.Add(guess); // «обе встречи, и с Олегом, и с заказчиком»
            return several;
        }

        /// <summary>Хоть чем-то похожие: их остров предложит, если названного нет.</summary>
        public List<Guess> Alike(IReadOnlyList<int> places, Func<int, bool> isNear) => [.. _titles.Select(title => Compare(title, places, isNear)).Where(guess => guess.Matched > 0 && guess.Title.Own is not null)];
    }

    /// <summary>Событие, которое может быть тем самым.</summary>
    /// <param name="Rank">Чем меньше, тем вернее: названный день, ближайшее из предстоящих, уже прошедшее.</param>
    /// <param name="Target">День, на который его переносят.</param>
    readonly record struct Candidate(CalendarEvent Item, int Rank, Match? Target, bool IsDayNamed);

    static readonly TimeSpan s_far = TimeSpan.FromDays(3700);

    CalendarEvent? Upcoming(OwnEvent own) => new OwnCalendar(own).Between(_instant, _instant + s_far).FirstOrDefault();

    EventEdit? Decide(Wish wish, Names names, CalendarEvent? shown, bool isPicked, OwnCalendar own)
    {
        int[] places = [.. Enumerable.Range(0, _words.Count).Where(i => !wish.Taken[i] && !_words.IsMark(i))];
        // Если просьба есть, намёки вроде «всё равно не пойду» — только пояснения.
        var mood = wish.Mood;
        var clauses = wish.Verbs.Where(verb => mood > Mood.Fact || verb.Mood <= Mood.Fact).Select(verb => names.ClauseOf(verb.From)).ToHashSet();
        // Без глагола важна та часть, где сказано когда: «инглиш теперь в четверть седьмого, преподавательница попросила».
        if (clauses.Count == 0) clauses = [.. wish.Found.Select(match => names.ClauseOf(match.From)), .. Enumerable.Range(0, _words.Count).Where(i => _words.Is(i, s_always)).Select(names.ClauseOf)];
        bool IsNear(int clause) => clauses.Count == 0 || clauses.Contains(clause);
        bool isNamed = !isPicked && places.Any(i => names.IsNaming(i) && IsNear(names.ClauseOf(i)));
        // «Стендап завтра отменить»: дело названо раньше глагола, значит, это просьба, а не само дело, как «отменить подписку».
        bool isObjectFirst = wish.Mood == Mood.Infinitive && wish.Verbs.Find(verb => verb.Mood == Mood.Infinitive).From is var at && places.Any(i => i < at && names.IsNaming(i) && names.ClauseOf(i) == names.ClauseOf(at));
        bool isStrict = wish.Mood is not (Mood.Order or Mood.Fact) && !isObjectFirst && !wish.IsNow && !wish.IsSwap && !wish.IsFailing;

        bool isAccusative = places.Where(names.IsNaming).Take(1).Any(i => !_words.Is(i - 1, "к", "ко", "у", "по", "для", "от", "до") && AffairOf(i) is var (stem, ending) && Word(i) != stem + ending && Word(i)[^1] is 'у' or 'ю' or 'а' or 'я');
        if (ActOf(wish, isShown: shown is not null && !isNamed, isAccusative) is not { } act) return null;
        if (act == Act.Remind && wish.Found.Exists(match => match.Kind is Kind.Moment or Kind.Length)) return null; // «через 5 часов встреча с напоминанием за полчаса», «созвон в 3 на 40 минут, напомни за 5»
        isStrict |= act == Act.Remind && wish.Found.Exists(match => match.Last is not null || match.Kind == Kind.Clock); // «сменщик в отпуске с 5 по 18, напоминать не надо» — новое событие

        if (act == Act.Delete && !isNamed && _words.Has(["все "]) && SpanOfAll(wish) is var (from, to))
        {
            CalendarEvent[] all = [.. own.Between(from, to)];
            return all.Length == 0 ? null : new(EditKind.Delete, CalendarFile.Arrange(all));
        }

        if (act == Act.Delete && !isPicked && _words.Is(places.FirstOrDefault(i => names.IsNaming(i)) is var first && places.Length > 1 ? places.FirstOrDefault(i => i > first && _words.Is(i, "и"), -1) : -1, "и") && names.Several(places) is { Count: > 1 } several)
        {
            foreach (int i in several.SelectMany(guess => guess.Places)) wish.Taken[i] = true;
            var items = several.Select(guess => Locate(guess.Title.Own!, wish, act, null, isLoose: true)?.Item).OfType<CalendarEvent>().ToList();
            if (items.Count == several.Count) return new(EditKind.Delete, CalendarFile.Arrange(items), wish.IsAll);
        }

        // «Удали то, что в 15:00»: событие названо только своим временем.
        if (act == Act.Delete && !places.Any(names.IsNaming) && shown is null && wish.Mood == Mood.Order && SpanOfAll(wish) is var (since, till) && own.Between(since, till).Where(item => IsAt(item, wish, act)).ToList() is { Count: > 0 } there)
            return there.Count == 1 ? Build(act, wish, new(there[0], 0, null, IsDayNamed: true), isShown: false) : new(EditKind.Ask, CalendarFile.Arrange(there)) { Question = EditQuestion.Which };

        var guesses = isPicked ? [] : names.Best(places, IsNear, isStrict);
        // Без глагола правку выдаёт только точное название: «банк — на завтра» скорее о банке, а «встречу на завтра» — о новой встрече.
        // Угадывать правку можно, только если названо почти всё событие и сначала оно, а потом новое время: «завтра на 11 маникюр» — это запись.
        bool IsOnChosen(Names.Guess guess) => _day is { } on && guess.Title.Own is { } its && new OwnCalendar(its).Between(on, on.AddDays(1)).Any();
        if (wish.IsImplicit) guesses.RemoveAll(guess => guess.Share < 0.6 && !IsOnChosen(guess) || guess.Places.Exists(i => _words.Is(i - 1, "к", "ко")) || wish.Found.Exists(match => _words.Is(match.From, "на") && match.From < guess.Places.Min()));
        else if (wish.Verbs.Count == 0 && wish.Shift is not null && ClockOf(wish) is not null) guesses.RemoveAll(guess => guess.Share < 0.5); // «выйти на пять минут раньше, в 8:25»
        if (wish.IsImplicit) guesses.RemoveAll(guess => guess.Places.TrueForAll(i => EventNames.IsCommon(_words[i].Text)) && !IsOnChosen(guess));
        var opened = shown;
        if (shown is not null && (!isNamed && guesses.Count == 0 || guesses.Exists(guess => guess.Title.Own is { } its ? its.Id == shown.Own?.Id : guess.Title.Text == shown.Title)))
        {
            // Открытая карточка важнее остальных похожих, если только не назван другой день.
            if (shown.Own is null) return new(EditKind.Ask, [shown]) { Question = EditQuestion.Foreign };
            if (guesses.Count == 0) guesses = [new(new(shown.Title, shown.Own, []), 1, 1, 1, 0, [])];
        }
        else shown = null;

        // «Удали эту запись»: словом «запись» могли назвать что угодно, а открыта карточка одного события.
        if (guesses.Count == 0 && opened?.Own is { } its0 && places.Where(names.IsNaming).All(i => EventNames.IsCommon(_words[i].Text) || !IsNear(names.ClauseOf(i)))) (shown, guesses) = (opened, [new(new(opened.Title, its0, []), 1, 1, 1, 0, [])]);
        if (guesses.Count == 0)
        {
            bool isFirm = wish.Verbs.Exists(verb => verb.Mood is Mood.Order or Mood.Fact && verb.Act is Act.Delete or Act.Move or Act.Rename && (verb.Mood == Mood.Order || verb.Act == Act.Delete) && _words.Starts(verb.From, s_firm));
            if (!isFirm) return null;
            bool isDated = IsTask && wish.Found.Exists(match => match.Kind is Kind.Day or Kind.Clock or Kind.Moment or Kind.Rule && !_words.Is(match.From, "на"));
            if (isDated && act == Act.Move && !isNamed) return null; // «move on Saturday» — переезд
            if (!isNamed && !(wish.Mood == Mood.Fact && places.Any(names.IsNaming))) return wish.Mood == Mood.Order ? new(EditKind.Ask, Soonest(own.Items)) { Question = EditQuestion.What } : null;
            var alike = Soonest(names.Alike(places, IsNear).Select(guess => guess.Title.Own!));
            return isDated && alike.Count == 0 ? null : new(EditKind.Ask, alike) { Question = EditQuestion.Missing }; // «cancel Netflix on Friday»: ничего похожего не записано, значит, дело новое
        }
        foreach (int i in guesses[0].Places) wish.Taken[i] = true;
        // «Перенеси тренировку во вторник и в четверг на 20:00»: разом меняется или одно повторение, или все
        if (act is Act.Move or Act.Stretch && wish.Found.Exists(IsSeveral) && guesses.Select(guess => guess.Title.Own).OfType<OwnEvent>().ToList() is { Count: > 0 } asked) return new(EditKind.Ask, Soonest(asked)) { Question = EditQuestion.How };

        var candidates = new List<Candidate>();
        foreach (var guess in guesses)
            if (guess.Title.Own is { } its && Locate(its, wish, act, shown) is { } candidate) candidates.Add(candidate);
        bool isExtra = IsTask && guesses[0].Strange > 0; // «cancel gym membership tomorrow» — может быть, и не о тренировке
        if (candidates.Count == 0)
        {
            if (isExtra) return null;
            if (guesses.Find(guess => guess.Title.Own is null) is { } foreign) return isStrict ? null : new(EditKind.Ask, [new(foreign.Title.Text, "", default, default, false)]) { Question = EditQuestion.Foreign };
            return isStrict || isObjectFirst || wish.Has(Act.Remind) ? null : new(EditKind.Ask, Soonest(guesses.Select(guess => guess.Title.Own!))) { Question = EditQuestion.OtherDay };
        }
        // «Созвон с Анной еженедельно» меняет разовое событие, а «тренировка через день» — скорее уже другая тренировка.
        if (wish.IsImplicit && act == Act.Repeat && candidates.Exists(candidate => candidate.Item.Own!.Rule is not null)) return null;
        int rank = candidates.Min(candidate => candidate.Rank);
        candidates.RemoveAll(candidate => candidate.Rank > rank);
        // «Перенеси созвон на завтра»: значит, не тот, который и так завтра.
        if (candidates.Count > 1 && candidates.FindAll(candidate => candidate.Target is { Week: null } target && candidate.Item.Start.Date != target.Date) is { Count: 1 } moving) candidates = moving;
        if (wish.IsSameDay && candidates.TrueForAll(candidate => candidate.Target is not null)) return null;
        if (candidates.Count > 1 && (wish.IsImplicit && !wish.IsShifting || act == Act.Remind && wish.Found.Exists(match => match.Kind == Kind.Clock))) return null;
        if (candidates.Count > 1) return new(EditKind.Ask, CalendarFile.Arrange(candidates.Select(candidate => candidate.Item))) { Question = EditQuestion.Which };
        var edit = Build(act, wish, candidates[0], isShown: shown is not null);
        if (edit is { Question: EditQuestion.How } && isStrict && shown is null) return null; // «до пяти сдать отчёт» — просто новое событие
        if (isExtra && edit is { Kind: not EditKind.Ask }) return edit with { IsGuess = true };
        if (edit is null || shown is not null || wish.Verbs.Count > 0) return edit;
        bool isDashed = wish.Found.Exists(match => _words.Is(match.From - 1, "—", "–", "-")); // «встреча с заказчиком — на четверг»
        // «Стоматолог до 17»: он как раз идёт с 15, так что речь о конце, а не о новом деле к пяти.
        bool isEnd = act == Act.Stretch && UntilOf(wish) is not null && edit.After is { } after && after.End - after.Start <= TimeSpan.FromHours(6);
        return edit with { IsGuess = true, IsUnlikely = wish.IsImplicit && !wish.IsShifting && !isAccusative && !isDashed && !isEnd && wish.Spans.Count == 0 };
    }

    /// <summary>Ближайшие повторения этих событий, а у прошедших — последние.</summary>
    List<CalendarEvent> Soonest(IEnumerable<OwnEvent> items)
    {
        var upcoming = items.Select(Upcoming).OfType<CalendarEvent>().ToList();
        return CalendarFile.Arrange(upcoming);
    }

    /// <summary>«Отмени всё», «удали всё на завтра»: день, о котором речь. Без него просьба стёрла бы весь календарь.</summary>
    (DateTime From, DateTime To)? SpanOfAll(Wish wish)
    {
        if (wish.Found.Find(match => match.Kind == Kind.Day) is { } day) return SpanOf(day);
        if (wish.Spans.Count > 0) return wish.Spans[0];
        return _day is { } chosen ? (chosen, chosen.AddDays(1)) : null;
    }

    Act? ActOf(Wish wish, bool isShown, bool isAccusative)
    {
        // «Созвон с дизайнером давай в полпервого», но «давай завтра созвон» — о новом.
        bool isOffer = Enumerable.Range(1, Math.Max(0, _words.Count - 1)).Any(i => _words.Is(i, "давай", "давайте", "пусть", "пускай") && !IsCorrection(i - 1) && !(_words.IsMark(i - 1) && IsCorrection(i - 2)));
        bool hasGoal = wish.IsHere || wish.Shift is not null || wish.Found.Exists(match => match.Kind is Kind.Day or Kind.Clock or Kind.Part or Kind.Moment);
        bool isHint = wish.IsNow || wish.IsSwap || isShown || isOffer;
        bool isInDay = _words.Has(["будет ", "будут ", "состоится ", "пройдет "]) && wish.Found.Exists(match => match.Week is not null) && wish.Found.Count(match => match.Kind == Kind.Day) > 1; // «планёрка на следующей неделе будет во вторник»
        if (wish.Name is not null || wish.Swap is not null || wish.Has(Act.Rename)) return Act.Rename;
        if (wish.Has(Act.Remind) && (wish.Leads.Count > 0 || wish.IsSilent)) return Act.Remind;
        if (wish.IsOnce) return Act.Repeat;
        if (wish.Rule is not null && !(wish.Has(Act.Delete) && !isHint && !_words.Has(["только "])) && (isHint || wish.IsMore || wish.Has(Act.Repeat, Act.Move) || _words.Has(["только ", "сделай ", "сделать "]))) return Act.Repeat;
        if (wish.Length is not null || wish.Longer is not null || UntilOf(wish) is not null && wish.Has(Act.Stretch, Act.Shrink, Act.Last)) return Act.Stretch;
        if (wish.Verbs.Exists(verb => verb.Act == Act.Move && (verb.Mood < Mood.Hint || !wish.Has(Act.Delete)))) return Act.Move; // «можно удалять» — удаление
        // «Не будет в три, перенесли на четыре» разобрано выше, а «тренировки не будет» — отмена.
        if (wish.Has(Act.Delete)) return Act.Delete;
        // «Встречу с заказчиком — на четверг», «стоматолога с 15 на 17:30»
        bool isInto = wish.Found.Exists(match => match.Kind is Kind.Day or Kind.Clock && _words.Is(match.From, "на") && !_words.Is(match.To - 1, "неделе") && match.Weight > 0);
        if (wish.Verbs.Count == 0 && !isHint)
        {
            wish.IsImplicit = true;
            if (wish.IsShifting || isInto) return Act.Move;
            // «Планёрка 15 минут», «созвон с Анной еженедельно»
            if (wish.Found.Count > 0 && wish.Found.TrueForAll(match => match.Kind == Kind.Length)) return Act.Stretch;
            if (wish.Found.Count == 1 && wish.Found[0] is { Kind: Kind.Rule, From: > 0 }) return Act.Repeat;
            // «Тренировку завтра в 20»
            if (isAccusative && wish.Found.Exists(match => match.Kind == Kind.Day) && wish.Found.Exists(match => match.Kind == Kind.Clock))
            {
                wish.IsSameDay = true;
                return Act.Move;
            }
            wish.IsImplicit = false;
        }
        if (wish.IsFailing && hasGoal && wish.Found.Count(match => match.Kind is Kind.Day or Kind.Clock) > 1 || isInDay) return Act.Move;
        if (wish.Verbs.Count > 0 && !isHint && wish.Shift is null && !wish.IsHere) return null;
        if (wish.Shift is not null || wish.IsHere) return Act.Move;
        if (!hasGoal) return null;
        if (UntilOf(wish) is not null && wish.Found.Count(match => match.Kind == Kind.Clock) == 1 && wish.Verbs.Count == 0)
        {
            // «Английский сегодня до полвосьмого», но не «сдать отчёт до пяти»: это срок.
            wish.IsImplicit = !isHint;
            return isHint || !Enumerable.Range(0, _words.Count).Any(i => Word(i).Length > 3 && Word(i).EndsWith("ть", StringComparison.Ordinal)) ? Act.Stretch : null;
        }
        return isHint ? Act.Move : null;
    }

    /// <summary>До каких часов или до какого дня: «продли до 16:00», «отпуск продлили до 16 апреля».</summary>
    Match? UntilOf(Wish wish)
    {
        bool isEnding = wish.Verbs.Exists(verb => _words.Starts(verb.From, "законч", "конч", "заканч"));
        return wish.Found.Find(match => match.Kind is Kind.Day or Kind.Clock or Kind.Part && (_words.Is(match.From, "до", "по") || match.Kind != Kind.Day && isEnding));
    }

    static (DateTime From, DateTime To) SpanOf(Match day) => day.Week is { } monday ? (monday, monday.AddDays(7)) : (day.Date, (day.Last ?? day.Date).AddDays(1));

    /// <summary>Находит нужное повторение события и решает, где в просьбе день, на который оно записано, а где новый.</summary>
    /// <returns>null, если в названный день этого события нет.</returns>
    /// <param name="isLoose">Событий названо несколько, и день относится, может быть, к другому из них.</param>
    static bool IsSeveral(Match match) => match is { Kind: Kind.Day, Rule: not null };

    /// <summary>Дни, названные подряд: «во вторник и в четверг», а с ними и «на следующей неделе».</summary>
    List<(DateTime From, DateTime To)> SpansOf(Match several, Wish wish)
    {
        var week = wish.Found.Find(match => match is { Kind: Kind.Day, Week: not null, Name: null })?.Week;
        return [.. DaysIn(several.Rule!)!.Select(name => Array.IndexOf(s_week, name)).Select(day => week is { } monday ? monday.AddDays(day) : Ahead((DayOfWeek)((day + 1) % 7))).Order().Select(date => (date, date.AddDays(1)))];
    }

    Candidate? Locate(OwnEvent own, Wish wish, Act act, CalendarEvent? shown, bool isLoose = false)
    {
        var alone = new OwnCalendar(own);
        CalendarEvent? In((DateTime From, DateTime To) span) =>
            alone.Between(span.From, span.To).OrderBy(item => CalendarFile.LeavesAt(item) <= _instant).ThenBy(item => item.Start < span.From).FirstOrDefault();
        bool IsInto(Match day) => _words.Is(day.From, "на", "к", "ко") && !_words.Is(day.To - 1, "неделе");
        // «Встреча, которая была 05.03»: число без года ищут впереди, но речь бывает и о прошедшем.
        (DateTime From, DateTime To) Around(Match day)
        {
            var (span, months) = (SpanOf(day), day.IsMonthless ? -1 : -12);
            var earlier = (From: span.From.AddMonths(months), To: span.To.AddMonths(months));
            return day.IsByNumber && In(span) is null && In(earlier) is not null ? earlier : span;
        }

        var spans = new List<(DateTime From, DateTime To)>(wish.Spans);
        spans.AddRange(wish.Refused.Where(match => match.Kind == Kind.Day).Select(SpanOf).Where(span => In(span) is not null));
        var days = wish.Found.FindAll(match => match.Kind == Kind.Day && match != UntilOf(wish));
        Match? target = null;
        if (act == Act.Move && !wish.IsHere)
        {
            bool hasClock = wish.Shift is not null || wish.Found.Exists(match => match.Kind is Kind.Clock or Kind.Part);
            var into = days.FindAll(IsInto);
            if (into.Count == 0 && days.FindAll(day => !_words.Is(day.From, "с", "со")) is { Count: > 0 } plain)
                if (plain.Count > 1 || !hasClock || In(SpanOf(plain[0])) is null) into = [plain[^1]];
            target = into.FindLast(day => day.IsByNumber) ?? into.LastOrDefault();
            // «На следующую неделю во вторник»: неделя и день в ней названы порознь.
            if (target is { Week: not null, Name: null } && days.Find(day => day.Name is not null) is { } inside) (target, days) = (inside with { Date = target.Week!.Value.AddDays(IndexOf(inside.Name!.Value)), Name = null }, days.FindAll(day => day != inside));
            else if (target is { Name: { } name } && days.Find(day => day.Week is not null) is { } week) target = target with { Date = week.Week!.Value.AddDays(IndexOf(name)), Name = null };
            days.RemoveAll(day => into.Contains(day));
        }
        else if (act == Act.Repeat) days = [];
        if (days.Find(IsSeveral) is { } several)
        {
            var each = SpansOf(several, wish);
            spans.Add(each.Find(span => In(span) is not null) is { From.Ticks: > 0 } first ? first : each[0]);
            days = days.FindAll(day => day != several && day.Week is null);
        }
        // «В четверг на следующей неделе»
        if (days.Find(day => day.Week is not null && day.Name is null) is { } whole && days.Find(day => day.Name is not null) is { } part)
        {
            days = days.FindAll(day => day != whole && day != part);
            days.Add(part with { Date = whole.Week!.Value.AddDays(IndexOf(part.Name!.Value)), Name = null });
        }
        spans.AddRange(days.Select(day => Around(day)));

        CalendarEvent? found;
        int rank = 0;
        if (spans.Count > 0)
        {
            var span = (From: spans.Max(span => span.From), To: spans.Min(span => span.To));
            found = span.From < span.To ? In(span) : null;
            // «Завтрашнюю тренировку… хотя в пятницу у меня Олег»: день из прилагательного вернее остальных.
            if (found is null && days.Count > 0 && wish.Spans.Count > 0) found = In(wish.Spans[0]);
            // «Об отчёте 19-го напомни накануне, 18-го в девять»: второй день — подробность.
            if (found is null && isLoose) found = spans.Select(In).FirstOrDefault(item => item is not null) ?? Upcoming(own);
            if (found is null && act == Act.Remind) found = spans.Select(In).FirstOrDefault(item => item is not null);
        }
        else if (wish.IsPast) found = alone.Between(_instant - s_far, _instant).LastOrDefault(item => CalendarFile.LeavesAt(item) <= _instant);
        else if (shown is not null && shown.Own!.Id == own.Id) found = shown with { Own = own };
        else if (_day is { } chosen && In((chosen, chosen.AddDays(1))) is { } onDay) found = onDay;
        else
        {
            (found, rank) = (Upcoming(own), 1);
            if (found is null) (found, rank) = (alone.Between(_instant - s_far, _instant).LastOrDefault(), 2);
        }
        if (found is null || !IsAt(found, wish, act)) return null;
        return new(found, rank, target, spans.Count > 0);
    }

    /// <summary>Не противоречат ли названные часы началу события: «удали стоматолога в 15:00», «созвон с 11 перенеси на 12».</summary>
    bool IsAt(CalendarEvent item, Wish wish, Act act)
    {
        var clocks = wish.Found.FindAll(match => match.Kind == Kind.Clock && match != UntilOf(wish));
        if (act == Act.Move) clocks = clocks.Count > 1 ? clocks.FindAll(match => match != ClockOf(wish)) : [];
        else if (act is Act.Repeat or Act.Rename or Act.Stretch || act == Act.Remind && _words.Has(["накануне "])) clocks = [];
        int start = (int)item.Start.TimeOfDay.TotalMinutes;
        return clocks.Concat(wish.Refused.Where(match => match.Kind == Kind.Clock && act is not (Act.Move or Act.Stretch)))
            .All(match => match.Clock.Half is Half.Bare or Half.Short ? match.Clock.Minute % (12 * Hour) == start % (12 * Hour) : MinuteOf(match.Clock.Minute, match.Clock.Half) == start);
    }

    /// <summary>Новые часы: из нескольких — те, что после «на», или последние.</summary>
    Match? ClockOf(Wish wish)
    {
        var clocks = wish.Found.FindAll(match => match.Kind == Kind.Clock && match != UntilOf(wish));
        // «К семи не успеваю, давай в полдевятого»
        int offer = Enumerable.Range(0, _words.Count).LastOrDefault(i => _words.Is(i, "давай", "давайте") || wish.IsFailing && _words.Is(i, s_failing), -1);
        if (clocks.Count > 1 && offer >= 0 && clocks.FindAll(match => match.From > offer) is { Count: > 0 } later) clocks = later;
        // «Можно созвон завтра в полдвенадцатого? В десять я ещё за рулём»
        if (clocks.Count > 1 && wish.Verbs.Find(verb => verb.Act == Act.Move) is { To: > 0 } verb && clocks.FindAll(match => match.From > verb.From && !Enumerable.Range(verb.To, match.From - verb.To).Any(i => _words.Is(i, "?", "!", ";") || _words.Is(i, ".") && !_words.IsGlued(i + 1))) is { Count: > 0 } near) clocks = near;
        return clocks.FindLast(match => _words.Is(match.From, "на", "к")) ?? clocks.FindLast(match => !_words.Is(match.From, "с", "со") || match.Clock is var _ && match.Until is not null) ?? clocks.LastOrDefault();
    }
}
