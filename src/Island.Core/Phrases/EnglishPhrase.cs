using System.Text;

namespace Island.Core.Phrases;

/// <summary>
/// Фраза на английском. Своего разбора у неё нет: слова о времени и просьбы переводятся на русский, «tomorrow at 3pm» — «завтра в 15:00», а дальше работает тот же <see cref="EventPhrase"/>.
/// Название события остаётся как набрано, а места, которые остров понял, показываются на английских словах.
/// </summary>
sealed class EnglishPhrase
{
    /// <summary>Кусок перевода: какое место фразы он занял и где стоит сам.</summary>
    readonly record struct Piece(int From, int To, int At, int Length, bool IsSame);

    /// <param name="IsOwner">«Thursday's gym»: день стоит при самом названии.</param>
    readonly record struct Token(string Text, int From, int To, int Number, bool IsOwner);

    /// <param name="Marker">0 — не сказано, утро это или вечер; 1 — am; 2 — pm; 3 — записано по двадцатичетырёхчасовым часам.</param>
    /// <param name="IsWritten">Написано как на часах, 6:30. В регионе, где пишут 18:30, это утро, а где 6:30 PM — и утро, и вечер, как и «half past six».</param>
    readonly record struct Clock(int Hour, int Minute, int Marker, bool IsWritten = false)
    {
        bool IsExact => Marker != 0 || IsWritten && !IsTwelveHour;
        public Clock As(int marker) => Marker == 0 && Hour is > 0 and <= 12 ? this with { Marker = marker } : this;
        /// <summary>
        /// «15:00» и «05:00»: с нулём впереди русский разбор о половине суток не гадает. Если она не названа, просто «5» или «6 часов 30 минут»: догадается сам. А 6:30 читается так же, как по-русски.
        /// </summary>
        public override string ToString() => Marker != 0 ? $"{(Marker switch { 1 => Hour % 12, 2 => Hour % 12 + 12, _ => Hour }):00}:{Minute:00}"
            : IsExact ? $"{Hour}:{Minute:00}" : Minute == 0 ? $"{Hour}" : $"{Hour} {(Hour == 1 ? "час" : Hour < 5 ? "часа" : "часов")} {Minute:00} минут";
        /// <summary>После «на» часы с минутами спутать с длительностью, поэтому половина суток выбирается сразу: до семи — после полудня.</summary>
        public string Strict => (IsExact || Minute == 0 ? this : As(Hour is 12 or <= 7 ? 2 : 1)).ToString();
    }

    static readonly string[] s_in = ["воскресенье", "понедельник", "вторник", "среду", "четверг", "пятницу", "субботу"], s_from = ["воскресенья", "понедельника", "вторника", "среды", "четверга", "пятницы", "субботы"],
        s_on = ["воскресеньям", "понедельникам", "вторникам", "средам", "четвергам", "пятницам", "субботам"], s_every = ["каждое", "каждый", "каждый", "каждую", "каждый", "каждую", "каждую"],
        s_next = ["следующее", "следующий", "следующий", "следующую", "следующий", "следующую", "следующую"], s_second = ["второе", "второй", "второй", "вторую", "второй", "вторую", "вторую"];
    static readonly string[][] s_places = [["первое", "первый", "первую"], ["второе", "второй", "вторую"], ["третье", "третий", "третью"], ["четвертое", "четвертый", "четвертую"], ["последнее", "последний", "последнюю"]];
    static readonly string[] s_months = ["января", "февраля", "марта", "апреля", "мая", "июня", "июля", "августа", "сентября", "октября", "ноября", "декабря"], s_inMonths = ["январе", "феврале", "марте", "апреле", "мае", "июне", "июле", "августе", "сентябре", "октябре", "ноябре", "декабре"];
    static readonly string[] s_monthNames = ["january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december"], s_dayNames = ["sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday"];
    static readonly string[] s_numbers = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve"];
    /// <summary>После этих слов числа через чёрточку — номера и счёт, а не часы: «read pages 10-20», «won 10-3», «go to 7-11».</summary>
    static readonly string[] s_numbered = ["page", "pages", "pp", "chapter", "chapters", "ch", "exercise", "exercises", "ex", "problem", "problems", "question", "questions", "unit", "units", "section", "sections", "slide", "slides",
        "episode", "episodes", "row", "rows", "seat", "seats", "step", "steps", "level", "levels", "size", "sizes", "age", "ages", "aged", "line", "lines", "item", "items", "paragraph", "paragraphs", "verse", "verses",
        "won", "win", "lost", "score", "flat", "apartment", "apt", "gate", "gates", "to", "the", "of", "number", "numbers", "no", "#", "in"];
    static readonly string[] s_articles = ["a", "an", "the", "my", "our", "new"];

    // Половину суток по-английски чаще не называют: её поясняет само дело. Но «buy movie tickets at 10» и «kids party at 10» — ещё не вечер.
    static readonly string[] s_evening = ["dinner", "supper", "movie", "movies", "cinema", "theater", "theatre", "concert", "party", "karaoke", "nightclub", "drinks", "pub", "opera", "fireworks", "gig"];
    static readonly string[] s_late = ["dinner", "supper", "movie", "movies", "cinema", "party", "karaoke", "nightclub", "drinks", "pub", "fireworks"];
    static readonly string[] s_morning = ["breakfast", "wake", "alarm", "jog", "jogging", "sunrise", "fishing"];
    static readonly string[] s_before = ["buy", "order", "plan", "discuss", "prepare", "organize", "organise", "call", "email", "text", "pay", "choose", "review", "confirm", "kids", "kid", "kid's", "kids'", "children's", "child's", "toddler", "school"];
    static readonly string[] s_after = ["ticket", "tickets", "planning", "prep", "rehearsal", "supplies", "budget", "menu", "review"];
    /// <summary>А едут и летят и глубокой ночью: «taxi at 4:30».</summary>
    static readonly string[] s_rides = ["flight", "train", "taxi", "cab", "bus", "airport", "ferry", "departure", "boarding"];

    /// <summary>В числовой дате первым идёт месяц: 1/5 — пятое января. Так пишут в США, а остальным привычнее первое мая.</summary>
    public static bool IsMonthFirst { get; set; }

    /// <summary>В регионе пишут 6:30 PM: тогда 6:30 само по себе — это и утро, и вечер. А где пишут 18:30, 6:30 — это утро.</summary>
    public static bool IsTwelveHour { get; set; }

    /// <summary>Стоит на месте чисел, которые не часы, чтобы их не увидел и русский разбор. В названии вместо него снова то, что набрали.</summary>
    const string Blank = "промежуток";

    readonly string _source;
    readonly List<Token> _tokens = [];
    readonly List<Piece> _pieces = [];
    readonly StringBuilder _text = new();
    readonly DateTime _today;
    readonly Func<string, bool>? _isTitle; // null, если разбирают новое дело, а не просьбу изменить прежнее
    readonly int _start; // где кончилась сама просьба
    bool _isReminder; // «remind me in 20 minutes to check the oven»: «to» перед самим делом в название не входит
    bool _isEdit, _isMove, _isStretch, _isLater, _isSooner, _hasRule; // просят поправить записанное: перенести, продлить или сократить, позже или раньше; уже сказано, как часто

    EnglishPhrase(string source, DateTime today, Func<string, bool>? isTitle)
    {
        (_source, _today, _isTitle) = (source, today, isTitle);
        for (int i = 0; i < source.Length;)
        {
            int from = i;
            if (char.IsAsciiDigit(source[i])) while (i < source.Length && char.IsAsciiDigit(source[i])) i++;
            else if (char.IsLetter(source[i])) while (i < source.Length && (char.IsLetter(source[i]) || source[i] is '\'' or '’' && i + 1 < source.Length && char.IsLetter(source[i + 1]))) i++;
            else if (char.IsWhiteSpace(source[i++])) continue;
            string text = source[from..i].ToLowerInvariant().Replace('’', '\'');
            bool isOwner = text.EndsWith("'s", StringComparison.Ordinal) && text[..^2] is var name && (name is "today" or "tomorrow" or "tonight" or "week" or "weekend" || s_dayNames.Contains(name));
            _tokens.Add(new(isOwner ? text[..^2] : text, from, i, char.IsAsciiDigit(text[0]) && int.TryParse(text, out int number) ? number : -1, isOwner));
        }
        _start = Begin();
        Translate(_start);
    }

    /// <summary>Просьба, которой может оказаться и новое дело: «cancel dentist» и «cancel Netflix on Friday» начинаются одинаково. По-русски это «отмени» и «отменить».</summary>
    public bool IsTask => _isEdit && _start > 0 && _tokens[.._start].Exists(token => token.Text is "cancel" or "move" or "clear" or "remove" or "push" or "shift" or "extend" or "shorten" or "rename" or "change" or "bring" or "make" or "repeat");

    /// <summary>Перевод.</summary>
    public string Text => _text.ToString();

    /// <param name="isTitle">Есть ли это в названии записанного события. null, если фраза — новое дело: «move furniture from 10 to 12» тогда не просьба.</param>
    /// <returns>null, если это не английский: в нём нет латинских букв или есть русские.</returns>
    public static EnglishPhrase? Read(string text, DateTime today, Func<string, bool>? isTitle = null)
    {
        bool isLatin = false;
        foreach (char letter in text)
        {
            if (IsRussian(letter)) return null;
            isLatin |= char.IsAsciiLetter(letter);
        }
        return isLatin ? new(text, today, isTitle) : null;
    }

