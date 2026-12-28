using System.Numerics;
using Island.Core;
using Island.Interop;
using Island.Rendering;
using Windows.UI;
using Windows.UI.Composition;

namespace Island.Views;

/// <summary>Элемент панели, который откликается на мышь. Координаты — от угла раздела, в котором он лежит.</summary>
abstract class Control(Vector2 position, Vector2 size)
{
    protected Vector2 Position { get; set; } = position;
    protected Vector2 Size { get; set; } = size;
    /// <summary>Правый край и середина.</summary>
    public float Right => Position.X + Size.X;
    public float Middle => Position.X + Size.X / 2;

    /// <summary>Раздел, в котором элемент лежит.</summary>
    public Section Owner { get; set; } = null!;

    public bool IsEnabled { get; protected set; } = true;
    public bool IsVisible { get; private set; } = true;
    /// <summary>Когда элемент сменил собой другой или стал значить другое; у постоянных — «всегда».</summary>
    public double ShownAt { get; private set; } = double.NegativeInfinity;

    /// <summary>Подпись, которую раздел показывает, пока курсор над элементом.</summary>
    public string Hint { get; set; } = "";

    public abstract Visual Visual { get; }

    /// <summary>Зона мыши шире самого элемента на столько пикселей с каждой стороны.</summary>
    protected virtual Vector2 Padding => new(3);

    public virtual bool Contains(Vector2 point)
    {
        var (min, max) = (Position - Padding, Position + Size + Padding);
        return IsVisible && point.X >= min.X && point.X < max.X && point.Y >= min.Y && point.Y < max.Y;
    }

    /// <summary>Элемент переехал вместе с тем, на чём лежит: картинку двигают без него, а мышь должна искать его на новом месте.</summary>
    public void Shift(float down) => Position += new Vector2(0, down);

    /// <param name="isBeside">Появляется он рядом с курсором, а не под ним, см. <see cref="Section.Show"/>.</param>
    public void Show(bool visible, bool isBeside = false)
    {
        if (IsVisible == visible) return;
        IsVisible = visible;
        if (visible)
        {
            ShownAt = isBeside ? double.NegativeInfinity : Clock.Now;
            Appear();
        }
        Visual.IsVisible = visible;
    }

    /// <summary>Элемент вот-вот появится: самое время нарисовать то, что откладывали.</summary>
    protected virtual void Appear() { }

    /// <summary>Элемент на том же месте теперь значит другое: например, строки списка сдвинулись.</summary>
    public void Renew() => ShownAt = Clock.Now;

    public virtual void Hover(bool isOver) { }
    /// <summary>Курсор движется над элементом с отпущенной кнопкой.</summary>
    public virtual void Move(Vector2 point) { }
    public virtual void Press(Vector2 point) { }
    public virtual void Drag(Vector2 point) { }
    /// <param name="point">null, если нажатие отменено.</param>
    public virtual void Release(Vector2? point) { }
}

enum ButtonLook
{
    Soft,
    /// <summary>Главное действие, белым. На странице оно одно.</summary>
    Main,
}

/// <summary>Круглая кнопка со значком или капсула с коротким текстом.</summary>
sealed class Button : Control
{
    readonly Compositor _compositor;
    readonly CompositionColorBrush _background;
    readonly TextLabel? _label;
    readonly CompositionColorBrush? _drawn; // чем нарисован значок, которого нет в шрифте
    readonly ButtonLook _look;
    readonly Action _click;
    Color? _accent, _ink;
    string _content = "";
    bool _isOver, _isPressed;

    /// <param name="draw">Рисует значок, которого нет в шрифте.</param>
    public Button(Painter painter, Vector2 position, Vector2 size, TextStyle style, ButtonLook look, Action click, Func<CompositionBrush, Visual>? draw = null) : base(position, size)
    {
        (_compositor, _look, _click) = (painter.Compositor, look, click);
        _background = _compositor.CreateColorBrush(Background);
        var container = _compositor.CreateContainerVisual();
        container.Offset = new(painter.Align(position), 0);
        container.Size = size;
        container.CenterPoint = new(size / 2, 0);
        var shape = painter.CreateSprite(_background, Vector2.Zero, size);
        shape.Clip = painter.CreateRoundClip(size, size.Y / 2);
        container.Children.InsertAtTop(shape);
        if (draw is not null) container.Children.InsertAtTop(draw(_drawn = _compositor.CreateColorBrush(Palette.Ink)));
        else container.Children.InsertAtTop((_label = new(painter, style, new(0, style.Font.StartsWith("Segoe UI") ? -1 : 0), size, TextAlignment.Center)).Visual); // заглавные буквы Segoe стоят чуть ниже середины строки
        Visual = container;
    }

