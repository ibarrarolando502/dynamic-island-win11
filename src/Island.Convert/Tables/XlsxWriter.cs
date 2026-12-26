using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Island.Convert.Tables;

/// <summary>Пишет таблицу Excel с одним листом. Числа и даты остаются числами и датами, ширина столбцов — по содержимому.</summary>
public static class XlsxWriter
{
    const string Head = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""";
    const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main", Relations = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    /// <summary>Больше строк и столбцов Excel не открывает.</summary>
    const int MaxRows = 1_048_576, MaxColumns = 16_384, MaxText = 32_767;

    /// <param name="cancel">Проверяется на каждой тысяче строк.</param>
    public static void Write(IEnumerable<Cell[]> rows, string sheet, Stream target, CultureInfo culture, CancellationToken cancel)
    {
        using var zip = new ZipArchive(target, ZipArchiveMode.Create, leaveOpen: true);
        Add("[Content_Types].xml", $"""{Head}<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/><Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/><Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/></Types>""");
        Add("_rels/.rels", $"""{Head}<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="{Relations}/officeDocument" Target="xl/workbook.xml"/></Relationships>""");
        Add("xl/workbook.xml", $"""{Head}<workbook xmlns="{Main}" xmlns:r="{Relations}"><sheets><sheet name="{Escape(SheetName(sheet))}" sheetId="1" r:id="rId1"/></sheets></workbook>""");
        Add("xl/_rels/workbook.xml.rels", $"""{Head}<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="{Relations}/worksheet" Target="worksheets/sheet1.xml"/><Relationship Id="rId2" Type="{Relations}/styles" Target="styles.xml"/></Relationships>""");
        // Стили по порядку: обычный, дата, дата со временем, процент.
        Add("xl/styles.xml", $"""{Head}<styleSheet xmlns="{Main}"><fonts count="1"><font><sz val="11"/><name val="Calibri"/><family val="2"/></font></fonts><fills count="2"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill></fills><borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs><cellXfs count="4"><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="14" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="22" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="10" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/></cellXfs><cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles></styleSheet>""");

        using var writer = new StreamWriter(zip.CreateEntry("xl/worksheets/sheet1.xml").Open(), new UTF8Encoding(false), 1 << 16);
        writer.Write($"""{Head}<worksheet xmlns="{Main}">""");
        using var source = rows.GetEnumerator();
        // Ширина столбцов стоит в файле раньше самих строк, поэтому её подсказывают первые из них.
        var first = new List<Cell[]>();
        while (first.Count < 1000 && source.MoveNext()) first.Add(source.Current);
        WriteColumns(writer, first, culture);
        writer.Write("<sheetData>");
        int number = 0;
        foreach (var row in first) WriteRow(writer, row, ++number);
        while (source.MoveNext())
        {
            if (number % 1000 == 0) cancel.ThrowIfCancellationRequested();
            if (number == MaxRows) throw new WorkException(L($"в файле больше {MaxRows:N0} строк, а в Excel больше не помещается", $"the file has more than {MaxRows:N0} rows, the most Excel can hold"));
            WriteRow(writer, source.Current, ++number);
        }
        writer.Write("</sheetData></worksheet>");

        void Add(string name, string text)
        {
            using var part = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
            part.Write(text);
        }
    }

    static void WriteColumns(StreamWriter writer, List<Cell[]> rows, CultureInfo culture)
    {
        int count = Math.Min(MaxColumns, rows.Select(row => row.Length).DefaultIfEmpty().Max());
        if (count == 0) return;
        writer.Write("<cols>");
        for (int column = 0; column < count; column++)
        {
            int longest = 0;
            foreach (var row in rows)
                if (column < row.Length) longest = Math.Max(longest, CsvWriter.Show(row[column], culture).Split('\n').Max(line => line.Length));
            writer.Write(string.Create(CultureInfo.InvariantCulture, $"""<col min="{column + 1}" max="{column + 1}" width="{Math.Clamp(longest * 1.1 + 2, 9, 60):0.##}" customWidth="1"/>"""));
        }
        writer.Write("</cols>");
    }

    static void WriteRow(StreamWriter writer, Cell[] row, int number)
    {
        writer.Write($"<row r=\"{number}\">");
        for (int column = 0; column < Math.Min(row.Length, MaxColumns); column++)
        {
            var cell = row[column];
            if (cell.Kind == CellKind.Empty) continue;
            string place = $"{ColumnName(column)}{number}";
            if (cell.Kind == CellKind.Text)
            {
                string text = cell.Text.Length > MaxText ? cell.Text[..MaxText] : cell.Text;
                writer.Write($"<c r=\"{place}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{Escape(text)}</t></is></c>");
            }
            else
            {
                int style = cell.Kind switch { CellKind.Date => 1, CellKind.DateTime or CellKind.Time => 2, CellKind.Percent => 3, _ => 0 };
                writer.Write(string.Create(CultureInfo.InvariantCulture, $"<c r=\"{place}\"{(style > 0 ? $" s=\"{style}\"" : "")}><v>{cell.Number:R}</v></c>"));
            }
        }
        writer.Write("</row>");
    }

    static string ColumnName(int column) => column < 26 ? $"{(char)('A' + column)}" : ColumnName(column / 26 - 1) + (char)('A' + column % 26);

    /// <summary>До 31 знака и без тех, что Excel запрещает.</summary>
    static string SheetName(string name)
    {
        string clean = string.Concat(name.Select(letter => @"[]:*?/\".Contains(letter) ? '_' : letter)).Trim('\'', ' ');
        return clean.Length == 0 ? L("Лист1", "Sheet1") : clean.Length > 31 ? clean[..31] : clean;
    }

    /// <summary>Знаки, которых в XML быть не может, пропадают: иначе Excel счёл бы испорченным весь файл.</summary>
    internal static string Escape(string text)
    {
        var clean = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char letter = text[i];
            if (letter is '&') clean.Append("&amp;");
            else if (letter is '<') clean.Append("&lt;");
            else if (letter is '>') clean.Append("&gt;");
            else if (letter is '"') clean.Append("&quot;");
            else if (char.IsHighSurrogate(letter) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) clean.Append(letter).Append(text[++i]);
            else if (letter is '\t' or '\n' || letter >= ' ' && !char.IsSurrogate(letter) && letter < '\uFFFE') clean.Append(letter);
        }
        return clean.ToString();
    }
}
