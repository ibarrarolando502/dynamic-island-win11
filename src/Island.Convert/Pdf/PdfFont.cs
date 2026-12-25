using System.Globalization;
using System.Text;

namespace Island.Convert.Pdf;

/// <summary>Переводит коды знаков в буквы и знает их ширину. Сами очертания не нужны.</summary>
sealed class PdfFont
{
    /// <summary>Имена знаков, которых в обычной латинице нет, и сами знаки.</summary>
    const string Names = "space  |exclam !|quotedbl \"|numbersign #|dollar $|percent %|ampersand &|quotesingle '|parenleft (|parenright )|asterisk *|plus +|comma ,|hyphen -|period .|slash /|colon :|semicolon ;|less <|equal =|greater >|question ?|at @|bracketleft [|backslash \\|bracketright ]|asciicircum ^|underscore _|grave `|braceleft {|braceright }|asciitilde ~|"
        + "zero 0|one 1|two 2|three 3|four 4|five 5|six 6|seven 7|eight 8|nine 9|quoteright ’|quoteleft ‘|quotedblleft “|quotedblright ”|quotesinglbase ‚|quotedblbase „|guillemotleft «|guillemotright »|guilsinglleft ‹|guilsinglright ›|endash –|emdash —|bullet •|ellipsis …|dagger †|daggerdbl ‡|perthousand ‰|Euro €|trademark ™|copyright ©|registered ®|degree °|section §|paragraph ¶|periodcentered ·|"
        + "exclamdown ¡|questiondown ¿|cent ¢|sterling £|currency ¤|yen ¥|brokenbar ¦|dieresis ¨|ordfeminine ª|ordmasculine º|logicalnot ¬|macron ¯|plusminus ±|twosuperior ²|threesuperior ³|onesuperior ¹|acute ´|mu µ|cedilla ¸|onequarter ¼|onehalf ½|threequarters ¾|multiply ×|divide ÷|minus −|florin ƒ|fraction ⁄|"
        + "Agrave À|Aacute Á|Acircumflex Â|Atilde Ã|Adieresis Ä|Aring Å|AE Æ|Ccedilla Ç|Egrave È|Eacute É|Ecircumflex Ê|Edieresis Ë|Igrave Ì|Iacute Í|Icircumflex Î|Idieresis Ï|Eth Ð|Ntilde Ñ|Ograve Ò|Oacute Ó|Ocircumflex Ô|Otilde Õ|Odieresis Ö|Oslash Ø|Ugrave Ù|Uacute Ú|Ucircumflex Û|Udieresis Ü|Yacute Ý|Thorn Þ|germandbls ß|"
        + "agrave à|aacute á|acircumflex â|atilde ã|adieresis ä|aring å|ae æ|ccedilla ç|egrave è|eacute é|ecircumflex ê|edieresis ë|igrave ì|iacute í|icircumflex î|idieresis ï|eth ð|ntilde ñ|ograve ò|oacute ó|ocircumflex ô|otilde õ|odieresis ö|oslash ø|ugrave ù|uacute ú|ucircumflex û|udieresis ü|yacute ý|thorn þ|ydieresis ÿ|"
        + "OE Œ|oe œ|Scaron Š|scaron š|Zcaron Ž|zcaron ž|Ydieresis Ÿ|dotlessi ı|Lslash Ł|lslash ł|circumflex ˆ|tilde ˜|breve ˘|dotaccent ˙|ring ˚|hungarumlaut ˝|ogonek ˛|caron ˇ|fi fi|fl fl|ff ff|ffi ffi|ffl ffl|f_i fi|f_l fl|f_f ff|nbspace  |sfthyphen -|afii61352 №|afii10023 Ё|afii10071 ё|afii00208 —|bar ||Abreve Ă|abreve ă|Aogonek Ą|aogonek ą|Cacute Ć|cacute ć|Ccaron Č|ccaron č|Dcaron Ď|dcaron ď|Ecaron Ě|ecaron ě|Eogonek Ę|eogonek ę|Gbreve Ğ|gbreve ğ|Idotaccent İ|Nacute Ń|nacute ń|Ncaron Ň|ncaron ň|Ohungarumlaut Ő|ohungarumlaut ő|Rcaron Ř|rcaron ř|Sacute Ś|sacute ś|Scedilla Ş|scedilla ş|Tcaron Ť|tcaron ť|Uhungarumlaut Ű|uhungarumlaut ű|Uring Ů|uring ů|Zacute Ź|zacute ź|Zdotaccent Ż|zdotaccent ż";