    public override Visual Visual { get; }

    Color Background
    {
        get
        {
            bool isLit = _isOver && IsEnabled;
            if (_accent is { } accent) return isLit ? Lighten(accent) : accent;
            return _look switch
            {
                ButtonLook.Main when IsEnabled => Palette.White(isLit ? 0.84 : 1),
                _ => isLit ? Palette.FillLit : Palette.Fill,
            };
        }
    }

    /// <param name="accent">Цвет включённого состояния; null — обычный фон.</param>
    /// <param name="ink">Цвет значка; null — чёрный или белый, смотря по фону.</param>
    public void Set(string content, string hint = "", Color? accent = null, bool enabled = true, Color? ink = null)
    {
        bool isSame = Nullable.Equals(accent, _accent) && enabled == IsEnabled;
        (_content, Hint, _accent, IsEnabled, _ink) = (content, hint, accent, enabled, ink);
        if (IsVisible) Appear();
        if (!isSame) Recolor();
    }

    protected override void Appear()
    {
        var color = !IsEnabled ? Palette.Faint : _ink ?? Palette.On(_accent ?? (_look == ButtonLook.Main ? Palette.Ink : Palette.Body));
        _label?.Set(_content, color);
        if (_drawn is not null && !_drawn.Color.Equals(color)) _drawn.Color = color;
    }

    public override void Hover(bool isOver)
    {
        if (_isOver == isOver) return;
        _isOver = isOver;
        Recolor();
    }

    public override void Press(Vector2 point) => SetPressed(true);

    public override void Drag(Vector2 point) => SetPressed(Contains(point));

    public override void Release(Vector2? point)
    {
        SetPressed(false);
        if (IsEnabled && point is { } at && Contains(at)) _click();
    }

    void SetPressed(bool pressed)
    {
        if (_isPressed == pressed) return;
        _isPressed = pressed;
        // Вернуться к обычному размеру кнопка должна, даже если за время нажатия стала недоступной.
        if (IsEnabled || !pressed) _compositor.Spring(Visual, "Scale", new(pressed ? 0.93f : 1), new(0.28, 0.6));
    }

    void Recolor() => _compositor.Recolor(_background, Background, 120);

    static Color Lighten(Color color)
    {
        static byte Lift(byte channel) => (byte)(channel + (255 - channel) * 0.18);
        return Color.FromArgb(255, Lift(color.R), Lift(color.G), Lift(color.B));
    }
}

/// <summary>Большая область как одна кнопка: число, название месяца, строка списка. Откликается под курсором то, что на ней написано, а рисует это её хозяин.</summary>
sealed class ClickArea(Painter painter, Vector2 position, Vector2 size, Action click) : Control(position, size)
{
    public override Visual Visual { get; } = painter.Compositor.CreateContainerVisual();
    protected override Vector2 Padding => Vector2.Zero;

    public bool IsOver { get; private set; }

    public void Place(Vector2 position, Vector2 size) => (Position, Size) = (position, size);

    public override void Hover(bool isOver) => IsOver = isOver;

    public override void Release(Vector2? point)
    {
        if (point is not { } at || !Contains(at)) return;
        Renew(); // второй щелчок двойного не должен открыть то же самое ещё раз
        click();
    }
}

/// <summary>То, за что тянут: файл или вся стопка. Откликается под курсором сама картинка, и рисует её тот, кому она принадлежит.</summary>
/// <param name="drag">Потащили; щелчком это нажатие уже не станет.</param>
sealed class Grip(Vector2 position, Vector2 size, Visual visual, Action click, Action drag) : Control(position, size)
{
    /// <summary>Дальше этого мышь уже тащит, а не щёлкает.</summary>
    const float DragDistance = 5;

    Vector2? _pressedAt;

    public override Visual Visual { get; } = visual;
    protected override Vector2 Padding => Vector2.Zero;

    public override void Press(Vector2 point) => _pressedAt = point;

    public override void Drag(Vector2 point)
    {
        if (_pressedAt is not { } start || Vector2.Distance(point, start) < DragDistance) return;
        _pressedAt = null;
        drag();
    }

    public override void Release(Vector2? point)
    {
        bool isClick = _pressedAt is not null && point is { } at && Contains(at);
        _pressedAt = null;
        if (!isClick) return;
        Renew(); // второй щелчок двойного не должен открыть тот же файл ещё раз
        click();
    }
}

