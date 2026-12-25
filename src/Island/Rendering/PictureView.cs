using System.Numerics;
using Island.Core;
using Island.Interop;
using Windows.UI;
using Windows.UI.Composition;

namespace Island.Rendering;

/// <summary>Квадратная картинка со скруглёнными углами: обложка, значок программы, миниатюра. Пока её нет — значок на цветном фоне.</summary>
sealed class PictureView
{
    readonly Painter _painter;
    readonly float _size, _inset;
    CompositionDrawingSurface? _surface;
    CompositionBrush? _pictureBrush;
    CompositionColorBrush? _background; // одноцветному фону своя поверхность не нужна, только значку на нём
    TextLabel? _glyph;
    (Picture? Picture, string Glyph, Color Background) _content;

    /// <param name="inset">Значок, у которого края прозрачные, на столько меньше квадрата и лежит на подложке: рядом с фотографиями все квадраты тогда одинаковые. 0 — занимает его весь, а подложки нет.</param>
    public PictureView(Painter painter, Vector2 position, float size, float radius, float inset = 0)
    {
        (_painter, _size, _inset) = (painter, size, inset);
        Visual = painter.CreateSprite(null, position, new(size));
        Visual.Clip = painter.CreateRoundClip(new(size), radius);
    }

    public SpriteVisual Visual { get; }

    /// <param name="glyph">Значок на случай, если картинки нет.</param>
    public void Set(Picture? picture, string glyph, Color? background = null)
    {
        var content = (picture, glyph, background ?? Palette.Fill);
        bool isInset = _inset > 0 && picture is { IsFull: false };
        if (_content.Glyph is not null && ReferenceEquals(picture, _content.Picture) && (picture is not null && !isInset || content == _content)) return;
        _content = content;
        if (_glyph is not null) _glyph.Visual.IsVisible = picture is null;
        if (picture is not null)
        {
            if (_surface is null) _pictureBrush = _painter.CreateBrush(_surface = _painter.CreateSurface(new(_size)));
            Visual.Brush = _pictureBrush;
            Visual.Size = new Vector2((float)_surface.Size.Width) / _painter.Scale; // пиксель в пиксель, см. Painter.SetSurface
            _painter.Paint(_surface, context =>
            {
                if (isInset) context.FillRoundedRectangle(default, Visual.Size, 0, content.Item3.ToVector());
                float inset = isInset ? _inset : 0;
                context.DrawPixels(picture.Pixels, picture.Size, picture.Size, new(inset), new(_size - 2 * inset));
            });
            return;
        }
        var color = content.Item3;
        Visual.Brush = _background ??= _painter.Compositor.CreateColorBrush(color);
        Visual.Size = new(_size);
        if (!_background.Color.Equals(color)) _background.Color = color;
        if (_glyph is null)
        {
            _glyph = new(_painter, TextStyle.Icon(MathF.Round(_size * 0.5f)), default, new(_size), TextAlignment.Center);
            Visual.Children.InsertAtTop(_glyph.Visual);
        }
        _glyph.Set(glyph, color.A < 255 ? Palette.Quiet : Palette.On(color));
    }
}