    static readonly Dictionary<string, string> s_names = Read();
    static readonly string s_windows = Decode(1252), s_mac = Decode(10000);

    readonly Dictionary<int, string> _unicode = [];
    readonly Dictionary<int, double> _widths = [];
    readonly string?[]? _encoding; // null у шрифтов, где код занимает два байта
    readonly double _usual;
    readonly bool _isWide;

    public PdfFont(PdfFile file, Dictionary<string, object?> info)
    {
        string name = file.Get<PdfName>(info, "BaseFont")?.Text ?? "";
        _isWide = file.Get<PdfName>(info, "Subtype")?.Text == "Type0";
        var inner = info;
        if (_isWide && file.Get(info.GetValueOrDefault("DescendantFonts")) is List<object?> { Count: > 0 } fonts) inner = file.Get(fonts[0]) as Dictionary<string, object?> ?? info;
        var look = file.Get<Dictionary<string, object?>>(inner, "FontDescriptor");
        int flags = look is null ? 0 : (int)file.Get<double>(look, "Flags");
        string plain = name.Contains('+') ? name[(name.IndexOf('+') + 1)..] : name;
        IsBold = Has(plain, "Bold", "Black", "Heavy", "Semibold", "SemiBold", "Demi") || (flags & 1 << 18) != 0 || look is not null && file.Get<double>(look, "FontWeight") >= 600;
        IsItalic = Has(plain, "Italic", "Oblique") || (flags & 1 << 6) != 0;
        Family = plain.Split('-', ',')[0];

        if (file.Get(info.GetValueOrDefault("ToUnicode")) is PdfStream map) ReadMap(file.Unpack(map));
        if (_isWide)
        {
            _usual = inner.ContainsKey("DW") ? file.Get<double>(inner, "DW") : 1000;
            ReadWideWidths(file, file.Get(inner.GetValueOrDefault("W")) as List<object?> ?? []);
        }
        else
        {
            _encoding = EncodingOf(file, info, (flags & 4) != 0);
            int first = (int)file.Get<double>(info, "FirstChar");
            if (file.Get(info.GetValueOrDefault("Widths")) is List<object?> widths)
                for (int i = 0; i < widths.Count; i++) _widths[first + i] = file.Get(widths[i]) as double? ?? 0;
            _usual = look is not null && file.Get<double>(look, "MissingWidth") is > 0 and var missing ? missing : _widths.Count > 0 ? 0 : 500;
        }
        if (file.Get<PdfName>(info, "Subtype")?.Text == "Type3" && file.Get(info.GetValueOrDefault("FontMatrix")) is List<object?> { Count: 6 } matrix) Unit = file.Get(matrix[0]) as double? ?? 0.001;
    }

    public bool IsBold { get; }
    public bool IsItalic { get; }
    public string Family { get; }
    /// <summary>Доля размера шрифта в единице ширины.</summary>
    public double Unit { get; } = 0.001;

