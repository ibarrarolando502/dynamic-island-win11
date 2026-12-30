using System.Numerics;
using Island.Core;
using Island.Interop;
using Island.Rendering;
using Island.Services;
using Island.Shell;
using Windows.UI.Composition;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Island.Views;

/// <summary>
/// Строка ввода. Рисует её сам остров, а не Windows: так понятые слова можно отмечать прямо по мере набора. Сама правка — дело <see cref="TextEditor"/>.
/// </summary>
sealed class TextField : Control
{
    const float CaretWidth = 1.5f, CaretHeight = 20, MarkHeight = 24;
    /// <summary>Отметка у края строки чуть шире самих слов.</summary>
    const float Margin = 4;
    const float Step = 128;
    /// <summary>Столько секунд курсор горит и столько же не горит.</summary>
    const double BlinkTime = 0.53;
    /// <summary>Рука дрожит: на столько курсор сдвигается и при простом щелчке.</summary>
    const float Tremble = 4;

    readonly record struct Look(string Text, int Caret, int Anchor, bool IsTyping, string Placeholder, IReadOnlyList<(int From, int To)> Marks);

    readonly Painter _painter;
    readonly TextEditor _editor;
    readonly Func<bool, bool> _type;
    readonly Func<string, bool> _copy;
    readonly Action _refresh;
    readonly ContainerVisual _container;
    readonly CompositionColorBrush _background, _caretBrush;
    readonly TextLabel? _icon;
    readonly string? _glyph;
    readonly float _textLeft;
    readonly CompositionDrawingSurface _surface;
    readonly SpriteVisual _text, _caret;
    readonly Vector2 _room;
    float _painted; // ширина поверхности: пока текст короткий, она меньше строки
    Look _look;
    float _scroll; // сколько начала строки ушло за левый край
    double _changedAt;
    (float X, double At) _clicked;
    bool _isDragging;

    /// <param name="type">true — взять клавиатуру себе, false — вернуть. Отвечает, у острова ли она теперь.</param>
    /// <param name="copy">Кладёт текст в буфер обмена и отвечает, вышло ли.</param>
    /// <param name="icon">Значок в начале строки; без него нет и подложки, виден только сам текст.</param>
    public TextField(Painter painter, Vector2 position, Vector2 size, TextEditor editor, Func<bool, bool> type, Func<string, bool> copy, Action refresh, string? icon = null) : base(position, size)
    {
        _glyph = icon;
        _textLeft = icon is null ? 0 : 44;
        (_painter, _editor, _type, _copy, _refresh) = (painter, editor, type, copy, refresh);
        var compositor = painter.Compositor;
        _container = compositor.CreateContainerVisual();
        _container.Offset = new(painter.Align(position), 0);
        _background = compositor.CreateColorBrush(Palette.Fill);
        var shape = painter.CreateSprite(_background, default, size);
        shape.Clip = painter.CreateRoundClip(size, size.Y / 2);
        shape.IsVisible = icon is not null;
        if (icon is not null) _icon = new(painter, TextStyle.Icon(15), new(16, 0), new(20, size.Y), TextAlignment.Center);
        _room = size - new Vector2(_textLeft + (icon is null ? 0 : 18), 0);
        _surface = painter.CreateSurface(new(_painted = Step, _room.Y));
        _text = painter.CreateSprite(_surface, new(_textLeft - Margin, 0));
        _caretBrush = compositor.CreateColorBrush(Palette.White());
        _caret = painter.CreateSprite(_caretBrush, default, new(MathF.Max(1, MathF.Round(CaretWidth * painter.Scale)) / painter.Scale, CaretHeight));
        _container.Children.InsertAtTop(shape);
        if (_icon is not null) _container.Children.InsertAtTop(_icon.Visual);
        _container.Children.InsertAtTop(_text);
        _container.Children.InsertAtTop(_caret);
    }

    /// <summary>Переставляет строку.</summary>
    public void Place(Vector2 position)
    {
        if (position == Position) return;
        Position = position;
        _container.Offset = new(_painter.Align(position), 0);
    }

    public override Visual Visual => _container;
    protected override Vector2 Padding => Vector2.Zero;

