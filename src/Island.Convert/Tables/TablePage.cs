using System.Globalization;
using System.Text;
using Island.Convert.Tables;

namespace Island.Convert;

/// <summary>Страница с таблицей: её печатают в PDF.</summary>
public static class TablePage
{
    /// <summary>Столько строк браузер ещё раскладывает за разумное время и память.</summary>
    const int MaxRows = 20_000;

    public static string Make(string title, IEnumerable<Sheet> sheets, CultureInfo culture)
    {
        var body = new StringBuilder();
        int rows = 0, widest = 0;
        foreach (var sheet in sheets)
        {
            var part = new StringBuilder();
            int columns = 0, count = 0;
            foreach (var row in sheet.Rows)
            {
                if (++rows > MaxRows) throw new WorkException(L($"в таблице больше {MaxRows / 1000} тысяч строк, для печати это слишком много", $"the table has more than {MaxRows / 1000} thousand rows, too many to print"));
                count++;
                columns = Math.Max(columns, row.Length);
                part.Append("<tr>");
                foreach (var cell in row)
                    part.Append(cell.Kind is CellKind.Text or CellKind.Empty ? "<td>" : "<td class=n>").Append(XlsxWriter.Escape(CsvWriter.Show(cell, culture)).Replace("\n", "<br>")).Append("</td>");
                part.Append("</tr>\n");
            }
            if (count == 0) continue;
            widest = Math.Max(widest, columns);
            if (sheet.Name.Length > 0) body.Append("<h1>").Append(XlsxWriter.Escape(sheet.Name)).Append("</h1>");
            body.Append("<table>").Append(part).Append("</table>\n");
        }
        if (body.Length == 0) throw new WorkException(L("таблица пуста", "the table is empty"));
        // Широкой таблице — альбомный лист и буквы помельче.
        string size = widest > 14 ? "7pt" : widest > 8 ? "8pt" : "9.5pt";
        return $$"""
            <!DOCTYPE html><html><head><meta charset="utf-8"><title>{{XlsxWriter.Escape(title)}}</title><style>
            @page { size: A4 {{(widest > 6 ? "landscape" : "portrait")}}; margin: 12mm }
            body { font: {{size}}/1.35 "Segoe UI", sans-serif; margin: 0 }
            h1 { font-size: 14pt; margin: 0 0 6pt } table { border-collapse: collapse; margin-bottom: 14pt } h1:not(:first-child) { break-before: page }
            td { border: .5pt solid #bbb; padding: 2pt 5pt; vertical-align: top; overflow-wrap: anywhere } .n { text-align: right; white-space: nowrap } tr { break-inside: avoid }
            </style></head><body>
            {{body}}</body></html>
            """;
    }
}
