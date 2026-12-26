using System.Globalization;

namespace Island.Core.Phrases;

// Название: всё, что осталось от фразы, без просьбы, вводных слов и повисших предлогов.
public sealed partial class EventPhrase
{
    static readonly string[] s_adding = ["добавь", "добавьте", "добавить", "создай", "создайте", "создать", "поставь", "поставьте", "поставить", "запиши", "запишите", "запланируй", "запланируйте", "назначь", "назначьте", "внеси", "внесите", "занеси", "занесите", "впиши", "впишите", "вставь", "отметь"];
    static readonly string[] s_reminding = ["напомни", "напомните", "напомнишь", "напоминай", "напоминайте", "напомнить", "напоминание", "напоминания", "напоминалка", "напоминалку", "напоминать"];
    static readonly string[] s_opening = ["мне", "нам", "будет", "будут", "надо", "нужно", "бы", "и", "а", "это", "давай", "давайте", "так", "короче", "вроде", "кажется", "наверное", "наверно", "ой", "ну", "сюда", "пожалуйста"];
    /// <summary>Слова, без которых обошлась бы и сама просьба: «слушай, можешь напомнить, что…»</summary>
    static readonly string[] s_polite = ["что", "чтобы", "слушай", "послушай", "прошу", "просьба", "окей", "ок", "эй", "привет", "можешь", "можете", "пж", "плиз", "плз", "будь", "добр", "добра", "ка", "алиса"];
    static readonly string[] s_hanging = ["и", "в", "во", "на", "к", "ко", "с", "со", "до", "за", "по", "о", "об", "про", "будет", "начало", "перенесли", "наверное", "наверно", "точно", "говорят", "пожалуйста", "at"];
    static readonly string[] s_about = ["про", "о", "об", "обо", "насчет"];

    /// <summary>
    /// Дела, которые называют не в начальной форме: «напомни о встрече», «добавь тренировку». Начало слова и окончание, которое ему нужно.
    /// </summary>
    static readonly (string Stem, string Ending)[] s_affairs =
    [
        ("встреч", "а"), ("тренировк", "а"), ("планерк", "а"), ("летучк", "а"), ("поездк", "а"), ("вечеринк", "а"), ("йог", "а"), ("зарядк", "а"), ("растяжк", "а"), ("прогулк", "а"), ("стрижк", "а"), ("пробежк", "а"), ("оплат", "а"), ("примерк", "а"), ("доставк", "а"), ("уборк", "а"),
        ("съемк", "а"), ("процедур", "а"), ("медитаци", "я"), ("лекци", "я"), ("репетици", "я"), ("операци", "я"), ("презентаци", "я"), ("консультаци", "я"), ("экскурси", "я"),
        ("собрани", "е"), ("совещани", "е"), ("заняти", "е"), ("свидани", "е"), ("собеседовани", "е"), ("запис", "ь"), ("созвон", ""), ("урок", ""), ("экзамен", ""), ("зачет", ""),
        ("прием", ""), ("вылет", ""), ("рейс", ""), ("поезд", ""), ("самолет", ""), ("концерт", ""), ("матч", ""), ("фильм", ""), ("сеанс", ""), ("отчет", ""), ("доклад", ""), ("вебинар", ""), ("семинар", ""),
        ("ужин", ""), ("обед", ""), ("завтрак", ""), ("маникюр", ""), ("педикюр", ""), ("массаж", ""), ("узи", ""), ("мрт", ""), ("кт", ""), ("кино", ""), ("театр", ""), ("электричк", "а"), ("осмотр", ""), ("техосмотр", ""), ("визит", ""), ("дедлайн", ""),
        ("врач", ""), ("стоматолог", ""), ("мастер", ""), ("репетитор", ""), ("тренер", ""), ("сантехник", ""), ("электрик", ""), ("курьер", ""), ("педиатр", ""), ("терапевт", ""), ("психолог", ""),
    ];