    /// <summary>Клавиатура у этой строки.</summary>
    public bool IsTyping { get; private set; }

    /// <summary>Клавиатуру на время одолжили другой строке той же карточки: курсор здесь не мигает.</summary>
    public bool IsResting { get; set; }

    /// <summary>Вместо букв точки: в строке пароль. Скопировать его тогда тоже нельзя.</summary>
    public bool IsSecret { get; set; }
    string Shown => IsSecret ? new('\u25CF', _editor.Text.Length) : _editor.Text;

    /// <summary>Берёт клавиатуру или возвращает её.</summary>
    public void SetTyping(bool isTyping)
    {
        if (isTyping == IsTyping) return;
        IsTyping = isTyping; // раньше самого вызова: по дороге остров обновляется
        IsTyping = _type(isTyping);
    }

    // ---- Клавиши ----

    public void Type(char letter) => _editor.Insert(letter.ToString());

    public void Press(VIRTUAL_KEY key)
    {
        bool isShift = Keyboard.IsDown(VIRTUAL_KEY.VK_SHIFT), isControl = Keyboard.IsDown(VIRTUAL_KEY.VK_CONTROL);
        switch (key)
        {
            case VIRTUAL_KEY.VK_LEFT: _editor.Move(-1, isControl, isShift); break;
            case VIRTUAL_KEY.VK_RIGHT: _editor.Move(1, isControl, isShift); break;
            case VIRTUAL_KEY.VK_HOME: _editor.MoveTo(0, isShift); break;
            case VIRTUAL_KEY.VK_END: _editor.MoveTo(_editor.Text.Length, isShift); break;
            case VIRTUAL_KEY.VK_BACK: _editor.Delete(-1, isControl); break;
            case VIRTUAL_KEY.VK_DELETE when !isShift: _editor.Delete(1, isControl); break;
            case VIRTUAL_KEY.VK_A when isControl: _editor.SelectAll(); break;
            case VIRTUAL_KEY.VK_Z when isControl: _editor.Undo(); break;
            case VIRTUAL_KEY.VK_C or VIRTUAL_KEY.VK_INSERT when isControl: Copy(isCut: false); break;
            case VIRTUAL_KEY.VK_X when isControl:
            case VIRTUAL_KEY.VK_DELETE when isShift: Copy(isCut: true); break;
            case VIRTUAL_KEY.VK_V when isControl:
            case VIRTUAL_KEY.VK_INSERT when isShift: Paste(); break;
        }
    }

    void Copy(bool isCut)
    {
        if (IsSecret || _editor.Selected is not { Length: > 0 } text) return;
        if (_copy(text) && isCut) _editor.Insert("");
    }

    async void Paste()
    {
        // Текст отдаёт программа, из которой его копировали. Если она зависла, Windows ждёт её полминуты.
        if (await Task.Run(Clipboard.ReadText) is not { } text || !IsTyping) return;
        _editor.Insert(text);
        _refresh();
    }

    // ---- Мышь ----

    /// <summary>Чем написана подсказка: на стекле панели задач серое не прочесть.</summary>
    public Windows.UI.Color HintColor { get; init; } = Palette.Quiet;

    void Recolor() => _painter.Compositor.Recolor(_background, IsTyping ? Palette.FillLit : Palette.Fill, 120);

    public override void Press(Vector2 point)
    {
        int position = PositionAt(point);
        SetTyping(true);
        double now = Clock.Now;
        bool isDouble = MathF.Abs(point.X - _clicked.X) < Tremble && now - _clicked.At < PanelView.DoubleClickTime;
        (_clicked, _isDragging) = ((point.X, now), false);
        if (isDouble && IsSecret) _editor.SelectAll(); // где в пароле слова, знать не положено
        else if (isDouble) _editor.SelectWord(position);
        else _editor.MoveTo(position, Keyboard.IsDown(VIRTUAL_KEY.VK_SHIFT));
    }

    public override void Drag(Vector2 point)
    {
        _isDragging |= MathF.Abs(point.X - _clicked.X) >= Tremble;
        if (_isDragging) _editor.MoveTo(PositionAt(point), isSelecting: true);
    }

    int PositionAt(Vector2 point)
    {
        using var layout = Layout(Shown);
        return layout.PositionAt(point.X - Position.X - _textLeft + _scroll);
    }

