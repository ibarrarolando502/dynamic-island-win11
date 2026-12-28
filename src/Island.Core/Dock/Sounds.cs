namespace Island.Core.Dock;

/// <summary>
/// Как слово звучит. Программы называют и по-русски: «хром», «стим», «дискорд», — а пишутся они латиницей. Согласные в двух записях должны совпасть, а гласные — стоять на тех же местах и быть похожими: одного согласного скелета мало, по нему «стул» — это Steel, а «понт» — Paint.
/// </summary>
public static class Sounds
{
    /// <summary>Обычные слова, которые звучат как программы: искать их на слух незачем.</summary>
    static readonly HashSet<string> s_plain = ["копия", "копии", "чек", "код", "банк", "трек", "стиль", "храм", "клад", "термос", "персик", "заказ", "еда", "вес", "тема", "темы", "монета"];
    const string RussianVowels = "аеиоуыэюяй", EnglishVowels = "aeiouy";
    const string Letters = "бвгджзклмнпрстфхчшщbdfghjklmnpqrstvwz",
                 Heard = "бвгджсклмнпрстфххшшбдфгхжклмнпкрстввс";
    /// <summary>Чтений у «ch», «th» и «c» перед «e» по два: «хром» и «логитек», «тандерберд» и «гитхаб», «эксель» и «центр».</summary>
    static readonly (string Letters, string One, string Other)[] s_groups =
    [
        ("дж", "ж", "ж"), ("ц", "тс", "тс"), ("dge", "ж", "ж"), ("ght", "т", "т"), ("sch", "ш", "ш"), ("sh", "ш", "ш"), ("ch", "х", "к"), ("ph", "ф", "ф"), ("th", "т", "тх"), ("wh", "в", "в"), ("ck", "к", "к"), ("qu", "кв", "кв"), ("x", "кс", "кс"),
    ];

    /// <param name="Steps">Согласные звуки и гласные перед каждым.</param>
    /// <param name="Tail">Гласные в конце.</param>
    sealed record Spoken(List<(char Sound, string Vowels)> Steps, string Tail);

    public static bool IsRussian(string word) => word.Any(letter => letter is >= 'а' and <= 'я');
    public static bool IsEnglish(string word) => word.Any(char.IsAsciiLetterLower);

    /// <summary>Насколько похоже набранное на слово из имени. Оба строчными буквами, «ё» уже заменена на «е».</summary>
    public static Likeness Compare(string typed, string its)
    {
        bool isRussian = IsRussian(typed);
        if (s_plain.Contains(typed) || !(isRussian && !IsEnglish(typed) && IsEnglish(its) || !isRussian && IsEnglish(typed) && IsRussian(its))) return Likeness.None;
        var best = Likeness.None;
        foreach (var one in Read(typed)) foreach (var other in Read(its)) if (Compare(one, other, isRussian, typed.Length <= Short && its.Length <= Short) is var likeness && likeness > best) best = likeness;
        return best;
    }

    /// <summary>Двух звуков хватает только коротким словам: «зум», «гит», «эдж».</summary>
    const int Short = 5;

    static Likeness Compare(Spoken typed, Spoken its, bool isRussian, bool isShort)
    {
        int count = typed.Steps.Count, weight = count + (count > 0 && typed.Steps[0].Vowels.Length > 0 ? 1 : 0);
        if (weight < 2 || count > its.Steps.Count) return Likeness.None;
        bool isWhole = count == its.Steps.Count;
        for (int i = 0; i < count; i++)
        {
            var (one, other) = (typed.Steps[i], its.Steps[i]);
            bool isLast = isWhole && i == count - 1; // в конце слова звонкая звучит глухо: «дискорт»
            if (!(one.Sound == other.Sound || isLast && Dull(one.Sound) == Dull(other.Sound)) || !AreAlike(one.Vowels, other.Vowels, isRussian)) return Likeness.None;
        }
        if (isWhole && (AreAlike(typed.Tail, its.Tail, isRussian) || (isRussian ? its : typed).Tail == "e")) return weight > 2 || isShort ? Likeness.Whole : Likeness.None;
        // Слово набрано не до конца.
        return weight > 2 && (typed.Tail.Length == 0 || !isWhole && AreAlike(typed.Tail, its.Steps[count].Vowels, isRussian)) ? Likeness.Start : Likeness.None;
    }

    static char Dull(char sound) => sound switch { 'д' => 'т', 'г' => 'к', 'б' => 'п', 'в' => 'ф', 'ж' => 'ш', _ => sound };

    static bool AreAlike(string typed, string its, bool isRussian)
    {
        var (russian, english) = isRussian ? (typed, its) : (its, typed);
        if (english.Length == 0) return russian.Length == 0;
        return russian.Length == 0 ? english == "e" : russian.Any(HeardIn(english).Contains); // одинокая «e» бывает немой: Chrome, Firefox
    }

    /// <summary>Какими русскими гласными передают эти английские.</summary>
    static string HeardIn(string vowels) => vowels switch
    {
        "ee" or "ea" or "ie" => "иеэй", "oo" => "уюо", "ai" or "ay" or "ei" or "ey" => "еэай", "au" or "ou" => "аоу", "oi" or "oy" => "ойи",
        _ => string.Concat(vowels.Select(letter => letter switch { 'a' => "аэеоя", 'e' => "еэи", 'i' => "ийеаэ", 'o' => "оау", 'u' => "уюаое", _ => "ийеыа" })),
    };

    static IEnumerable<Spoken> Read(string word)
    {
        yield return Read(word, isOther: false);
        if (word.Contains("ch", StringComparison.Ordinal) || word.Contains("th", StringComparison.Ordinal) || word.Contains('c')) yield return Read(word, isOther: true);
    }

    static Spoken Read(string word, bool isOther)
    {
        List<(char, string)> steps = [];
        string vowels = "";
        char last = '\0';
        for (int i = 0; i < word.Length;)
        {
            char letter = word[i];
            if (RussianVowels.Contains(letter) || EnglishVowels.Contains(letter))
            {
                vowels += letter;
                last = '\0';
                i++;
                continue;
            }
            var (sound, length) = At(word, i, isOther);
            i += length;
            foreach (char its in sound)
            {
                if (its == last) continue; // «ff» — один звук
                steps.Add((last = its, vowels));
                vowels = "";
            }
        }
        return new(steps, vowels);
    }

    /// <summary>Звук в этом месте слова и сколько букв он занял. Мягкий и твёрдый знаки молчат, цифра звучит сама собой.</summary>
    static (string Sound, int Length) At(string word, int i, bool isOther)
    {
        foreach (var (letters, one, other) in s_groups) if (string.CompareOrdinal(word, i, letters, 0, letters.Length) == 0) return (isOther ? other : one, letters.Length);
        char letter = word[i];
        if (letter is 'ь' or 'ъ') return ("", 1);
        if (letter == 'c') return (i + 1 < word.Length && word[i + 1] is 'e' or 'i' or 'y' ? isOther ? "тс" : "с" : "к", 1);
        int at = Letters.IndexOf(letter);
        return (at < 0 ? $"{letter}" : $"{Heard[at]}", 1);
    }
}

public enum Likeness { None, Start, Whole }