    /// <param name="used">Места, которые остров понял как время, повторение и напоминание.</param>
    (string Title, bool IsReminder) Name(List<Match?> used)
    {
        var cut = new bool[_words.Count];
        foreach (var match in used)
            if (match is { IsKept: false }) Array.Fill(cut, true, match.From, match.To - match.From);
        bool hasLead = used.Exists(match => match is { Kind: Kind.Lead });

        bool isReminder = false, isAbout = false;
        for (int i = 0; i < cut.Length; i++)
            if (!cut[i] && !_words[i].IsQuoted && _words.Is(i, s_reminding) && IsRequest(i)) (cut[i], isReminder) = (true, true);

        bool isRequest = isReminder || Enumerable.Range(0, Math.Min(cut.Length, 6)).Any(i => _words.Is(i, s_adding) && !Word(i).EndsWith("ть", StringComparison.Ordinal));
        for (bool isAdding = false; Array.IndexOf(cut, false) is var first and >= 0;)
        {
            int second = Array.IndexOf(cut, false, first + 1) is var next and >= 0 ? next : cut.Length;
            bool Skip(int count)
            {
                cut[first] = true;
                if (count > 1 && second < cut.Length) cut[second] = true;
                return true;
            }
            // «Добавить обои» — само дело, а «добавить встречу» — просьба к острову.
            bool isCut = !isAdding && _words.Is(first, s_adding) && (!Word(first).EndsWith("ть", StringComparison.Ordinal) || AffairOf(second) is not null || _words.Is(second, "событие", "мероприятие", "будильник", "таймер") || _words.Is(first + 1, s_reminding)) ? isAdding = isAbout = Skip(1)
                : _words.Is(first, "сделай", "сделать") && isReminder && first == 0 ? Skip(1)
                : isAdding && _words.Is(first, "меня", "нас") && _words.Is(second, "на", "к", "ко") ? Skip(_words.Is(second, "на") ? 2 : 1)
                : _words.Is(first, "в") && _words.Is(second, "общем") ? Skip(2)
                : _words.Is(first, "у") && _words.Is(second, "меня", "нас") && !_words.Is(second + 1, "с", "со") ? Skip(2) && (Array.IndexOf(cut, false) is not (>= 0 and var third) || !_words.Is(third, "есть") || (cut[third] = true))
                : _words.Is(first, "не") && _words.Is(second, "забыть", "забудь", "забудьте") ? Skip(2)
                : _words.Is(first, "в") && _words.Is(second, "календарь", "календаре") ? Skip(2)
                : _words.Is(first, "событие", "мероприятие") && second < cut.Length && !_words.Is(second, "года") ? Skip(1)
                : isReminder && _words.Is(first, "о") && _words.Is(second, "том") ? Skip(2)
                : _words.Is(first, "хочу", "хотим", "планирую", "планируем", "собираюсь", "собираемся") && Word(second) is [.., 'т', 'ь'] or [.., 'т', 'и'] or [.., 'ь', 'с', 'я'] ? Skip(1) // «хочу сходить на выставку»
                : _day is not null && _words.Is(first, "здесь", "тут") ? Skip(1)
                : _words.Is(first, "перенесли") && AffairOf(second) is not null ? isAbout = Skip(1)
                // «О встрече» станет «Встречей», а незнакомое «о платеже» лучше не трогать.
                : (isReminder || hasLead) && _words.Is(first, s_about) && (_words.Is(first, "про", "насчет") || IsKnown(second)) ? isAbout = Skip(1)
                : isRequest && _words.Is(first, s_polite) ? Skip(1)
                : (_words.Is(first, s_opening) || IsLoose(first)) && Skip(1);
            if (!isCut) break;
        }
        while (Array.LastIndexOf(cut, false) is var last and >= 0)
        {
            int previous = last > 0 ? Array.LastIndexOf(cut, false, last - 1) : -1;
            if (_words.Is(last, "меня", "нас") && _words.Is(previous, "у")) cut[previous] = true;
            else if (_words.Is(last, "это") && IsLoose(previous)) cut[previous] = true; // «помочь с переездом, это завтра»
            else if ((!_words.Is(last, s_hanging) || _words.IsGlued(last) || _words.Is(previous, "не") || Word(last).Length == 1 && PhraseWords.PlaceBond(Word(previous)) == Bond.Likely) && !IsLoose(last)) break; // «завтра меня не будет», «терминал С»
            isAbout |= _words.Is(last, "перенесли"); // «планёрку перенесли на 11:30» — это «Планёрка» в 11:30
            cut[last] = true;
        }

        int start = Array.IndexOf(cut, false);
        bool isMeasured = used.Exists(match => match is { Kind: Kind.Length } && match.To == start); // «сорок минут йоги»
        string title = _words.Without(cut);
        if (title.Length == 0) return (isReminder ? L("Напоминание", "Reminder") : L("Событие", "Event"), isReminder);
        // Будильник и таймер звонят один раз и часа не длятся.
        bool isAlarm = _words.Is(start, "будильник", "таймер", "разбуди", "разбудите") || _words.Is(start, "разбудить") && Array.IndexOf(cut, false, start + 1) is var whom && (whom < 0 || _words.Is(whom, "меня")); // «разбудить сына» — уже дело
        isReminder |= isAlarm;
        if (isAbout || hasLead || isMeasured) title = Nominative(title, isAbout);
        return (char.ToUpper(title[0], CultureInfo.CurrentCulture) + title[1..], isReminder);

        // «Отправить напоминание клиентам» и «позвонить и напомнить о встрече» — это само дело, а не просьба к острову: та стоит с краю.
        bool IsRequest(int i) =>
            _words.Is(i, "напомни", "напомните", "напомнишь", "напоминай", "напоминайте")
            || Enumerable.Range(0, i).All(before => cut[before] || IsLoose(before) || _words.Is(before, s_opening) || _words.Is(before, s_polite) || _words.Is(before, s_adding) || _words.Is(before, "сделай", "сделать"))
            || Array.IndexOf(cut, false, i + 1) < 0;
        bool IsKnown(int i) => AffairOf(i) is not null || _words.Starts(i, "звонк") || _words.Is(i, "дне") && _words.Starts(i + 1, "рожд");
    }

