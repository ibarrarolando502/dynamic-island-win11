using System.Globalization;
using System.Text;

namespace Island.Convert.Tables;

/// <summary>Пишет CSV так, чтобы Excel открыл его двойным щелчком: со знаком-разделителем, датами и дробями, принятыми на этом компьютере.</summary>
public static class CsvWriter
{
    public static void Write(IEnumerable<Cell[]> rows, Stream target, CultureInfo culture)
    {
        string separator = culture.TextInfo.ListSeparator is { Length: 1 } own && own != culture.NumberFormat.NumberDecimalSeparator ? own : culture.NumberFormat.NumberDecimalSeparator == "," ? ";" : ",";
        using var writer = new StreamWriter(target, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), 1 << 16, leaveOpen: true) { NewLine = "\r\n" };
        int width = 0, gap = 0;
        foreach (var row in rows)
        {
            if (row.Length == 0)
            {
                gap++; // пустые строки в конце листа не нужны
                continue;
            }
            width = Math.Max(width, row.Length);
            for (; gap > 0; gap--) writer.WriteLine(new string(separator[0], Math.Max(0, width - 1)));
            for (int column = 0; column < Math.Max(row.Length, width); column++)
            {
                if (column > 0) writer.Write(separator);
                if (column < row.Length) writer.Write(Quote(Show(row[column], culture), separator[0]));
            }
            writer.WriteLine();
        }
    }

    static string Quote(string text, char separator) =>
        text.AsSpan().IndexOfAny(separator, '"', '\n') < 0 && !text.Contains('\r') ? text : $"\"{text.Replace("\"", "\"\"")}\"";

    /// <summary>Как значение выглядит в самой таблице.</summary>
    public static string Show(Cell cell, CultureInfo culture) => cell.Kind switch
    {
        CellKind.Text => cell.Text,
        CellKind.Number => Plain(cell.Number, culture),
        CellKind.Percent => Plain(cell.Number * 100, culture) + "%",
        CellKind.Date => FromSerial(cell.Number).ToString("d", culture),
        CellKind.DateTime => FromSerial(cell.Number) is var time && time.Second != 0 ? time.ToString("d", culture) + time.ToString(" HH:mm:ss", CultureInfo.InvariantCulture) : time.ToString("d", culture) + time.ToString(" HH:mm", CultureInfo.InvariantCulture),
        CellKind.Time => FromSerial(cell.Number) is var clock && clock.Second != 0 ? clock.ToString("HH:mm:ss", CultureInfo.InvariantCulture) : clock.ToString("HH:mm", CultureInfo.InvariantCulture),
        _ => "",
    };

    /// <summary>Пятнадцать знаков, как в Excel: иначе 0,1 + 0,2 стало бы 0,30000000000000004.</summary>
    static string Plain(double value, CultureInfo culture)
    {
        string text = value.ToString("G15", CultureInfo.InvariantCulture);
        if (text.Contains('E') && Math.Abs(value) is >= 1e-15 and < 1e28) text = ((decimal)value).ToString(CultureInfo.InvariantCulture);
        return text.Replace(".", culture.NumberFormat.NumberDecimalSeparator);
    }

    /// <summary>Excel считает дни от 1 января 1900-го и верит, что тот год был високосным.</summary>
    public static DateTime FromSerial(double serial)
    {
        serial = Math.Clamp(serial < 60 ? serial + 1 : serial, 0, 2958465.99999);
        return new DateTime(1899, 12, 30).AddTicks((long)Math.Round(serial * 86400) * TimeSpan.TicksPerSecond);
    }

    public static double ToSerial(DateTime time)
    {
        double serial = (time - new DateTime(1899, 12, 30)).TotalDays;
        return serial < 61 ? serial - 1 : serial;
    }
}
