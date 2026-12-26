using Island.Core.Calendars;

namespace Island.Core.Phrases;

// Просьбы изменить уже записанное: «перенеси стоматолога на пятницу», «тренировки завтра не будет», «планёрка теперь в 11». Здесь — что именно просят.
public sealed partial class EventPhrase
{
    enum Act { Delete, Move, Rename, Stretch, Shrink, Last, Remind, Repeat }

    /// <summary>
    /// Как об этом сказано. «Удали» — просьба к острову. «Удалить» — может быть, и само дело: «удалить старые фото». «Отменили» — известие,
    /// а «не будет» — и вовсе намёк. Чем слабее сказано, тем точнее должно быть названо событие.
    /// </summary>
    enum Mood { Order, Infinitive, Fact, Hint, Noun }

    readonly record struct Verb(Act Act, Mood Mood, int From, int To);

    /// <summary>На сколько сдвинуть начало или конец.</summary>
    readonly record struct Shift(int Sign, Amount By)
    {
        public DateTime From(DateTime time) => time.AddMonths(Sign * By.Months).AddDays(Sign * By.Days).AddMinutes(Sign * By.Minutes);
        public bool IsWhole => By.Minutes % WholeDay == 0;
    }

    static readonly (Act Act, Mood Mood, string[] Forms)[] s_verbs =
    [
        (Act.Delete, Mood.Order, ["удали", "удалите", "удаляй", "удаляйте", "убери", "уберите", "убирай", "убирайте", "отмени", "отмените", "отменяй", "отменяйте", "сотри", "сотрите", "вычеркни", "вычеркивай", "выкинь", "сними", "исключи", "очисти", "забудь", "снеси", "дропни", "зачеркни", "кэнсель", "закэнсель", "закансель", "отменим", "уберем", "удалим"]),
        (Act.Delete, Mood.Infinitive, ["удалить", "убрать", "отменить", "стереть", "вычеркнуть", "выкинуть", "исключить", "очистить", "отменять", "дропнуть", "закэнселить"]),
        (Act.Delete, Mood.Fact, ["отменили", "отменил", "отменила", "отменилось", "отменился", "отменилась", "отменились", "отменяется", "отменяются", "отменяем", "отменяю", "скипаю", "скипаем", "пропускаю", "пропущу"]),
        (Act.Delete, Mood.Hint, ["отмена", "отменен", "отменена", "отменено", "отменены"]),
        (Act.Move, Mood.Noun, ["сдвиг"]),
        (Act.Move, Mood.Order, ["перенеси", "перенесите", "переноси", "переносите", "сдвинь", "сдвиньте", "сдвигай", "передвинь", "передвиньте", "передвигай", "подвинь", "подвиньте", "отодвинь", "перекинь", "переставь", "перемести", "отложи", "отложите", "смести", "измени", "измените", "поменяй", "поменяйте", "смени", "переведи", "зарескедуль", "рескедуль", "перенесем", "сдвинем", "передвинем", "перекинем", "двигай", "двигайте", "двинь", "подвигай"]),
        (Act.Move, Mood.Hint, ["начнется", "начнутся", "начинается", "начинаются", "начнем", "начинаем", "стартует", "можно"]),
        (Act.Move, Mood.Infinitive, ["перенести", "переносить", "сдвинуть", "передвинуть", "подвинуть", "отодвинуть", "перекинуть", "переставить", "переместить", "отложить", "сместить", "перевести"]),
        (Act.Move, Mood.Fact, ["перенесли", "перенес", "перенесла", "перенесен", "перенесена", "перенесено", "перенесены", "переносится", "переносятся", "переносим", "переношу", "сдвинули", "сдвинул", "сдвинулся", "сдвинулась", "сдвинулось", "сдвинулись", "сдвигается", "сдвигаются", "сдвигаем", "передвинули", "переехал", "переехала", "переехало", "переехали", "переезжает", "отложили", "перевели", "поменяли", "поменял", "поменяла", "поменялся", "поменялась", "поменялось", "изменили", "изменился", "изменилась", "изменилось"]),
        (Act.Rename, Mood.Order, ["переименуй", "переименуйте", "назови", "назовите", "обзови", "обозови"]),
        (Act.Rename, Mood.Infinitive, ["переименовать", "назвать"]),
        (Act.Rename, Mood.Fact, ["называется", "называются"]),
        (Act.Stretch, Mood.Order, ["продли", "продлите", "продлевай", "удлини", "увеличь", "растяни"]),
        (Act.Stretch, Mood.Infinitive, ["продлить", "удлинить", "увеличить"]),
        (Act.Stretch, Mood.Fact, ["продлили", "продлил", "продлила", "продлевается", "продлеваем", "продлен", "продлена", "затянется", "затянутся", "затягивается"]),
        (Act.Shrink, Mood.Order, ["сократи", "сократите", "сокращай", "укороти", "уменьши", "урежь"]),
        (Act.Shrink, Mood.Infinitive, ["сократить", "укоротить", "уменьшить"]),
        (Act.Shrink, Mood.Fact, ["сократили", "сократил", "сократился", "сократилась", "сократилось", "сокращается"]),
        (Act.Last, Mood.Hint, ["продлится", "продлятся", "длится", "длятся", "длиться", "займет", "займут", "занимает", "идет", "идут", "пойдет", "пойдут", "уложимся", "закладывай", "закладывайте", "заложи", "закончится", "закончатся", "кончится", "заканчивается"]),
        (Act.Remind, Mood.Order, ["напомни", "напомните", "напоминай", "напоминайте", "предупреди", "предупредите", "уведоми", "пингани", "пингуй", "пни", "дерни", "толкни", "маякни", "свистни", "пиликай", "дергай", "беспокой", "звони", "буди"]),
        (Act.Remind, Mood.Infinitive, ["напомнить", "напоминать", "предупредить"]),
        (Act.Remind, Mood.Noun, ["напоминание", "напоминания", "напоминаний", "напоминанием", "напоминалка", "напоминалку", "напоминалки", "ремайндер", "ремайндеры"]),
        (Act.Repeat, Mood.Order, ["повторяй", "повторяйте"]),
        (Act.Repeat, Mood.Order, ["оставь", "оставьте", "оставить"]), // «оставь только ближайшую»; без «только» это вовсе не о повторениях
        (Act.Repeat, Mood.Infinitive, ["повторять"]),
        (Act.Repeat, Mood.Fact, ["повторяется", "повторяются", "повторялась", "повторялся", "повторялось"]),
        (Act.Repeat, Mood.Noun, ["повтор", "повторением"]),
    ];