    /// <summary>Те же места, но в самой английской фразе.</summary>
    public IReadOnlyList<(int From, int To)> Back(IReadOnlyList<(int From, int To)> marks)
    {
        var back = new List<(int From, int To)>();
        foreach (var (from, to) in marks)
        {
            int start = -1, end = -1;
            foreach (var its in _pieces)
            {
                if (its.At + its.Length <= from || its.At >= to || its.To == its.From) continue;
                if (start < 0) start = its.IsSame ? its.From + Math.Max(0, from - its.At) : its.From;
                end = its.IsSame ? Math.Min(its.To, its.From + to - its.At) : its.To;
            }
            if (start < 0 || end <= start) continue;
            if (back is [.., var last] && start <= last.To) back[^1] = (last.From, Math.Max(last.To, end));
            else back.Add((start, end));
        }
        return back;
    }

    /// <summary>
    /// Название без русских слов. Если переведённое место разбору не пригодилось («every day at 8am and 8pm»: событие начинается один раз), оно осталось в названии, и вместо перевода там снова встаёт то, что набрали.
    /// </summary>
    public string Restore(string title)
    {
        if (title is "Событие" or "Напоминание") return title == "Событие" ? "Event" : "Reminder"; // во фразе его и не было
        foreach (var its in _pieces)
            if (!its.IsSame && its.Length > 0 && title.IndexOf(Text.Substring(its.At, its.Length), StringComparison.OrdinalIgnoreCase) is >= 0 and var at)
                title = title[..at] + _source[its.From..its.To] + title[(at + its.Length)..];
        if (!title.Any(IsRussian)) return title.Length > 0 ? char.ToUpperInvariant(title[0]) + title[1..] : title;
        title = string.Join(' ', title.Split(' ').Where(word => !word.Any(IsRussian))).Trim(' ', ',', '-', '–', '—', ':'); // от переведённого места осталась половина
        return title.Length > 0 ? char.ToUpperInvariant(title[0]) + title[1..] : "Event";
    }

    static bool IsRussian(char letter) => letter is >= 'Ѐ' and <= 'ӿ';

    // ---- Части фразы ----

    Token this[int i] => i >= 0 && i < _tokens.Count ? _tokens[i] : new("", _source.Length, _source.Length, -1, false);
    bool Is(int i, params ReadOnlySpan<string> words) => words.Contains(this[i].Text);
    /// <summary>Вплотную к предыдущему: 3pm, 5th, 3-5.</summary>
    bool IsGlued(int i) => i > 0 && i < _tokens.Count && _tokens[i].From == _tokens[i - 1].To;

    /// <summary>Стоят ли здесь подряд эти слова.</summary>
    bool Says(int i, string words)
    {
        foreach (var range in words.AsSpan().Split(' '))
            if (!words.AsSpan(range).SequenceEqual(this[i++].Text)) return false;
        return true;
    }

    /// <summary>Первое из сочетаний, которое здесь стоит, и сколько в нём слов.</summary>
    int Length(int i, params ReadOnlySpan<string> phrases)
    {
        foreach (string phrase in phrases)
            if (Says(i, phrase)) return phrase.Count(' ') + 1;
        return 0;
    }

    int Number(int i) => this[i].Number >= 0 ? this[i].Number : Array.IndexOf(s_numbers, this[i].Text) is >= 0 and var number ? number : this[i].Text switch { "fifteen" => 15, "twenty" => 20, "thirty" => 30, "forty" => 40, "fifty" => 50, _ => -1 };

    int Weekday(int i)
    {
        string text = this[i].Text.TrimEnd('.');
        return text switch { "tues" => 2, "wednes" => 3, "thur" or "thurs" => 4, _ => text.Length == 3 && text != "sat" && text != "sun" || text.Length > 3 ? Array.FindIndex(s_dayNames, name => name == text || text.Length == 3 && name.StartsWith(text)) : -1 };
    }

    /// <summary>Mondays; Sat и Sun сами по себе — обычные слова, поэтому днями они бывают только после «on», «this», «next», «every».</summary>
    int Weekdays(int i) => this[i].Text is [.. var name, 's'] ? Array.IndexOf(s_dayNames, name) : -1;
    int AnyWeekday(int i) => Weekday(i) is >= 0 and var day ? day : this[i].Text switch { "sat" => 6, "sun" => 0, _ => -1 };
    /// <summary>И без предлога это день, если рядом время или дата: «brunch Sat 10am», «party sat night». Или если этим словом, да ещё с большой буквы, фраза кончается.</summary>
    bool IsShortDay(int i) => Is(i, "sat", "sun") && (Is(i + 1, "at", "from", "morning", "afternoon", "evening", "night") || IsTime(i + 1) || Date(i + 1) is not null
        || i == _tokens.Count - 1 && i > 0 && char.IsUpper(_source[this[i].From]));

    /// <summary>March и May — ещё и обычные слова: месяцем они бывают только рядом с числом.</summary>
    int Month(int i)
    {
        string text = this[i].Text;
        return text == "sept" ? 8 : text.Length < 3 ? -1 : Array.FindIndex(s_monthNames, name => name == text || text.Length == 3 && name.StartsWith(text));
    }

    /// <summary>Число месяца: 5, 5th.</summary>
    (int Day, int Next)? DayNumber(int i) =>
        this[i].Number is >= 1 and <= 31 and var day ? IsGlued(i + 1) && Is(i + 1, "st", "nd", "rd", "th") ? (day, i + 2) : IsGlued(i + 1) && Is(i + 1, ":", "/", "am", "pm", "h", "k") ? null : (day, i + 1) : null;

    // ---- Перевод ----

    void Put(string russian, int from, int to)
    {
        if (_text.Length > 0 && russian.Length > 0 && _text[^1] != ' ') _text.Append(' ');
        _pieces.Add(new(this[from].From, _tokens[to - 1].To, _text.Length, russian.Length, IsSame: false));
        _text.Append(russian);
    }

    void Keep(int i)
    {
        if (_text.Length > 0 && !IsGlued(i) && _text[^1] != ' ') _text.Append(' ');
        else if (i > 0 && !IsGlued(i) && _text.Length > 0 && _text[^1] != ' ') _text.Append(' ');
        else if (_pieces is [.., { IsSame: false, Length: > 0 }] && char.IsLetterOrDigit(this[i].Text[0]) && _text[^1] != ' ') _text.Append(' ');
        _pieces.Add(new(this[i].From, this[i].To, _text.Length, this[i].To - this[i].From, IsSame: true));
        _text.Append(_source, this[i].From, this[i].To - this[i].From);
    }

    void Translate(int i)
    {
        if (Eve(i) is var (day, party))
        {
            int from = this[i].From;
            while (i < party) Keep(i++);
            _text.Append(' ');
            _pieces.Add(new(from, this[party - 1].To, _text.Length, day.Length, IsSame: false));
            _text.Append(day);
        }
        char quote = '\0';
        while (i < _tokens.Count)
        {
            // Название в кавычках не переводится.
            char sign = this[i].Text[0];
            if (quote == '\0' && sign is '"' or '“' or '«') quote = sign == '"' ? '"' : sign == '“' ? '”' : '»';
            else if (sign == quote) quote = '\0';
            else if (quote == '\0' && !IsInside(i) && ReadAny(i) is var (russian, next) && next > i)
            {
                Put(russian, i, next);
                i = next;
                continue;
            }
            Keep(i++);
        }
    }

    /// <summary>
    /// «New Year's Eve party at 10pm»: праздник назван в самом названии и остаётся там, но день известен. А «Christmas shopping» — это до праздника, и «Christmas party on January 7» — уже после.
    /// </summary>
    (string, int)? Eve(int i) =>
        Holiday(i) is var (day, next) && !_isEdit && !_tokens.Exists(token => s_shopping.Contains(token.Text)) && (!Is(next - 1, "christmas") || Is(next, "dinner", "lunch", "brunch", "breakfast", "morning"))
        && !Enumerable.Range(next, _tokens.Count - next).Any(k => (ReadRule(k) ?? ReadDays(k) ?? ReadDay(k)) is not null) ? (day, next) : null;

    (string, int)? ReadAny(int i) => ReadTask(i) ?? ReadLink(i) ?? ReadRename(i) ?? ReadFact(i) ?? ReadLead(i) ?? ReadReminder(i) ?? ReadWay(i) ?? ReadShift(i) ?? ReadRule(i) ?? ReadDays(i) ?? ReadHours(i) ?? ReadLength(i) ?? ReadDay(i) ?? ReadClock(i) ?? ReadPart(i);

    (string, int)? ReadTask(int i)
    {
        if (!_isReminder || !Is(i, "to") || _pieces is not [.., { IsSame: false, Length: > 0 }]) return null;
        _isReminder = false;
        return ("", i + 1);
    }

    /// <summary>«The play is on Friday»: связка перед временем в название не входит.</summary>
    (string, int)? ReadLink(int i) => i > 0 && Length(i, "will be", "is", "are", "starts", "takes place") is > 0 and var link && ((ReadDays(i + link) ?? ReadDay(i + link)) is not null || IsTime(i + link)) ? ("", i + link) : null;

