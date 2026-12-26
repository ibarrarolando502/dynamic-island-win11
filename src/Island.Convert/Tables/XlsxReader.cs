using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace Island.Convert.Tables;

/// <summary>Читает листы Excel: значения, а не формулы, и только те листы, которые видны.</summary>
public sealed class XlsxReader : IDisposable
{
    const string Relations = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    static readonly XmlReaderSettings s_settings = new() { DtdProcessing = DtdProcessing.Prohibit, IgnoreComments = true, IgnoreProcessingInstructions = true };

    readonly ZipArchive _zip;
    readonly List<string> _strings = [];
    readonly List<CellKind> _styles = []; // вид значения по номеру стиля
    readonly List<(string Name, string Path)> _sheets = [];
    bool _isFrom1904; // так считают дни таблицы, начатые на старых «Маках»

    public XlsxReader(Stream stream)
    {
        try { _zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true); }
        catch (InvalidDataException e) { throw new WorkException(L("это не таблица Excel или она защищена паролем", "this is not an Excel table or it has a password"), e); } // с паролем внутри не ZIP
        if (_zip.GetEntry("xl/workbook.xml") is null) throw new WorkException(L("это не таблица Excel", "this is not an Excel table"));
        ReadStyles();
        ReadStrings();
        ReadBook();
    }

    public IEnumerable<Sheet> Sheets => _sheets.Select(sheet => new Sheet(sheet.Name, Rows(sheet.Path)));

    XmlReader? Open(string path) => _zip.GetEntry(path) is { } entry ? XmlReader.Create(entry.Open(), s_settings) : null;

    void ReadBook()
    {
        var targets = new Dictionary<string, string>();
        using (var xml = Open("xl/_rels/workbook.xml.rels"))
            while (xml?.Read() == true)
                if (xml is { NodeType: XmlNodeType.Element, LocalName: "Relationship" } && xml.GetAttribute("Type")?.EndsWith("/worksheet") == true)
                    targets[xml.GetAttribute("Id")!] = xml.GetAttribute("Target") is ['/', .. var rooted] ? rooted : "xl/" + xml.GetAttribute("Target");
        using var book = Open("xl/workbook.xml")!;
        while (book.Read())
        {
            if (book.NodeType != XmlNodeType.Element) continue;
            if (book.LocalName == "workbookPr") _isFrom1904 = book.GetAttribute("date1904") is "1" or "true";
            else if (book.LocalName == "sheet" && book.GetAttribute("state") is null or "visible" && book.GetAttribute("id", Relations) is { } id && targets.TryGetValue(id, out string? path))
                _sheets.Add((book.GetAttribute("name") ?? "", path));
        }
    }

    void ReadStrings()
    {
        using var xml = Open("xl/sharedStrings.xml");
        if (xml is null) return;
        while (xml.Read())
            if (xml is { NodeType: XmlNodeType.Element, LocalName: "si" }) _strings.Add(ReadRich(xml));
    }

    /// <summary>Текст может быть разбит на куски с разным оформлением, а рядом с японским лежит ещё и его произношение.</summary>
    static string ReadRich(XmlReader xml)
    {
        if (xml.IsEmptyElement) return "";
        int depth = xml.Depth;
        var text = new StringBuilder();
        while (xml.Read() && xml.Depth > depth)
        {
            if (xml.NodeType != XmlNodeType.Element) continue;
            if (xml.LocalName == "rPh") xml.Skip();
            if (xml is { NodeType: XmlNodeType.Element, LocalName: "t", IsEmptyElement: false })
            {
                xml.Read();
                if (xml.NodeType is XmlNodeType.Text or XmlNodeType.SignificantWhitespace or XmlNodeType.Whitespace or XmlNodeType.CDATA) text.Append(xml.Value);
            }
        }
        return text.ToString().Replace("_x000D_", "").Replace("\r\n", "\n");
    }

    void ReadStyles()
    {
        using var xml = Open("xl/styles.xml");
        var formats = new Dictionary<int, string>();
        bool isInside = false; // cellXfs: рядом лежат такие же записи для именованных стилей
        while (xml?.Read() == true)
        {
            if (xml.LocalName == "cellXfs") isInside = xml.NodeType == XmlNodeType.Element && !xml.IsEmptyElement;
            else if (xml.NodeType != XmlNodeType.Element) continue;
            else if (xml.LocalName == "numFmt" && int.TryParse(xml.GetAttribute("numFmtId"), out int id)) formats[id] = xml.GetAttribute("formatCode") ?? "";
            else if (isInside && xml.LocalName == "xf") _styles.Add(int.TryParse(xml.GetAttribute("numFmtId"), out int format) ? KindOf(format, formats.GetValueOrDefault(format)) : CellKind.Number);
        }
    }

    /// <summary>Дата в Excel — обычное число, и выдаёт её только формат ячейки.</summary>
    static CellKind KindOf(int id, string? code) => code is null
        ? id switch { 9 or 10 => CellKind.Percent, 14 or 15 or 16 or 17 or (>= 27 and <= 31) or 36 or (>= 50 and <= 58) => CellKind.Date, 18 or 19 or 20 or 21 or (>= 32 and <= 35) or (>= 45 and <= 47) => CellKind.Time, 22 => CellKind.DateTime, _ => CellKind.Number }
        : KindOf(code);

    static CellKind KindOf(string code)
    {
        bool hasDay = false, hasHour = false, hasPercent = false, isQuoted = false;
        for (int i = 0; i < code.Length && code[i] != ';'; i++) // дальше — формат отрицательных чисел
        {
            char letter = char.ToLowerInvariant(code[i]);
            if (letter == '"') isQuoted = !isQuoted;
            else if (isQuoted) continue;
            else if (letter is '\\' or '_' or '*') i++;
            else if (letter == '[')
            {
                int end = code.IndexOf(']', i);
                if (end < 0) break;
                if (code.AsSpan(i + 1, end - i - 1).ToString().ToLowerInvariant() is "h" or "hh" or "m" or "mm" or "s" or "ss") hasHour = true; // [h]:mm — длительность
                i = end;
            }
            else if (letter is 'd' or 'y') hasDay = true;
            else if (letter is 'h' or 's') hasHour = true;
            else if (letter == 'm' && !hasHour) hasDay |= !code[i..].Contains('s', StringComparison.OrdinalIgnoreCase) || hasDay;
            else if (letter == '%') hasPercent = true;
            else if (code.AsSpan(i).StartsWith("General", StringComparison.OrdinalIgnoreCase)) i += 6;
        }
        return hasDay ? hasHour ? CellKind.DateTime : CellKind.Date : hasHour ? CellKind.Time : hasPercent ? CellKind.Percent : CellKind.Number;
    }

    IEnumerable<Cell[]> Rows(string path)
    {
        using var xml = Open(path);
        if (xml is null) yield break;
        var row = new List<Cell>();
        int number = 0;
        while (xml.Read())
        {
            if (xml is not { NodeType: XmlNodeType.Element, LocalName: "row" }) continue;
            // Пустые строки файл пропускает, а в таблице они есть.
            int its = int.TryParse(xml.GetAttribute("r"), out int written) ? written : number + 1;
            for (number++; number < its; number++) yield return [];
            row.Clear();
            if (!xml.IsEmptyElement) ReadRow(xml, row);
            while (row.Count > 0 && row[^1].Kind == CellKind.Empty) row.RemoveAt(row.Count - 1);
            yield return [.. row];
        }
    }

    void ReadRow(XmlReader xml, List<Cell> row)
    {
        int depth = xml.Depth;
        while (xml.Read() && xml.Depth > depth)
        {
            if (xml is not { NodeType: XmlNodeType.Element, LocalName: "c" }) continue;
            int column = ColumnOf(xml.GetAttribute("r")) ?? row.Count;
            while (row.Count < column) row.Add(default);
            string type = xml.GetAttribute("t") ?? "n";
            int style = int.TryParse(xml.GetAttribute("s"), out int its) ? its : -1;
            string value = "";
            if (!xml.IsEmptyElement)
            {
                int cell = xml.Depth;
                while (xml.Read() && xml.Depth > cell)
                {
                    if (xml.NodeType != XmlNodeType.Element) continue;
                    if (xml.LocalName == "is") value = ReadRich(xml);
                    else if (xml.LocalName == "v" && !xml.IsEmptyElement && xml.Read() && xml.HasValue) value = xml.Value;
                }
            }
            row.Add(CellOf(type, value, style));
        }
    }

    Cell CellOf(string type, string value, int style)
    {
        if (value.Length == 0) return default;
        switch (type)
        {
            case "s": return int.TryParse(value, out int index) && index < _strings.Count ? Cell.Of(_strings[index]) : default;
            case "str" or "inlineStr" or "e": return Cell.Of(value);
            case "b": return Cell.Of(value == "1" ? L("ИСТИНА", "TRUE") : L("ЛОЖЬ", "FALSE"));
            case "d" when DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date): return new(date.TimeOfDay == default ? CellKind.Date : CellKind.DateTime, "", CsvWriter.ToSerial(date));
        }
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)) return Cell.Of(value);
        var kind = style >= 0 && style < _styles.Count ? _styles[style] : CellKind.Number;
        if (kind is CellKind.Date or CellKind.DateTime or CellKind.Time)
        {
            if (_isFrom1904) number += 1462;
            if (number is < 0 or >= 2958466) kind = CellKind.Number;
            else if (kind == CellKind.Date && number % 1 is > 1e-6 and < 1 - 1e-6) kind = number < 1 ? CellKind.Time : CellKind.Date;
        }
        return new(kind, "", number);
    }

    /// <summary>«BC12» → 54.</summary>
    static int? ColumnOf(string? reference)
    {
        int column = 0;
        foreach (char letter in reference ?? "")
        {
            if (!char.IsAsciiLetter(letter)) break;
            column = column * 26 + (char.ToUpperInvariant(letter) - 'A' + 1);
        }
        return column is > 0 and <= 16384 ? column - 1 : null;
    }

    public void Dispose() => _zip.Dispose();
}