    // Слова, похожие на эти глаголы на одну букву, но совсем другие.
    static readonly string[] s_notVerbs = ["удачи", "измена", "найдет", "пойдем", "займем", "назову", "перенос", "переноса", "отменный", "смена", "смену", "смены", "смене", "сменой", "сменка", "звонит", "звонил", "будит"];

    /// <summary>«Не будет», «не состоится», «не идём», «больше не нужно».</summary>
    static readonly string[] s_callingOff = ["будет", "состоится", "состоятся", "идем", "иду", "пойдем", "пойду", "хожу", "ходим", "еду", "едем", "поеду", "поедем", "нужно", "нужна", "нужен", "нужны", "надо", "актуально"];

    /// <summary>«Сегодня не успею, позвоню завтра».</summary>
    static readonly string[] s_failing = ["успею", "успеваю", "успеем", "успеваем", "смогу", "сможем", "получится", "получается"];

    static readonly string[] s_always = ["теперь", "отныне", "впредь", "всегда", "постоянно"];
    static readonly string[] s_whole = ["все", "всю", "всех", "вся", "весь", "всей", "совсем", "насовсем", "навсегда", "полностью", "целиком", "вообще", "серию", "серия", "серии", "повторы", "повторения", "повторений", "каждый", "каждая", "каждую", "каждое", "везде"];

    /// <summary>Слова, которые о событии ничего не говорят. Предлоги и союзы сюда входят тоже.</summary>
    static readonly HashSet<string> s_idle =
    [
        "а", "и", "но", "да", "ну", "то", "в", "во", "на", "с", "со", "к", "ко", "о", "об", "обо", "у", "за", "из", "от", "до", "по", "про", "для", "при", "под", "без", "или", "не", "нет", "ли", "же", "бы", "ка", "так", "что", "чтобы", "как", "когда", "там", "тут", "здесь", "сюда", "вот",
        "я", "мы", "ты", "вы", "он", "она", "оно", "они", "его", "ее", "их", "ему", "ей", "меня", "мне", "мной", "нас", "нам", "тебя", "себя", "мой", "мою", "мое", "моя", "мои", "моего", "наш", "нашу", "свой", "свою", "это", "этот", "эту", "эта", "эти", "этого", "этой", "этом", "этих", "тот", "ту", "те", "той",
        "которая", "который", "которое", "которую", "которые", "был", "была", "было", "были", "быть", "будет", "будут", "буду", "есть", "уже", "еще", "тоже", "также", "только", "лишь", "просто", "сам", "сама", "само", "один", "одна", "одно", "одну", "раз", "вместо", "пусть", "пускай", "давай", "давайте", "больше", "снова", "опять", "потом", "сразу",
        "пожалуйста", "плиз", "пж", "плз", "слушай", "послушай", "короче", "кстати", "оказывается", "кажется", "вроде", "наверное", "ой", "эй", "ок", "окей", "алиса", "остров", "привет", "спасибо", "можешь", "можете", "хочу", "прошу", "надо", "нужно", "нужна", "нужен", "нужны", "можно", "лучше", "придется",
        "событие", "события", "событий", "событию", "мероприятие", "календарь", "календаря", "календаре", "время", "времени", "дата", "дату", "срок", "начало", "начала", "конец", "название", "имя", "число", "числа", "длительность", "продолжительность", "причина", "курс", "начнется", "начнутся", "начинается", "начинаются", "начинаться", "начнем", "проводят", "проводим", "проходит", "проходят", "состоится", "остается", "оставь", "оставить",
        "поправь", "поправить", "исправь", "исправить", "сделай", "сделать", "поставь", "поставить", "добавь", "добавить", "отключи", "отключить", "выключи", "выключить", "попросил", "попросила", "попросили", "просит", "сказал", "сказала", "сказали", "говорит", "закончился", "закончилась", "закончен", "кончился", "могу", "смогу", "сможем", "успеваю", "успею", "успеваем", "пойду", "хожу", "иду", "идем", "помню", "дополнительно",
        "вечно", "постоянно", "пока", "всего", "никто", "ничего", "опять", "короткая", "короткий", "короткое", "прошел", "прошла", "прошло", "договорились", "новый", "новая", "новое", "разок", "отсюда", "оттуда", "прошу", "будь", "добр", "добры", "напиши", "запланировано", "стоит", "передумал", "передумали", "врач", "благодарю",
        "иначе", "ровно", "примерно", "прежняя", "прежнее", "прежний", "обратно", "назад", "позже", "раньше", "попозже", "пораньше", "позднее", "дольше", "короче", "месяца", "месяц", "неделю", "день", "дня", "часов", "часа", "минут", "никак", "точно", "опаздываю", "заболел", "заболела",
    ];

    /// <summary>Всё, что сказано в просьбе, кроме названия самого события.</summary>
    sealed class Wish(int count)
    {
        /// <summary>Слова, которые остров уже понял или пропустил.</summary>
        public bool[] Taken { get; } = new bool[count];
        /// <summary>Из них пропущенные: причины и то, от чего тут же отказались.</summary>
        public bool[] Ignored { get; } = new bool[count];
        public List<Verb> Verbs { get; } = [];
        /// <summary>Дни, часы и повторения; отвергнутые («не в три, а в четыре») лежат отдельно.</summary>
        public List<Match> Found { get; set; } = [];
        public List<Match> Refused { get; } = [];

        /// <summary>«Теперь», «отныне»: и просьба, и сразу обо всех повторениях.</summary>
        public bool IsNow { get; set; }
        /// <summary>«Все», «совсем», «больше не».</summary>
        public bool IsAll { get; set; }
        /// <summary>«Только эту», «ближайшую».</summary>
        public bool IsOne { get; set; }
        /// <summary>«Ещё», «дополнительно»: к тому, что есть.</summary>
        public bool IsMore { get; set; }
        /// <summary>«Прошлую встречу».</summary>
        public bool IsPast { get; set; }
        /// <summary>«Сюда»: на выбранный день.</summary>
        public bool IsHere { get; set; }
        /// <summary>«Не X, а Y».</summary>
        public bool IsSwap { get; set; }
        public bool IsSilent { get; set; }
        public bool IsOnce { get; set; }
        /// <summary>«С пятницы на вторник»: переносят и без глагола.</summary>
        public bool IsShifting { get; set; }
        /// <summary>О правке говорит только сам вид фразы.</summary>
        public bool IsImplicit { get; set; }
        /// <summary>Правка это, только если событие записано как раз на названный день: «тренировку завтра в 20».</summary>
        public bool IsSameDay { get; set; }
        /// <summary>«Не в этот четверг, а в следующий».</summary>
        public bool IsNextWeek { get; set; }
        /// <summary>«Со следующей недели», «с первого апреля»: серия меняется с этого дня.</summary>
        public DateTime? Since { get; set; }
        /// <summary>«Не успею».</summary>
        public bool IsFailing { get; set; }
        /// <summary>«Каждого месяца», «каждый раз»: сильнее, чем названный день.</summary>
        public bool IsEvery { get; set; }
        /// <summary>«Не в кино, а в театр»: слово названия и то, что должно встать на его место.</summary>
        public (int Old, string New)? Swap { get; set; }