    static bool Has(string name, params ReadOnlySpan<string> parts)
    {
        foreach (string part in parts) if (name.Contains(part, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    /// <summary>Коды знаков в строке и что они значат; пустой текст — знак, который перевести не удалось.</summary>
    public IEnumerable<(int Code, string Text, double Width, bool IsSpace)> Read(byte[] text)
    {
        if (!_isWide)
        {
            foreach (byte code in text) yield return (code, _unicode.GetValueOrDefault(code) ?? _encoding![code] ?? "", _widths.GetValueOrDefault(code, _usual), code == 32);
            yield break;
        }
        for (int i = 0; i + 1 < text.Length; i += 2)
        {
            int code = text[i] << 8 | text[i + 1];
            yield return (code, _unicode.GetValueOrDefault(code) ?? "", _widths.GetValueOrDefault(code, _usual), false);
        }
    }

    // ---- Ширина ----

    void ReadWideWidths(PdfFile file, List<object?> list)
    {
        for (int i = 0; i < list.Count;)
        {
            if (file.Get(list[i++]) is not double first || i >= list.Count) break;
            var next = file.Get(list[i++]);
            if (next is List<object?> widths)
                for (int k = 0; k < widths.Count; k++) _widths[(int)first + k] = file.Get(widths[k]) as double? ?? 0;
            else if (next is double last && i < list.Count && file.Get(list[i++]) is double width)
                for (int code = (int)first; code <= Math.Min((int)last, 0xFFFF); code++) _widths[code] = width;
        }
    }

    // ---- Буквы ----

    /// <summary>Таблица «код — буква», которую кладут в файл, чтобы из него можно было копировать.</summary>
    void ReadMap(byte[] data)
    {
        var lexer = new PdfLexer(data);
        var before = new List<object?>();
        while (lexer.Read(out var value))
        {
            if (value is not PdfWord word)
            {
                before.Add(value);
                continue;
            }
            if (word.Text == "endbfchar")
                for (int i = 0; i + 1 < before.Count; i += 2) Add(before[i], before[i + 1], 0);
            else if (word.Text == "endbfrange")
                for (int i = 0; i + 2 < before.Count; i += 3)
                {
                    if (before[i] is not byte[] from || before[i + 1] is not byte[] to) continue;
                    int first = CodeOf(from), count = Math.Min(CodeOf(to) - first, 0xFFFF);
                    for (int k = 0; k <= count; k++)
                        if (before[i + 2] is List<object?> list) { if (k < list.Count) Add(first + k, list[k], 0); }
                        else Add(first + k, before[i + 2], k);
                }
            before.Clear();
        }

        static int CodeOf(object? code) => code switch { byte[] bytes => bytes.Aggregate(0, (sum, value) => sum << 8 | value), int number => number, _ => -1 };

        void Add(object? code, object? text, int shift)
        {
            if (text is not byte[] { Length: > 0 } bytes) return;
            string its = bytes.Length == 1 ? $"{(char)bytes[0]}" : Encoding.BigEndianUnicode.GetString(bytes);
            if (shift > 0 && its.Length > 0) its = its[..^1] + (char)(its[^1] + shift);
            its = its.Replace("\0", "");
            if (its.Length > 0 && its != "\uFFFD") _unicode[CodeOf(code)] = its;
        }
    }

    static string?[] EncodingOf(PdfFile file, Dictionary<string, object?> info, bool isSymbolic)
    {
        var its = file.Get(info.GetValueOrDefault("Encoding"));
        string? name = (its as PdfName)?.Text ?? (its is Dictionary<string, object?> own ? file.Get<PdfName>(own, "BaseEncoding")?.Text : null);
        string letters = name == "MacRomanEncoding" ? s_mac : s_windows;
        var table = new string?[256];
        for (int i = 32; i < 256; i++) table[i] = i == 127 || letters[i] == '\uFFFD' || isSymbolic && its is null && i >= 128 ? null : $"{letters[i]}";
        if (its is Dictionary<string, object?> changes && file.Get(changes.GetValueOrDefault("Differences")) is List<object?> list)
        {
            int code = 0;
            foreach (var item in list)
            {
                var value = file.Get(item);
                if (value is double number) code = (int)number;
                else if (value is PdfName glyph && code is >= 0 and < 256) table[code++] = LetterOf(glyph.Text);
            }
        }
        return table;
    }

    static string? LetterOf(string name)
    {
        if (s_names.TryGetValue(name, out string? known)) return known;
        if (name.Length == 1) return name;
        if (name.IndexOf('.') is > 0 and var dot) return LetterOf(name[..dot]); // «a.sc», «one.oldstyle»
        if (name.StartsWith("afii") && int.TryParse(name.AsSpan(4), out int afii))
            return afii switch { >= 10017 and <= 10022 => $"{(char)(0x410 + afii - 10017)}", >= 10024 and <= 10049 => $"{(char)(0x416 + afii - 10024)}", >= 10065 and <= 10070 => $"{(char)(0x430 + afii - 10065)}", >= 10072 and <= 10097 => $"{(char)(0x436 + afii - 10072)}", _ => null };
        string hex = name.StartsWith("uni") ? name[3..] : name.StartsWith('u') ? name[1..] : "";
        return hex.Length >= 4 && int.TryParse(hex.AsSpan(0, Math.Min(hex.Length, name.StartsWith("uni") ? 4 : 6)), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code) && code is > 31 and < 0x110000 and (< 0xD800 or > 0xDFFF) ? char.ConvertFromUtf32(code) : null;
    }

    static Dictionary<string, string> Read()
    {
        var names = new Dictionary<string, string>();
        foreach (string pair in Names.Split('|'))
            if (pair.IndexOf(' ') is > 0 and var space && space + 1 < pair.Length) names[pair[..space]] = pair[(space + 1)..];
        names["space"] = names["nbspace"] = " ";
        names["bar"] = "|";
        return names;
    }

    static string Decode(int codePage)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(codePage).GetString([.. Enumerable.Range(0, 256).Select(code => (byte)code)]);
    }
}