/// <summary>
/// Крестик: маленький кружок, который появляется вслед за курсором, а под ним самим белеет. На углу картинки вокруг него ещё и чёрный поясок:
/// картинка выглядит вырезанной, и крестик виден на любой.
/// </summary>
sealed class Cross : Control
{
    const float Diameter = 20, Belt = 2.5f, Arm = 3.4f, Thickness = 1.7f;

    readonly Compositor _compositor;
    readonly ShapeVisual _shape;
    readonly CompositionColorBrush _disc, _ink;
    readonly Color _color;
    readonly bool _hasBelt;
    readonly Action _click;
    bool _isRevealed = true, _isPressed;

    /// <param name="center">Середина кружка.</param>
    /// <param name="color">Цвет кружка, пока курсор не на нём.</param>
    public Cross(Painter painter, Vector2 center, Color color, bool hasBelt, Action click) : base(center - new Vector2(Diameter / 2), new(Diameter))
    {
        (_compositor, _color, _hasBelt, _click) = (painter.Compositor, color, hasBelt, click);
        (_disc, _ink) = (_compositor.CreateColorBrush(color), _compositor.CreateColorBrush(Palette.Ink));
        var size = new Vector2(Diameter + 2 * Belt);
        _shape = _compositor.CreateShapeVisual();
        (_shape.Size, _shape.Offset, _shape.CenterPoint) = (size, new(painter.Align(center - size / 2), 0), new(size / 2, 0));
    }

    public override Visual Visual => _shape;
    protected override Vector2 Padding => new(2);

    /// <summary>Проявляет крестик или прячет. Спрятанный, он всё равно на месте: курсор, который пришёл прямо к нему, его и покажет.</summary>
    public void Reveal(bool isRevealed)
    {
        if (_isRevealed == isRevealed) return;
        _isRevealed = isRevealed;
        Appear();
        _compositor.Fade(_shape, isRevealed ? 1 : 0, isRevealed ? 120 : 90);
    }

    /// <summary>Рисуется, только когда впервые понадобился: до большинства крестиков дело так и не доходит.</summary>
    protected override void Appear()
    {
        if (!_isRevealed || _shape.Shapes.Count > 0) return;
        var middle = _shape.Size / 2;
        if (_hasBelt) AddCircle(Diameter / 2 + Belt, _compositor.CreateColorBrush(Palette.Body));
        AddCircle(Diameter / 2, _disc);
        foreach (float slope in (ReadOnlySpan<float>)[Arm, -Arm])
        {
            var line = _compositor.CreateLineGeometry();
            (line.Start, line.End) = (middle - new Vector2(Arm, slope), middle + new Vector2(Arm, slope));
            var stroke = _compositor.CreateSpriteShape(line);
            (stroke.StrokeBrush, stroke.StrokeThickness, stroke.StrokeStartCap, stroke.StrokeEndCap) = (_ink, Thickness, CompositionStrokeCap.Round, CompositionStrokeCap.Round);
            _shape.Shapes.Add(stroke);
        }

        void AddCircle(float radius, CompositionBrush brush)
        {
            var circle = _compositor.CreateEllipseGeometry();
            (circle.Center, circle.Radius) = (middle, new(radius));
            var shape = _compositor.CreateSpriteShape(circle);
            shape.FillBrush = brush;
            _shape.Shapes.Add(shape);
        }
    }

    public override void Hover(bool isOver)
    {
        _compositor.Recolor(_disc, isOver ? Palette.Ink : _color, 100);
        _compositor.Recolor(_ink, isOver ? Palette.Body : Palette.Ink, 100);
    }

    public override void Press(Vector2 point) => SetPressed(true);
    public override void Drag(Vector2 point) => SetPressed(Contains(point));

    public override void Release(Vector2? point)
    {
        SetPressed(false);
        if (point is { } at && Contains(at)) _click();
    }

    void SetPressed(bool isPressed)
    {
        if (_isPressed == isPressed) return;
        _isPressed = isPressed;
        _compositor.Spring(_shape, "Scale", new(isPressed ? 0.85f : 1), new(0.28, 0.6));
    }
}

/// <summary>Слово, которое нажимают: отметка на шкале, «Сегодня», «Убрать все». Под курсором оно белеет.</summary>
sealed class WordButton : Control
{
    readonly ContainerVisual _container;
    readonly TextLabel _label;
    readonly string _text;
    readonly Vector2 _padding;
    readonly Action _click;
    Color _color = Palette.Quiet;
    bool _isOver;