        /// <summary>Дни, на которые событие записано сейчас: «завтрашний созвон», «в этом месяце».</summary>
        public List<(DateTime From, DateTime To)> Spans { get; } = [];
        public Shift? Shift { get; set; }
        /// <summary>На сколько стать длиннее.</summary>
        public Shift? Longer { get; set; }
        /// <summary>Сколько теперь длится.</summary>
        public Amount? Length { get; set; }
        public List<int> Leads { get; set; } = [];
        public string? Rule { get; set; }
        public string? Name { get; set; }

        public bool Has(params ReadOnlySpan<Act> acts)
        {
            foreach (var verb in Verbs)
                if (acts.Contains(verb.Act)) return true;
            return false;
        }

        public void Take(int from, int to) => Array.Fill(Taken, true, from, to - from);

        public void Ignore(int from, int to)
        {
            Take(from, to);
            Array.Fill(Ignored, true, from, to - from);
        }

        public Mood Mood => Verbs.Count == 0 ? Mood.Hint : Verbs.Min(verb => verb.Mood);
    }

    /// <summary>Понимает просьбу изменить событие, которое уже записано.</summary>
    /// <param name="now">Местное время.</param>
    /// <param name="day">День, выбранный в календаре.</param>
    /// <param name="shown">Событие, о котором сейчас рассказывает остров: его можно не называть.</param>
    /// <param name="isPicked">Событие выбрали из предложенных: каким словом его назвали в просьбе, уже неважно.</param>
    /// <param name="own">События, которые можно менять.</param>
    /// <param name="known">Все события на виду, и чужие тоже: если просят изменить чужое, остров это объяснит.</param>
    /// <returns>null, если это не просьба, а, может быть, новое событие.</returns>
    public static EventEdit? ParseEdit(string text, DateTime now, DateTime? day, CalendarEvent? shown, bool isPicked, OwnCalendar own, IReadOnlyList<CalendarEvent> known)
    {
        var english = EnglishPhrase.Read(text, now.Date, title => own.Items.Any(item => item.Title.Contains(title, StringComparison.OrdinalIgnoreCase)));
        var edit = new EventPhrase(english?.Text ?? text, now, day) { IsTask = english?.IsTask == true }.Edit(shown, isPicked, own, known);
        return edit is null || english is null ? edit : Back(edit);

        // Понятые места — в самой английской фразе.
        EventEdit Back(EventEdit its) => its with { After = its.After is { } after ? after with { Title = english.Restore(after.Title), Marks = english.Back(after.Marks) } : null, Marks = english.Back(its.Marks), Other = its.Other is { } other ? Back(other) : null };
    }

    EventEdit? Edit(CalendarEvent? shown, bool isPicked, OwnCalendar own, IReadOnlyList<CalendarEvent> known)
    {
        if (Enumerable.Range(0, _words.Count).All(_words.IsMark) || IsAdding()) return null;
        var names = new Names(this, own, known);
        var wish = new Wish(_words.Count);
        SkipReasons(wish);
        ReadVerbs(wish);
        SkipCorrected(wish, names);
        ReadArrow(wish, names);
        if (wish.Has(Act.Rename) || _words.Has(["назван"])) ReadName(wish, names, shown);
        else if (_words.Is(0, "вместо")) ReadReplacement(wish);
        if (wish.Name is null) ReadSwap(wish, names, shown);
        ReadDetails(wish);
        var edit = Decide(wish, names, shown, isPicked, own);
        return edit is null ? null : edit with { Marks = MarksOf(wish) };
    }

    /// <summary>«Добавь встречу» — это всегда новое событие. Но «добавь к встрече напоминание за час» — правка.</summary>
    bool IsAdding()
    {
        int i = 0;
        while (i < _words.Count && (IsLoose(i) || _words.Is(i, s_opening) || _words.Is(i, s_polite))) i++;
        return _words.Is(i, s_adding) && !_words.Has(["напоминан", "напоминал", "повтор"]);
    }

    IReadOnlyList<(int From, int To)> MarksOf(Wish wish)
    {
        var marks = new List<(int From, int To)>();
        for (int i = 0; i < wish.Taken.Length; i++)
        {
            if (!IsKnown(i)) continue;
            int from = i;
            while (IsKnown(i + 1)) i++;
            while (from < i && _words.IsMark(from) && _words[from].Text is "," or "." or "-" or "—" or "–") from++;
            if (!_words.IsMark(from)) marks.Add(_words.Place(from, i + 1));
        }
        return marks;

        bool IsKnown(int i) => i < wish.Taken.Length && wish.Taken[i] && !wish.Ignored[i];
    }

    // ---- Лишнее ----

    /// <summary>«…, потому что начальник улетает в пятницу»: причина ничего не меняет, а дней и дел в ней хватает.</summary>
    void SkipReasons(Wish wish)
    {
        for (int i = 1; i < _words.Count; i++)
        {
            if (_words[i].IsQuoted || !(_words.Is(i, "потому", "поскольку", "ведь", "ибо") || _words.Is(i, "так") && _words.Is(i + 1, "как") || _words.Is(i, "а") && _words.Is(i + 1, "то") && _words.IsMark(i - 1))) continue;
            // Просьба бывает и после причины: «так как заболел, отмени стоматолога».
            int to = i + 1;
            while (to < _words.Count && !(_words.IsMark(to - 1) && ReadVerb(to) is { Mood: Mood.Order } && !Enumerable.Range(0, i).Any(before => ReadVerb(before) is { Mood: Mood.Order or Mood.Infinitive }))) to++;
            wish.Ignore(i, to);
            i = to;
        }
    }

    /// <summary>«Ой, нет», «хотя стоп», «вернее»: от сказанного раньше отказались.</summary>
    bool IsCorrection(int i) => !_words[i].IsQuoted && (_words.Is(i, "ой", "вернее", "точнее", "стоп", "вру", "хотя") || _words.Is(i, "нет") && (_words.IsMark(i - 1) || _words.Is(i - 1, "хотя", "ой")) || _words.Is(i, "то") && _words.Is(i + 1, "есть"));

