namespace Island.Core.Phrases;

/// <summary>
/// Узнаёт событие по тому, как его назвали. Повторять название буква в букву не нужно: «стомат», «звонок в банк», «мамин др» и «созвон с Аней» —
/// это «Стоматолог», «Позвонить в банк», «День рождения мамы» и «Созвон с Анной».
/// </summary>
static class EventNames
{
    /// <summary>Похожи хотя бы настолько — значит, речь об одном и том же.</summary>
    public const double Similar = 0.6;

    static readonly string[] s_endings =
    [
        "иями", "ться", "ами", "ями", "ого", "его", "ому", "ему", "ыми", "ими", "иях", "иям", "ией", "ить", "ать", "ять", "еть", "уть", "ах", "ях", "ов", "ев", "ей", "ой", "ий", "ый", "ая", "яя", "ое", "ее", "ые", "ие",
        "ом", "ем", "ам", "ям", "им", "ым", "их", "ых", "ую", "юю", "ию", "ия", "ии", "ью", "ть", "ти", "а", "я", "о", "е", "ы", "и", "у", "ю", "ь", "й",
    ];

    static readonly string[] s_prefixes = ["пере", "при", "по", "со", "за", "от", "вы", "до", "на", "об", "с", "о", "у"];

    /// <summary>Слова, которых в календаре много: по ним одним событие не узнать.</summary>
    static readonly string[] s_common = ["встреч", "созвон", "звонок", "звонк", "урок", "занят", "прием", "запис", "поход", "визит", "событ", "мероприят", "напомин", "ден", "рожден", "поездк", "дел", "созван",
        "meeting", "call", "lesson", "class", "appointment", "visit", "event", "session", "birthday", "trip", "talk", "practice"];

    /// <summary>Как ещё называют то же самое. Здесь начала слов.</summary>
    static readonly string[][] s_synonyms = [["вылет", "рейс", "самолет", "перелет"], ["врач", "доктор"], ["стоматолог", "зуб", "дантист"], ["заказчик", "клиент"], ["планерк", "летучк", "пятиминутк"], ["оплат", "оплач"], ["инет", "интернет"], ["парикмах", "стрижк", "барбер"], ["кин", "фильм", "сеанс"], ["комп", "компьютер"], ["отпуск", "каникул"],
        ["созвон", "звонок", "звонк", "колл", "кол", "зум", "созван"], ["встреч", "митинг", "стрелк"], ["английск", "инглиш"]];

    /// <summary>Имена людей: полное и домашние, без окончаний.</summary>
    static readonly string[][] s_names =
    [
        ["анн", "ан", "анют", "анечк"], ["екатерин", "кат", "катюш", "катеньк"], ["александр", "саш", "шур", "сан", "сашеньк"], ["алекс", "алексе", "леш", "алеш", "лех"], ["дмитри", "дим", "мит", "димк"], ["мари", "маш", "машеньк", "марус"],
        ["елен", "лен", "леночк"], ["наталь", "натали", "наташ", "нат"], ["ольг", "ол", "оленьк"], ["татьян", "тан", "танюш"], ["ирин", "ир", "иришк"], ["светлан", "свет"], ["юли", "юл", "юлечк"], ["анастаси", "наст", "настен"], ["дарь", "даш"],
        ["ксени", "ксюш", "оксан"], ["виктори", "вик"], ["людмил", "люд", "люс"], ["галин", "гал"], ["надежд", "над"], ["любов", "люб"], ["софи", "софь", "сон"], ["полин", "пол"], ["евгени", "жен"], ["серге", "сереж", "серег"],
        ["владимир", "вов", "волод"], ["михаил", "миш"], ["никола", "кол"], ["иван", "ван"], ["павел", "павл", "паш"], ["петр", "пет"], ["константин", "кост"], ["максим", "макс"], ["антон", "тош"], ["роман", "ром"], ["васили", "вас"],
        ["григори", "гриш"], ["борис", "бор"], ["юри", "юр"], ["артем", "тем"], ["станислав", "стас"], ["вячеслав", "слав"], ["анатоли", "тол"], ["валери", "валер"], ["георги", "гош", "жор"], ["леонид", "лен"], ["федор", "фед"], ["маргарит", "рит"],
        ["валентин", "вал"], ["вероник", "ник"], ["елизавет", "лиз"], ["тимофе", "тим"], ["степан", "степ"], ["варвар", "вар"], ["алин", "алинк"], ["кирилл", "кирюш"], ["илья", "иль", "илюш"], ["егор", "егорк"],
    ];

    /// <summary>Слова названия, по которым его можно узнать, строчными буквами и через «е».</summary>
    public static string[] WordsOf(string title)
    {
        var text = new PhraseText(title);
        return [.. Enumerable.Range(0, text.Count).Where(i => !text.IsMark(i)).Select(i => text[i].Text).SelectMany(Expand).Where(word => word.Length > 1 && !IsSmall(word))];
    }

    /// <summary>«ДР» — это два слова сразу, а «о дне» и «ко дню» — просто «день».</summary>
    public static string[] Expand(string word) => word switch
    {
        "др" or "днюха" or "днюху" or "днюхи" or "днюхе" => ["день", "рождения"],
        "дня" or "дне" or "дню" or "днем" => ["день"],
        _ => [word],
    };

