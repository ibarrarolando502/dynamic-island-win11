using System.Globalization;
using System.Text;

namespace Island.Convert.Pdf;

sealed record PdfName(string Text);
readonly record struct PdfRef(int Number, int Generation);
/// <summary>Слово вне значений: obj, endstream или команда рисования.</summary>
sealed record PdfWord(string Text);
/// <param name="Start">Где в файле начинаются данные.</param>
sealed record PdfStream(Dictionary<string, object?> Info, byte[] File, int Start, int Length, PdfRef Owner);

/// <summary>
/// Разбирает значения PDF: числа — double, строки — byte[], массивы — List, словари — Dictionary, остальное — записи выше.
/// Один и тот же и для файла, и для команд, которыми нарисована страница.
/// </summary>
sealed class PdfLexer(byte[] data, int position = 0, int end = int.MaxValue)
{
    static readonly object s_end = new(), s_close = new();
    readonly int _end = Math.Min(end, data.Length);

    public int Position { get; set; } = position;
    public bool IsOver => Position >= _end;

    static bool IsSpace(int value) => value is 0 or 9 or 10 or 12 or 13 or 32;
    static bool IsDelimiter(int value) => value is '(' or ')' or '<' or '>' or '[' or ']' or '{' or '}' or '/' or '%';

    public void SkipSpace()
    {
        while (Position < _end)
        {
            if (data[Position] == '%') while (Position < _end && data[Position] is not (10 or 13)) Position++;
            else if (IsSpace(data[Position])) Position++;
            else break;
        }
    }

    /// <returns>false, если данные кончились.</returns>
    public bool Read(out object? value)
    {
        value = Next(0);
        if (value == s_end) return false;
        if (value == s_close) value = new PdfWord("]");
        return true;
    }

    public object? Read() => Read(out var value) ? value : null;

    object? Next(int depth)
    {
        SkipSpace();
        if (Position >= _end) return s_end;
        if (depth > 100) throw new InvalidDataException("слишком глубоко");
        int first = data[Position];
        switch (first)
        {
            case '/': return ReadName();
            case '(': return ReadText();
            case '[':
                Position++;
                var list = new List<object?>();
                while (true)
                {
                    var item = Next(depth + 1);
                    if (item == s_end || item == s_close) return list;
                    if (item is PdfWord { Text: "R" } && list is [.., double number, double generation]) Collapse(list, new((int)number, (int)generation));
                    else list.Add(item);
                }
            case ']' or '>' or ')' or '}' or '{':
                Position++;
                if (first == '>' && Position < _end && data[Position] == '>') Position++;
                return s_close;
            case '<':
                if (Position + 1 < _end && data[Position + 1] == '<') return ReadDictionary(depth);
                return ReadHex();
        }
        int start = Position;
        while (Position < _end && !IsSpace(data[Position]) && !IsDelimiter(data[Position])) Position++;
        var word = data.AsSpan(start, Position - start);
        if (first is '+' or '-' or '.' or >= '0' and <= '9' && ParseNumber(word) is { } parsed) return parsed;
        return Encoding.Latin1.GetString(word) switch { "true" => true, "false" => false, "null" => null, var text => new PdfWord(text) };
    }

    /// <summary>«5 0 R» — это одна ссылка, а не два числа и буква.</summary>
    static void Collapse(List<object?> list, PdfRef reference)
    {
        list.RemoveRange(list.Count - 2, 2);
        list.Add(reference);
    }

    /// <summary>Встречаются и «--5», и «1.2.3»: такое читается, как его читают просмотрщики.</summary>
    static double? ParseNumber(ReadOnlySpan<byte> word)
    {
        double value = 0, scale = 0;
        bool isNegative = false, hasDigit = false;
        for (int i = 0; i < word.Length; i++)
        {
            int letter = word[i];
            if (letter == '-' && !hasDigit) isNegative = true;
            else if (letter == '+' && i == 0) { }
            else if (letter == '.')
            {
                if (scale > 0) break;
                scale = 1;
            }
            else if (letter is >= '0' and <= '9')
            {
                hasDigit = true;
                if (scale > 0) value += (letter - '0') * (scale /= 10);
                else value = value * 10 + (letter - '0');
            }
            else if (letter == '-') break;
            else return null;
        }
        return hasDigit || scale > 0 ? isNegative ? -value : value : null;
    }

    PdfName ReadName()
    {
        var name = new StringBuilder();
        for (Position++; Position < _end && !IsSpace(data[Position]) && !IsDelimiter(data[Position]); Position++)
        {
            if (data[Position] == '#' && Position + 2 < _end && byte.TryParse(Encoding.Latin1.GetString(data, Position + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte code))
            {
                name.Append((char)code);
                Position += 2;
            }
            else name.Append((char)data[Position]);
        }
        return new(name.ToString());
    }

    byte[] ReadText()
    {
        var bytes = new List<byte>();
        int depth = 1;
        for (Position++; Position < _end; Position++)
        {
            int letter = data[Position];
            if (letter == '(') depth++;
            else if (letter == ')' && --depth == 0)
            {
                Position++;
                break;
            }
            else if (letter == '\\' && Position + 1 < _end)
            {
                letter = data[++Position];
                switch (letter)
                {
                    case 'n': letter = 10; break;
                    case 'r': letter = 13; break;
                    case 't': letter = 9; break;
                    case 'b': letter = 8; break;
                    case 'f': letter = 12; break;
                    case 13: // перенос строки внутри текста
                        if (Position + 1 < _end && data[Position + 1] == 10) Position++;
                        continue;
                    case 10: continue;
                    case >= '0' and <= '7':
                        letter -= '0';
                        for (int i = 0; i < 2 && Position + 1 < _end && data[Position + 1] is >= (byte)'0' and <= (byte)'7'; i++) letter = letter * 8 + data[++Position] - '0';
                        break;
                }
            }
            bytes.Add((byte)letter);
        }
        return [.. bytes];
    }

    byte[] ReadHex()
    {
        var bytes = new List<byte>();
        int high = -1;
        for (Position++; Position < _end && data[Position] != '>'; Position++)
        {
            int digit = data[Position] switch { >= (byte)'0' and <= (byte)'9' and var d => d - '0', >= (byte)'a' and <= (byte)'f' and var d => d - 'a' + 10, >= (byte)'A' and <= (byte)'F' and var d => d - 'A' + 10, _ => -1 };
            if (digit < 0) continue;
            if (high < 0) high = digit;
            else
            {
                bytes.Add((byte)(high * 16 + digit));
                high = -1;
            }
        }
        Position++;
        if (high >= 0) bytes.Add((byte)(high * 16));
        return [.. bytes];
    }

    Dictionary<string, object?> ReadDictionary(int depth)
    {
        Position += 2;
        var items = new List<object?>();
        while (true)
        {
            var item = Next(depth + 1);
            if (item == s_end || item == s_close) break;
            if (item is PdfWord { Text: "R" } && items is [.., double number, double generation]) Collapse(items, new((int)number, (int)generation));
            else items.Add(item);
        }
        var result = new Dictionary<string, object?>();
        for (int i = 0; i + 1 < items.Count; i++)
            if (items[i] is PdfName key) result[key.Text] = items[++i];
        return result;
    }
}