    /// <summary>Поправились ли между этими местами.</summary>
    bool IsCorrected(int from, int to) => Enumerable.Range(from, Math.Max(0, to - from)).Any(IsCorrection);

    /// <summary>«Удали стоматолога, ой нет, не его — парикмахера», «кино оставь, удали созвон».</summary>
    void SkipCorrected(Wish wish, Names names)
    {
        for (int i = 0; i < _words.Count; i++)
        {
            if (!_words.Is(i, "оставь", "оставьте") || wish.Taken[i] || !wish.Verbs.Exists(verb => names.ClauseOf(verb.From) != names.ClauseOf(i))) continue;
            foreach (int j in Enumerable.Range(0, _words.Count).Where(j => names.ClauseOf(j) == names.ClauseOf(i))) wish.Ignore(j, j + 1);
        }
        int slip = Enumerable.Range(1, Math.Max(0, _words.Count - 1)).LastOrDefault(i => !wish.Taken[i] && IsCorrection(i), -1);
        if (slip < 0) return;
        // Новое название события — в просьбе или само по себе, а не в пояснении: «хотя в пятницу у меня Олег».
        var after = Enumerable.Range(slip, _words.Count - slip).Where(i => !wish.Taken[i]).GroupBy(names.ClauseOf)
            .Where(clause => wish.Verbs.Exists(verb => names.ClauseOf(verb.From) == clause.Key) || !clause.Any(i => _words.Is(i, "у") || ReadDay(i) is not null || ReadClock(i, isAfterDay: false) is not null)).SelectMany(clause => clause);
        if (names.ScoreOf(after) <= 0) return;
        for (int i = 0; i < slip; i++)
            if (!wish.Taken[i] && names.IsNaming(i) && ReadDay(i) is null && !_words[i].IsQuoted) wish.Ignore(i, i + 1);
    }

    /// <summary>«Созвон → 14:00», «кино с Катей → театр с Катей».</summary>
    void ReadArrow(Wish wish, Names names)
    {
        int arrow = Enumerable.Range(1, Math.Max(0, _words.Count - 1)).FirstOrDefault(i => _words.Is(i, "→", "⇒") || _words.Is(i, "-", "=") && _words.Is(i + 1, ">") && _words.IsGlued(i + 1), -1);
        int next = _words.Is(arrow + 1, ">") ? arrow + 2 : arrow + 1;
        if (arrow < 0 || next >= _words.Count || wish.Verbs.Count > 0 || names.ScoreOf(Enumerable.Range(0, arrow)) <= 0) return;
        wish.Take(arrow, next);
        if (Find(wish.Taken).Exists(match => match.From >= next))
        {
            wish.IsShifting = true;
            wish.Verbs.Add(new(Act.Move, Mood.Order, arrow, next));
            return;
        }
        var (left, right) = _words.Place(next, _words.Count);
        string name = _words.Raw(left, right).Trim(' ', '«', '»', '"', '“', '”', '„', '.');
        if (name.Length == 0) return;
        wish.Name = char.ToUpper(name[0], System.Globalization.CultureInfo.CurrentCulture) + name[1..];
        wish.Verbs.Add(new(Act.Rename, Mood.Order, arrow, next));
        wish.Take(next, _words.Count);
    }

    // ---- Глаголы ----

    Verb? ReadVerb(int i)
    {
        string word = Word(i);
        if (word.Length < 3 || _words[i].IsQuoted || word.StartsWith("остав", StringComparison.Ordinal) && !_words.Has(["только ", "лишь "])) return null;
        // «МРТ в пятницу — отмена» — известие, а «отмена подписки» — дело.
        if (word == "отмена" && (i + 1 == _words.Count || _words.IsMark(i + 1))) return new(Act.Delete, Mood.Fact, i, i + 1);
        foreach (var (act, mood, forms) in s_verbs)
            if (forms.Contains(word)) return new(act, mood, i, i + 1);
        if (word.Length < 5 && word is not ("удли" or "удал") || s_notVerbs.Contains(word)) return null;
        foreach (var (act, mood, forms) in s_verbs)
            if (act != Act.Last && Array.Exists(forms, form => form.Length >= 5 && form[0] == word[0] && PhraseWords.IsAlmost(form, word))) return new(act, mood, i, i + 1);
        return null;
    }

    void ReadVerbs(Wish wish)
    {
        for (int i = 0; i < _words.Count; i++)
        {
            if (wish.Taken[i]) continue;
            if (ReadVerb(i) is { } verb)
            {
                // «Перенеси отменить подписку на завтра»: после просьбы это уже само название. А «напоминать не нужно» — всё ещё просьба.
                if (verb.Mood == Mood.Infinitive && verb.Act is not (Act.Remind or Act.Repeat) && wish.Verbs.Exists(other => other.Mood is Mood.Order or Mood.Infinitive)) continue;
                wish.Verbs.Add(verb);
                wish.Take(verb.From, verb.To);
            }
            else if (_words.Is(i, "не") && _words.Is(i + 1, s_failing)) wish.IsFailing = true;
            else if (_words.Is(i, "не") && _words.Is(i + 1, s_callingOff) && !_words[i].IsQuoted && !IsAbout(i, Act.Remind) && !IsAbout(i, Act.Repeat))
            {
                wish.Verbs.Add(new(Act.Delete, Mood.Hint, i, i + 2));
                wish.Take(i, i + 2);
            }
        }

        // «Напоминать не нужно», «не нужно повторять»
        bool IsAbout(int i, Act act) => _words.Is(i + 1, s_needless) && (ReadVerb(SkipBetween(i - 1, -1))?.Act == act || ReadVerb(SkipBetween(i + 2, 1))?.Act == act);
    }

    static readonly string[] s_needless = ["нужно", "надо", "нужен", "нужна", "нужны"];

    /// <summary>«Напоминать мне больше не нужно»: слова посередине ничего не меняют.</summary>
    int SkipBetween(int i, int step)
    {
        while (_words.Is(i, "мне", "нам", "больше", "уже", "пока", "совсем", "вообще")) i += step;
        return i;
    }

    /// <summary>Отрицают ли сам этот глагол: «не повторяй», «повторять не нужно», «больше не нужно повторять», «без повторений», «напоминание не нужно».</summary>
    /// <returns>Место вместе с отрицанием.</returns>
    (int From, int To)? Refusal(Verb verb)
    {
        int before = SkipBetween(verb.From - 1, -1), after = SkipBetween(verb.To, 1);
        if (_words.Is(before, "не", "без")) return (before, verb.To);
        if (_words.Is(after, "не") && _words.Is(after + 1, s_needless)) return (verb.From, after + 2);
        return _words.Is(before, "нужно", "надо") && _words.Is(before - 1, "не") ? (before - 1, verb.To) : null;
    }

