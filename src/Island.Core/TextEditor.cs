using System.Globalization;

namespace Island.Core;

/// <summary>Строка, которую набирают: текст, курсор и выделение. О клавишах и рисовании ничего не знает.</summary>
public sealed class TextEditor
{
    /// <summary>Помещается и длинная ссылка на календарь.</summary>
    const int MaxLength = 1000;
    const int MaxHistory = 50;

    enum Edit { Other, Typing, Erasing }

    readonly List<(string Text, int Caret)> _history = [];
    Edit _last; // набранное подряд отменяется вместе, и стёртое подряд тоже

    public string Text { get; private set; } = "";
    public int Caret { get; private set; }
    /// <summary>Другой край выделения. Если ничего не выделено, он там же, где курсор.</summary>
    public int Anchor { get; private set; }

    public (int From, int To) Selection => (Math.Min(Caret, Anchor), Math.Max(Caret, Anchor));
    public string Selected => Text[Selection.From..Selection.To];

    /// <summary>Ставит текст на место выделенного. Строка одна, поэтому её переводы становятся пробелами.</summary>
    public void Insert(string text)
    {
        var (from, to) = Selection;
        text = string.Concat(text.Select(letter => char.IsControl(letter) || letter is '\u2028' or '\u2029' ? ' ' : letter));
        if (Text.Length - (to - from) + text.Length > MaxLength) return;
        Replace(from, to, text, text.Length == 1 ? Edit.Typing : Edit.Other);
    }

    /// <summary>Удаляет выделенное, а если ничего не выделено, то соседний знак или слово.</summary>
    /// <param name="direction">-1 — перед курсором, 1 — после него.</param>
    public void Delete(int direction, bool isWord)
    {
        bool isSelected = Caret != Anchor;
        if (!isSelected) Anchor = Next(direction, isWord);
        Replace(Selection.From, Selection.To, "", isSelected || isWord ? Edit.Other : Edit.Erasing);
    }

    public void Clear() => Replace(0, Text.Length, "", Edit.Other);

    /// <summary>Стирает так, что и отмена текста не вернёт: ссылка на календарь тайная.</summary>
    public void Forget()
    {
        Clear();
        _history.Clear();
    }

    void Replace(int from, int to, string text, Edit edit)
    {
        if (from == to && text.Length == 0) return;
        if (edit == Edit.Other || edit != _last || (edit == Edit.Typing && from != to))
        {
            if (_history.Count == MaxHistory) _history.RemoveAt(0);
            _history.Add((Text, Math.Max(from, to)));
        }
        Text = string.Concat(Text.AsSpan(0, from), text, Text.AsSpan(to));
        Caret = Anchor = from + text.Length;
        _last = edit;
    }

    public void Undo()
    {
        if (_history.Count == 0) return;
        (Text, Caret) = _history[^1];
        _history.RemoveAt(_history.Count - 1);
        (Anchor, _last) = (Caret, Edit.Other);
    }

    /// <param name="isSelecting">Тянуть ли за курсором выделение.</param>
    public void Move(int direction, bool isWord, bool isSelecting)
    {
        // Без Shift стрелка снимает выделение и ставит курсор на тот его край, в сторону которого указывает.
        bool isLeaving = !isSelecting && !isWord && Caret != Anchor;
        MoveTo(!isLeaving ? Next(direction, isWord) : direction > 0 ? Selection.To : Selection.From, isSelecting);
    }

    public void MoveTo(int position, bool isSelecting)
    {
        Caret = Math.Clamp(position, 0, Text.Length);
        if (!isSelecting) Anchor = Caret;
        _last = Edit.Other;
    }

    public void SelectAll()
    {
        MoveTo(0, isSelecting: false);
        MoveTo(Text.Length, isSelecting: true);
    }

    /// <summary>Выделяет слово, в котором лежит эта точка.</summary>
    public void SelectWord(int position)
    {
        int from = position, to = position;
        while (from > 0 && IsWord(from - 1)) from--;
        while (to < Text.Length && IsWord(to)) to++;
        MoveTo(from, isSelecting: false);
        MoveTo(to, isSelecting: true);
    }

    int Next(int direction, bool isWord)
    {
        int at = Caret;
        if (isWord)
        {
            // Вправо — к началу следующего слова, влево — к началу этого или предыдущего.
            if (direction > 0)
            {
                while (at < Text.Length && IsWord(at)) at++;
                while (at < Text.Length && !IsWord(at)) at++;
            }
            else
            {
                while (at > 0 && !IsWord(at - 1)) at--;
                while (at > 0 && IsWord(at - 1)) at--;
            }
            return at;
        }
        if (direction > 0) return at + StringInfo.GetNextTextElementLength(Text, at);
        // Знак бывает и из нескольких char, а считать их умеют только с начала строки.
        int previous = 0;
        for (int next = 0; next < at; next += StringInfo.GetNextTextElementLength(Text, next)) previous = next;
        return previous;
    }

    bool IsWord(int index) => char.IsLetterOrDigit(Text[index]) || char.IsSurrogate(Text[index]);
}