    /// <summary>Предлоги и союзы: названия по ним не различить.</summary>
    static bool IsSmall(string word) => IsSmallEnglish(word) || word is "на" or "во" or "со" or "ко" or "по" or "от" or "до" or "за" or "из" or "об" or "обо" or "про" or "для" or "под" or "при" or "или" or "не" or "ни" or "же" or "ли" or "бы" or "то";

    /// <summary>По одному «with» «cancel meeting with Bob» — не про «Meeting with Oleg».</summary>
    public static bool IsSmallEnglish(string word) => word is "an" or "the" or "with" or "to" or "for" or "and" or "or" or "at" or "in" or "on" or "of" or "by" or "from" or "about" or "my" or "our" or "your" or "his" or "her" or "their" or "is" or "are" or "it" or "its" or "this" or "that";

    /// <summary>Сколько значит это слово названия: одно «встреча» говорит о событии вдвое меньше, чем «заказчик».</summary>
    public static double WeightOf(string word) => IsCommon(word) || word.Length > 4 && (word.EndsWith("ть", StringComparison.Ordinal) || word.EndsWith("ти", StringComparison.Ordinal)) ? 0.5 : 1;

    public static bool IsCommon(string word) => Array.Exists(s_common, stem => word.StartsWith(stem, StringComparison.Ordinal) && word.Length <= stem.Length + 4);

    /// <summary>Насколько сказанное похоже на слово из названия: 1 — то же самое, 0 — совсем другое.</summary>
    /// <param name="isUnfinished">Слово, может быть, ещё набирают.</param>
    public static double Likeness(string said, string word, bool isUnfinished = false)
    {
        if (said == word) return 1;
        if (isUnfinished && said.Length >= 2 && word.StartsWith(said, StringComparison.Ordinal)) return 0.9;
        if (said.Length < 2 || !char.IsLetter(said[0]) || !char.IsLetter(word[0])) return 0;
        string a = StemOf(said), b = StemOf(word);
        if (a == b || Tighten(a) == Tighten(b)) return 1;
        if (IsSameName(said, word)) return 0.95;
        if (a.Length >= 4 && (a == said || a == "трен") && b.StartsWith(a, StringComparison.Ordinal)) return 0.85; // «стомат», «англ», «треня», но не «масло» и «Масленица»
        // «Интренет», «сзаказчиком». В коротких словах другая буква — уже другое слово: «полив» и «полис».
        if (Math.Min(a.Length, b.Length) >= (a.Length != b.Length || IsSwapped(a, b) ? 5 : 6) && PhraseWords.IsAlmost(a, b)) return 0.85;
        if (b.Length >= 3 && a.StartsWith(b, StringComparison.Ordinal) && a[b.Length..] is "ин" or "ч" or "н" or "очн" or "ск" or "в" or "ил" or "ал" or "ила" or "ала" || b.Length >= 5 && a.StartsWith(b, StringComparison.Ordinal) && a[b.Length..] is "а" or "я" or "и") return 0.8; // «мамин день рождения», «сдача отчёта»
        if (Array.Exists(s_synonyms, group => IsOf(group, a) && IsOf(group, b))) return 0.8;
        string left = RootOf(a), right = RootOf(b); // «звонок» и «позвонить», «платёж» и «оплатить»
        return Math.Min(left.Length, right.Length) >= 4 && (left.StartsWith(right, StringComparison.Ordinal) || right.StartsWith(left, StringComparison.Ordinal)) ? Similar : 0;

        // Те же буквы, только две соседние перепутаны местами.
        static bool IsSwapped(string a, string b)
        {
            int at = a.AsSpan().CommonPrefixLength(b);
            return at + 1 < a.Length && a[at] == b[at + 1] && a[at + 1] == b[at];
        }

        static bool IsOf(string[] group, string stem) => Array.Exists(group, start => stem.StartsWith(start, StringComparison.Ordinal) && stem.Length <= start.Length + 4);
    }

    static string StemOf(string word)
    {
        if (word.Length > 3 && word[^1] == 's' && word[^2] is >= 'a' and <= 'z' and not ('s' or 'u' or 'i')) return word[..^1]; // «calls» и «call»
        foreach (string ending in s_endings)
            if (word.Length >= ending.Length + 3 && word.EndsWith(ending, StringComparison.Ordinal)) return word[..^ending.Length];
        return word;
    }

    /// <summary>Беглая гласная: «планёрок» и «планёрки».</summary>
    static string Tighten(string stem) => stem.Length > 4 && stem[^2] is 'о' or 'е' && stem[^1] is 'к' or 'ц' or 'н' or 'л' ? stem[..^2] + stem[^1] : stem;

    static string RootOf(string stem)
    {
        foreach (string prefix in s_prefixes)
            if (stem.Length >= prefix.Length + 4 && stem.StartsWith(prefix, StringComparison.Ordinal)) return stem[prefix.Length..];
        return stem;
    }

    static bool IsSameName(string said, string word)
    {
        static bool Is(string stem, string word) => word.StartsWith(stem, StringComparison.Ordinal) && word[stem.Length..] is "" or "а" or "я" or "ы" or "и" or "у" or "ю" or "е" or "ой" or "ей" or "ом" or "ем" or "ь" or "й" or "ин" or "ина" or "ины" or "ию" or "ия" or "ии" or "ией";
        return Array.Exists(s_names, name => Array.Exists(name, stem => Is(stem, said)) && Array.Exists(name, stem => Is(stem, word)));
    }
}