    // ---- Подробности ----

    void ReadDetails(Wish wish)
    {
        foreach (var verb in wish.Verbs.FindAll(verb => verb.Act is Act.Remind or Act.Repeat))
        {
            if (_words.Starts(verb.From, "остав")) wish.IsOnce = true;
            if (Refusal(verb) is not var (from, to)) continue;
            if (verb.Act == Act.Remind) wish.IsSilent = true;
            else wish.IsOnce = true;
            if (Enumerable.Range(from, to - from).Any(i => _words.Is(i, "больше"))) wish.IsAll = true;
            wish.Take(from, to);
        }
        bool isAboutReminder = wish.Has(Act.Remind);
        if (isAboutReminder && _words.Has(["напоминан", "напоминал"]) && _words.Has(["отключ", "выключ"])) wish.IsSilent = true;

        for (int i = 0; i < _words.Count; i++)
        {
            if (_words[i].IsQuoted || wish.Taken[i]) continue;
            int to = ReadSameTime(i) ?? ReadPlace(i, wish) ?? ReadShift(i, wish) ?? ReadLasting(i, wish) ?? ReadAdjective(i, wish) ?? i;
            // «Дёрни меня минут за сорок»
            if (to == i && isAboutReminder && _words.Is(i, "минут", "часа", "часов") && _words.Is(i + 1, "за") && i + 2 is var early && ReadNumber(ref early) is { } about)
            {
                wish.Leads.Add(about * (_words.Is(i, "минут") ? 1 : Hour));
                to = early;
            }
            if (to == i && isAboutReminder && _words.Is(i, "за", "накануне", "задень"))
            {
                if (_words.Is(i, "задень"))
                {
                    wish.Leads.Add(WholeDay);
                    to = i + 1;
                }
                else if (ReadLeads(i, i) is { } leads)
                {
                    if (wish.Leads.Count > 0 && IsCorrected(0, i)) wish.Leads.Clear();
                    if (!_words.Is(i - 1, "не")) wish.Leads.AddRange(leads.Leads); // «не за десять минут, а за час»
                    to = leads.To;
                }
                // «За два часа, хотя нет, за три»
                else if (wish.Leads.Count > 0 && IsCorrected(0, i) && i + 1 is var number && ReadNumber(ref number) is { } several)
                {
                    int unit = wish.Leads[^1] % WholeDay == 0 ? WholeDay : wish.Leads[^1] % Hour == 0 ? Hour : 1;
                    wish.Leads.Clear();
                    wish.Leads.Add(several * unit);
                    to = number;
                }
            }
            if (to == i) continue;
            wish.Take(i, to);
            i = to - 1;
        }

        foreach (var match in Find(wish.Taken))
        {
            wish.Take(match.From, match.To);
            if (match.Kind == Kind.Not)
            {
                // «Не в три, а в четыре». А «в шесть, хотя нет, в семь» — просто оговорка.
                wish.IsSwap |= match.Other is not null;
                if (match.Other is { } refused) wish.Refused.Add(refused);
            }
            else if (_words.Is(match.From - 1, "не", "вместо"))
            {
                wish.Take(match.From - 1, match.From);
                wish.IsSwap = true;
                wish.Refused.Add(match);
            }
            else if (match.Kind == Kind.Lead) wish.Leads.AddRange(match.Leads);
            else wish.Found.Add(match);
        }
        // «С пятницы на вторник», «с 15 на 17:30», а «с 16 на 18 марта» — это тоже дни.
        foreach (var match in wish.Found.FindAll(match => _words.Is(match.From, "с", "со") && match.Until is null))
        {
            if (wish.Found.Find(other => (other.From == match.To || other.From == match.To + 1 && _words.IsMark(match.To)) && _words.Is(other.From, "на")) is not { } next) continue;
            if (match.Kind == Kind.Clock && next is { Kind: Kind.Day, IsByNumber: true } && match.Clock.Half == Half.Bare) wish.Found.Remove(match);
            else if (match.Kind != next.Kind) continue;
            wish.IsShifting = true;
        }
        wish.IsSwap |= wish.Found.Exists(match => _words.Is(match.From - 1, "а") && Enumerable.Range(0, match.From - 1).Any(i => _words.Is(i, "не"))); // «сдать не 19, а 22-го»
        // «Каждую неделю, то есть нет, раз в две недели»
        var rules = wish.Found.FindAll(match => match.Kind == Kind.Rule);
        for (int i = 1; i < rules.Count; i++)
            if (IsCorrected(rules[i - 1].To, rules[i].From)) wish.Found.Remove(rules[i - 1]);
        if (wish.IsNextWeek) wish.Found = [.. wish.Found.Select(match => match.Name is null ? match : match with { Date = match.Date.AddDays(7), Name = null })];
        if (wish.Found.Exists(match => match.Kind == Kind.Rule)) wish.Rule = JoinRules(wish.Found, [])!.Rule;
        // «Не только по вторникам и четвергам, но ещё и по субботам»
        if (wish.Rule is not null && _words.Has(["только "]) && Enumerable.Range(0, _words.Count).Any(i => _words.Is(i, "не") && _words.Is(i + 1, "только")))
            wish.Rule = WithDays(wish.Rule, wish.Found.Where(match => match.Kind == Kind.Rule).SelectMany(match => DaysIn(match.Rule!) ?? []));
        // «С первого апреля тренировки в 20:00»
        if (wish.Found.Find(match => match is { Kind: Kind.Day, Last: null } && _words.Is(match.From, "с", "со")) is { } since && !wish.IsShifting && (wish.IsNow || wish.Rule is not null))
        {
            wish.Since = since.Date;
            wish.Found.Remove(since);
        }

        for (int i = 0; i < _words.Count; i++)
        {
            if (wish.Taken[i] || _words[i].IsQuoted) continue;
            string word = Word(i);
            bool isKnown = true;
            if (_words.Is(i, s_always) || word.Length > 5 && PhraseWords.IsAlmost("теперь", word)) wish.IsNow = true;
            else if (_words.Is(i, "каждого", "каждый") && _words.Is(i + 1, "месяца", "раз", "месяц", "недели"))
            {
                wish.IsEvery = true;
                wish.Taken[i + 1] = true;
            }
            else if (_words.Is(i, s_whole)) wish.IsAll = true;
            else if (word == "больше" && _words.Has(["не "])) wish.IsAll = true;
            else if (word is "еще" or "дополнительно" or "также") wish.IsMore = true;
            else if (word == "разок") wish.IsOne = true;
            else if (_words.Is(i, "новый", "новая", "новое") && _words.Is(i + 1, "срок", "дата", "время")) wish.IsSwap = true;
            else if (word.StartsWith("ближайш", StringComparison.Ordinal) || word is "эту" or "этот" or "разово" or "следующую" or "следующий" or "следующее" || word is "только" or "лишь" && _words.Is(i + 1, "это", "одно", "одну", "один") || word == "это" && _words.Is(i + 1, "одно", "событие", "занятие")) wish.IsOne = true;
            else if (word.StartsWith("прошл", StringComparison.Ordinal) || word.StartsWith("предыдущ", StringComparison.Ordinal)) wish.IsPast = true;
            else if (RuleOfWord(word) is { } rule) wish.Rule ??= rule;
            else isKnown = false;
            if (isKnown) wish.Taken[i] = true;
        }

        // «Сделай еженедельным»
        static string? RuleOfWord(string word) => word.StartsWith("еженедельн", StringComparison.Ordinal) ? "FREQ=WEEKLY" : word.StartsWith("ежедневн", StringComparison.Ordinal) ? "FREQ=DAILY" : word.StartsWith("ежемесячн", StringComparison.Ordinal) ? "FREQ=MONTHLY" : word.StartsWith("ежегодн", StringComparison.Ordinal) ? "FREQ=YEARLY" : null;
    }

