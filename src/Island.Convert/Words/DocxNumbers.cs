using System.Text;
using System.Xml.Linq;

namespace Island.Convert.Words;

/// <summary>Номера и маркеры списков: в самих абзацах их нет, только ссылка на список и уровень.</summary>
sealed class DocxNumbers
{
    readonly Dictionary<int, int> _abstractOf = [];
    readonly Dictionary<int, XElement> _abstracts = [], _lists = [];
    readonly Dictionary<int, int?[]> _counters = [];
    readonly HashSet<int> _started = [];

    /// <param name="listOfStyle">Номер списка, который задан стилем: описание списка может ссылаться на стиль.</param>
    public DocxNumbers(XElement? root, Func<string, int?> listOfStyle)
    {
        static int? Id(XElement element, string name) => (int?)element.Number(name);
        foreach (var its in root.All("abstractNum")) if (Id(its, "abstractNumId") is { } id) _abstracts[id] = its;
        foreach (var its in root.All("num"))
            if (Id(its, "numId") is { } id && (int?)its.Child("abstractNumId").Number("val") is { } its0) (_abstractOf[id], _lists[id]) = (its0, its);
        foreach (var (id, its) in _abstracts.ToArray())
            if (its.Value("numStyleLink") is { } style && listOfStyle(style) is { } list && _abstractOf.TryGetValue(list, out int real) && _abstracts.TryGetValue(real, out var target)) _abstracts[id] = target;
    }

    public XElement? LevelOf(int list, int level) =>
        _lists.GetValueOrDefault(list).All("lvlOverride").FirstOrDefault(its => its.Number("ilvl") == level).Child("lvl")
        ?? (_abstractOf.TryGetValue(list, out int id) && _abstracts.TryGetValue(id, out var its) ? its.All("lvl").FirstOrDefault(one => one.Number("ilvl") == level) : null);

    /// <summary>Номер следующего абзаца списка: «2.1.», «б)» или маркер.</summary>
    public string? Next(int list, int level)
    {
        if (LevelOf(list, level) is not { } its) return null;
        int id = _abstractOf[list];
        if (!_counters.TryGetValue(id, out var counters)) _counters[id] = counters = new int?[9];
        if (_started.Add(list))
            foreach (var change in _lists[list].All("lvlOverride"))
                if (change.Child("startOverride").Number("val") is { } from && change.Number("ilvl") is { } at and >= 0 and < 9) counters[(int)at] = (int)from - 1;
        counters[level] = (counters[level] ?? StartOf(its) - 1) + 1;
        for (int deeper = level + 1; deeper < 9; deeper++) counters[deeper] = null;

        string kind = its.Value("numFmt") ?? "decimal", text = its.Value("lvlText") ?? "";
        if (kind == "bullet") return Bullet(text);
        if (kind == "none") return "";
        var label = new StringBuilder();
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] != '%' || i + 1 == text.Length || !char.IsAsciiDigit(text[i + 1]))
            {
                label.Append(text[i]);
                continue;
            }
            int other = text[++i] - '1';
            if (other is < 0 or > 8) continue;
            var its0 = LevelOf(list, other);
            label.Append(Format(counters[other] ?? StartOf(its0), other == level ? kind : its0.Value("numFmt") ?? "decimal"));
        }
        return label.ToString();
    }

    static int StartOf(XElement? level) => (int?)level.Child("start").Number("val") ?? 1;

    /// <summary>Маркеры берут из шрифтов-картинок, а в обычном шрифте на этом месте пусто.</summary>
    static string Bullet(string text) => text.Length == 0 ? "•" : (int)text[0] switch
    {
        0xF0B7 or 0xF09F => "•", 0xF0A7 or 0xF06E or 0xF0A8 => "▪", 0xF0D8 => "➢", 0xF0FC => "✓", 0xF076 => "❖", 0xF02D or 0xF0BE => "–", 'o' => "◦", >= 0xE000 and <= 0xF8FF => "•", _ => text,
    };

    static string Format(int number, string kind) => kind switch
    {
        "lowerLetter" => Letters(number, "abcdefghijklmnopqrstuvwxyz"),
        "upperLetter" => Letters(number, "ABCDEFGHIJKLMNOPQRSTUVWXYZ"),
        "russianLower" => Letters(number, "абвгдежзиклмнопрстуфхцчшщэюя"),
        "russianUpper" => Letters(number, "АБВГДЕЖЗИКЛМНОПРСТУФХЦЧШЩЭЮЯ"),
        "lowerRoman" => Roman(number).ToLowerInvariant(),
        "upperRoman" => Roman(number),
        "decimalZero" => $"{number:00}",
        _ => $"{number}",
    };

    /// <summary>После «z» идёт «aa», потом «bb».</summary>
    static string Letters(int number, string alphabet) => number < 1 ? "" : new(alphabet[(number - 1) % alphabet.Length], Math.Min(20, (number - 1) / alphabet.Length + 1));

    static string Roman(int number)
    {
        var text = new StringBuilder();
        foreach (var (value, letters) in ((int, string)[])[(1000, "M"), (900, "CM"), (500, "D"), (400, "CD"), (100, "C"), (90, "XC"), (50, "L"), (40, "XL"), (10, "X"), (9, "IX"), (5, "V"), (4, "IV"), (1, "I")])
            for (; number >= value && text.Length < 40; number -= value) text.Append(letters);
        return text.ToString();
    }
}