    bool IsLoose(int index) => Word(index) is "," or "." or "-" or "–" or "—" or ":" or ";" or "|" or "/" or "!" or "?" or "…";

    /// <summary>Известное дело в любом падеже: его начало и начальная форма.</summary>
    (string Stem, string Ending)? AffairOf(int index) => AffairOf(Word(index));

    static (string Stem, string Ending)? AffairOf(string word)
    {
        foreach (var affair in s_affairs)
            if (word.StartsWith(affair.Stem, StringComparison.Ordinal) && word[affair.Stem.Length..] is "" or "а" or "у" or "е" or "ы" or "и" or "я" or "ю" or "ь" or "ой" or "ей" or "ом" or "ем" or "ам" or "ям") return affair;
        return null;
    }

    /// <summary>«Добавь важную встречу с Петей» — это событие «Важная встреча с Петей».</summary>
    /// <param name="isAccusative">Незнакомое слово на «-у» — тоже дело, названное в винительном падеже.</param>
    static string Nominative(string title, bool isAccusative)
    {
        string[] words = title.Split(' ');
        int noun = 0;
        // Прилагательные склоняются вместе с существительным, поэтому меняются, только если нашлось и оно.
        while (noun < words.Length - 1 && words[noun].EndsWith("ую", StringComparison.Ordinal) | words[noun].EndsWith("юю", StringComparison.Ordinal)) noun++;
        string word = words[noun], plain = word.ToLowerInvariant().Replace('ё', 'е');
        if (AffairOf(plain) is var (stem, ending)) words[noun] = word[..stem.Length] + (char.IsUpper(word[^1]) ? ending.ToUpperInvariant() : ending);
        else if (plain is "дне" or "дня" or "дню" && noun + 1 < words.Length && words[noun + 1].StartsWith("рожд", StringComparison.OrdinalIgnoreCase)) words[noun] = word[..1] + "ень";
        else if (plain is "звонке" or "звонка" or "звонку" or "звонком") words[noun] = word[..4] + "ок";
        else if (isAccusative && word.Length > 3 && word[^1] is 'у' or 'ю') words[noun] = word[..^1] + (word[^1] == 'у' ? 'а' : 'я');
        else return title;
        for (int i = 0; i < noun; i++) words[i] = words[i][..^2] + (words[i][^2] == 'у' ? "ая" : "яя");
        return string.Join(' ', words);
    }
}