    /// <summary>«Время то же», «на то же время»: часы не меняются.</summary>
    int? ReadSameTime(int i)
    {
        int j = _words.Is(i, "в", "на") ? i + 1 : i;
        if (_words.Is(j, "время"))
        {
            int to = j + 1;
            while (_words.Is(to, "то", "же", "самое", "прежнее", "такое", "тоже", "не", "меняй", "меняется", "меняем")) to++;
            return to > j + 1 ? to : null;
        }
        if (!_words.Is(j, "то", "тоже", "это", "такое", "прежнее")) return null;
        int time = j + 1;
        while (_words.Is(time, "же", "самое")) time++;
        return _words.Is(time, "время") ? time + 1 : null;
    }

    /// <summary>«Сюда», «в этот день», «в этом месяце».</summary>
    int? ReadPlace(int i, Wish wish)
    {
        // «Со следующей недели планёрка в 9:30»
        if (_words.Is(i, "с", "со") && IsNext(Word(i + 1)) && _words.Is(i + 2, "недели", "месяца"))
        {
            (wish.IsNow, wish.Since) = (true, _words.Is(i + 2, "недели") ? ThisMonday.AddDays(7) : new DateTime(_today.Year, _today.Month, 1).AddMonths(1));
            return i + 3;
        }
        // «Попозже: в полшестого вместо двух»
        if (_words.Is(i, "вместо") && i + 1 is var number && ReadNumber(ref number) is { } hour and <= 24 && !_words.Is(number, ":", ".", "часов"))
        {
            wish.IsSwap = true;
            wish.Refused.Add(new(Kind.Clock, i, number) { Clock = new(hour * Hour) });
            return number;
        }
        // «В четверг, только не в этот, а в следующий»
        if (_words.Is(i, "не") && _words.Is(i + 1, "в", "на") && _words.Is(i + 2, "этот", "эту", "это") && (_words.Is(i + 3, ",") ? i + 4 : i + 3) is var other && _words.Is(other, "а") && _words.Is(other + 1, "в", "на") && IsNext(Word(other + 2)))
        {
            wish.IsNextWeek = true;
            return other + 3;
        }
        if (_words.Is(i, "сюда"))
        {
            wish.IsHere = true;
            return i + 1;
        }
        if (_words.Is(i, "в", "на") && _words.Is(i + 1, "этот"))
        {
            int day = _words.Is(i + 2, "же", "самый") ? i + 3 : i + 2;
            if (_words.Is(day, "раз"))
            {
                wish.IsOne = wish.IsSwap = true;
                return day + 1;
            }
            if (!_words.Is(day, "день")) return null;
            if (_words.Is(i, "на")) wish.IsHere = true;
            else if (_day is { } chosen) wish.Spans.Add((chosen, chosen.AddDays(1)));
            return day + 1;
        }
        if (_words.Is(i, "в") && _words.Is(i + 2, "месяце") && (IsThis(Word(i + 1)) || IsNext(Word(i + 1))) && !_words.Is(i + 4, "числа", "го"))
        {
            var month = new DateTime(_today.Year, _today.Month, 1).AddMonths(IsNext(Word(i + 1)) ? 1 : 0);
            wish.Spans.Add((month, month.AddMonths(1)));
            return i + 3;
        }
        return null;
    }

    static int LaterOrEarlier(string word) => word switch { "позже" or "позднее" or "попозже" or "вперед" => 1, "раньше" or "пораньше" or "назад" => -1, _ => 0 };

    static int LongerOrShorter(string word) => word switch { "дольше" or "длиннее" or "подольше" => 1, "короче" or "меньше" or "покороче" => -1, _ => 0 };

    /// <summary>«На час позже», «на полтора часа раньше», «позже на день», «на полчаса дольше», а рядом с «сдвинь» и просто «на час».</summary>
    int? ReadShift(int i, Wish wish)
    {
        if ((LaterOrEarlier(Word(i)) != 0 || LongerOrShorter(Word(i)) != 0) && _words.Is(i + 1, "на") && ReadAmount(SkipSoftener(i + 2)) is { } after)
        {
            if (LaterOrEarlier(Word(i)) is not 0 and var way) wish.Shift = new(way, after);
            else wish.Longer = new(LongerOrShorter(Word(i)), after);
            return after.To;
        }
        int j = SkipSoftener(i);
        bool isOn = _words.Is(j, "на");
        if (isOn) j = SkipSoftener(j + 1);
        if (ReadAmount(j) is not { } amount) return null;
        if (LaterOrEarlier(Word(amount.To)) is not 0 and var sign && (isOn || !_words.Is(amount.To, "назад")))
        {
            wish.Shift = new(sign, amount);
            return amount.To + 1;
        }
        if (LongerOrShorter(Word(amount.To)) is not 0 and var length)
        {
            wish.Longer = new(length, amount);
            return amount.To + 1;
        }
        if (!isOn || QualifierOf(Word(amount.To)) is not null) return null;
        if (wish.Has(Act.Stretch, Act.Shrink))
        {
            wish.Longer = new(wish.Has(Act.Shrink) ? -1 : 1, amount);
            return amount.To;
        }
        // «Перенеси на два часа» — это в два часа, а «сдвинь на два часа» и «перенеси на полчаса» — на столько позже.
        bool isShift = amount.Minutes % Hour != 0 || amount.Days > 0 || amount.Months > 0 || _words.Has(["сдви", "двин", "отлож", "подвин", "передвин", "отодвин"]);
        if (!wish.Has(Act.Move) || !isShift) return null;
        wish.Shift = new(1, amount);
        return amount.To;
    }

