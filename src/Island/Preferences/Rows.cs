using System.Numerics;
using Island.Interop;
using Island.Rendering;
using Island.Views;
using Windows.UI;
using Windows.UI.Composition;

namespace Island.Preferences;

/// <summary>Строки, которые лежат вместе на одной тёмной подложке; между ними тонкая черта.</summary>
sealed class RowGroup
{
    public const float Radius = 14;

    readonly Painter _painter;
    readonly Vector2 _position;
    readonly float _width;
    readonly SpriteVisual _back;
    readonly List<Row> _rows = [];

    public RowGroup(Painter painter, Vector2 position, float width)
    {
        (_painter, _position, _width) = (painter, position, width);
        Visual = painter.Compositor.CreateContainerVisual();
        Visual.Offset = new(painter.Align(position), 0);
        Visual.Children.InsertAtTop(_back = painter.CreateSprite(painter.Compositor.CreateColorBrush(Tones.Group), default, default));
    }

    public ContainerVisual Visual { get; }
    public float Bottom { get; private set; }

    public Row Add(float height, float reserve, Action? act)
    {
        float top = Bottom > 0 ? Bottom - _position.Y : 0;
        var row = new Row(_painter, _position + new Vector2(0, top), new(0, top), new(_width, height), reserve, act);
        _rows.Add(row);
        Visual.Children.InsertAtTop(row.Visual);
        if (top > 0) Visual.Children.InsertAtTop(CreateLine(_painter, new(Row.Inset, top), _width - Row.Inset));
        Show(_rows.Count);
        return row;
    }

    /// <summary>Черта толщиной ровно в пиксель экрана.</summary>
    public static SpriteVisual CreateLine(Painter painter, Vector2 position, float width) =>
        painter.CreateSprite(painter.Compositor.CreateColorBrush(Tones.Line), position, new(width, 1 / painter.Scale));

    /// <summary>Оставляет на виду столько первых строк.</summary>
    public void Show(int count)
    {
        float height = _rows.Take(count).Sum(row => row.Height);
        Bottom = _position.Y + height;
        if (_back.Size.Y == height) return;
        _back.Size = new(_width, height);
        Visual.Clip = _painter.CreateRoundClip(_back.Size, Radius);
    }
}

/// <summary>Строка: слева название и, если нужно, пояснение под ним, справа то, что меняют. Отвечает на щелчок целиком.</summary>
sealed class Row : Control
{
    /// <summary>Поле внутри строки.</summary>
    public const float Inset = 16;
    const float TitleHeight = 20, NoteHeight = 18, TagHeight = 18, TagSide = 6, TagRadius = 5, TagGap = 8;

    readonly Painter _painter;
    readonly ContainerVisual _container;
    readonly CompositionColorBrush _light;
    readonly TextLabel _title, _note;
    readonly Action? _act;
    SpriteVisual? _tag;
    CompositionDrawingSurface? _tagSurface;
    string _name = "", _word = "";
    float _top;
    bool _isOver, _isMarked, _isLit;

    /// <param name="position">Угол в координатах страницы: по ним строку находит мышь.</param>
    /// <param name="offset">Тот же угол там, где лежит картинка.</param>
    public Row(Painter painter, Vector2 position, Vector2 offset, Vector2 size, float reserve, Action? act) : base(position, size)
    {
        (_painter, _act) = (painter, act);
        _container = painter.Compositor.CreateContainerVisual();
        _container.Offset = new(painter.Align(offset), 0);
        _light = painter.Compositor.CreateColorBrush(Tones.Group);
        _container.Children.InsertAtTop(painter.CreateSprite(_light, default, size));
        float room = size.X - 2 * Inset - reserve;
        _title = new(painter, TextStyle.Body, new(Inset, 0), new(room, TitleHeight));
        _note = new(painter, TextStyle.Caption, new(Inset, 0), new(room, NoteHeight));
        Put(_title.Visual);
        Put(_note.Visual);
    }

