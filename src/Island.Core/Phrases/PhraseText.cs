using System.Text;

namespace Island.Core.Phrases;

/// <summary>Слово, число или знак. Текст записан строчными буквами и через «е».</summary>
/// <param name="Number">Значение числа, записанного цифрами; у остальных −1.</param>
/// <param name="IsQuoted">Стоит в кавычках: это чьё-то название, и время в нём не ищут.</param>
readonly record struct Token(string Text, int From, int To, int Number, bool IsQuoted);

/// <summary>Фраза, разобранная на части. Умеет вырезать из себя лишнее и отдать остальное как название.</summary>
sealed class PhraseText
{
    const string Opening = "«“„\"", Closing = "»”“\"";

    readonly string _text;
    readonly List<Token> _tokens = [];

    public PhraseText(string text)
    {
        _text = text;
        // Фразу могли скопировать вместе с кавычками, и тогда они ничего не значат.
        int start = 0, end = text.Length;
        while (start < end && char.IsWhiteSpace(text[start])) start++;
        while (end > start && char.IsWhiteSpace(text[end - 1])) end--;
        if (end - start > 1 && Opening.Contains(text[start]) && Closing.Contains(text[end - 1]) && text.IndexOfAny([.. Opening, .. Closing], start + 1) == end - 1) (start, end) = (start + 1, end - 1);

        bool isQuoted = false;
        for (int i = start; i < end;)
        {
            int from = i;
            if (char.IsAsciiDigit(text[i]))
            {
                while (i < end && char.IsAsciiDigit(text[i])) i++;
                Add(from, i, int.TryParse(text.AsSpan(from, i - from), out int number) ? number : -1);
            }
            else if (char.IsLetter(text[i]))
            {
                while (i < end && char.IsLetter(text[i])) i++;
                Add(from, i, -1);
            }
            else
            {
                i++;
                if (char.IsWhiteSpace(text[from])) continue;
                bool isClosing = isQuoted && Closing.Contains(text[from]);
                // Незакрытая кавычка — просто знак: фразу ещё набирают, или так обозначили дюймы.
                if (!isQuoted && Opening.Contains(text[from]) && text.IndexOfAny([.. Closing], from + 1) >= 0) isQuoted = true;
                Add(from, i, -1);
                if (isClosing) isQuoted = false;
            }
        }

        // «19ю45» и «18Ж15»: двоеточие и точка на тех же клавишах, но в другой раскладке.
        for (int i = 1; i < _tokens.Count - 1; i++)
            if (_tokens[i].Text is "ю" or "ж" && IsGlued(i) && IsGlued(i + 1) && _tokens[i - 1].Number >= 0 && _tokens[i + 1].Number >= 0) _tokens[i] = _tokens[i] with { Text = ":" };

        void Add(int from, int to, int number)
        {
            string word = text[from..to].ToLowerInvariant().Replace('ё', 'е');
            _tokens.Add(new(isQuoted || number >= 0 ? word : PhraseWords.Correct(word), from, to, number, isQuoted));
        }
    }

    public int Count => _tokens.Count;

    /// <summary>За краем фразы лежат пустые слова: так образцам не нужно проверять границы.</summary>
    public Token this[int index] => index >= 0 && index < _tokens.Count ? _tokens[index] : new("", _text.Length, _text.Length, -1, false);

    public bool Is(int index, params ReadOnlySpan<string> words) => words.Contains(this[index].Text);

    /// <summary>Есть ли во фразе слово с таким началом. Если начало кончается пробелом, это слово целиком.</summary>
    public bool Has(ReadOnlySpan<string> stems)
    {
        for (int i = 0; i < _tokens.Count; i++)
            if (Starts(i, stems)) return true;
        return false;
    }

    /// <summary>Начинается ли слово так же, см. <see cref="Has"/>.</summary>
    public bool Starts(int index, params ReadOnlySpan<string> stems)
    {
        string text = this[index].Text;
        foreach (string stem in stems)
            if (stem[^1] == ' ' ? text.Length == stem.Length - 1 && stem.StartsWith(text, StringComparison.Ordinal) : text.StartsWith(stem, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>Стоит ли часть вплотную к предыдущей: 17:00, 25-го, 30мин.</summary>
    public bool IsGlued(int index) => index > 0 && index < _tokens.Count && _tokens[index].From == _tokens[index - 1].To;

    public bool IsWord(int index) => this[index].Text is { Length: > 0 } text && char.IsLetter(text[0]);

    /// <summary>Написано с большой буквы.</summary>
    public bool IsCapitalized(int index) => this[index] is { Text.Length: > 0 } token && char.IsUpper(_text[token.From]);

    public bool IsMark(int index) => this[index].Text is { Length: > 0 } text && !char.IsLetterOrDigit(text[0]);

    /// <summary>Место этих частей в исходной фразе.</summary>
    public (int From, int To) Place(int from, int to) => (_tokens[from].From, _tokens[to - 1].To);

    /// <summary>Кусок исходной фразы как есть.</summary>
    public string Raw(int from, int to) => _text[from..to];

    /// <summary>Склеивает то, что осталось от фразы без вырезанных частей.</summary>
    /// <param name="isCut">Какие части вырезаны.</param>
    public string Without(bool[] isCut)
    {
        // «Врач (завтра в 10)»: пустые скобки уходят вместе с тем, что в них было.
        for (int i = 0; i < _tokens.Count; i++)
        {
            if (isCut[i] || _tokens[i].Text != "(" || _tokens.FindIndex(i, token => token.Text == ")") is not (> 0 and var end)) continue;
            if (Enumerable.Range(i + 1, end - i - 1).All(inner => isCut[inner] || IsMark(inner))) Array.Fill(isCut, true, i, end - i + 1);
        }

        var rest = new StringBuilder();
        int last = -1; // последняя оставшаяся часть
        for (int i = 0; i < _tokens.Count; i++)
        {
            if (isCut[i]) continue;
            var token = _tokens[i];
            bool isNear = last == i - 1;
            // Знаки препинания вокруг вырезанного места остались бы парами: «врач, , кабинет 5».
            if (last >= 0 && !isNear && IsSeparator(token) && IsSeparator(_tokens[last])) continue;
            if (last >= 0 && (isNear ? token.From > _tokens[last].To : token.Text is not ("," or "." or ";" or "!" or "?" or ":" or ")" or "»"))) rest.Append(' ');
            rest.Append(_text, token.From, token.To - token.From);
            last = i;
        }
        return rest.ToString();
    }

    static bool IsSeparator(Token token) => token.Text is "," or ";" or "-" or "–" or "—" or ":";
}
