using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Island.Convert.Tables;

/// <summary>Читает CSV: сам находит разделитель и решает, что из написанного числа и даты, а что похоже на них лишь на вид.</summary>
public sealed partial class CsvReader
{
    readonly string _text;
    readonly int _start;
    readonly char _separator, _decimal;
    readonly CultureInfo _culture;

    public CsvReader(string text, CultureInfo culture)
    {
        (_text, _culture) = (text, culture);
        // Первой строкой «sep=;» разделитель объявляют самому Excel.
        if (text.StartsWith("sep=", StringComparison.OrdinalIgnoreCase) && text.Length > 4)
        {
            _separator = text[4];
            _start = text.IndexOf('\n') + 1;
        }
        else _separator = FindSeparator(text);
        _decimal = FindDecimal();
    }

    public char Separator => _separator;

    public IEnumerable<Cell[]> Rows()
    {
        foreach (var row in Lines()) yield return [.. row.Select(field => field.IsQuoted && !IsNumber(field.Text) ? Cell.Of(field.Text) : Guess(field.Text))];
    }

    /// <summary>Знак, который делит строки на одинаковое число частей; из равных — тот, что даёт больше столбцов.</summary>
    static char FindSeparator(string text)
    {
        var (best, bestScore) = (';', 0.0);
        foreach (char candidate in ";,\t|")
        {
            var counts = new Dictionary<int, int>();
            int count = 0, lines = 0;
            bool isQuoted = false, isEmpty = true;
            for (int i = 0; i <= text.Length && lines < 50; i++)
            {
                char letter = i < text.Length ? text[i] : '\n';
                if (letter == '"') isQuoted = !isQuoted;
                if (isQuoted && i < text.Length) continue;
                if (letter == candidate) count++;
                else if (letter == '\n')
                {
                    if (!isEmpty)
                    {
                        counts[count] = counts.GetValueOrDefault(count) + 1;
                        lines++;
                    }
                    (count, isEmpty) = (0, true);
                    continue;
                }
                if (letter > ' ') isEmpty = false;
            }
            var usual = counts.Where(pair => pair.Key > 0).OrderByDescending(pair => pair.Value * Math.Log2(1 + pair.Key)).FirstOrDefault();
            double score = lines == 0 ? 0 : (double)usual.Value / lines * Math.Log2(1 + usual.Key);
            if (score > bestScore) (best, bestScore) = (candidate, score);
        }
        return best;
    }

    /// <summary>В одних файлах дробь пишут с точкой, в других с запятой: решает большинство.</summary>
    char FindDecimal()
    {
        if (_separator == ',') return '.';
        int commas = 0, points = 0;
        foreach (var row in Lines().Take(200))
            foreach (var (field, _) in row)
            {
                if (WithComma().IsMatch(field)) commas++;
                if (WithPoint().IsMatch(field)) points++;
            }
        return commas == points ? _culture.NumberFormat.NumberDecimalSeparator[0] : commas > points ? ',' : '.';
    }

    IEnumerable<List<(string Text, bool IsQuoted)>> Lines()
    {
        var row = new List<(string, bool)>();
        var field = new StringBuilder();
        bool isQuoted = false, wasQuoted = false;
        for (int i = _start; i < _text.Length; i++)
        {
            char letter = _text[i];
            if (isQuoted)
            {
                if (letter != '"') field.Append(letter);
                else if (i + 1 < _text.Length && _text[i + 1] == '"') field.Append(_text[++i]);
                else isQuoted = false;
            }
            else if (letter == '"' && field.ToString().AsSpan().Trim().IsEmpty)
            {
                field.Clear();
                isQuoted = wasQuoted = true;
            }
            else if (letter == _separator) End();
            else if (letter is '\n' or '\r')
            {
                if (letter == '\r' && i + 1 < _text.Length && _text[i + 1] == '\n') i++;
                End();
                yield return row;
                row = [];
            }
            else field.Append(letter);
        }
        if (field.Length > 0 || row.Count > 0)
        {
            End();
            yield return row;
        }

        void End()
        {
            row.Add((wasQuoted ? field.ToString() : field.ToString().Trim(), wasQuoted));
            field.Clear();
            wasQuoted = false;
        }
    }