    /// <summary>«Идёт два часа», «продлится час», «уложимся в полчаса», «теперь по 15 минут», «сократи до получаса».</summary>
    int? ReadLasting(int i, Wish wish)
    {
        bool isAfterVerb = wish.Verbs.Exists(verb => verb.Act == Act.Last && verb.To == i);
        int j = SkipSoftener(i);
        // «Займёт не час, а два»
        if (isAfterVerb && _words.Is(j, "не") && ReadAmount(j + 1) is { } wrong && (_words.Is(wrong.To, ",") ? wrong.To + 1 : wrong.To) is var but && _words.Is(but, "а")) j = but + 1;
        else if (isAfterVerb && _words.Is(j, "в", "не")) j += _words.Is(j, "не") ? 2 : 1; // «не больше часа»
        else if (_words.Is(j, "по", "всего")) j++;
        else if (_words.Is(j, "до") && wish.Has(Act.Stretch, Act.Shrink)) j++;
        else if (!isAfterVerb) return null;
        j = SkipSoftener(j);
        if (_words.Is(j - 1, "по") && _words.Is(j, "часу") || _words.Is(j - 1, "до") && _words.Is(j, "часа") && !_words.Is(j + 1, "дня", "ночи"))
        {
            wish.Length = new(Hour, 0, 0, j + 1);
            wish.IsAll |= _words.Is(j, "часу");
            return j + 1;
        }
        int about = j + 1;
        // «Займёт минут 40», «часа два»
        if (_words.Is(j, "минут", "часа", "часов") && ReadNumber(ref about) is { } several and > 0 and < 300)
        {
            wish.Length = new(several * (_words.Is(j, "минут") ? 1 : Hour), 0, 0, about);
            return about;
        }
        // «Закладывай два с половиной»: часы не назвали, но это они.
        int count = j;
        if (isAfterVerb && ReadAmount(j) is null && ReadNumber(ref count) is { } hours and > 0 and <= 12)
        {
            bool isHalf = _words.Is(count, "с") && _words.Is(count + 1, "половиной");
            wish.Length = new(hours * Hour + (isHalf ? 30 : 0), 0, 0, isHalf ? count + 2 : count);
            return wish.Length.Value.To;
        }
        if (ReadAmount(j) is not { Months: 0 } amount) return null;
        // «Продли до 17 часов» — до пяти вечера, а «сократи до двух часов» — столько она теперь длится.
        if (_words.Is(j - 1, "до") && amount.Minutes % Hour == 0 && amount.Minutes > 0 && !wish.Has(Act.Shrink) && !_words.Is(j, "часа")) return null;
        wish.Length = amount;
        wish.IsAll |= _words.Is(j - 1, "по"); // «планёрки по 15 минут» — обо всех сразу
        return amount.To;
    }

    static readonly (string Stem, int Shift)[] s_dayAdjectives = [("сегодняшн", 0), ("послезавтрашн", 2), ("завтрашн", 1), ("позавчерашн", -2), ("вчерашн", -1)];
    static readonly (string Stem, DayOfWeek Day)[] s_weekdayAdjectives = [("понедельничн", DayOfWeek.Monday), ("вторничн", DayOfWeek.Tuesday), ("четвергов", DayOfWeek.Thursday), ("пятничн", DayOfWeek.Friday), ("субботн", DayOfWeek.Saturday), ("воскресн", DayOfWeek.Sunday)];

    /// <summary>«Завтрашний созвон», «пятничная встреча»: день, на который событие записано сейчас. А «с сегодняшнего дня» — это «теперь».</summary>
    int? ReadAdjective(int i, Wish wish)
    {
        string word = Word(i);
        if (word.Length < 7) return null;
        foreach (var (stem, shift) in s_dayAdjectives)
        {
            if (!word.StartsWith(stem, StringComparison.Ordinal) && !(word.Length >= stem.Length && PhraseWords.IsAlmost(stem, word[..(stem.Length - 1)]))) continue;
            if (_words.Is(i + 1, "день", "дня", "дню"))
            {
                if (!_words.Is(i - 1, "с", "со")) return null;
                wish.Since = _today.AddDays(shift);
                return i + 2;
            }
            wish.Spans.Add((_today.AddDays(shift), _today.AddDays(shift + 1)));
            return i + 1;
        }
        foreach (var (stem, day) in s_weekdayAdjectives)
        {
            if (!word.StartsWith(stem, StringComparison.Ordinal)) continue;
            wish.Spans.Add((Ahead(day), Ahead(day).AddDays(1)));
            return i + 1;
        }
        return null;
    }

    // ---- Новое название ----

    /// <summary>«Вместо „Кино с Катей“ напиши „Театр с Катей“».</summary>
    void ReadReplacement(Wish wish)
    {
        int[] quoted = [.. Enumerable.Range(1, Math.Max(0, _words.Count - 1)).Where(i => _words[i].IsQuoted)];
        int gap = Enumerable.Range(1, Math.Max(0, quoted.Length - 1)).FirstOrDefault(i => quoted[i] > quoted[i - 1] + 1, -1);
        if (gap < 0) return;
        var (left, right) = _words.Place(quoted[gap], quoted[^1] + 1);
        string name = _words.Raw(left, right).Trim(' ', '«', '»', '"', '“', '”', '„');
        if (name.Length == 0) return;
        wish.Name = name;
        wish.Verbs.Add(new(Act.Rename, Mood.Order, 0, 1));
        wish.Take(0, 1);
        wish.Take(quoted[gap - 1] + 1, quoted[^1] + 1);
    }