    /// <summary>Просьба, с которой начинается фраза: записать, удалить, перенести.</summary>
    /// <returns>С какого места начинается остальное.</returns>
    int Begin()
    {
        int i = 0;
        while (Is(i, "please", ",", "can", "could", "you", "hey", "i", "need", "want", "to", "have", "got", "let's") && i < 5 && _tokens.Count > i + 1) i++;
        if (i > 0 && !IsCommand(i) && !Is(0, "please") && !(Says(0, "i have") || Says(0, "i got") || Says(0, "i need to") || Says(0, "i want to"))) i = 0;
        int start = i;
        (string Russian, int Words) command =
            Length(i, "remind me not", "don't remind me", "do not remind me", "stop reminding me", "don't remind") is > 0 and var n0 ? ("не напоминай", n0)
            : Length(i, "remind me") is > 0 and var n1 ? ("напомни", n1)
            : Length(i, "stop repeating", "don't repeat", "do not repeat") is > 0 and var n2 ? ("больше не повторяй", n2)
            : Length(i, "delete", "remove", "erase", "clear") is > 0 and var n3 ? ("удали", n3)
            : Length(i, "turn off", "switch off", "disable") is > 0 and var n13 && _tokens.Exists(token => s_reminders.Contains(token.Text)) ? ("убери", n13)
            : Length(i, "cancel", "call off") is > 0 and var n4 ? ("отмени", n4)
            : Length(i, "bring forward", "move up", "pull forward") is > 0 and var n5 ? ("сдвинь", n5)
            : Length(i, "push back", "postpone", "delay", "push", "put off") is > 0 and var n6 ? ("сдвинь", n6)
            : Length(i, "move", "reschedule") is > 0 and var n7 ? ("перенеси", n7)
            : Is(i, "change", "shift") && HasGoal(i + 1) ? ("перенеси", 1)
            : Is(i, "bring") && _tokens.Exists(token => token.Text == "forward") ? ("сдвинь", 1)
            : Is(i, "make") && _tokens.Exists(token => token.Text is "longer" or "shorter") ? ("сделай", 1)
            : Is(i, "repeat") && _tokens.Exists(token => token.Text is "every" or "daily" or "weekly" or "monthly" or "yearly") ? ("повторяй", 1)
            : Length(i, "rename") is > 0 and var n8 ? ("переименуй", n8)
            : Length(i, "extend", "prolong") is > 0 and var n9 ? ("продли", n9)
            : Length(i, "shorten", "cut") is > 0 and var n10 && Is(i, "shorten") ? ("сократи", n10)
            : Length(i, "add a reminder for", "add reminder for", "set a reminder for", "set reminder for", "create a reminder for", "set a reminder to", "set reminder to", "add a reminder to", "add reminder to") is > 0 and var n11 ? ("напомни", n11)
            : Length(i, "add", "schedule", "create", "new event", "event") is > 0 and var n12 && _tokens.Count > i + n12 ? ("добавь", n12)
            : ("", 0);
        if (command.Words > 0 && _isTitle is null && command.Russian is not ("напомни" or "добавь")) command = ("", 0); // «Cancel Netflix on Friday» записывают целиком
        if (command.Words == 0)
        {
            if (start > 0) Put("", 0, start);
            return SkipArticle(start, command.Words > 0);
        }
        _isEdit = command.Russian is not ("напомни" or "добавь");
        _isMove = command.Russian is "перенеси" or "сдвинь";
        _isStretch = command.Russian is "продли" or "сократи";
        _isSooner = Is(i, "bring", "pull") || Says(i, "move up");
        _isLater = Is(i, "push", "postpone", "delay", "put");
        i += command.Words;
        if (command.Russian is "напомни" or "не напоминай")
        {
            _isReminder = !Is(i, "to", "about", "of");
            if (Is(i, "to")) i++;
            else if (Is(i, "about", "of")) (command.Russian, i) = (command.Russian + " про", i + 1);
        }
        if (command.Russian == "добавь" && Is(i, ":", "-")) i++;
        Put(command.Russian, 0, i);
        if (_isEdit && Length(i, "everything", "all events", "all my events", "all") is > 0 and var all)
        {
            Put("все", i, i + all);
            return i + all;
        }
        return SkipArticle(i, true);

        bool IsCommand(int at) => Is(at, "remind", "delete", "remove", "cancel", "move", "reschedule", "postpone", "push", "rename", "extend", "shorten", "add", "schedule", "create", "don't", "stop");
        int SkipArticle(int at, bool isAfterCommand)
        {
            int end = at;
            if (_isMove && Length(end, "the time of", "the date of", "time of", "date of") is > 0 and var time) end += time;
            while (Is(end, s_articles) && _tokens.Count > end + 1 && (isAfterCommand || Is(end, "a", "an", "the"))) end++;
            if (isAfterCommand && (Is(end, "event") || Is(end, "reminder") && !_isEdit) && Is(end + 1, ":", "called", "for")) end += 2;
            if (_isEdit && Is(end, "event", "one", "thing") && (ReadDay(end + 1) is not null || IsTime(end + 1))) end++; // «delete the event tomorrow at 10»
            if (end > at) Put("", at, end);
            return end;
        }

        // «Change dentist to 4pm» — просьба, а «change tires tomorrow at 10», «change to winter tires on Friday» и «shift on Friday 9-5» — новые дела.
        bool HasGoal(int from)
        {
            _isEdit = true;
            bool hasGoal = Enumerable.Range(from, _tokens.Count - from).Any(k => k > from && (Is(k, "to") && (ReadDay(k) ?? ReadClock(k)) is not null || Is(k, "by") && Amount(k + 1) is not null));
            _isEdit = false;
            return hasGoal;
        }
    }

    /// <summary>«Rename dentist to Dr. Smith»: всё, что после «to», — новое имя.</summary>
    (string, int)? ReadRename(int i)
    {
        if (!Is(i, "to") || i <= _start || !_tokens[.._start].Exists(token => token.Text == "rename") || i + 1 >= _tokens.Count) return null;
        // «Rename trip to Rome to Vacation»: «to» бывает и в самом названии записанного события.
        for (int next = i + 2; next < _tokens.Count - 1; next++)
            if (Is(next, "to") && _isTitle!(_source[this[_start].From..this[next - 1].To])) return null;
        string name = _source[this[i + 1].From..].Trim().Trim('"', '“', '”', '«', '»');
        return ($"в «{name}»", _tokens.Count);
    }

    static string Unit(string word) => word switch
    {
        "minute" or "minutes" or "min" or "mins" => "minute", "hour" or "hours" or "hr" or "hrs" or "h" => "hour", "day" or "days" => "day", "week" or "weeks" => "week", "month" or "months" => "month", "year" or "years" => "year", _ => "",
    };

    static string Say(int count, string unit) => (count == 1 ? "" : $"{count} ") + (count == 1 ? 0 : DayText.IsOne(count) ? 0 : count % 10 is >= 2 and <= 4 && count % 100 is < 12 or > 14 ? 1 : 2) switch
    {
        0 => unit switch { "minute" => "минуту", "hour" => "час", "day" => "день", "week" => "неделю", "month" => "месяц", _ => "год" },
        1 => unit switch { "minute" => "минуты", "hour" => "часа", "day" => "дня", "week" => "недели", "month" => "месяца", _ => "года" },
        _ => unit switch { "minute" => "минут", "hour" => "часов", "day" => "дней", "week" => "недель", "month" => "месяцев", _ => "лет" },
    };

    /// <summary>Сколько времени: «an hour and a half», «1h 30m», «2 weeks».</summary>
    (string Russian, string Unit, int Next)? Amount(int i)
    {
        if (Length(i, "half an hour", "a half hour", "half hour", "half-hour") is > 0 and var half) return ("полчаса", "hour", i + half);
        if (Length(i, "an hour and a half", "one and a half hours", "hour and a half") is > 0 and var long1) return ("полтора часа", "hour", i + long1);
        if (this[i].Number >= 0 && Is(i + 1, ".") && this[i + 2].Number == 5 && IsGlued(i + 1) && Unit(this[i + 3].Text) == "hour") return (this[i].Number == 1 ? "полтора часа" : $"{Say(this[i].Number, "hour")} 30 минут", "hour", i + 4);
        int count = Is(i, "a", "an") ? 1 : Is(i, "couple") ? 2 : Number(i), at = i + 1;
        if (Length(i, "a couple of", "couple of") is > 0 and var pair) (count, at) = (2, i + pair);
        if (count <= 0) return null;
        if (Is(at, "-")) at++; // 30-minute
        string unit = Unit(this[at].Text);
        if (unit.Length == 0) return null;
        string text = Say(count, unit);
        at++;
        if (unit == "hour")
        {
            int more = Is(at, "and") ? at + 1 : at;
            if (Number(more) is > 0 and < 60 and var minutes && Is(more + 1, "minute", "minutes", "min", "mins", "m")) (text, at) = ($"{count} {Say(count, unit).Split(' ')[^1]} {Say(minutes, "minute")}", more + 2);
        }
        return (text, unit, at);
    }

