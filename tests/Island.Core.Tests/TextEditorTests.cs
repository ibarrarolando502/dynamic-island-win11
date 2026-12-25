namespace Island.Core.Tests;

public class TextEditorTests
{
    /// <summary>Вертикальная черта — курсор, скобки — выделение от якоря до курсора.</summary>
    static string Show(TextEditor editor)
    {
        var (from, to) = editor.Selection;
        if (from == to) return editor.Text.Insert(from, "|");
        return editor.Text[..from] + (editor.Caret == from ? "|[" : "[") + editor.Text[from..to] + (editor.Caret == to ? "]|" : "]") + editor.Text[to..];
    }

    static TextEditor With(string text, int? caret = null)
    {
        var editor = new TextEditor();
        editor.Insert(text);
        editor.MoveTo(caret ?? text.Length, isSelecting: false);
        return editor;
    }

    static void Type(TextEditor editor, string text)
    {
        foreach (char letter in text) editor.Insert(letter.ToString());
    }

    [Fact]
    public void TypingGoesWhereTheCaretIs()
    {
        var editor = With("в 10 врач", 4);
        Type(editor, " к");
        Assert.Equal("в 10 к| врач", Show(editor));
    }

    [Fact]
    public void WhatIsTypedReplacesTheSelection()
    {
        var editor = With("завтра врач");
        editor.SelectWord(2);
        Assert.Equal("[завтра]| врач", Show(editor));
        editor.Insert("в среду");
        Assert.Equal("в среду| врач", Show(editor));
    }

    [Theory]
    [InlineData("завтра\r\nврач", "завтра  врач|")]
    [InlineData("завтра\u2028врач", "завтра врач|")]
    public void LineBreaksBecomeSpaces(string text, string expected) => Assert.Equal(expected, Show(With(text)));

    [Fact]
    public void ArrowsStopAtTheEnds()
    {
        var editor = With("да");
        editor.Move(1, isWord: false, isSelecting: false);
        Assert.Equal("да|", Show(editor));
        for (int i = 0; i < 3; i++) editor.Move(-1, isWord: false, isSelecting: false);
        Assert.Equal("|да", Show(editor));
        editor.Delete(-1, isWord: false);
        Assert.Equal("|да", Show(editor));
    }

    [Fact]
    public void ArrowLeavesTheSelectionAtItsEdge()
    {
        var editor = With("завтра врач");
        editor.SelectAll();
        editor.Move(-1, isWord: false, isSelecting: false);
        Assert.Equal("|завтра врач", Show(editor));
        editor.SelectAll();
        editor.Move(1, isWord: false, isSelecting: false);
        Assert.Equal("завтра врач|", Show(editor));
    }

    [Fact]
    public void ShiftExtendsAndShrinksTheSelection()
    {
        var editor = With("врач", 2);
        editor.Move(1, isWord: false, isSelecting: true);
        Assert.Equal("вр[а]|ч", Show(editor));
        editor.Move(-1, isWord: false, isSelecting: true);
        editor.Move(-1, isWord: false, isSelecting: true);
        Assert.Equal("в|[р]ач", Show(editor));
    }

    [Fact]
    public void WordsAreSteppedOverWithTheirSpaces()
    {
        var editor = With("в 10:30 врач", 0);
        editor.Move(1, isWord: true, isSelecting: false);
        Assert.Equal("в |10:30 врач", Show(editor));
        editor.MoveTo(12, isSelecting: false);
        editor.Move(-1, isWord: true, isSelecting: false);
        Assert.Equal("в 10:30 |врач", Show(editor));
        editor.Delete(-1, isWord: true);
        Assert.Equal("в 10:|врач", Show(editor));
    }

    [Fact]
    public void EmojiIsOneSign()
    {
        var editor = With("ёлка 🎄👨‍👩‍👧");
        editor.Delete(-1, isWord: false);
        Assert.Equal("ёлка 🎄|", Show(editor));
        editor.Move(-1, isWord: false, isSelecting: false);
        Assert.Equal("ёлка |🎄", Show(editor));
        editor.Delete(1, isWord: false);
        Assert.Equal("ёлка |", Show(editor));
    }

    [Fact]
    public void UndoTakesBackEverythingTypedInARow()
    {
        var editor = new TextEditor();
        Type(editor, "завтра врач");
        editor.SelectAll();
        editor.Delete(-1, isWord: false);
        Assert.Equal("|", Show(editor));
        editor.Undo();
        Assert.Equal("завтра врач|", Show(editor));
        editor.Undo();
        Assert.Equal("|", Show(editor));
        editor.Undo();
        Assert.Equal("|", Show(editor));
    }

    [Fact]
    public void UndoTakesBackEverythingErasedInARow()
    {
        var editor = new TextEditor();
        Type(editor, "послезавтра в десять утра к врачу в поликлинику на улице Ленина, захватить паспорт");
        string text = editor.Text;
        while (editor.Text.Length > 0) editor.Delete(-1, isWord: false);
        editor.Undo();
        Assert.Equal(text + "|", Show(editor));
    }

    [Theory]
    [InlineData("обед")]
    [InlineData("\U0001F384")] // такой знак клавиатура присылает двумя половинами
    public void UndoTakesBackWhatWasTypedOverTheSelection(string typed)
    {
        var editor = With("ужин");
        editor.SelectAll();
        Type(editor, typed);
        editor.Undo();
        Assert.Equal("ужин|", Show(editor));
    }

    [Fact]
    public void ForgottenTextNeverComesBack()
    {
        var editor = With("https://example.com/secret.ics");
        editor.Forget();
        editor.Undo();
        Assert.Equal("|", Show(editor));
    }

    [Fact]
    public void TooLongTextIsNotTakenAtAll()
    {
        var editor = With("врач");
        editor.Insert(new string('а', 1000));
        Assert.Equal("врач", editor.Text);
    }

    // Сколько ни нажимай что попало, курсор остаётся внутри текста и не попадает в середину знака.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void AnythingGoes(int seed)
    {
        var random = new Random(seed);
        var editor = new TextEditor();
        for (int i = 0; i < 20_000; i++)
        {
            bool isWord = random.Next(2) == 0, isSelecting = random.Next(2) == 0;
            int direction = random.Next(2) == 0 ? -1 : 1;
            switch (random.Next(9))
            {
                case 0 or 1 or 2: editor.Insert(random.Next(4) switch { 0 => " ", 1 => "🎄", 2 => "в 10", _ => "я" }); break;
                case 3: editor.Delete(direction, isWord); break;
                case 4 or 5: editor.Move(direction, isWord, isSelecting); break;
                case 6: editor.SelectWord(editor.Caret); break;
                case 7: editor.Undo(); break;
                default: if (random.Next(20) == 0) editor.Clear(); break;
            }
            Assert.InRange(editor.Caret, 0, editor.Text.Length);
            Assert.InRange(editor.Anchor, 0, editor.Text.Length);
            foreach (int at in (int[])[editor.Caret, editor.Anchor]) Assert.False(at < editor.Text.Length && char.IsLowSurrogate(editor.Text[at]));
        }
    }
}