    public override Visual Visual => _container;
    protected override Vector2 Padding => Vector2.Zero;

    public Vector2 Corner => Position;
    public float Height => Size.Y;
    public Stop? Stop { get; set; }
    /// <summary>Строка посветлела или потемнела: клавиши в ней должны остаться заметны.</summary>
    public Action<bool>? LitChanged { get; set; }

    /// <summary>Добавляет картинку; координаты — от угла строки.</summary>
    public void Put(Visual visual) => _container.Children.InsertAtTop(visual);

    /// <summary>Светлая и без курсора: здесь записывают клавиши или сюда дошли стрелками.</summary>
    public bool IsMarked
    {
        set
        {
            _isMarked = value;
            Recolor();
        }
    }

    public void Set(string title, string note = "", Color? noteColor = null)
    {
        // Хвосты букв пояснения свисают ниже, чем поднимаются заглавные буквы названия, поэтому две строки стоят на пиксель выше середины.
        float top = note.Length > 0 ? (Size.Y - TitleHeight - NoteHeight) / 2 - 1 : (Size.Y - TitleHeight) / 2;
        _title.Place(new(Inset, top));
        _note.Place(new(Inset, top + TitleHeight));
        _title.Set(title, Palette.Ink);
        _note.Set(note, noteColor ?? Tones.Quiet);
        (_name, _top) = (title, top);
        PlaceTag();
    }

    /// <summary>Ставит сразу за названием слово на плашке, такой же, как у клавиш: «BETA».</summary>
    public void Tag(string word)
    {
        _word = word;
        var size = new Vector2(MathF.Round((_painter.Measure(word, TextStyle.Small) + 2 * TagSide) * _painter.Scale), MathF.Round(TagHeight * _painter.Scale)); // края по целым пикселям
        _painter.SetSurface(_tag = _painter.CreateSprite(null, default, default), _tagSurface = _painter.CreateSurface(size, scale: 1));
        Put(_tag);
        PlaceTag();
        PaintTag();
    }

    void PlaceTag()
    {
        if (_tag is not null) _tag.Offset = new(_painter.Align(new(Inset + _painter.Measure(_name, TextStyle.Body) + TagGap, _top + (TitleHeight - TagHeight) / 2)), 0);
    }

    void PaintTag()
    {
        if (_tag is null) return;
        _painter.Paint(_tagSurface!, context =>
        {
            context.FillRoundedRectangle(Vector2.Zero, _tag.Size, TagRadius, (_isLit ? Tones.CapLit : Tones.Cap).ToVector());
            _painter.Write(context, _word, TextStyle.Small, Vector2.Zero, _tag.Size, Palette.Soft);
        });
    }

    public override void Hover(bool isOver)
    {
        _isOver = isOver;
        Recolor();
    }

    void Recolor()
    {
        bool isLit = _isOver || _isMarked;
        if (isLit == _isLit) return;
        _isLit = isLit;
        _painter.Compositor.Recolor(_light, isLit ? Tones.GroupLit : Tones.Group, 120);
        PaintTag();
        LitChanged?.Invoke(isLit);
    }

    public override void Release(Vector2? point)
    {
        if (point is { } at && Contains(at)) _act?.Invoke();
    }
}

static class Motion
{
    extension(Compositor compositor)
    {
        /// <summary>Плавно переставляет картинку. Это не пружина: предмет может исчезнуть и сразу, см. Animations.</summary>
        public void Glide(Visual target, Vector2 to)
        {
            var move = compositor.CreateVector3KeyFrameAnimation();
            move.InsertKeyFrame(1, new(to, 0), compositor.CreateCubicBezierEasingFunction(new(0.2f, 0.8f), new(0.2f, 1)));
            move.Duration = TimeSpan.FromMilliseconds(180);
            target.StartAnimation("Offset", move);
        }
    }
}