    /// <summary>За сколько напомнить: «remind me an hour before», «with a reminder 10 minutes before», «no reminder».</summary>
    (string, int)? ReadLead(int i)
    {
        if (Length(i, "without a reminder", "without reminders", "without reminder", "no reminders", "no reminder", "don't remind me") is > 0 and var none) return ("без напоминания", i + none);
        int at = i;
        bool isAsked = Length(at, "remind me", "with a reminder", "with reminder", "a reminder", "reminder", "alert me", "alert", "and") is > 0 and var said;
        if (isAsked) at += Length(at, "remind me", "with a reminder", "with reminder", "a reminder", "reminder", "alert me", "alert", "and");
        var leads = new List<string>();
        while (Amount(at) is var (text, _, next))
        {
            bool isLead = Is(next, "before", "prior", "ahead", "earlier") && (isAsked || leads.Count > 0 || !Is(next, "earlier"));
            if (!isLead && !(Is(next, "and", ",") && Amount(next + 1) is var (_, _, after) && Is(after, "before", "prior", "ahead"))) break;
            leads.Add(text);
            at = isLead ? next + 1 : next;
            if (isLead && Is(at, "the", "it", "that") && Is(at + 1, "start", "event", "time")) at += 2;
            if (!Is(at, "and", ",") || Amount(at + 1) is null) break;
            at++;
        }
        if (leads.Count > 0) return ((isAsked && !Is(i, "and") || !_text.ToString().Contains("напомни") ? "напомни " : "") + string.Join(" и ", leads.Select(lead => "за " + lead)), at);
        if (isAsked && Length(i, "remind me") > 0) return ("напомни", i + 2 + (Is(i + 2, "to") ? 1 : 0));
        return null;
    }

    /// <summary>«Dentist moved to Friday», «gym is cancelled tomorrow»: это не просьба, а новость, но и по ней календарь правят.</summary>
    (string, int)? ReadFact(int i)
    {
        if (i > _start && Length(i, "from now on", "from today on", "going forward") is > 0 and var always) return ("теперь", i + always);
        if (_isEdit || i <= _start) return null;
        int at = i + Length(i, "has been", "have been", "will be", "is", "are", "was", "were", "got"), next = at + 1;
        if (Is(at, "cancelled", "canceled") && (next == _tokens.Count || Is(next, ",", ".", "!") || ReadDay(next) is not null)) return ("отменили", next);
        if (!Is(at, "moved", "rescheduled", "postponed", "pushed", "shifted") || !Is(next, "to", "until", "till", "by", "from")) return null;
        _isEdit = _isMove = true;
        _isEdit = _isMove = (ReadDays(next) ?? ReadDay(next) ?? ReadHours(next) ?? ReadClock(next) ?? ReadShift(next)) is not null;
        return _isEdit ? ("перенесли", next) : null;
    }

    static readonly string[] s_reminders = ["reminder", "reminders", "notification", "notifications", "alert", "alerts"];

    /// <summary>«Delete the reminder for the dentist»: убрать только напоминание, а не само событие.</summary>
    (string, int)? ReadReminder(int i)
    {
        if (!_isEdit || !Is(i, s_reminders)) return null;
        int next = i + 1;
        if (Is(next, "for", "about", "of", "from", "on", "to") && ReadDay(next) is null) next++;
        while (Is(next, s_articles) && next + 1 < _tokens.Count) next++;
        return (this[i].Text[^1] == 's' ? "напоминания" : "напоминание", next);
    }

    /// <summary>«Move dentist up 30 minutes», «push the call back by an hour»: в какую сторону, сказано и после названия. А «time» в «change dentist time to 4pm» ничего не добавляет.</summary>
    (string, int)? ReadWay(int i)
    {
        if (!_isMove || i <= _start) return null;
        if (Is(i, "time", "date") && Is(i + 1, "to", "from")) return ("", i + 1);
        if (!Is(i, "up", "back", "forward", "ahead", "out") || i + 1 < _tokens.Count && !Is(i + 1, "by", "to", "from", "until", "on") && Amount(i + 1) is null) return null;
        _isSooner |= Is(i, "up");
        _isLater |= Is(i, "back", "out") && !_isSooner;
        return ("", i + 1);
    }

    /// <summary>На сколько сдвинуть или продлить записанное: «by an hour», «30 minutes later», «2 days earlier».</summary>
    (string, int)? ReadShift(int i)
    {
        // «Shorten the call to 15 minutes»
        if (_isEdit && Is(i, "longer", "shorter") && Is(i + 1, "by") && Amount(i + 2) is var (more, _, last)) return ($"на {more} {(Is(i, "longer") ? "длиннее" : "короче")}", last);
        if (_isEdit && Is(i, "to") && Amount(i + 1) is var (length, unit, end) && unit is "minute" or "hour" && !Is(end, "later", "earlier")) return ("до " + length.Replace("полчаса", "получаса").Replace("полтора", "полутора"), end);
        int at = Is(i, "by") ? i + 1 : i;
        if (Amount(at) is not var (text, _, next)) return null;
        if (Is(next, "later", "forward") && !_isSooner) return ($"на {text} позже", next + 1);
        if (Is(next, "earlier", "sooner")) return ($"на {text} раньше", next + 1);
        if (Is(next, "longer", "shorter") && _isEdit) return ($"на {text} {(Is(next, "longer") ? "длиннее" : "короче")}", next + 1);
        bool isBy = at > i || _isMove && (_isSooner || _isLater) && (next == _tokens.Count || Is(i - 1, "up", "back", "forward", "ahead", "out")); // «move dentist up 30 minutes»
        return isBy && _isEdit ? ($"на {text}{(_isSooner ? " раньше" : _isLater ? " позже" : "")}", next) : null;
    }

    (string, int)? Rule((string, int) its)
    {
        _hasRule = true;
        return its;
    }

    /// <summary>Как часто: «every day», «on Mondays and Thursdays», «every other Friday», «on the first Monday of every month».</summary>
    (string, int)? ReadRule(int i)
    {
        if (_hasRule && Length(i, "except for", "except on", "except", "but not on", "but not", "excluding") is > 0 and var except)
        {
            if (Length(i + except, "the weekend", "weekends", "weekend") is > 0 and var free) return ("кроме выходных", i + except + free);
            if (Days(i + except) is var (skipped, past)) return ("кроме " + string.Join(" и ", skipped.Select(its => s_from[its])), past);
        }
        int at = Is(i, "on", "repeat", "repeating") && !Is(i + 1, "the") ? i + 1 : i;
        if (Length(at, "every weekday", "every working day", "every workday", "each weekday", "weekdays", "all weekdays") is > 0 and var work) return Rule(("по будням", at + work));
        if (Length(at, "every weekend", "weekends", "each weekend") is > 0 and var rest) return Rule(("по выходным", at + rest));
        if (Length(at, "every morning", "each morning") is > 0 and var morning) return Rule(("каждое утро", at + morning));
        if (Length(at, "every evening", "every night", "nightly") is > 0 and var evening) return Rule(("каждый вечер", at + evening));
        if (Length(at, "every afternoon") is > 0 and var noon) return Rule(("каждый день днем", at + noon));
        if (Length(at, "biweekly", "bi - weekly", "fortnightly", "every fortnight") is > 0 and var two) return Rule(("каждые 2 недели", at + two));
        // «Every month on the 5th», «on the 1st and 15th of every month»
        if (Length(i, "at the end of every month", "at the end of each month", "end of every month", "end of each month") is > 0 and var close) return Rule(("в последний день каждого месяца", i + close));
        if (Length(at, "every month", "each month", "monthly") is > 0 and var month) return Rule(Is(at + month, "on") && Nth(at + month + 1) is var (which, third) ? (which, third) : Is(at + month, "on") && Numbers(at + month + 1) is var (days, after) ? ($"каждый месяц {days} числа", after) : ("каждый месяц", at + month));
        if (Is(i, "on") && Numbers(i + 1) is var (dates, end) && Length(end, "of every month", "of each month", "every month", "each month") is > 0 and var monthly) return Rule(($"{dates} числа каждого месяца", end + monthly));
        if (Length(at, "every day", "daily", "everyday", "each day") is > 0 and var daily) return Rule(("каждый день", at + daily));
        if (Length(at, "every week", "weekly", "each week") is > 0 and var weekly) return Is(at + weekly, "on") && Days(at + weekly + 1) is not null ? List(at + weekly + 1) : Rule(("каждую неделю", at + weekly));
        // «Twice a day»: сколько раз, говорит само название, а повторяется оно каждый день
        if ((Is(i, "once") ? 1 : Is(i, "twice") ? 2 : Is(i + 1, "times") ? Number(i) : 0) is > 0 and var times && i + (Is(i + 1, "times") ? 2 : 1) is var per && Is(per, "a", "per") && Unit(this[per + 1].Text) is { Length: > 0 } period and not ("minute" or "hour") && (times == 1 || period == "day"))
            return Rule(($"{(times == 1 ? "раз" : times < 5 ? $"{times} раза" : $"{times} раз")} в {Say(1, period)}", per + 2));
        if (Length(at, "every year", "yearly", "annually", "each year") is > 0 and var yearly) return Rule(("каждый год", at + yearly));
        // «First Monday of every month»
        int place = Is(i, "every", "each") ? i + 1 : Is(i, "on") && Is(i + 1, "the") ? i + 2 : Is(i, "the") ? i + 1 : i;
        // А «every second Monday» без «of the month» — это через неделю, как «every other».
        if (Nth(place) is var (monthday, name1) && Length(name1, "of every month", "of each month", "of the month", "every month", "each month") is var of && (of > 0 || Is(i, "every", "each") && !Is(place, "second") && this[place].Number != 2))
            return Rule((monthday, name1 + of));
        if (Length(i, "on the last day of every month", "on the last day of each month", "the last day of every month", "last day of every month", "last day of each month") is > 0 and var ending) return Rule(("в последний день каждого месяца", i + ending));
        if (Is(at, "every", "each"))
        {
            if ((Is(at + 1, "other", "second") ? at + 2 : DayNumber(at + 1) is (2, var after2) && after2 == at + 3 ? after2 : 0) is > 0 and var alternate)
            {
                if (AnyWeekday(alternate) is >= 0 and var other) return Rule(($"{s_every[other]} {s_second[other]} {s_in[other]}", alternate + 1));
                if (Unit(this[alternate].Text) is { Length: > 0 } unit and not ("minute" or "hour")) return Rule(($"каждые {Say(2, unit)}", alternate + 1));
            }
            if (Number(at + 1) is > 1 and var count && Unit(this[at + 2].Text) is { Length: > 0 } its and not ("minute" or "hour"))
                return Rule(Is(at + 3, "on") && AnyWeekday(at + 4) is >= 0 and var on ? ($"каждые {Say(count, its)} по {s_on[on]}", at + 5) : ($"каждые {Say(count, its)}", at + 3));
            if (AnyWeekday(at + 1) >= 0 || Weekdays(at + 1) >= 0) return List(at + 1);
        }
        return Weekdays(at) >= 0 ? List(at) : null;

        // «The first Monday», «3rd Thursday»
        (string, int)? Nth(int from)
        {
            if (Is(from, "the")) from++;
            var (nth, name) = DayNumber(from) is (>= 1 and <= 4 and var digit, var next) && next == from + 2 ? (digit - 1, next) : (Array.IndexOf(["first", "second", "third", "fourth", "last"], this[from].Text), from + 1);
            return nth >= 0 && AnyWeekday(name) is >= 0 and var day ? ($"{s_every[day]} {s_places[nth][s_every[day] switch { "каждое" => 0, "каждый" => 1, _ => 2 }]} {s_in[day]} месяца", name + 1) : null;
        }

        (string, int)? List(int from)
        {
            var (days, next) = Days(from)!.Value;
            return Rule((days.Count == 1 ? $"{s_every[days[0]]} {s_in[days[0]]}" : "по " + string.Join(", ", days.Take(days.Count - 1).Select(its => s_on[its])) + " и " + s_on[days[^1]], next));
        }
    }

