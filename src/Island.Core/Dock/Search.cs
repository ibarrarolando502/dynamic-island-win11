using System.Text;

namespace Island.Core.Dock;

/// <summary>Что нашлось. Порядок — тот, в котором равные по силе встают друг за другом.</summary>
public enum FoundKind { App, Setting, Folder, Document, Picture, Music, Video, File, Web }

/// <summary>Разделы, по которым найденное отбирают.</summary>
public enum SearchSection { All, Apps, Settings, Documents, Folders, Pictures }

/// <param name="Launch">Чем это открывают; по нему же строка узнаётся. У сайта — сам вопрос.</param>
/// <param name="Path">Где файл лежит или файл самой программы; пусто, если неизвестно.</param>
/// <param name="Note">Что сказать под именем, если вид сам по себе ничего не объясняет: раздел параметров.</param>
/// <param name="At">Когда меняли файл или когда в последний раз открывали программу.</param>
/// <param name="CanElevate">Можно запустить от имени администратора.</param>
/// <param name="Glyph">Свой значок из шрифта Windows; пусто — обычный для этого вида.</param>
/// <param name="Category">Чья это программа. Решает это тот, кто её читает, см. <see cref="AppCategories"/>; у остального найденного ничего не значит.</param>
public sealed record Found(FoundKind Kind, string Name, string Launch, string Path = "", string Note = "", DateTime? At = null, long Size = 0, bool CanElevate = false, string Glyph = "", AppCategory Category = AppCategory.User)
{
    public bool IsIn(SearchSection section) => section switch
    {
        SearchSection.Apps => Kind == FoundKind.App,
        SearchSection.Settings => Kind == FoundKind.Setting,
        SearchSection.Documents => Kind is FoundKind.Document or FoundKind.File or FoundKind.Music or FoundKind.Video,
        SearchSection.Folders => Kind == FoundKind.Folder,
        SearchSection.Pictures => Kind == FoundKind.Picture,
        _ => true,
    };

    /// <summary>Лежит ли это на диске: тогда есть и папка, и путь. «Корзина» — тоже папка, но места у неё нет.</summary>
    public bool IsFile => Path.Length > 0 && Kind is not (FoundKind.App or FoundKind.Setting or FoundKind.Web);
}

/// <summary>
/// Набранное в строке поиска. Подходит то, в чём каждое набранное слово начинает какое-нибудь слово имени; хуже, если стоит в его середине или встречается только среди слов, которые с именем связаны.
/// </summary>
public sealed class SearchQuery
{
    /// <summary>Самое большое число очков: имя совпало целиком.</summary>
    public const int Best = 1000;
    const int WholeFile = 900, FirstWords = 900, StartOfName = 800, Whole = 760, Glued = 740, Prefix = 700, Initials = 640, WholeSound = 720, File = 620, StartOfSound = 480, Hidden = 420, Typo = 350, Inside = 300;
    /// <summary>Набранное не в той раскладке — догадка, и точному совпадению она уступает.</summary>
    const int Guess = 60;

    /// <summary>О том, что с этим сделать, в поиске не спрашивают: «поменять обои» — это «обои».</summary>
    static readonly HashSet<string> s_actions =
    [
        "как", "где", "не", "работает", "включить", "выключить", "включение", "отключить", "отключение", "поменять", "сменить", "изменить", "настроить", "подключить", "подключение", "добавить", "убавить", "прибавить", "увеличить", "уменьшить",
        "проверить", "сделать", "убрать", "открыть", "запустить", "найти", "показать", "скачать", "мой", "моя", "мои",
        "how", "to", "turn", "on", "off", "change", "set", "enable", "disable", "open", "start", "run", "show", "find", "the", "my", "download",
    ];

    /// <summary>Эти слова лишние, только если рядом есть другое: «дискорд апп» — это «дискорд», но «открыть браузер» — это «браузер».</summary>
    static readonly HashSet<string> s_kinds = ["настройка", "настройки", "приложение", "программа", "браузер", "десктоп", "апп", "игра", "app", "desktop", "browser", "game", "settings"];

    static string[] Shorten(string[] words)
    {
        string[] things = [.. words.Where(word => !s_actions.Contains(word))], names = [.. things.Where(word => !s_kinds.Contains(word))];
        return names.Length > 0 ? names : things;
    }

