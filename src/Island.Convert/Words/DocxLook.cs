using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace Island.Convert.Words;

/// <summary>Имена в файлах Word сравниваются без пространств имён: у строгого варианта формата они другие.</summary>
static class XmlNames
{
    public static bool Is(this XElement element, string name) => element.Name.LocalName == name;
    public static XElement? Child(this XElement? element, string name) => element?.Elements().FirstOrDefault(child => child.Name.LocalName == name);
    public static IEnumerable<XElement> All(this XElement? element, string name) => element?.Elements().Where(child => child.Name.LocalName == name) ?? [];
    public static string? Get(this XElement? element, string name) => element?.Attributes().FirstOrDefault(attribute => attribute.Name.LocalName == name)?.Value;
    /// <summary>Значение вложенной записи: &lt;w:jc w:val="center"/&gt;.</summary>
    public static string? Value(this XElement? element, string name) => element.Child(name).Get("val");
    public static float? Number(this XElement? element, string name) => float.TryParse(element.Get(name), NumberStyles.Float, CultureInfo.InvariantCulture, out float value) ? value : null;

    /// <summary>Признак: сама запись означает «да», если в ней не сказано обратное.</summary>
    public static bool? Flag(this XElement? element, string name) => element.Child(name) is { } its ? its.Get("val") is not ("0" or "false" or "off" or "none") : null;
}

/// <summary>Как выглядят буквы.</summary>
sealed record RunLook
{
    public bool IsBold { get; init; }
    public bool IsItalic { get; init; }
    public bool IsUnderlined { get; init; }
    public bool IsStruck { get; init; }
    public bool IsCaps { get; init; }
    public bool IsSmallCaps { get; init; }
    public bool IsHidden { get; init; }
    public float Size { get; init; } = 10;
    public string Font { get; init; } = "Times New Roman";
    public string? Color { get; init; }
    public string? Back { get; init; }
    public string? Shift { get; init; }

    /// <param name="fonts">Шрифты темы: в документе бывает написано не имя, а «основной шрифт заголовков».</param>
    public RunLook With(XElement? its, Func<string, string?> fonts)
    {
        if (its is null) return this;
        var font = its.Child("rFonts");
        string? theme = font.Get("asciiTheme") ?? font.Get("hAnsiTheme");
        string? back = its.Child("shd").Get("fill"), mark = its.Value("highlight"), color = its.Value("color");
        return this with
        {
            IsBold = its.Flag("b") ?? IsBold,
            IsItalic = its.Flag("i") ?? IsItalic,
            IsUnderlined = its.Flag("u") ?? IsUnderlined,
            IsStruck = its.Flag("strike") ?? its.Flag("dstrike") ?? IsStruck,
            IsCaps = its.Flag("caps") ?? IsCaps,
            IsSmallCaps = its.Flag("smallCaps") ?? IsSmallCaps,
            IsHidden = its.Flag("vanish") ?? IsHidden,
            Size = its.Child("sz").Number("val") / 2 ?? Size,
            Font = (theme is null ? null : fonts(theme)) ?? font.Get("ascii") ?? font.Get("hAnsi") ?? Font,
            Color = color is null ? Color : color == "auto" ? null : color,
            Back = mark is not null ? mark == "none" ? null : HighlightOf(mark) : back is null ? Back : back == "auto" ? null : "#" + back,
            Shift = its.Value("vertAlign") is { } shift ? shift == "superscript" ? "super" : shift == "subscript" ? "sub" : null : Shift,
        };
    }

    static string HighlightOf(string name) => name switch
    {
        "yellow" => "#FFFF00", "green" => "#00FF00", "cyan" => "#00FFFF", "magenta" => "#FF00FF", "blue" => "#0000FF", "red" => "#FF0000", "darkBlue" => "#000080", "darkCyan" => "#008080",
        "darkGreen" => "#008000", "darkMagenta" => "#800080", "darkRed" => "#800000", "darkYellow" => "#808000", "darkGray" => "#808080", "lightGray" => "#C0C0C0", "black" => "#000000", _ => "#FFFFFF",
    };