    /// <summary>Дни недели подряд: «Mon, Wed and Fri», «Tue/Thu».</summary>
    (List<int> Days, int Next)? Days(int i)
    {
        var days = new List<int>();
        while (Math.Max(AnyWeekday(i), Weekdays(i)) is >= 0 and var name)
        {
            days.Add(name);
            i++;
            int more = Is(i, ",") ? i + 1 : i;
            if (Is(more, "and", "&", "/")) more++;
            if (more == i || Math.Max(AnyWeekday(more), Weekdays(more)) < 0) break;
            i = more;
        }
        return days.Count > 0 ? (days, i) : null;
    }

    /// <summary>Числа месяца подряд: «the 1st and 15th».</summary>
    (string Text, int Next)? Numbers(int i)
    {
        if (Is(i, "the")) i++;
        var numbers = new List<int>();
        while (DayNumber(i) is var (day, next) && next == i + 2)
        {
            numbers.Add(day);
            i = next;
            int more = Is(i, "and", ",", "&") ? Is(i + 1, "the") ? i + 2 : i + 1 : i;
            if (more == i || DayNumber(more) is null) break;
            i = more;
        }
        return numbers.Count == 0 ? null : (string.Join(" и ", numbers), i);
    }

    // ---- Дни ----

    /// <summary>Дата с названным месяцем: «January 5th, 2027», «5 Jan», «the 5th of January».</summary>
    (int Day, int Month, int Year, int Next)? Date(int i)
    {
        if (Is(i, "the")) i++;
        if (Month(i) is >= 0 and var month)
        {
            int at = Is(i + 1, ".") && IsGlued(i + 1) ? i + 2 : i + 1; // «Jan. 5»
            if (Is(at, "the")) at++;
            return DayNumber(at) is var (day, next) ? (day, month, Year(ref next), next) : null;
        }
        if (DayNumber(i) is not var (number, end)) return null;
        if (Is(end, "of")) end++;
        if (Month(end) is not (>= 0 and var name)) return null;
        end++;
        return (number, name, Year(ref end), end);

        int Year(ref int next)
        {
            int at = Is(next, ",") ? next + 1 : next;
            if (this[at].Number is not (>= 2000 and <= 2100 and var year) || IsGlued(at + 1) && Is(at + 1, ":")) return 0;
            next = at + 1;
            return year;
        }
    }

    static string Say((int Day, int Month, int Year, int Next) date) => $"{date.Day} {s_months[date.Month]}" + (date.Year > 0 ? $" {date.Year}" : "");

    /// <summary>Несколько дней: «from January 5 to 10», «Jan 5-10», «Monday to Friday», «all next week».</summary>
    (string, int)? ReadDays(int i)
    {
        if (Length(i, "all next week", "the whole next week") is > 0 and var week) return ("всю следующую неделю", i + week);
        int at = Is(i, "from") ? i + 1 : i;
        bool isFrom = at > i;
        string till = isFrom && _isMove ? "на" : "по"; // «move dentist from Thursday to Friday»
        if (Date(at) is { } first && Is(first.Next, "to", "-", "–", "until", "till", "through"))
        {
            int then = first.Next + 1;
            if (Date(then) is { } last) return ($"с {Say(first)} {till} {Say(last)}", last.Next);
            if (DayNumber(then) is var (end, next) && !Is(next, "am", "pm", ":")) return ($"с {first.Day} {till} {end} {s_months[first.Month]}", next);
        }
        // «5-10 January», «from the 5th to the 10th of January», «from the 5th to the 20th»
        int bare = Is(at, "the") ? at + 1 : at;
        if (DayNumber(bare) is var (from, dash) && Is(dash, "-", "–", "to", "until", "till", "through"))
        {
            if (Date(dash + 1) is { } until && Month(dash + 1) < 0) return ($"с {from} {till} {Say(until)}", until.Next);
            int other = Is(dash + 1, "the") ? dash + 2 : dash + 1;
            if (dash == bare + 2 && DayNumber(other) is var (to, stop1) && stop1 == other + 2 && Month(stop1) < 0) return ($"с {from}-го {till} {to}-е", stop1);
        }
        // «From 10.01 to 20.01», «1/5-1/8»
        if (Numeric(at, isDotted: isFrom) is var (since, middle) && Is(middle, "to", "-", "–", "until", "till", "through") && Numeric(middle + 1, isDotted: isFrom) is var (finish, over)) return ($"с {since} {till} {finish}", over);
        if (AnyWeekday(at) is >= 0 and var start && Is(at + 1, "to", "-", "–", "until", "till", "through") && AnyWeekday(at + 2) is >= 0 and var stop && (isFrom || !_isEdit)) return ($"с {s_from[start]} {till} {s_in[stop]}", at + 3);
        return null;
    }