    readonly string[] _words, _swapped;
    readonly string _text, _swappedText, _file, _glued;

    public SearchQuery(string text) : this(text, isBare: false) { }

    SearchQuery(string text, bool isBare)
    {
        Text = text.Trim();
        _text = Flat(Text);
        _words = Split(_text);
        _glued = string.Concat(_words);
        _file = Path.GetExtension(Text).ToLowerInvariant() is ".exe" or ".msc" or ".cpl" ? Flat(Path.ChangeExtension(Text, null)) : _text; // «services.msc» — то же, что «services»
        if (!isBare && _words.Length > 1 && Shorten(_words) is { Length: > 0 } rest && rest.Length < _words.Length) Bare = new(string.Join(' ', rest), isBare: true);
        string swapped = Layouts.Swap(Text);
        // На месте «ж», «э» и «ю» в английской раскладке знаки препинания: слова с ними набрали как раз по-русски. Кроме точки перед расширением: «кузщкеюзва» — это «report.pdf».
        string bare = FoundKinds.Of(swapped) == FoundKind.File ? swapped : Path.ChangeExtension(swapped, null);
        _swappedText = Sounds.IsRussian(Text.ToLowerInvariant()) && bare.IndexOfAny(['[', ']', ';', '\'', ',', '.', '`', '{', '}', ':', '"', '<', '>', '~']) >= 0 ? _text : Flat(swapped);
        _swapped = Split(_swappedText);
    }

    /// <summary>Как набрали, без пробелов по краям.</summary>
    public string Text { get; }
    public bool IsEmpty => _words.Length == 0 && _swapped.Length == 0;
    /// <summary>То же без слов, которые ничего не называют; null, если таких нет.</summary>
    public SearchQuery? Bare { get; }
    public IReadOnlyList<string> Words => _words;
    /// <summary>Слова, какими они были бы в другой раскладке; пусто, если менять нечего.</summary>
    public IReadOnlyList<string> Swapped => _swappedText == _text ? [] : _swapped;

    /// <param name="name">Имя, которое видно.</param>
    /// <param name="hidden">Слова, которые с ним связаны, но в имени их нет.</param>
    /// <param name="file">Файл программы без расширения: «mspaint» находит Paint.</param>
    /// <returns>0, если не подходит; чем больше, тем лучше.</returns>
    public int Score(string name, string hidden = "", string file = "")
    {
        if (IsEmpty) return 0;
        string flat = Flat(name);
        string[] parts = Split(Spread(name));
        string[] others = hidden.Length > 0 ? Split(Flat(hidden)) : [];
        string exe = Flat(file);
        int own = Math.Max(Score(_words, _text, flat, parts, others, exe), exe.Length > 0 && exe == _file ? WholeFile : ScoreGlued(flat));
        return _swappedText == _text ? own : Math.Max(own, Score(_swapped, _swappedText, flat, parts, others, exe) - Guess);
    }

    /// <summary>Набрали слитно то, что пишется врозь: «nodejs» — Node.js, «gpuz» — GPU-Z.</summary>
    int ScoreGlued(string name)
    {
        const int least = 4;
        if (_glued.Length < least) return 0;
        string[] parts = Split(name);
        for (int i = 0; i < parts.Length - 1; i++) if (string.Concat(parts[i..]).StartsWith(_glued, StringComparison.Ordinal)) return Glued - Math.Min(50, name.Length / 2) - (i > 0 ? 50 : 0);
        return 0;
    }

    static int Score(string[] words, string text, string name, string[] parts, string[] others, string file)
    {
        if (words.Length == 0) return 0;
        if (name == text) return Best;
        if (file.Length > 0 && file == text) return WholeFile; // «cmd» — это командная строка, а не «Git CMD»
        int worst = int.MaxValue;
        foreach (string word in words)
        {
            int best = 0;
            foreach (string part in parts) best = Math.Max(best, part == word ? Whole : part.StartsWith(word, StringComparison.Ordinal) ? Prefix : IsInside(word, part) ? Inside : 0);
            if (best < File && file.Length > 0 && file.StartsWith(word, StringComparison.Ordinal)) best = File;
            if (best < Hidden) foreach (string other in others) if (other.StartsWith(word, StringComparison.Ordinal)) best = Hidden;
            worst = Math.Min(worst, best);
            if (worst == 0) break;
        }
        if (worst < Initials && words is [{ Length: > 1 and < 6 } letters] && Split(name) is var whole && whole.Length >= letters.Length && IsInitials(letters, whole)) worst = Initials;
        if (worst <= 0) return 0;
        if (worst >= Prefix && name.StartsWith(text, StringComparison.Ordinal)) worst = text.Length > 2 && name[text.Length] == ' ' ? FirstWords : StartOfName; // «minecraft» — это Minecraft Launcher, а не папка с тем же именем
        return Math.Max(1, worst - Math.Min(50, name.Length / 2)); // из равных короче — ближе к тому, что набрали
    }

