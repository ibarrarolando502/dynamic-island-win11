using System.Numerics;
using Island.Core;
using Island.Rendering;
using Windows.UI.Composition;

namespace Island.Dock;

/// <summary>
/// Тело карточки над панелью: такое же стекло, как у неё самой. Стоит на середине нижнего края и растёт вверх и в стороны.
/// Анимируется одно значение — размер, остальное привязано к нему выражениями: как и у <see cref="DockBody"/>, все кадры считает DWM.
/// </summary>
sealed class CardBody : IShape
{
    readonly Compositor _compositor;
    readonly CompositionPropertySet _state; // Size — размер тела
    readonly ContainerVisual _shadow;
    readonly SpriteVisual _glass, _shade;
    readonly ShapeVisual _edge;
    readonly CompositionColorBrush _tint;
    bool _isTransparent, _isOverWindow;

    public CardBody(Painter painter, Vector2 size, int radius, bool isTransparent)
    {
        (_compositor, _isTransparent) = (painter.Compositor, isTransparent);
        _state = _compositor.CreatePropertySet();
        _state.InsertVector2("Size", size);
        Visual = _compositor.CreateContainerVisual();
        Bind(Visual, "Offset", "Vector3(-s.Size.X / 2, -s.Size.Y, 0)");

        _shadow = _compositor.CreateContainerVisual();
        const int low = 38; // у названия в одно слово тени нет: она была бы больше его самого
        int side = 2 * (radius + 14) + 1;
        _shadow.Children.InsertAtTop(Shadow.CreateLayer(painter, this, side, side, radius, $"Clamp((s.Size.Y - {low}) / 46, 0, 1)"));
        string corner = $"Min(s.Size.Y / 2, {radius})";
        var body = _compositor.CreateContainerVisual();
        body.Clip = Glass.CreateClip(_compositor, this, corner);
        body.Children.InsertAtTop(_glass = Glass.CreateFill(_compositor, this, isTransparent ? Glass.CreateBackdrop(_compositor) : null));
        body.Children.InsertAtTop(_shade = Glass.CreateFill(_compositor, this, _tint = _compositor.CreateColorBrush(Shade)));
        _edge = Glass.CreateEdge(painter, this, corner);
        Content = _compositor.CreateContainerVisual();
        Bind(Content, "Size", "s.Size");
        Content.Clip = Glass.CreateClip(_compositor, this, corner);
        Over = _compositor.CreateContainerVisual();
        foreach (var part in (ReadOnlySpan<Visual>)[_shadow, body, _edge, Content, Over]) Visual.Children.InsertAtTop(part);
    }

    public ContainerVisual Visual { get; }
    /// <summary>Сюда кладётся содержимое; за край тела оно не выйдет.</summary>
    public ContainerVisual Content { get; }
    /// <summary>А сюда то, что само из стекла и лежит поверх содержимого. Обрезки здесь нет: скруглённая внутри скруглённой заставила бы рисовать его отдельно, и за ним ничего не было бы видно.</summary>
    public ContainerVisual Over { get; }

    /// <summary>Стекло потемнело, посветлело или перестало быть стеклом.</summary>
    public event Action? Shaded;
    public bool IsTransparent => _isTransparent;
    public bool IsOverWindow => _isOverWindow;
    Windows.UI.Color Shade => Glass.ShadeOf(_isTransparent, _isOverWindow);

    /// <summary>Привязывает свойство к размеру тела; в выражении он доступен как s.Size.</summary>
    public void Bind(CompositionObject target, string property, string expression)
    {
        var animation = _compositor.CreateExpressionAnimation(expression);
        animation.SetReferenceParameter("s", _state);
        target.StartAnimation(property, animation);
    }

    /// <summary>Слой для стекла поверх карточки: начало у него в её левом верхнем углу.</summary>
    /// <param name="size">Размер карточки.</param>
    public ContainerVisual AddLayer(Vector2 size)
    {
        var layer = _compositor.CreateContainerVisual();
        Bind(layer, "Offset", $"Vector3((s.Size.X - {size.X}) / 2, s.Size.Y - {size.Y}, 0)");
        Over.Children.InsertAtTop(layer);
        return layer;
    }

    /// <summary>Ставит размер сразу: карточки сейчас не видно.</summary>
    public void Set(Vector2 size)
    {
        // Остановить пружину и вписать размер недостаточно: если она ещё качалась, вписанное пропадает, и тело остаётся прежним. А новое движение сменяет прежнее наверняка.
        var jump = _compositor.CreateVector2KeyFrameAnimation();
        jump.InsertKeyFrame(1, size);
        jump.Duration = TimeSpan.FromMilliseconds(1);
        _state.StartAnimation("Size", jump);
    }

    public void Animate(Vector2 to, Vector2 velocity, SpringSettings settings)
    {
        var spring = _compositor.CreateSpringVector2Animation();
        (spring.FinalValue, spring.InitialVelocity) = (to, velocity); // сам DWM при смене цели начинает с нулевой скорости
        (spring.Period, spring.DampingRatio) = (Animations.SpringPeriod(settings.Response), (float)settings.Damping);
        _state.StartAnimation("Size", spring);
    }

    /// <summary>Проявляет карточку или гасит, по частям: см. <see cref="Glass.CreateBackdrop"/>.</summary>
    public void Fade(float to, int milliseconds)
    {
        foreach (var part in (ReadOnlySpan<Visual>)[_shadow, _glass, _shade, _edge, Content]) _compositor.Fade(part, to, milliseconds);
    }

    /// <summary>Прозрачность выключают в параметрах Windows.</summary>
    public void SetTransparent(bool isTransparent)
    {
        if (isTransparent == _isTransparent) return;
        if (isTransparent && _glass.Brush is null) _glass.Brush = Glass.CreateBackdrop(_compositor);
        _glass.IsVisible = _isTransparent = isTransparent;
        _compositor.Recolor(_tint, Shade, 160);
        Shaded?.Invoke();
    }

    /// <summary>Под карточкой окно, а не обои, или наоборот.</summary>
    /// <param name="isAtOnce">Она только открывается, и меняться на глазах нечему.</param>
    public void SetOverWindow(bool isOverWindow, bool isAtOnce)
    {
        if (isOverWindow == _isOverWindow) return;
        _isOverWindow = isOverWindow;
        _compositor.Recolor(_tint, Shade, isAtOnce ? 1 : 260);
        Shaded?.Invoke();
    }
}