    /// <summary>День: «tomorrow», «on Friday», «next Monday», «January 5», «in 3 days», «next week».</summary>
    (string, int)? ReadDay(int i)
    {
        // Предлог говорит, что с этим днём делать: перенести на него, успеть к нему, продлить до него.
        int at = i;
        string link = "";
        if (Is(i, "on", "at", "this", "coming", "for", "to", "until", "till", "by", "from", "since", "starting", "due"))
        {
            link = this[i].Text;
            at++;
            if (link is "on" or "for" or "to" or "until" or "till" or "by" or "from" && Is(at, "this", "coming")) at++;
            if (link == "due" && Is(at, "on", "by")) at++;
        }
        if (link == "to" && !_isEdit) return null;
        // «Extend vacation to January 15» — до пятнадцатого, а «postpone the call until Wednesday» — на среду.
        bool isUntil = link is "until" or "till" && !_isMove || link == "to" && _isStretch, isTo = link is "to" or "for" or "until" or "till" && !isUntil, isFrom = link is "from" or "since" or "starting";
        string before = isUntil ? "до " : isFrom ? "с " : isTo ? "на " : "";
        // «Study for Friday's exam at 6pm»: в пятницу экзамен, а не само дело. Но «Friday's meeting at 5pm» — о пятнице.
        if (!_isEdit && (this[at].IsOwner || Is(at, "next", "this") && this[at + 1].IsOwner) && (link.Length > 0 || i > _start && _pieces is [.., { IsSame: true }])) return null;

        // «Cancel today's gym», «move Thursday gym to Friday»: день, на который событие записано сейчас.
        if (_isEdit && link.Length == 0 && (this[at].IsOwner || _isMove && at == _start && Enumerable.Range(at + 1, _tokens.Count - at - 1).Any(k => Is(k, "to"))))
        {
            if (Is(at, "today", "tonight")) return ("сегодняшний", at + 1);
            if (Is(at, "tomorrow")) return ("завтрашний", at + 1);
            if (AnyWeekday(at) is >= 0 and var old) return (_isMove ? $"с {s_from[old]}" : $"{(old == 2 ? "во" : "в")} {s_in[old]}", at + 1);
        }

        // «A week from Friday», «two weeks from tomorrow»
        if ((Is(at, "a", "one") ? 1 : Number(at)) is > 0 and < 100 and var count && Unit(this[at + 1].Text) is "week" or "day" && Is(at + 2, "from") && From(at + 3) is var (since, last3))
            return (before + Say(since.AddDays(count * (Unit(this[at + 1].Text) == "week" ? 7 : 1))), last3);

        if (Length(at, "the day after tomorrow", "day after tomorrow") is > 0 and var after) return (Lead("послезавтра"), at + after);
        if (Is(at, "today")) return (isFrom ? "с сегодняшнего дня" : isUntil ? "до сегодня" : Lead("сегодня"), at + 1);
        if (Is(at, "tonight")) return ("сегодня вечером", at + 1);
        if (Is(at, "tomorrow", "tmrw", "tmr", "tomorow", "tommorow", "tommorrow")) return (isFrom ? "с завтрашнего дня" : isUntil ? "до завтра" : Lead("завтра"), at + 1);
        if (link == "this" && Is(at, "morning", "afternoon", "evening")) return ("сегодня " + PartOf(at), at + 1);

        if (Is(at, "next") && AnyWeekday(at + 1) is >= 0 and var next) return (isUntil ? $"до следующей {s_from[next]}" : (isTo ? "на " : "в ") + $"{s_next[next]} {s_in[next]}", at + 2);
        if (Is(at, "the") && Length(at + 1, "weekend") > 0 || Is(at, "weekend") && link.Length > 0) return ("на выходных", at + (Is(at, "the") ? 2 : 1));
        if (Length(at, "next weekend") is > 0 and var weekend) return ("на следующих выходных", at + weekend);
        if (Length(at, "next week") is > 0 and var week) return (isTo ? "на следующую неделю" : "на следующей неделе", at + week);
        if (Length(at, "this week") is > 0 and var thisWeek || link == "this" && Is(at, "week") && (thisWeek = 1) > 0) return ("на этой неделе", at + thisWeek);
        if (Length(at, "next month") is > 0 and var month) return ("в следующем месяце", at + month);
        if (Length(i, "on the last day of the month", "the last day of the month", "last day of the month") is > 0 and var closing) return ("в последний день месяца", i + closing);
        if (Length(i, "at the end of the month", "end of the month", "end of month", "by the end of the month") is > 0 and var ending) return ("в конце месяца", i + ending);
        if (Length(i, "at the end of the week", "end of the week", "by the end of the week") is > 0 and var last) return ("в конце недели", i + last);

        bool isNamed = Weekday(at) >= 0, isShort = !isNamed && AnyWeekday(at) >= 0;
        if ((isNamed || isShort && (link.Length > 0 || IsShortDay(at))) && AnyWeekday(at) is var day)
        {
            // «Tue & Thu 7pm»: два дня, но не каждую неделю
            if (link is "" or "on" && Days(at) is var (several, stop2) && several.Count > 1)
            {
                int ahead1 = Says(stop2, "next week") ? 2 : 0;
                return (string.Join(" и ", several.Select(its => $"{(its == 2 ? "во" : "в")} {s_in[its]}")) + (ahead1 > 0 ? " на следующей неделе" : ""), stop2 + ahead1);
            }
            int end = at + 1, nth = Is(end, ",") ? end + 1 : end;
            if (Is(nth, "the")) nth++;
            string week2 = Says(end, "next week") ? " на следующей неделе" : Says(end, "this week") ? " на этой неделе" : "";
            if (week2.Length > 0) end += 2;
            else if (DayNumber(nth) is var (exact, stop3) && stop3 == nth + 2 && !Is(stop3, "of") && Month(stop3) < 0) (week2, end) = ($" {exact}-го", stop3); // «Friday the 15th»
            return ((isUntil ? $"до {s_from[day]}" : isFrom ? $"с {s_from[day]}" : isTo ? $"на {s_in[day]}" : link == "this" ? $"в {(s_every[day] switch { "каждое" => "это", "каждый" => "этот", _ => "эту" })} {s_in[day]}" : $"{(day == 2 ? "во" : "в")} {s_in[day]}") + week2, end);
        }
        if (Date(at) is { } date) return (before + Say(date), date.Next);
        // «On the 15th», «on 15th», а без предлога — если дальше время или ничего: «recital 15th at 4pm», но не «20th anniversary» и не «5th grade».
        int plain = Is(at, "the") ? at + 1 : at;
        if (DayNumber(plain) is var (number, stop) && stop == plain + 2 && (plain > at || link.Length > 0 || stop == _tokens.Count || Is(stop, "at", "@", "from", "with", "in", ",") || IsTime(stop)))
        {
            if (Length(stop, "of next month", "next month") is > 0 and var ahead) return (before + Say(new DateTime(_today.Year, _today.Month, 1).AddMonths(1), number), stop + ahead);
            if (link is "on" or "to" or "until" or "till" or "by" or "from" or "due" or "") return (before + $"{number}-го", stop + Length(stop, "of this month", "of the month", "this month"));
        }
        if (Numeric(at, isDotted: link is not ("" or "at")) is var (numeric, finish)) return (before + numeric, finish);
        if (link == "on" && Holiday(at) is var (known, over)) return (known, over);

        if (Is(i, "in"))
        {
            if (Amount(i + 1) is var (text, _, done) && !Is(done, "before")) return ($"через {text}", done);
            if (Month(i + 1) is >= 0 and var name && DayNumber(i + 2) is null) return ($"в {s_inMonths[name]}", i + 2);
        }
        if (Amount(i) is var (amount, _, now) && Length(now, "from now") > 0) return ($"через {amount}", now + 2);
        return null;

        string Lead(string word) => isTo ? "на " + word : link is "by" or "due" ? "к " + word : word;

        (DateTime, int)? From(int k)
        {
            if (Is(k, "today", "now")) return (_today, k + 1);
            if (Is(k, "tomorrow")) return (_today.AddDays(1), k + 1);
            if (AnyWeekday(k) is >= 0 and var name) return (_today.AddDays((name - (int)_today.DayOfWeek + 7) % 7), k + 1);
            return null;
        }
    }

    static string Say(DateTime date) => $"{date.Day} {s_months[date.Month - 1]} {date.Year}";
    /// <summary>Такое число этого месяца, а если оно в нём не бывает, последнее.</summary>
    static string Say(DateTime month, int day) => Say(month.AddDays(Math.Min(day, DateTime.DaysInMonth(month.Year, month.Month)) - 1));

    /// <summary>1/5, 01/05/2027, 2027-01-05.</summary>
    /// <param name="isDotted">Годится и 15.01: перед ним стоит предлог, с которым называют день. Без него это прочтёт сам русский разбор.</param>
    (string, int)? Numeric(int i, bool isDotted)
    {
        int first = this[i].Number, second = this[i + 2].Number;
        if (first < 0 || second < 0 || !IsGlued(i + 1) || !IsGlued(i + 2)) return null;
        if (Is(i + 1, "-") && first is >= 2000 and <= 2100 && Is(i + 3, "-") && this[i + 4].Number is >= 1 and <= 31 and var last) return second is >= 1 and <= 12 ? ($"{last} {s_months[second - 1]} {first}", i + 5) : null;
        if (isDotted && Is(i + 1, ".") && this[i + 2].Text.Length == 2 && first is >= 1 and <= 31 && second is >= 1 and <= 12 && !Is(i + 3, "am", "pm", ".")) return ($"{first} {s_months[second - 1]}", i + 3);
        if (!Is(i + 1, "/")) return null;
        var (day, month) = IsMonthFirst && first <= 12 || second > 12 ? (second, first) : (first, second);
        if (day is < 1 or > 31 || month is < 1 or > 12) return null;
        bool hasYear = Is(i + 3, "/") && IsGlued(i + 4) && this[i + 4].Number is >= 0 and <= 99 or >= 2000 and <= 2100;
        int year = hasYear ? this[i + 4].Number is < 100 and var brief ? 2000 + brief : this[i + 4].Number : 0;
        return ($"{day} {s_months[month - 1]}" + (hasYear ? $" {year}" : ""), hasYear ? i + 5 : i + 3);
    }

    static readonly string[] s_shopping = ["shopping", "gift", "gifts", "present", "presents", "card", "cards", "tree", "costume", "costumes", "decorations", "tickets", "buy", "order"];

    (string, int)? Holiday(int i) =>
        Length(i, "christmas eve") is > 0 and var eve ? ("24 декабря", i + eve) : Length(i, "christmas day", "christmas") is > 0 and var christmas ? ("25 декабря", i + christmas)
        : Length(i, "new year's eve", "new years eve") is > 0 and var before ? ("31 декабря", i + before) : Length(i, "new year's day", "new years day", "new year's") is > 0 and var year ? ("1 января", i + year)
        : Length(i, "valentine's day", "valentines day") is > 0 and var love ? ("14 февраля", i + love) : Length(i, "halloween") is > 0 and var pumpkin ? ("31 октября", i + pumpkin) : null;

    // ---- Часы ----