    bool IsNumber(string text) => Guess(text).Kind is CellKind.Number or CellKind.Percent;

    /// <summary>Номера телефонов, артикулы с нулём впереди и длинные номера карт числами не становятся: Excel испортил бы их.</summary>
    Cell Guess(string text)
    {
        if (text.Length == 0) return default;
        if (text.Length <= 24 && (char.IsAsciiDigit(text[0]) || text[0] is '-' or '−'))
        {
            var number = Number().Match(text);
            if (number.Success)
            {
                string whole = number.Groups["whole"].Value, digits = string.Concat(whole.Where(char.IsAsciiDigit)), fraction = number.Groups["fraction"].Value;
                char point = number.Groups["point"].Value is { Length: > 0 } sign ? sign[0] : _decimal;
                char group = whole.FirstOrDefault(letter => !char.IsAsciiDigit(letter));
                bool isPlain = digits.Length + fraction.Length <= 15 && (digits.Length == 1 || digits[0] != '0') && point == _decimal && group != _decimal;
                if (isPlain && double.TryParse($"{digits}.{(fraction.Length > 0 ? fraction : "0")}", CultureInfo.InvariantCulture, out double value))
                {
                    if (number.Groups["minus"].Success) value = -value;
                    return number.Groups["percent"].Success ? new(CellKind.Percent, "", value / 100) : new(CellKind.Number, "", value);
                }
            }
            if (Date().Match(text) is { Success: true } date && Read(date) is { } time)
                return new(date.Groups["hour"].Success ? CellKind.DateTime : CellKind.Date, "", CsvWriter.ToSerial(time));
        }
        return Cell.Of(text);
    }

    DateTime? Read(Match date)
    {
        int Part(string name) => date.Groups[name] is { Success: true } group ? int.Parse(group.Value, CultureInfo.InvariantCulture) : 0;
        int year = Part("year"), month = Part("month"), day = Part("day");
        // «03/04/2027» — в Америке это март. Решает компьютер, а если так не выходит, другой порядок.
        if (date.Groups["slash"].Success && _culture.DateTimeFormat.ShortDatePattern.TrimStart('\'').StartsWith('M')) (month, day) = (day, month);
        if (date.Groups["slash"].Success && month > 12) (month, day) = (day, month);
        if (year < 100) year += year < 50 ? 2000 : 1900;
        if (year is < 1900 or > 9999 || month is < 1 or > 12 || day < 1 || day > DateTime.DaysInMonth(year, month) || Part("hour") > 23 || Part("minute") > 59 || Part("second") > 59) return null;
        return new(year, month, day, Part("hour"), Part("minute"), Part("second"));
    }

    [GeneratedRegex(@"^\s*-?\d[\d\s]*,\d+\s*%?$")] private static partial Regex WithComma();
    [GeneratedRegex(@"^\s*-?\d[\d\s]*\.\d+\s*%?$")] private static partial Regex WithPoint();
    [GeneratedRegex(@"^(?<minus>[-−])?(?<whole>\d{1,3}(?:[\s,.']\d{3})+|\d+)(?:(?<point>[.,])(?<fraction>\d+))?\s*(?<percent>%)?$")] private static partial Regex Number();
    [GeneratedRegex(@"^(?:(?<year>\d{4})-(?<month>\d\d?)-(?<day>\d\d?)|(?<day>\d\d?)\.(?<month>\d\d?)\.(?<year>\d{4}|\d\d)|(?<day>\d\d?)(?<slash>/)(?<month>\d\d?)/(?<year>\d{4}))(?:[T ]+(?<hour>\d\d?):(?<minute>\d\d)(?::(?<second>\d\d))?(?:\.\d+)?Z?)?$")] private static partial Regex Date();
}