    /// <param name="padding">На сколько зона, в которой слово отвечает на мышь, шире и выше его самого с каждой стороны.</param>
    public WordButton(Painter painter, Vector2 position, Vector2 size, Vector2 padding, TextStyle style, string text, Action click) : base(position, size)
    {
        (_text, _padding, _click) = (text, padding, click);
        _container = painter.Compositor.CreateContainerVisual();
        _label = new(painter, style, position, size);
        _container.Children.InsertAtTop(_label.Visual);
    }

    public override Visual Visual => _container;
    protected override Vector2 Padding => _padding;
    public float Width => Size.X;

    /// <summary>Переставляет слово.</summary>
    public void Place(Vector2 position)
    {
        if (position == Position) return;
        Position = position;
        _label.Place(position);
    }

    /// <param name="color">Каким слово написано, пока курсор не на нём.</param>
    /// <param name="isEnabled">false — слово сейчас просто подпись.</param>
    public void Set(Color color, bool isEnabled = true)
    {
        (_color, IsEnabled) = (color, isEnabled);
        Paint();
    }

    void Paint() => _label.Set(_text, _isOver && IsEnabled ? Palette.Ink : _color);

    public override void Hover(bool isOver)
    {
        _isOver = isOver;
        Paint();
    }

    public override void Release(Vector2? point)
    {
        if (IsEnabled && point is { } at && Contains(at)) _click();
    }
}

/// <summary>Капсула, которую заполняет уровень: такая же шкала, какой бывает сам остров.</summary>
abstract class GaugeControl : Control
{
    readonly Painter _painter;
    readonly Compositor _compositor;
    readonly ContainerVisual _container;
    readonly SpriteVisual _line;

    protected GaugeControl(Painter painter, Vector2 position, Vector2 size) : base(position, size)
    {
        (_painter, _compositor) = (painter, painter.Compositor);
        _container = _compositor.CreateContainerVisual();
        Gauge = new(painter, size);
        _container.Children.InsertAtTop(_line = painter.CreateSprite(_compositor.CreateColorBrush(Palette.Fill), default, size));
        _container.Children.InsertAtTop(Gauge.Visual);
        Place(position, size.X);
    }

    /// <summary>Переставляет шкалу. Высота её не меняется.</summary>
    public void Place(Vector2 position, float width)
    {
        var size = new Vector2(width, Size.Y);
        if (position == Position && size == Size && _container.Clip is not null) return;
        (Position, Size) = (position, size);
        _container.Offset = new(_painter.Align(position), 0);
        _container.Size = _line.Size = size;
        _container.Clip = _painter.CreateRoundClip(size, size.Y / 2);
        Gauge.Width = width;
    }

    public override Visual Visual => _container;
    protected Gauge Gauge { get; }

    protected void Add(TextLabel label) => Add(label.Visual);
    protected void Add(Visual visual) => _container.Children.InsertAtTop(visual);

    protected float FractionAt(Vector2 point) => Math.Clamp((point.X - Position.X) / Size.X, 0, 1);
}

/// <summary>Кнопка карточки: один значок или слово. Подложки у неё нет: под курсором значок подрастает, а слово белеет.</summary>
sealed class GlyphButton : Control
{
    /// <summary>Во сколько раз значок больше под курсором и меньше, пока его нажимают.</summary>
    const float Grown = 1.14f, Shrunk = 0.9f;

    readonly Compositor _compositor;
    readonly CompositionColorBrush _ink;
    readonly TextLabel? _label;
    readonly bool _isWord; // от увеличения буквы расплылись бы
    readonly Action _click;
    string _glyph = "";
    Color _color = Palette.Ink;
    bool _isOver, _isPressed;

    /// <param name="center">Середина кнопки.</param>
    /// <param name="glyph">Размер значка из шрифта.</param>
    /// <param name="draw">Рисует значок, которого в шрифте нет.</param>
    public GlyphButton(Painter painter, Vector2 center, Vector2 size, float glyph, Action click, Func<CompositionBrush, Visual>? draw = null) : this(painter, center, size, TextStyle.Icon(glyph), click, draw) { }