    /// <summary>Время на часах: «3», «3:30», «3pm», «half past three», «noon».</summary>
    /// <param name="isRange">Дальше может стоять конец: «from 10 to 12» — это не «без десяти двенадцать».</param>
    (Clock Clock, int Next)? ReadTime(int i, bool isRange = false)
    {
        if (Is(i, "noon", "midday")) return (new(12, 0, 3), i + 1);
        if (Is(i, "midnight")) return (new(0, 0, 3), i + 1);
        foreach (var (words, past) in (ReadOnlySpan<(string, int)>)[("half past", 30), ("half", 30), ("a quarter past", 15), ("quarter past", 15), ("a quarter to", -15), ("quarter to", -15)])
            if (Length(i, words) is > 0 and var count && Number(i + count) is >= 1 and <= 12 and var hour) return Marked(past > 0 ? new(hour, past, 0) : new(hour == 1 ? 12 : hour - 1, 45, 0), i + count + 1);
        if (Number(i) is >= 1 and <= 59 and var minutes && (Is(i + 1, "past") || Is(i + 1, "to") && !isRange) && Number(i + 2) is >= 1 and <= 12 and var of && !IsGlued(i + 1) && minutes % 5 == 0)
            return Marked(Is(i + 1, "past") ? new(of, minutes, 0) : new(of == 1 ? 12 : of - 1, 60 - minutes, 0), i + 3);
        int number = Number(i);
        if (Is(i - 1, "at", "@") && this[i] is { Number: >= 0 and < 2400, Text.Length: 4 } && number % 100 < 60) return (new(number / 100, number % 100, 3), i + 1); // «at 1930», а «to 2027» — это год
        if (number is < 0 or > 24) return null;
        if (Is(i + 1, "h") && IsGlued(i + 1)) return (new(number, 0, 3), i + 2); // 15h
        if (Is(i + 1, ":", ".") && IsGlued(i + 1) && IsGlued(i + 2) && this[i + 2] is { Number: >= 0 and < 60, Text.Length: 2 } minute && number < 24) return Marked(new(number, minute.Number, number is 0 or > 12 || this[i].Text.Length == 2 && number < 10 ? 3 : 0, IsWritten: true), i + 3);
        if (IsGlued(i + 1) && Is(i + 1, ":", "/", "-", "%", "$", "k", "x", "st", "nd", "rd", "th") && !Is(i + 1, "-")) return null;
        return Marked(new(number, 0, number > 12 ? 3 : 0), i + 1);

        (Clock, int)? Marked(Clock clock, int next)
        {
            if (Is(next, "o'clock", "oclock")) next++;
            int marker = Is(next, "am") || Is(next, "a") && IsGlued(next) ? 1 : Is(next, "pm") || Is(next, "p") && IsGlued(next) ? 2 : 0;
            if (marker == 0 && Is(next, "a", "p") && Is(next + 1, ".") && Is(next + 2, "m")) return (clock.As(Is(next, "a") ? 1 : 2), next + (Is(next + 3, ".") ? 4 : 3)); // 3 p.m.
            if (marker > 0) return clock.Hour is > 0 and <= 12 ? (clock with { Marker = marker }, next + 1) : (clock, next + 1);
            if (Length(next, "in the morning") is > 0 and var morning) return (clock.As(1), next + morning);
            if (Length(next, "in the afternoon", "in the evening") is > 0 and var later) return (clock.As(2), next + later);
            if (Length(next, "at night") is > 0 and var night) return (clock.As(clock.Hour is >= 6 and < 12 ? 2 : 1), next + night);
            return (clock, next);
        }
    }

    /// <summary>Промежуток: «from 3 to 5pm», «10-11:30am», «between 2 and 4».</summary>
    (string, int)? ReadHours(int i)
    {
        bool isFrom = Is(i, "from", "between");
        int at = isFrom || Is(i, "at") ? i + 1 : i;
        // «Meeting 10 to 12» — с десяти до двенадцати, а «at 10 to 12» и «20 to 5» — без десяти двенадцать и без двадцати пять.
        if (ReadTime(at, isRange: isFrom || at == i && Number(i) < 20) is not var (start, middle) || !Is(middle, "to", "-", "–", "—", "until", "till", "and") || Is(middle, "and") && !Is(i, "between")) return null;
        if (ReadTime(middle + 1) is not var (end, next)) return null;
        if (start.Marker is 0 or 3 && end.Marker is 0 or 3 && (IsMonth(at + 1) || IsMonth(middle + 2))) return null; // «Dubai 10.01-20.01», «10-20.01» — даты
        bool isBare = middle == at + 1 && next == middle + 2 && start.Marker is 0 or 3 && end.Marker is 0 or 3; // просто числа
        // «Read pages 10-20», «10-15 people», «room 10-12 tomorrow at 5pm», «camp for kids from 7 to 10 at 2pm»: это не часы.
        if (isBare && (HasExact(i, next) || at == i && (Is(i - 1, s_numbered) || IsCounted(next) || HasTimed(i, next)))) return (Blank, next);
        if (at == i && start.Marker == 0 && end.Marker == 0)
        {
            if (isBare)
            {
                // «Lunch tomorrow 12-1», «work 9-5»: через полдень. А «won 3-1» — не часы.
                bool isOverNoon = start.Hour >= 7 && end.Hour <= 6;
                bool isClear = next == _tokens.Count || _pieces is [.., { IsSame: false, Length: > 0 }] || AnyWeekday(next) >= 0 || Weekdays(next) >= 0 || Date(next) is not null
                    || Is(next, ",", ".", "on", "every", "each", "daily", "weekdays", "today", "tomorrow", "tonight", "this", "next", "with", "in", "at");
                if (!isClear || !isOverNoon && start.Hour >= end.Hour) return null;
            }
            else if (start.IsWritten && end.IsWritten && !IsTwelveHour) return null; // «10:00-12:00» понятно и так
        }
        bool isShift = isFrom && _isMove; // «move the call from 10 to 11»
        if (start.Marker == 0 && end.Marker is 1 or 2) start = start.As(start.Hour % 12 <= end.Hour % 12 ? end.Marker : 3 - end.Marker);
        else if (!isShift) start = Guess(start, i, next);
        if (end.Marker == 0 && start.Marker is 1 or 2) end = end.As(start.Hour % 12 < end.Hour % 12 ? start.Marker : 3 - start.Marker);
        return isShift ? ($"с {start} на {end.Strict}", next) : ($"с {start} до {end}", next);
    }

    /// <summary>Через точку здесь, может быть, месяц: 10.01.</summary>
    bool IsMonth(int dot) => Is(dot, ".") && IsGlued(dot) && IsGlued(dot + 1) && this[dot + 1] is { Number: >= 1 and <= 12, Text.Length: 2 } && !Is(dot + 2, "am", "pm");

    /// <summary>«10-15 people», «2-3 bottles», «12-14 days»: посчитано, а не назначено.</summary>
    bool IsCounted(int i) => Is(i, "people", "men", "women", "children", "guests", "%", "$", "percent", "kg", "km", "more", "times")
        || this[i].Text is [_, _, .., not ('s' or 'i' or 'u'), 's'] && Weekdays(i) < 0 && !Is(i, "weekdays", "always");

    /// <summary>Время с предлогом или без него, но тогда должно быть видно, что это часы: «at 5», «5pm», «17:30», «to 5pm».</summary>
    (string, int)? ReadClock(int i)
    {
        string link = Is(i, "at", "@", "by", "until", "till", "to", "from", "after", "around", "about", "before", "for", "starting", "now") ? this[i].Text : "";
        int at = link.Length > 0 ? i + 1 : i;
        bool isNow = link == "now" && Is(at, "at"); // «standup is now at 11»
        if (isNow) at++;
        if (link is "at" or "starting" && Is(at, "about", "around", "at")) at++;
        if (ReadTime(at) is not var (clock, next)) return null;
        bool isPlain = next == at + 1 && !Is(at, "noon", "midday", "midnight") && !isNow; // одно число: «room 14», «for 20 people»
        if (isPlain && !_isEdit && IsAddress(next)) return null;
        // «Taxi 04:30», «Zoom 15.01 10:00»: часы это или дата, русский разбор видит и сам. А после «by», «until», «from» через точку пишут дату.
        bool isWritten = next == at + 3 && IsWritten(at);
        if (isWritten && link.Length > 0 && link is not ("at" or "@") && IsMonth(at + 1)) return null;
        if (link is "" or "for" or "from" or "about" or "now" or "to" or "before" or "after" or "around" && isPlain && !(link == "to" && _isEdit)) return null;
        if (link == "to" && !_isEdit) return null;
        if (isPlain && (Unit(this[next].Text).Length > 0 || Is(next, "%", "$", "people", "pm"))) return null;
        var guess = Guess(clock, i, next);
        if (isWritten && link.Length == 0 && (Is(at + 1, ".") ? !(IsClear(at, next) && this[at + 2].Number is 0 or > 12) : guess.Marker is 0 or 3 && !IsTwelveHour)) return null;
        string russian = link switch { "by" => "к ", "until" or "till" => _isMove ? "на " : "до ", "to" => _isStretch ? "до " : "на ", "for" => "на ", "now" => "теперь в ", _ => "в " };
        return (russian + (russian == "в " ? guess.ToString() : guess.Strict), next);
    }

