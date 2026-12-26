using System.Numerics;
using Island.Interop;
using Island.Rendering;
using Windows.UI;
using Windows.UI.Composition;

namespace Island.Views;

/// <summary>
/// Число или слово под курсором среди многих, которые нарисованы одной картинкой: поверх прежнего встаёт такое же, но крупнее. Своя надпись у каждой клетки заняла бы больше памяти.
/// </summary>
sealed class Lens
{
    /// <summary>С какой доли своего размера надпись начинает расти.</summary>
    const float Start = 0.78f;

    readonly Painter _painter;
    readonly ContainerVisual _container;
    readonly TextLabel _label;
    readonly Vector2 _size;
    Vector2? _middle;

    /// <param name="size">Клетка, посередине которой оно стоит.</param>
    /// <param name="cover">Сколько клетки, считая сверху, занимает прежняя надпись: её нужно закрыть.</param>
    public Lens(Painter painter, Vector2 size, float cover, TextStyle style)
    {
        (_painter, _size) = (painter, size);
        _container = painter.Compositor.CreateContainerVisual();
        (_container.Size, _container.CenterPoint, _container.IsVisible) = (size, new(size / 2, 0), false);
        _container.Children.InsertAtTop(painter.CreateSprite(painter.Compositor.CreateColorBrush(Palette.Body), default, new(size.X, cover)));
        _label = new(painter, style, default, size, TextAlignment.Center);
        _container.Children.InsertAtTop(_label.Visual);
    }

    public Visual Visual => _container;

    /// <param name="middle">Середина клетки.</param>
    public void Show(string text, Color color, Vector2 middle)
    {
        _label.Set(text, color);
        if (middle == _middle) return;
        _middle = middle;
        _container.Offset = new(_painter.Align(middle - _size / 2), 0);
        _container.IsVisible = true;
        _container.StopAnimation("Scale");
        _container.Scale = new(Start);
        _painter.Compositor.Ease(_container, "Scale", new(1), 150);
    }

    public void Hide()
    {
        _middle = null;
        _container.IsVisible = false;
    }
}