    // ---- Картинка ----

    TextLayout Layout(string text) => _painter.Layout(text, TextStyle.Body, new(100_000, _room.Y), TextAlignment.Left);

    /// <param name="placeholder">Подсказка вместо пустой строки.</param>
    /// <param name="marks">Слова, которые остров понял.</param>
    /// <returns>Когда курсору пора мигнуть.</returns>
    public double Update(double now, string placeholder, IReadOnlyList<(int From, int To)> marks)
    {
        var look = new Look(Shown, _editor.Caret, _editor.Anchor, IsTyping, placeholder, marks);
        if (look != _look)
        {
            if (IsTyping != _look.IsTyping) Recolor();
            (_look, _changedAt) = (look, now); // пока печатают, курсор не мигает
            using var layout = Layout(look.Text);
            float caret = layout.XOf(look.Caret), end = layout.XOf(look.Text.Length), visible = _room.X - CaretWidth;
            _scroll = IsTyping ? Math.Clamp(_scroll, MathF.Max(0, caret - visible), caret) : 0;
            _scroll = MathF.Min(_scroll, MathF.Max(0, end - visible));
            Stretch(look.Text.Length > 0 ? end : _painter.Measure(placeholder, TextStyle.Body) + 3);
            _painter.Paint(_surface, context => Paint(context, layout));
            _caret.Offset = new(_painter.Align(new(_textLeft + caret - _scroll, (Size.Y - CaretHeight) / 2)), 0);
            _icon?.Set(_glyph!, IsTyping ? Palette.Ink : HintColor);
        }
        bool hasCaret = IsTyping && !IsResting && look.Caret == look.Anchor;
        int blink = (int)((now - _changedAt + 0.001) / BlinkTime);
        _caret.IsVisible = hasCaret && blink % 2 == 0;
        return hasCaret ? _changedAt + (blink + 1) * BlinkTime : double.PositiveInfinity;
    }

    /// <summary>Поверхность растёт вместе с текстом, но не длиннее самой строки.</summary>
    void Stretch(float text)
    {
        float needed = MathF.Min(_room.X + 2 * Margin, MathF.Ceiling((text + 3 * Margin) / Step) * Step);
        if (needed <= _painted) return;
        _painted = needed;
        _painter.Resize(_text, _surface, new(MathF.Ceiling(needed * _painter.Scale), MathF.Ceiling(_room.Y * _painter.Scale)));
    }

    void Paint(DrawingContext context, TextLayout layout)
    {
        if (_look.Text.Length == 0)
        {
            using var hint = _painter.Layout(_look.Placeholder, TextStyle.Body, _room, TextAlignment.Left);
            context.DrawText(hint, new(Margin + 3, 0), HintColor.ToVector()); // чуть дальше курсора, иначе он закрыл бы первую букву
            return;
        }
        var mark = Palette.Red.ToVector() with { W = 0.3f };
        for (int i = 0; i < _look.Marks.Count; i++)
        {
            // Соседние слова вместе говорят об одном: «послезавтра в 17:00».
            var (from, to) = _look.Marks[i];
            for (; i + 1 < _look.Marks.Count && string.IsNullOrWhiteSpace(_look.Text[to.._look.Marks[i + 1].From]); i++) to = _look.Marks[i + 1].To;
            Highlight(from, to, Margin, 7, mark);
        }
        var (first, last) = (Math.Min(_look.Caret, _look.Anchor), Math.Max(_look.Caret, _look.Anchor));
        if (IsTyping && first < last) Highlight(first, last, 0, 2, Palette.White(0.3).ToVector());
        context.DrawText(layout, new(Margin - _scroll, 0), Palette.Ink.ToVector()); // серой бывает только подсказка, иначе недописанную фразу не отличить от неё

        void Highlight(int from, int to, float margin, float radius, Vector4 color)
        {
            float left = Margin + layout.XOf(from) - _scroll - margin, right = Margin + layout.XOf(to) - _scroll + margin;
            context.FillRoundedRectangle(new(left, (_room.Y - MarkHeight) / 2), new(right - left, MarkHeight), radius, color);
        }
    }
}
