using System.Text;

namespace Island.Core.Calendars;

/// <summary>
/// Читает файл iCalendar по строкам, не держа его в памяти. Длинные строки в нём перенесены, и склеивать их приходится ещё в байтах:
/// перенос может оказаться посреди буквы.
/// </summary>
/// <param name="read">Заполняет массив с начала и говорит, сколько прочитано; ноль — файл кончился.</param>
sealed class IcsReader(Func<byte[], int> read)
{
    /// <summary>Конец более длинной строки теряется. Здесь помещаются почти две тысячи дат.</summary>
    const int MaxLength = 32 * 1024;

    readonly byte[] _buffer = new byte[8 * 1024];
    int _position, _filled;
    bool _isLineOver = true;

    readonly char[] _name = new char[32]; // все нужные имена короче
    int _nameLength, _delimiter;

    // То, что идёт после имени: параметры и значение.
    byte[] _bytes = new byte[256];
    char[] _rest = [];
    int _parametersLength;

    /// <summary>Имя свойства заглавными буквами.</summary>
    public ReadOnlySpan<char> Name => _name.AsSpan(0, _nameLength);

    /// <summary>Переходит к следующей строке, но читает только имя: описания и вложения бывают огромными, а они не нужны.</summary>
    /// <returns>false, если файл кончился.</returns>
    public bool Next()
    {
        while (Take() >= 0) { } // остаток прежней строки
        if (Peek() < 0) return false;
        (_isLineOver, _nameLength) = (false, 0);
        for (_delimiter = Take(); _delimiter is >= 0 and not (':' or ';'); _delimiter = Take())
        {
            // Имена пишутся латиницей. Остальное — метка UTF-8 в начале файла.
            if (_delimiter < 128 && _nameLength < _name.Length) _name[_nameLength++] = char.ToUpperInvariant((char)_delimiter);
        }
        return true;
    }

    /// <summary>Дочитывает строку до конца.</summary>
    /// <returns>Значение свойства; пустое, если строка испорчена.</returns>
    public ReadOnlySpan<char> ReadValue()
    {
        int count = 0;
        for (int value = _delimiter; value >= 0; value = Take())
        {
            if (count == MaxLength) continue;
            if (count == _bytes.Length) Array.Resize(ref _bytes, 2 * count);
            _bytes[count++] = (byte)value;
        }
        if (_rest.Length < _bytes.Length) _rest = new char[_bytes.Length];
        var rest = _rest.AsSpan(0, Encoding.UTF8.GetChars(_bytes.AsSpan(0, count), _rest));

        int colon = IndexOutsideQuotes(rest, ':');
        _parametersLength = Math.Max(colon, 0);
        return colon < 0 ? default : rest[(colon + 1)..];
    }

    /// <summary>То же для значений, в которых регистр букв ничего не значит: возвращает их заглавными.</summary>
    public ReadOnlySpan<char> ReadKeyword()
    {
        int length = ReadValue().Length;
        var value = _rest.AsSpan(_parametersLength + 1, length);
        foreach (ref char letter in value) letter = char.ToUpperInvariant(letter);
        return value.Trim();
    }

    /// <summary>То же для свойств с текстом: запятые и переводы строк в них записаны через обратную косую черту.</summary>
    /// <param name="maxLength">Остальное отбрасывается.</param>
    public void ReadText(StringBuilder text, int maxLength)
    {
        var value = ReadValue();
        text.Clear();
        for (int i = 0; i < value.Length && text.Length < maxLength; i++)
        {
            char letter = value[i];
            if (letter == '\\' && i + 1 < value.Length)
            {
                letter = value[++i];
                if (letter is 'n' or 'N') letter = '\n';
            }
            text.Append(letter);
        }
    }

    /// <summary>Параметр прочитанной строки, без кавычек; пусто, если его нет.</summary>
    public ReadOnlySpan<char> Parameter(string name)
    {
        ReadOnlySpan<char> rest = _rest.AsSpan(0, _parametersLength); // ;TZID="A;B";VALUE=DATE
        while (rest.Length > 0)
        {
            rest = rest[1..];
            int end = IndexOutsideQuotes(rest, ';');
            var part = end < 0 ? rest : rest[..end];
            int sign = part.IndexOf('=');
            if (sign >= 0 && part[..sign].Equals(name, StringComparison.OrdinalIgnoreCase)) return part[(sign + 1)..].Trim('"');
            rest = rest[part.Length..];
        }
        return default;
    }

    static int IndexOutsideQuotes(ReadOnlySpan<char> text, char what)
    {
        bool isQuoted = false;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '"') isQuoted = !isQuoted;
            else if (text[i] == what && !isQuoted) return i;
        }
        return -1;
    }

    /// <summary>Следующий байт строки; -1, если она кончилась.</summary>
    int Take()
    {
        while (!_isLineOver)
        {
            int value = Peek();
            if (value >= 0) _position++;
            if (value == '\r') continue;
            if (value is >= 0 and not '\n') return value;
            // Строка, начатая с пробела, продолжает предыдущую.
            if (Peek() is ' ' or '\t') _position++;
            else _isLineOver = true;
        }
        return -1;
    }

    int Peek()
    {
        if (_position == _filled) (_position, _filled) = (0, read(_buffer));
        return _position < _filled ? _buffer[_position] : -1;
    }
}