    /// <param name="style">Чем набран значок или слово.</param>
    public GlyphButton(Painter painter, Vector2 center, Vector2 size, TextStyle style, Action click, Func<CompositionBrush, Visual>? draw = null) : base(center - size / 2, size)
    {
        (_compositor, _click, _isWord) = (painter.Compositor, click, style.Font.StartsWith("Segoe UI"));
        _ink = _compositor.CreateColorBrush(Palette.Ink);
        var container = _compositor.CreateContainerVisual();
        container.Offset = new(painter.Align(Position), 0);
        container.Size = size;
        container.CenterPoint = new(size / 2, 0);
        if (draw is not null) container.Children.InsertAtTop(draw(_ink));
        else container.Children.InsertAtTop((_label = new(painter, style, new(0, _isWord ? -1 : 0), size, TextAlignment.Center)).Visual); // заглавные буквы Segoe стоят чуть ниже середины строки
        Visual = container;
    }

    public override Visual Visual { get; }
    protected override Vector2 Padding => Vector2.Zero;

    /// <summary>
    /// Кнопка переехала вместе с рядом, в котором стоит: картинку двигает сам ряд, а мышь должна искать её на новом месте.
    /// Первый миг она там не откликается: щелчок мог предназначаться тому, что было на этом месте раньше.
    /// </summary>
    public void Follow(Vector2 center)
    {
        Position = center - Size / 2;
        Renew();
    }

    /// <param name="glyph">Не нужен, если значок нарисован.</param>
    /// <param name="color">Каким он нарисован, пока курсор не на нём.</param>
    public void Set(string glyph, Color color, bool isEnabled = true)
    {
        bool wasEnabled = IsEnabled;
        (_glyph, _color, IsEnabled) = (glyph, color, isEnabled);
        Paint();
        if (_isOver && isEnabled != wasEnabled) Settle();
    }

    void Paint()
    {
        var color = !IsEnabled ? Palette.Faint : _isOver ? Palette.Ink : _color;
        _label?.Set(_glyph, color);
        if (_label is null && !_ink.Color.Equals(color)) _ink.Color = color;
    }

    Vector3 Rest => new(_isOver && IsEnabled && !_isWord ? Grown : 1);
    void Settle() => _compositor.Ease(Visual, "Scale", Rest, 150);

    public override void Hover(bool isOver)
    {
        if (_isOver == isOver) return;
        _isOver = isOver;
        Paint();
        Settle();
    }

    public override void Press(Vector2 point) => SetPressed(true);
    public override void Drag(Vector2 point) => SetPressed(Contains(point));

    public override void Release(Vector2? point)
    {
        SetPressed(false);
        if (IsEnabled && point is { } at && Contains(at)) _click();
    }

    void SetPressed(bool isPressed)
    {
        if (_isPressed == isPressed) return;
        _isPressed = isPressed;
        if (IsEnabled || !isPressed) _compositor.Spring(Visual, "Scale", isPressed ? new(Shrunk) : Rest, new(0.28, 0.6));
    }

    /// <summary>Подпрыгивает: щелчок что-то изменил.</summary>
    public void Pop()
    {
        Visual.StopAnimation("Scale");
        Visual.Scale = new(1.35f);
        _compositor.Spring(Visual, "Scale", Rest, new(0.35, 0.45));
    }
}

/// <summary>Место в треке: тонкая полоса между прошедшим и оставшимся временем. Под курсором она белеет: за неё можно тянуть.</summary>
sealed class SeekBar : GaugeControl
{
    public const float Height = 8;

    readonly Action<float> _changed;
    bool _isOver, _isDragging;

    /// <param name="changed">Пользователь выбрал место 0..1 и отпустил кнопку.</param>
    public SeekBar(Painter painter, Action<float> changed) : base(painter, default, new(1, Height)) => _changed = changed;

    protected override Vector2 Padding => new(4, 11);

    /// <summary>Куда пользователь тянет прямо сейчас.</summary>
    public float? Dragged { get; private set; }

    public void Set(float fraction, bool isEnabled)
    {
        IsEnabled = isEnabled;
        Gauge.SetColor((_isOver || _isDragging) && isEnabled ? Palette.Ink : Palette.Level);
        Gauge.Set(Dragged ?? fraction, animate: false);
    }

    public override void Hover(bool isOver) => _isOver = isOver;

    public override void Press(Vector2 point)
    {
        _isDragging = true;
        Drag(point);
    }

    public override void Drag(Vector2 point)
    {
        if (_isDragging && IsEnabled) Dragged = FractionAt(point);
    }

    public override void Release(Vector2? point)
    {
        var dragged = Dragged;
        Cancel();
        if (point is not null && dragged is { } value) _changed(value);
    }

    /// <summary>Трек сменился под рукой: отпустив кнопку, пользователь не должен перемотать уже следующий.</summary>
    public void Cancel() => (_isDragging, Dragged) = (false, null);
}