    /// <summary>В середине слова короткое встречается случайно: «чат» есть в «печати», «мина» в «терминале».</summary>
    static bool IsInside(string word, string part) => word.Length > 4 ? part.Contains(word, StringComparison.Ordinal) : word.Length == 4 && part.EndsWith(word, StringComparison.Ordinal);

    /// <summary>Подходит ли имя на слух: «хром» — это Chrome, «стим» — Steam. Только для программ: среди тысяч файлов похожее по звучанию нашлось бы на всё.</summary>
    public int ScoreBySound(string name)
    {
        const int most = 5; // длиннее программ не зовут
        if (_words.Length is 0 or > most) return 0;
        string[] parts = Split(Spread(name, isPlain: _words.Length == 1)); // «мси афтербернер» — тут сокращение названо не зря
        int worst = int.MaxValue;
        foreach (string word in _words)
        {
            int best = 0;
            foreach (string part in parts) best = Math.Max(best, part.StartsWith(word, StringComparison.Ordinal) ? WholeSound : Sounds.Compare(word, part) switch { Likeness.Whole => WholeSound, Likeness.Start => StartOfSound, _ => 0 });
            worst = Math.Min(worst, best);
            if (worst == 0) return 0;
        }
        return worst - Math.Min(50, name.Length / 2);
    }

    /// <summary>Подходит ли имя с одной опечаткой в слове: лишняя, пропущенная или не та буква. Спрашивают об этом, только если больше ничего не нашлось.</summary>
    public int ScoreByTypo(string name)
    {
        const int most = 4, least = 5; // в коротком слове одна буква меняет всё
        if (_words.Length is 0 or > most || !_words.Any(word => word.Length >= least)) return 0;
        string[] parts = Split(Spread(name));
        return _words.All(word => parts.Any(part => part.StartsWith(word, StringComparison.Ordinal) || word.Length >= least && IsTypo(word, part))) ? Typo - Math.Min(50, name.Length / 2) : 0;
    }

    /// <summary>Отличается ли набранное от начала слова одной буквой. Конец слова ещё могли не набрать, но немного: иначе похожим оказалось бы слишком многое.</summary>
    static bool IsTypo(string word, string part)
    {
        const int complete = 5; // «логин» — не «логитек»
        if (part.Length > word.Length + (word.Length > complete ? 2 : 1)) return false;
        int same = 0;
        while (same < word.Length && same < part.Length && word[same] == part[same]) same++;
        if (same == word.Length || same == part.Length) return word.Length - part.Length <= 1;
        string rest = word[(same + 1)..], its = part[(same + 1)..];
        return its.StartsWith(rest, StringComparison.Ordinal) // не та буква
            || part[same..].StartsWith(rest, StringComparison.Ordinal) // лишняя
            || its.StartsWith(word[same..], StringComparison.Ordinal) // пропущенная
            || rest.Length > 0 && its.Length > 0 && word[same] == its[0] && rest[0] == part[same] && its[1..].StartsWith(rest[1..], StringComparison.Ordinal); // две местами
    }

    static bool IsInitials(string letters, string[] parts)
    {
        for (int i = 0; i < letters.Length; i++) if (parts[i][0] != letters[i]) return false;
        return true;
    }

    /// <summary>Строчными, «ё» как «е», всё, кроме букв и цифр, — пробелы.</summary>
    static string Flat(string text)
    {
        var flat = new StringBuilder(text.Length);
        foreach (char letter in text)
        {
            char its = char.ToLowerInvariant(letter);
            its = its == 'ё' ? 'е' : char.IsLetterOrDigit(its) || its is '+' or '#' ? its : ' '; // C++ и C# — это не C
            if (its != ' ' || flat.Length > 0 && flat[^1] != ' ') flat.Append(its);
        }
        return flat.ToString().TrimEnd();
    }