    public string Css(RunLook parent)
    {
        var css = new StringBuilder();
        if (IsBold != parent.IsBold) css.Append(IsBold ? "font-weight:bold;" : "font-weight:normal;");
        if (IsItalic != parent.IsItalic) css.Append(IsItalic ? "font-style:italic;" : "font-style:normal;");
        if (IsUnderlined || IsStruck) css.Append("text-decoration:").Append(IsUnderlined ? "underline " : "").Append(IsStruck ? "line-through" : "").Append(';');
        if (IsCaps) css.Append("text-transform:uppercase;");
        if (IsSmallCaps) css.Append("font-variant:small-caps;");
        if (Size != parent.Size) css.Append(CultureInfo.InvariantCulture, $"font-size:{Size:0.##}pt;");
        if (Font != parent.Font) css.Append($"font-family:{Family};");
        if (Color != parent.Color) css.Append($"color:{(Color is null ? "#000" : "#" + Color)};");
        if (Back is not null) css.Append($"background:{Back};");
        if (Shift is not null) css.Append($"vertical-align:{Shift};font-size:65%;");
        return css.ToString();
    }

    public string Family => $"'{Font.Replace("'", "")}',{(IsSerif ? "serif" : IsMono ? "monospace" : "sans-serif")}";

    bool IsSerif => Font.Contains("Times") || Font.Contains("Cambria") || Font.Contains("Georgia") || Font.Contains("Garamond") || Font.Contains("Serif") || Font.Contains("Book");
    bool IsMono => Font.Contains("Courier") || Font.Contains("Consolas") || Font.Contains("Mono");

    /// <summary>Одинарный интервал в Word — это собственная высота строки шрифта, а в HTML — размер букв.</summary>
    public float NaturalLine => Font switch
    {
        "Times New Roman" or "Arial" or "Arial Narrow" or "Liberation Serif" or "Liberation Sans" => 1.149f, "Calibri" or "Calibri Light" or "Carlito" => 1.221f, "Cambria" => 1.172f, "Segoe UI" => 1.33f, "Verdana" => 1.215f,
        "Tahoma" => 1.207f, "Georgia" => 1.136f, "Courier New" => 1.133f, "Consolas" => 1.171f, "Aptos" or "Aptos Display" => 1.28f, _ => 1.2f,
    };
}

/// <summary>Как стоит абзац. Размеры в пунктах.</summary>
sealed record ParagraphLook
{
    public string? Align { get; init; }
    public float Left { get; init; }
    public float Right { get; init; }
    /// <summary>Отступ первой строки; отрицательный — выступ.</summary>
    public float First { get; init; }
    public float Before { get; init; }
    public float After { get; init; }
    public float Line { get; init; } = 240;
    public string LineRule { get; init; } = "auto";
    public bool BreaksPage { get; init; }
    public bool KeepsNext { get; init; }
    public bool IsContextual { get; init; }
    public string? Back { get; init; }
    public string? Borders { get; init; }
    public int? Number { get; init; }
    public int Level { get; init; }
    /// <summary>Табуляция к правому краю, как в оглавлении; значение — чем заполнить просвет.</summary>
    public string? RightTab { get; init; }

    public ParagraphLook With(XElement? its)
    {
        if (its is null) return this;
        XElement? indent = its.Child("ind"), spacing = its.Child("spacing"), number = its.Child("numPr"), borders = its.Child("pBdr");
        float? Twips(XElement? element, string name) => element.Number(name) / 20;
        string? back = its.Child("shd").Get("fill");
        return this with
        {
            Align = its.Value("jc") switch { null => Align, "center" => "center", "right" or "end" => "right", "both" or "distribute" => "justify", _ => null },
            Left = Twips(indent, "left") ?? Twips(indent, "start") ?? Left,
            Right = Twips(indent, "right") ?? Twips(indent, "end") ?? Right,
            First = -Twips(indent, "hanging") ?? Twips(indent, "firstLine") ?? First,
            Before = spacing.Get("beforeAutospacing") is "1" or "true" ? 14 : Twips(spacing, "before") ?? Before,
            After = spacing.Get("afterAutospacing") is "1" or "true" ? 14 : Twips(spacing, "after") ?? After,
            Line = spacing.Number("line") ?? Line,
            LineRule = spacing.Get("lineRule") ?? (spacing.Get("line") is null ? LineRule : "auto"),
            BreaksPage = its.Flag("pageBreakBefore") ?? BreaksPage,
            KeepsNext = its.Flag("keepNext") ?? KeepsNext,
            IsContextual = its.Flag("contextualSpacing") ?? IsContextual,
            Back = back is null ? Back : back == "auto" ? null : "#" + back,
            Borders = borders is null ? Borders : string.Concat(new[] { "top", "bottom", "left", "right" }.Select(side => BorderCss(borders.Child(side), side))),
            Number = number is null ? Number : (int?)number.Child("numId").Number("val") ?? Number,
            Level = (int?)number.Child("ilvl").Number("val") ?? Level,
            RightTab = its.Child("tabs").All("tab").LastOrDefault(tab => tab.Get("val") is "right" or "end") is { } tab ? tab.Get("leader") ?? "none" : RightTab,
        };
    }

    /// <summary>Рамка: толщина записана в восьмых долях пункта.</summary>
    public static string BorderCss(XElement? border, string side) => border.Get("val") switch
    {
        null => "",
        "nil" or "none" => $"border-{side}:none;",
        var kind => string.Create(CultureInfo.InvariantCulture, $"border-{side}:{Math.Max(0.5f, (border.Number("sz") ?? 4) / 8):0.##}pt {(kind is "double" ? "double" : kind is "dotted" ? "dotted" : kind.StartsWith("dash") || kind.StartsWith("dot") ? "dashed" : "solid")} {(border.Get("color") is { } color and not "auto" ? "#" + color : "#000")};"),
    };
}
