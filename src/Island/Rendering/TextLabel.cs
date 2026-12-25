using System.Numerics;
using Island.Interop;
using Windows.UI;
using Windows.UI.Composition;

namespace Island.Rendering;

/// <summary>Одна строка текста или значок. Перерисовывается, только если текст или цвет действительно изменились.</summary>
sealed class TextLabel
{
    /// <summary>
    /// Поверхность занимает место самого текста, а не всё отведённое ему: кнопки большие, а числа и слова в них короткие.
    /// Растёт она такими шагами, чтобы не менять её из-за каждой буквы. В пикселях экрана.
    /// </summary>
    const int Step = 16;
    /// <summary>Края букв чуть выходят за их размеры.</summary>
    const float Overhang = 3;

    readonly Painter _painter;
    readonly TextStyle _style;
    readonly TextAlignment _alignment;
    readonly Vector2 _size;
    CompositionDrawingSurface? _surface;
    Vector2 _position; // угол отведённого места
    Vector2 _room;     // величина поверхности в пикселях экрана
    string _text = "";
    bool _isLong;
    Color _color;

    public TextLabel(Painter painter, TextStyle style, Vector2 position, Vector2 size, TextAlignment alignment = TextAlignment.Left)
    {
        (_painter, _style, _position, _size, _alignment) = (painter, style, position, size, alignment);
        Visual = painter.CreateSprite(null, position, default);
    }

    /// <summary>Двигает её <see cref="Place"/>: картинка меньше отведённого ей места и стоит не в самом его углу.</summary>
    public SpriteVisual Visual { get; }

    /// <summary>Каким шрифтом набрать строку, которая начинается с цифры: «Сегодня» — словами, а «15:51» на том же месте — числом.</summary>
    public TextStyle? Figures { get; init; }

    /// <summary>Чем набрать строку, которая не помещается: пусть лучше будет мельче, чем без конца.</summary>
    public TextStyle? Compact { get; init; }

    /// <summary>Переставляет отведённое надписи место.</summary>
    public void Place(Vector2 position)
    {
        _position = position;
        Visual.Offset = new(_painter.Align(position) + Inset, 0);
    }

    public void Set(string text, Color color)
    {
        if (text == _text && color.Equals(_color)) return;
        (_text, _color, _isLong) = (text, color, Compact is not null && text.Length > 0 && _painter.Measure(text, _style) > _size.X);
        if (_surface is null && text.Length == 0) return; // многим надписям показывать пока нечего, и память на них не тратится
        var needed = text.Length > 0 ? Vector2.Max(_room, NeededRoom()) : _room;
        if (needed != _room)
        {
            _room = needed;
            if (_surface is null) _painter.SetSurface(Visual, _surface = _painter.CreateSurface(needed, scale: 1));
            else _painter.Resize(Visual, _surface, needed);
            Place(_position);
        }
        _painter.Paint(_surface!, Paint);
    }

    TextStyle Style => _isLong ? Compact!.Value : Figures is { } figures && char.IsAsciiDigit(_text[0]) ? figures : _style;

    /// <summary>Отведённое место в целых пикселях экрана.</summary>
    Vector2 Full => new(MathF.Ceiling(_size.X * _painter.Scale), MathF.Ceiling(_size.Y * _painter.Scale));

    /// <summary>На сколько поверхность отступает от угла отведённого места. Это целое число пикселей, поэтому буквы ложатся туда же, куда и без неё.</summary>
    Vector2 Inset
    {
        get
        {
            var spare = Full - _room;
            return new Vector2(_alignment switch { TextAlignment.Left => 0, TextAlignment.Right => spare.X, _ => spare.X / 2 }, _style.IsWrapped ? 0 : spare.Y / 2) / _painter.Scale;
        }
    }

    Vector2 NeededRoom()
    {
        using var layout = _painter.Layout(_text, Style, _size, _alignment);
        var (full, text) = (Full, (layout.Size + new Vector2(2 * Overhang)) * _painter.Scale);
        return new(Fit(text.X, full.X, isMiddle: _alignment == TextAlignment.Center), Fit(text.Y, full.Y, isMiddle: !_style.IsWrapped));

        static float Fit(float needed, float full, bool isMiddle)
        {
            float room = MathF.Min(full, MathF.Ceiling(needed / Step) * Step);
            return isMiddle && (full - room) % 2 != 0 ? room + 1 : room; // иначе середины не совпали бы на полпикселя
        }
    }

    void Paint(DrawingContext context)
    {
        if (_text.Length > 0) _painter.Write(context, _text, Style, -Inset, _size, _color, _alignment);
    }
}
