using System.Numerics;
using Island.Rendering;
using Windows.UI.Composition;

namespace Island.Views;

/// <summary>Громкость, яркость или короткий ответ на раскрытой карточке: значок и тонкая полоса или слова в её нижнем поле, где всегда свободно.</summary>
sealed class LevelLine
{
    const float Width = 120, Height = 4, IconSize = 12, Gap = 7, Bottom = 11, MaxTextWidth = 320;

    readonly Painter _painter;
    readonly TextLabel _icon, _text;
    readonly ContainerVisual _bar;
    readonly Gauge _gauge;
    float _width = Width;

    public LevelLine(Painter painter)
    {
        _painter = painter;
        Visual = painter.Compositor.CreateContainerVisual();
        Visual.Opacity = 0;
        var size = new Vector2(Width, Height);
        var bar = _bar = painter.Compositor.CreateContainerVisual();
        bar.Offset = new(IconSize + Gap, -Height / 2, 0);
        bar.Size = size;
        bar.Clip = painter.CreateRoundClip(size, Height / 2);
        _gauge = new(painter, size);
        bar.Children.InsertAtTop(painter.CreateSprite(painter.Compositor.CreateColorBrush(Palette.Fill), default, size));
        bar.Children.InsertAtTop(_gauge.Visual);
        _icon = new(painter, TextStyle.Icon(IconSize), new(0, -9), new(IconSize + 3, 18));
        _text = new(painter, TextStyle.Caption, new(IconSize + Gap, -10), new(MaxTextWidth + 4, 18));
        foreach (var visual in (ReadOnlySpan<Visual>)[bar, _icon.Visual, _text.Visual]) Visual.Children.InsertAtTop(visual);
    }

    public ContainerVisual Visual { get; }

    public void Set(string icon, float level, bool isOff)
    {
        _icon.Set(icon, isOff ? Palette.Quiet : Palette.Ink);
        _gauge.SetColor(isOff ? Palette.Level : Palette.Ink);
        _gauge.Set(level, animate: false);
        (_bar.IsVisible, _text.Visual.IsVisible, _width) = (true, false, Width);
    }

    public void Set(string icon, string text)
    {
        text = _painter.Shorten(text, TextStyle.Caption, MaxTextWidth);
        _icon.Set(icon, Palette.Ink);
        _text.Set(text, Palette.Ink);
        (_bar.IsVisible, _text.Visual.IsVisible, _width) = (false, true, _painter.Measure(text, TextStyle.Caption));
    }

    /// <param name="height">Высота карточки.</param>
    public void Place(float height) => Visual.Offset = new(_painter.Align(new((Card.Width - IconSize - Gap - _width) / 2, height - Bottom)), 0);
}