    /// <summary>«PowerShell» — это и «power», и «shell», но и целиком «powershell» тоже.</summary>
    /// <param name="isPlain">Без сокращений: «MSI» и «VS» не произносят как слова.</param>
    static string Spread(string name, bool isPlain = false)
    {
        if (isPlain && string.Join(' ', name.Split([' ', '-', '.', '_', '(', ')'], StringSplitOptions.RemoveEmptyEntries).Where(word => word.Length > 3 || word.Length == 3 && !word.All(char.IsUpper))) is { Length: > 0 } plain) name = plain; // а «MAX» — это всё имя
        var spread = new StringBuilder(Flat(name)).Append(' ');
        for (int i = 0; i < name.Length; i++)
        {
            if (i > 0 && (char.IsUpper(name[i]) && char.IsLower(name[i - 1]) || char.IsDigit(name[i]) != char.IsDigit(name[i - 1]) && char.IsLetterOrDigit(name[i - 1]))) spread.Append(' ');
            spread.Append(name[i]);
        }
        return Flat(spread.ToString());
    }

    static string[] Split(string flat) => flat.Split(' ', StringSplitOptions.RemoveEmptyEntries);
}

/// <summary>Две раскладки, русская и английская: то же нажатие в каждой даёт свою букву.</summary>
public static class Layouts
{
    const string English = "`qwertyuiop[]asdfghjkl;'zxcvbnm,.~QWERTYUIOP{}ASDFGHJKL:\"ZXCVBNM<>", Russian = "ёйцукенгшщзхъфывапролджэячсмитьбюЁЙЦУКЕНГШЩЗХЪФЫВАПРОЛДЖЭЯЧСМИТЬБЮ";

    /// <summary>«зфште» — «paint», а «gfytkm» — «панель». Язык набранного решает большинство букв: знаки препинания есть в обеих раскладках.</summary>
    public static string Swap(string text)
    {
        int russian = text.Count(letter => letter is >= 'а' and <= 'я' or >= 'А' and <= 'Я' or 'ё' or 'Ё'), english = text.Count(char.IsAsciiLetter);
        if (russian == 0 && english == 0) return text;
        var (from, to) = russian >= english ? (Russian, English) : (English, Russian);
        return string.Concat(text.Select(letter => from.IndexOf(letter) is >= 0 and var at ? to[at] : letter));
    }
}

/// <summary>Собирает ответ из частей: программы и параметры находятся сразу, файлы чуть позже.</summary>
public static class SearchList
{
    /// <summary>Файлов рядом с программами показывают не больше стольких: остальные — в своих разделах.</summary>
    const int FewFiles = 6, FewSettings = 4;
    public const int Most = 40;

    /// <param name="scored">Найденное вместе с очками.</param>
    public static IReadOnlyList<Found> Arrange(IEnumerable<(Found Item, int Score)> scored, SearchSection section, DateTime now)
    {
        var all = scored.Where(its => its.Score > 0 && its.Item.IsIn(section)).Select(its => (its.Item, Score: its.Score + Fresh(its.Item, now)))
            .OrderByDescending(its => its.Score).ThenBy(its => its.Item.Kind).ThenBy(its => its.Item.Name.Length).ThenBy(its => its.Item.Name, StringComparer.OrdinalIgnoreCase).Select(its => its.Item).DistinctBy(its => its.Launch, StringComparer.OrdinalIgnoreCase);
        if (section != SearchSection.All) return [.. all.Take(Most)];
        int files = 0, settings = 0;
        return [.. all.Where(its => its.Kind == FoundKind.Setting ? settings++ < FewSettings : !its.IsFile || files++ < FewFiles).Take(Most)];
    }

    /// <summary>То, с чем работали недавно, ищут чаще. Но хорошему совпадению имени это не помеха.</summary>
    static int Fresh(Found item, DateTime now) => item.At is not { } at ? 0 : (now - at).TotalDays switch { < 1 => 60, < 7 => 45, < 30 => 25, < 180 => 10, _ => 0 };
}

