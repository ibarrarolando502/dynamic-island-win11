using System.Numerics;
using Island.Rendering;
using Windows.UI.Composition;

namespace Island.Dock;

/// <summary>Кусочек стекла поверх карточки или рядом с ней: меню, подпись. Обрезка карточки на него не действует, а размер у него один на всю жизнь.</summary>
sealed class GlassPlate
{
    readonly Compositor _compositor;
    readonly CardBody _frame;
    readonly bool _isMenu;
    readonly SpriteVisual _glass;
    readonly CompositionColorBrush _tint;

    /// <param name="frame">Тело карточки: стекло здесь такое же.</param>
    /// <param name="isMenu">Лежит поверх самой карточки: чуть темнее её и с тенью, иначе они слились бы.</param>
    public GlassPlate(Painter painter, CardBody frame, Vector2 size, float radius, bool isMenu)
    {
        (_compositor, _frame, _isMenu) = (painter.Compositor, frame, isMenu);
        Visual = _compositor.CreateContainerVisual();
        Visual.Size = size;
        Content = _compositor.CreateContainerVisual();
        if (isMenu)
        {
            var under = painter.CreateSprite(_compositor.CreateColorBrush(Palette.Body), new(radius / 2), size - new Vector2(radius)); // само под стеклом не видно, но от него тень
            var shadow = _compositor.CreateDropShadow();
            (shadow.Color, shadow.BlurRadius, shadow.Opacity) = (Palette.Body, 30, 0.6f);
            under.Shadow = shadow;
            Add(under);
        }
        _glass = painter.CreateSprite(frame.IsTransparent ? Glass.CreateBackdrop(_compositor) : null, default, size); // оно показывает то, что за окном, и карточку под собой закрывает
        var shade = painter.CreateSprite(_tint = _compositor.CreateColorBrush(Shade), default, size);
        (_glass.Clip, shade.Clip) = (painter.CreateRoundClip(size, radius), painter.CreateRoundClip(size, radius));
        foreach (var part in (ReadOnlySpan<Visual>)[_glass, shade, Glass.CreatePlateEdge(painter, size, radius, isMenu), Content]) Add(part);

        void Add(Visual part)
        {
            part.Opacity = 0;
            Visual.Children.InsertAtTop(part);
        }
    }

    public ContainerVisual Visual { get; }
    public ContainerVisual Content { get; }

    Windows.UI.Color Shade => _isMenu ? Glass.ShadeOfMenu(_frame.IsTransparent, _frame.IsOverWindow) : Glass.ShadeOf(_frame.IsTransparent, _frame.IsOverWindow);

    /// <summary>Карточка потемнела, посветлела или перестала быть стеклом: этот кусочек меняется вместе с ней.</summary>
    public void Reshade()
    {
        if (_frame.IsTransparent) _glass.Brush ??= Glass.CreateBackdrop(_compositor);
        _glass.IsVisible = _frame.IsTransparent;
        _compositor.Recolor(_tint, Shade, 260);
    }

    /// <summary>Проявляет или гасит, по частям: см. <see cref="Glass.CreateBackdrop"/>.</summary>
    public void Fade(float to, int milliseconds, int delay = 0)
    {
        foreach (var part in Visual.Children) _compositor.Fade(part, to, milliseconds, delay);
    }
}