    /// <summary>«Party at 15 Elm St»: это дом, а не часы.</summary>
    bool IsAddress(int i) => this[i].Text.Length > 0 && char.IsLetter(this[i].Text[0]) && AnyWeekday(i) < 0 && Month(i) < 0
        && (Is(i + 1, "st", "street", "ave", "avenue", "rd", "road", "ln", "lane", "drive", "blvd", "boulevard", "square", "way", "court") || Is(i, "street", "avenue", "road"));

    /// <summary>Рядом с днём 9.30 — это время: «meeting 9.30 tomorrow». А «release 2.15» — нет.</summary>
    bool IsClear(int from, int next) => _pieces is [.., { IsSame: false, Length: > 0 }] && from > 0 && !Is(from - 1, s_numbered) || ReadDay(next) is not null && !Is(from - 1, s_numbered) && !Is(from - 1, "release", "version", "v", "build");

    /// <summary>Середина числа 9:00 или 10.01: здесь ничего не начинается.</summary>
    bool IsInside(int i) => this[i].Number >= 0 && IsGlued(i) && Is(i - 1, ":", ".") && IsGlued(i - 1) && this[i - 2].Number >= 0;

    /// <summary>10:30, 10.30.</summary>
    bool IsWritten(int i) => this[i].Number is >= 0 and <= 24 && Is(i + 1, ":", ".") && IsGlued(i + 1) && IsGlued(i + 2) && this[i + 2] is { Number: >= 0 and < 60, Text.Length: 2 };

    /// <summary>Назван ли в другом месте час, который ни с чем не спутать: «2pm», «14:30».</summary>
    bool HasExact(int from, int to) => Enumerable.Range(0, _tokens.Count).Any(k => (k < from || k >= to) && (this[k].Number is >= 1 and <= 12 && Is(k + 1, "am", "pm") || IsWritten(k) && Is(k + 1, ":")));
    /// <summary>Или хотя бы с «at».</summary>
    bool HasTimed(int from, int to) => Enumerable.Range(0, _tokens.Count).Any(k => (k < from || k >= to) && Is(k, "at", "@") && ReadTime(k + 1) is not null);

    /// <summary>Сказано ли здесь, в котором часу.</summary>
    bool IsTime(int i) => ReadHours(i) is var (hours, _) && hours != Blank || ReadClock(i) is not null || IsWritten(i) && Is(i + 1, ":");

    /// <summary>Сказано ли это где-нибудь, кроме этого места.</summary>
    bool HasTime(int from, int to) => Enumerable.Range(0, _tokens.Count).Any(k => (k < from || k >= to) && (IsTime(k) || IsPart(k) || Is(k, "now") || Is(k, "in") && Amount(k + 1) is (_, "minute" or "hour", _)));

    // ---- Утро или вечер ----

    /// <summary>«Tomorrow evening», «tonight», «in the morning». А в «game night» и «morning run» это часть названия.</summary>
    bool IsPart(int i) => Is(i, "tonight") || Is(i, "morning", "afternoon", "evening", "night") && (Is(i - 1, "tomorrow", "this", "every", "each", "at") || AnyWeekday(i - 1) >= 0 || Is(i - 1, "the") && Is(i - 2, "in"));

    /// <summary>Какая половина суток, если её не назвали прямо: её поясняют слова рядом. Остальное решает русский разбор: до семи — после полудня.</summary>
    Clock Guess(Clock clock, int from, int to)
    {
        if (clock.Marker != 0) return clock;
        int hour = clock.Hour;
        if (PartOf(from, to) is { } part)
            return part switch
            {
                "morning" => hour is >= 4 and <= 11 ? clock.As(1) : clock,
                "afternoon" => hour is 12 or <= 7 ? clock.As(2) : clock,
                _ => hour is >= 4 and <= 11 ? clock.As(2) : clock,
            };
        bool isNight = IsAny(i => Is(i, "night", "evening") && !IsPart(i)); // «game night», «back to school night», «night shift»
        if (hour is >= 5 and <= 9 && (isNight || IsAbout(s_evening)) || hour == 10 && (isNight || IsAbout(s_late) && !_tokens.Exists(token => token.Text == "birthday")) || hour == 11 && isNight) return clock.As(2);
        if (hour is >= 4 and <= 7 && (IsAbout(s_morning) || IsAny(i => Is(i, "morning") && !IsPart(i) || Is(i, "blood") && Is(i + 1, "test", "tests", "work", "draw")))) return clock.As(1);
        // «Drive kids to school at 7», «be at work by 7:30»
        if (hour is 6 or 7 && IsAny(i => Is(i, "to", "at") && Is(i + 1, "work", "school", "kindergarten", "daycare", "college", "university") && !Is(i - 1, "back"))) return clock.As(1);
        return clock is { IsWritten: true, Hour: <= 5 } && !IsTwelveHour && _tokens.Exists(token => s_rides.Contains(token.Text)) ? clock with { Marker = 3 } : clock;

        // Само ли это дело, а не сборы к нему: «dinner with the kids», но не «kids party» и не «movie tickets».
        bool IsAbout(string[] affairs) => IsAny(i => affairs.Contains(this[i].Text) && !_tokens[..i].Exists(token => s_before.Contains(token.Text)) && !Is(i + 1, s_after));
        // И то ли это дело, о котором эти часы: в «dentist at 9:30, movie later» и «dentist at 9:30 movie later» их два.
        bool IsAny(Func<int, bool> isIt) => Enumerable.Range(0, _tokens.Count).Any(i => (i < from || i >= to) && isIt(i) && !IsApart(i < from ? i + 1 : to, i < from ? from : i)
            && (i < from || Is(to, "for", "with", "at", "in", "on") || !Enumerable.Range(_start, Math.Max(0, from - _start)).Any(IsNaming)));
    }

    /// <summary>Слово названия, а не времени.</summary>
    bool IsNaming(int i) => char.IsLetter(this[i].Text[0]) && ReadDay(i) is null && !IsPart(i) && (i == 0 || ReadDay(i - 1) is null);

    /// <summary>Другое ли дело стоит за этими словами: «dentist, movie at 8». А «dinner with Bob, Alice and Tom» и «dinner, tomorrow» — всё ещё одно.</summary>
    bool IsApart(int from, int to)
    {
        bool isList = false;
        for (int i = from; i < to; i++)
        {
            isList |= Is(i, "with");
            if (Is(i, ";", "then", "but") || Is(i, "and", "&") && !isList || Is(i, ".") && this[i - 1].Text.Length > 3) return true;
            if (Is(i, ",") && !(isList && i + 1 < to && char.IsUpper(_source[this[i + 1].From])) && Enumerable.Range(i + 1, to - i - 1).Any(IsNaming)) return true;
        }
        return false;
    }

    /// <summary>Часть дня, которая относится к этим часам: «meet at 8 with Bob tomorrow evening». А в «dentist at 9:30, movie in the evening» — уже к другому делу.</summary>
    string? PartOf(int from, int to)
    {
        for (int i = 0; i < _tokens.Count; i++)
        {
            if (!IsPart(i)) continue;
            int first = i < from ? i + 1 : to, last = i < from ? from : i;
            if (IsApart(first, last)) continue;
            // Между часами и вечером стоят слова: они должны быть о том же деле, «with Bob», «at Tony's».
            if (i >= to && last > first && !Is(to, "with", "at", "in", "on", "for", "about", "to", "from", "tomorrow", "this", "today") && AnyWeekday(to) < 0) continue;
            return this[i].Text;
        }
        return null;
    }

    static string PartOf(string word) => word switch { "morning" => "утром", "afternoon" => "днем", _ => "вечером" };
    string PartOf(int i) => PartOf(this[i].Text);

    /// <summary>«In the morning», а сразу за днём и просто «morning»: «tomorrow morning», «Friday night».</summary>
    (string, int)? ReadPart(int i)
    {
        if (Length(i, "in the morning", "in the afternoon", "in the evening") is > 0 and var part) return (PartOf(i + 2), i + part);
        if (Length(i, "at night") is > 0 and var night) return ("вечером", i + night);
        if (Length(i, "all day", "all-day", "the whole day") is > 0 and var whole) return ("весь день", i + whole);
        return Is(i, "morning", "afternoon", "evening", "night") && _pieces is [.., { IsSame: false, Length: > 0 }] ? (PartOf(i), i + 1) : null;
    }

    /// <summary>Сколько продлится: «for 2 hours», «30 min call», «5 days in a row». Рядом с повторением «until» — это его последний день, и его читает <see cref="ReadDay"/>.</summary>
    (string, int)? ReadLength(int i)
    {
        // «Yoga tomorrow for 2 hours»: в котором часу, не сказано, а «завтра на 2 часа» по-русски — это в два. Пусть лучше останется в названии.
        if (Is(i, "for", "lasting") && Amount(i + 1) is var (text, kind, next)) return (kind is not ("minute" or "hour") || _isEdit || HasTime(i, next) ? $"на {text}" : Blank, next);
        if (Amount(i) is not var (amount, unit, end)) return null;
        if (Length(end, "in a row", "straight") is > 0 and var row) return Rule(($"{(amount.Contains(' ') ? amount : "1 " + amount)} подряд", end + row));
        return unit is "minute" or "hour" && !Is(end, "before", "from", "ago", "later", "earlier") && !_hasRule && (this[i].Number is > 0 and < 24 || unit == "minute" && this[i].Number > 0 || Is(i, "half")) ? (_isEdit || HasTime(i, end) ? $"на {amount}" : Blank, end) : null;
    }
}