/// <summary>Одна строка на каждое: вид, имя, чем открывать, где лежит, пояснение, когда открывали, можно ли от имени администратора и свой значок. Так это помнится в реестре и в файле.</summary>
public static class FoundLine
{
    const char Gap = '\t';

    /// <summary>Категории здесь нет: прежним выпускам строка с ней показалась бы испорченной, а человек, попробовав новый, к ним возвращается. Называют её заново, когда строку читают.</summary>
    public static string Write(Found its) => string.Join(Gap, its.Kind, Clean(its.Name), Clean(its.Launch), Clean(its.Path), Clean(its.Note), its.At?.Ticks ?? 0, its.CanElevate ? 1 : 0, Clean(its.Glyph));

    static string Clean(string text) => text.Replace(Gap, ' ').ReplaceLineEndings(" ");

    /// <returns>null, если строка испорчена.</returns>
    public static Found? Read(string line) =>
        line.Split(Gap) is [var kind, { Length: > 0 } name, { Length: > 0 } launch, var path, var note, var at, "0" or "1", var glyph] parts && Enum.TryParse(kind, out FoundKind its) && $"{its}" == kind && long.TryParse(at, out long ticks) && ticks >= 0 && ticks < DateTime.MaxValue.Ticks
            ? new(its, name, launch, path, note, ticks == 0 ? null : new(ticks), CanElevate: parts[6] == "1", Glyph: glyph, Category: its == FoundKind.App ? AppCategories.Of(launch, path) : default) : null;
}

/// <summary>То, что открывали из поиска. Вместе с программами, которые недавно закрыли, это и есть список, который поиск показывает сразу: запущенных в нём ради заполнения нет, они и так на панели.</summary>
/// <param name="lines">То, что вернул в прошлый раз <see cref="Lines"/>.</param>
public sealed class SearchHistory(IEnumerable<string> lines)
{
    const int Most = 30, Shown = 11;

    readonly List<Found> _items = [.. lines.Select(FoundLine.Read).OfType<Found>().Where(its => its.At is not null).Take(Most)];

    public string[] Lines => [.. _items.Select(FoundLine.Write)];

    public void Add(Found item, DateTime now)
    {
        item = Merge([item, .. _items.Where(its => IsSame(its, item))]);
        Remove(item);
        _items.Insert(0, item with { At = now, Size = 0, Note = item.Kind == FoundKind.App ? "" : item.Note });
        if (_items.Count > Most) _items.RemoveAt(Most);
    }

    public void Remove(Found item) => _items.RemoveAll(its => IsSame(its, item));
    public void Clear() => _items.Clear();

    public bool IsEmpty => _items.Count == 0;
    public IReadOnlyList<Found> Items => _items;
    public bool Has(Found item) => _items.Exists(its => IsSame(its, item));

    /// <summary>Всё недавнее, новое первым.</summary>
    /// <param name="used">Программы, которые закрыли, см. <see cref="UsedPrograms.Closed"/>.</param>
    public IReadOnlyList<Found> With(IEnumerable<Found> used) => [.. _items.Concat(used).GroupBy(KeyOf, StringComparer.OrdinalIgnoreCase).Select(Merge).OrderByDescending(its => its.At).Take(Shown)];

    /// <summary>Одно и то же, записанное дважды. Верно последнее: программу могли поставить заново, и прежний её адрес уже никуда не ведёт. Но с панели о ней знают только имя и ярлык, поэтому остальное берётся из прежнего.</summary>
    static Found Merge(IEnumerable<Found> same)
    {
        Found[] all = [.. same];
        var last = all.MaxBy(its => its.At ?? DateTime.MaxValue)!; // без времени — то, что открывают прямо сейчас
        return last with { Path = last.Path.Length > 0 ? last.Path : all.Max(its => its.Path)!, CanElevate = all.Any(its => its.CanElevate) };
    }

    static bool IsSame(Found one, Found other) => KeyOf(one).Equals(KeyOf(other), StringComparison.OrdinalIgnoreCase);

    /// <summary>По чему видно, что это одно и то же. Программу поиск открывает из меню «Пуск», а панель — ярлыком, и узнаётся она по имени.</summary>
    static string KeyOf(Found its) => its.Kind == FoundKind.App ? its.Name : its.Launch;
}