    /// <summary>«Это не созвон, а собеседование с Анной», «идём не в кино, а в театр, поправь название».</summary>
    void ReadSwap(Wish wish, Names names, CalendarEvent? shown)
    {
        int not = Enumerable.Range(0, _words.Count).FirstOrDefault(i => _words.Is(i, "не") && !_words[i].IsQuoted, -1);
        int but = Enumerable.Range(not + 1, _words.Count - not - 1).FirstOrDefault(i => _words.Is(i, "а"), -1);
        if (not < 0 || but < not + 2) return;
        int from = but + 1, old = _words.Is(not + 1, "в", "на", "к", "с") ? not + 2 : not + 1, end = from;
        while (end < _words.Count && !_words.IsMark(end)) end++;
        int fresh = _words.Is(from, "в", "на", "к", "с") ? from + 1 : from;
        if (fresh >= end || old >= but || names.ScoreOf([old]) <= 0 || ReadDay(from) is not null || ReadClock(from, isAfterDay: false) is not null) return;
        if (_words.Is(0, "это") && not == 1 && shown is not null && names.IsLike(shown, [old]))
        {
            wish.Name = Title(from);
            wish.Take(0, end);
        }
        else if (_words.Has(["назван"]) || wish.Has(Act.Rename) || wish.Verbs.Count == 0 && Find().Count == 0) // «пятничная встреча будет не с Олегом, а с Игорем»
        {
            wish.Swap = (old, Title(fresh));
            wish.Verbs.Clear();
            wish.Take(not, old);
            wish.Take(but, end);
        }

        string Title(int first)
        {
            var (left, right) = _words.Place(first, end);
            string name = Nominative(_words.Raw(left, right), isAccusative: true);
            return char.ToUpper(name[0], System.Globalization.CultureInfo.CurrentCulture) + name[1..];
        }
    }

    /// <summary>«Переименуй X в Y», «назови X Y», «измени название на Y», «X теперь называется Y». Где кончается одно и начинается другое, подсказывают сами события.</summary>
    void ReadName(Wish wish, Names names, CalendarEvent? shown)
    {
        int end = Array.IndexOf(wish.Ignored, true) is > 0 and var reason ? reason : _words.Count;
        while (end > 0 && (_words.IsMark(end - 1) && !_words[end - 1].IsQuoted && _words[end - 1].Text is not (")" or "%") || _words.Is(end - 1, "пожалуйста"))) end--;
        var verb = wish.Verbs.Find(verb => verb.Act == Act.Rename);
        int from = verb.To;
        if (!wish.Has(Act.Rename))
        {
            // «Измени название на „Отчёт“», «название изменить на…»
            int title = Enumerable.Range(0, end).FirstOrDefault(i => _words.Starts(i, "назван"), -1);
            if (!wish.Has(Act.Move) && !_words.Has(["исправ", "поправ", "измени", "поменя", "сделай ", "поставь "])) return;
            from = Enumerable.Range(title + 1, Math.Max(0, end - title - 1)).FirstOrDefault(i => _words.Is(i, "на", "в") && !wish.Taken[i], -1);
            if (from < 0) return;
            wish.Verbs.RemoveAll(other => other.Act == Act.Move);
            wish.Verbs.Add(verb = new(Act.Rename, Mood.Order, title, title + 1));
            Name(from + 1, isAccusative: true);
            return;
        }

        // Название в кавычках: последние кавычки и есть новое.
        int last = Enumerable.Range(0, end).LastOrDefault(i => _words[i].IsQuoted, -1);
        if (last == end - 1 && last > 0)
        {
            int first = last;
            while (first > 0 && _words[first - 1].IsQuoted && !(_words[first].Text is "«" or "“" or "„")) first--;
            if (_words[last].Text == "\"") first = Enumerable.Range(0, last).LastOrDefault(i => _words.Is(i, "\""), first);
            if (first > 0 || shown is not null)
            {
                // «„Презентация“, нет, лучше „Защита проекта“»
                int before = Enumerable.Range(0, first).LastOrDefault(i => _words[i].IsQuoted, -1);
                if (before >= from && IsCorrected(before, first)) wish.Ignore(Enumerable.Range(from, before - from + 1).First(i => _words[i].IsQuoted), first);
                Name(first, isAccusative: false);
                return;
            }
        }
        int mark = Enumerable.Range(from, Math.Max(0, end - from)).FirstOrDefault(i => _words.Is(i, ":", "—", "–") || _words.Is(i, "-") && !_words.IsGlued(i), -1);
        if (mark > 0 && mark + 1 < end)
        {
            Name(mark + 1, isAccusative: false);
            return;
        }

        bool isInto = !_words.Starts(verb.From, "наз", "обз", "обоз");
        int best = -1;
        double bestScore = names.ScoreOf(Enumerable.Range(0, verb.From));
        if (isInto)
        {
            foreach (int i in Enumerable.Range(from, Math.Max(0, end - from)).Where(i => _words.Is(i, "в", "во", "на") && i + 1 < end))
            {
                double score = names.ScoreOf(Enumerable.Range(0, i).Where(j => j < verb.From || j >= verb.To));
                if (best < 0 || score > bestScore + 0.01) (best, bestScore) = (i, score);
            }
            if (best >= 0) Name(best + 1, isAccusative: true);
            return;
        }
        // «Назови треню кроссфит»: сначала то, что похоже на событие, а дальше новое название.
        int start = from;
        while (start < end && (_words.IsMark(start) || _words.Is(start, "пожалуйста", "теперь"))) start++;
        if (bestScore > 0 || verb.Mood == Mood.Fact) best = start;
        else
        {
            for (int i = start + 1; i < end; i++)
            {
                bool IsJoint(int at) => _words.Is(at, "с", "со", "в", "во", "на", "к", "ко", "о", "про", "по", "у", "для", "и");
                if (IsJoint(i) || IsJoint(i - 1)) continue; // новое название с предлога не начинается, а прежнее им не кончается
                double score = names.ScoreOf(Enumerable.Range(start, i - start));
                if (score > bestScore + 0.01) (best, bestScore) = (i, score);
            }
            // Открыта карточка «Позвонить в банк», а пишут «назови позвонить в сбер»: дело названо сразу по-новому.
            if (shown is not null && (best < 0 || Word(start).EndsWith("ть", StringComparison.Ordinal) || !names.IsLike(shown, Enumerable.Range(start, best - start)) && _words.Is(start, "это", "его", "ее", "просто"))) best = start;
        }
        if (best >= 0) Name(best, isAccusative: false);

        void Name(int first, bool isAccusative)
        {
            while (first < end && (_words.IsMark(first) && !_words[first].IsQuoted || _words.Is(first, "это", "его", "ее", "просто", "так", "иначе", "короче", "лучше", "теперь", "по") && first + 1 < end && (!_words.Is(first, "по") || _words.Is(first + 1, "-", "другому")) || _words.Is(first, "другому", "новому"))) first++;
            if (first >= end) return;
            var (left, right) = _words.Place(first, end);
            string name = _words.Raw(left, right).Trim(' ', '«', '»', '"', '“', '”', '„');
            if (name.Length == 0) return;
            if (!_words[first].IsQuoted) name = Nominative(name, isAccusative); // «в защиту проекта», «назови летучкой»
            wish.Name = char.ToUpper(name[0], System.Globalization.CultureInfo.CurrentCulture) + name[1..];
            wish.Take(first, end);
        }
    }
}
