using System.Numerics;
using Island.Core;
using Island.Core.Dock;
using Island.Rendering;
using Windows.UI.Composition;

namespace Island.Dock;

/// <summary>
/// Тело панели: тёмное стекло, за которым размыто то, что под ним. Спрятанная, она уходит вниз за край экрана вся целиком.
/// Анимируются только размер и место, остальное привязано к ним выражениями: как и у <see cref="Capsule"/>, все кадры считает DWM.
/// </summary>
sealed class DockBody : IShape
{
    /// <summary>Настолько ниже края экрана лежит спрятанная панель: пружина покачивается, и показываться при этом ничего не должно.</summary>
    const float Depth = 6;

    readonly Compositor _compositor;
    readonly CompositionPropertySet _state; // Size — размер тела; Place — ширина ряда значков и высота над краем экрана; Side — ширина правой части ряда
    readonly SizeSpring _size, _place;
    readonly SpriteVisual _glass, _call;
    readonly CompositionColorBrush _tint;
    readonly ContainerVisual _content;
    bool _isLit, _isCalling, _isTransparent = true, _isOverWindow;

    /// <param name="foot">Середина нижнего края экрана.</param>
    /// <param name="row">Ширина ряда значков.</param>
    public DockBody(Painter painter, Vector2 foot, float row)
    {
        _compositor = painter.Compositor;
        (_size, _place) = (new(new(row, DockLayout.Height)), new(new(row, RiseOf(DockMode.Hidden))));
        _state = _compositor.CreatePropertySet();
        _state.InsertVector2("Size", _size.Target);
        _state.InsertVector2("Place", _place.Target);
        _state.InsertScalar("Side", 0);

        Visual = _compositor.CreateContainerVisual();
        Bind(Visual, "Offset", $"Vector3({foot.X} - s.Size.X / 2, {foot.Y} - s.Place.Y - s.Size.Y, 0)");
        const int radius = (int)DockLayout.Height / 2;
        Add(Shadow.CreateLayer(painter, this, 2 * (radius + Shadow.Reach) + 1, 2 * radius, radius, $"Clamp((s.Place.Y + 10) / {10 + DockLayout.Gap}, 0, 1)"));

        var body = _compositor.CreateContainerVisual();
        const string corner = "s.Size.Y / 2";
        body.Clip = Glass.CreateClip(_compositor, this, corner);
        body.Children.InsertAtTop(_glass = Glass.CreateFill(_compositor, this, null));
        body.Children.InsertAtTop(Glass.CreateFill(_compositor, this, _tint = _compositor.CreateColorBrush()));
        Add(body);
        Add(Glass.CreateEdge(painter, this, corner));

        _content = _compositor.CreateContainerVisual();
        Bind(_content, "Size", "s.Size");
        _content.Clip = Glass.CreateClip(_compositor, this, corner);
        _content.Opacity = 0;
        (Left, Right) = (_compositor.CreateContainerVisual(), _compositor.CreateContainerVisual());
        const string middle = "(s.Size.Y - 48) / 2";
        // Когда программа добавилась, половины ряда расходятся вместе с краями.
        Bind(Left, "Offset", $"Vector3((s.Size.X - s.Place.X) / 2, {middle}, 0)");
        Bind(Right, "Offset", $"Vector3((s.Size.X + s.Place.X) / 2 - s.Side, {middle}, 0)");
        _content.Children.InsertAtTop(Right);
        _content.Children.InsertAtTop(Left);
        Add(_content);

        // Сама панель в это время за краем экрана, а знак стоит у самого края.
        var size = new Vector2(30, 2);
        _call = painter.CreateSprite(_compositor.CreateColorBrush(Palette.Amber), default, size);
        _call.Clip = painter.CreateRoundClip(size, 1);
        _call.Opacity = 0;
        Bind(_call, "Offset", $"Vector3(s.Size.X / 2 - {size.X / 2}, s.Size.Y + s.Place.Y - {size.Y + 1}, 0)");
        Add(_call);
        _tint.Color = Shade;
        SetTransparent(true);
    }

    public ContainerVisual Visual { get; }

    /// <summary>Левая часть ряда: «Пуск», поиск, программы.</summary>
    public ContainerVisual Left { get; }
    /// <summary>Правая часть, от черты до часов. Она стоит у правого края.</summary>
    public ContainerVisual Right { get; }

    /// <summary>Ширина правой части.</summary>
    public float Side { set => _state.InsertScalar("Side", value); }

    void Add(Visual visual) => Visual.Children.InsertAtTop(visual);

    public void Bind(CompositionObject target, string property, string expression)
    {
        var animation = _compositor.CreateExpressionAnimation(expression);
        animation.SetReferenceParameter("s", _state);
        target.StartAnimation(property, animation);
    }

    /// <summary>Прозрачность выключают в параметрах Windows, и панель слушается этого, как и сама Windows.</summary>
    public void SetTransparent(bool isTransparent)
    {
        if (isTransparent && _glass.Brush is null) _glass.Brush = Glass.CreateBackdrop(_compositor);
        _glass.IsVisible = _isTransparent = isTransparent;
        _compositor.Recolor(_tint, Shade, 160);
    }

    /// <summary>Под панелью теперь окно, а не обои, или наоборот.</summary>
    public void SetOverWindow(bool isOverWindow)
    {
        if (isOverWindow == _isOverWindow) return;
        _isOverWindow = isOverWindow;
        _compositor.Recolor(_tint, Shade, 260);
    }

    Windows.UI.Color Shade => Glass.ShadeOf(_isTransparent, _isOverWindow);

    static float RiseOf(DockMode mode) => mode == DockMode.Out ? DockLayout.Gap : -DockLayout.Height - Depth;

    /// <summary>Ведёт тело туда, где ему быть. Повторный вызов с тем же ничего не делает.</summary>
    /// <param name="row">Ширина ряда значков.</param>
    public void Show(DockMode mode, float row, double now)
    {
        bool isOut = mode == DockMode.Out;
        var settings = isOut ? SpringSettings.Expand : SpringSettings.Collapse;
        Move("Size", _size, new(row, DockLayout.Height));
        Move("Place", _place, new(row, RiseOf(mode)));
        if (isOut && !_isLit) _compositor.Fade(_content, 1, 200, delay: 70); // в первый раз значки ещё только рисуются
        _isLit |= isOut;

        void Move(string property, SizeSpring spring, Vector2 to)
        {
            if (to == spring.Target) return;
            var motion = _compositor.CreateSpringVector2Animation();
            (motion.FinalValue, motion.InitialVelocity) = (to, spring.Retarget(now, to, settings));
            (motion.Period, motion.DampingRatio) = (Animations.SpringPeriod(settings.Response), (float)settings.Damping);
            _state.StartAnimation(property, motion);
        }
    }

    /// <summary>Пока панель спрятана, о программе, которая просит внимания, говорит янтарная черта у края экрана.</summary>
    public void Call(bool isCalling)
    {
        if (isCalling == _isCalling) return;
        _isCalling = isCalling;
        _compositor.Fade(_call, isCalling ? 1 : 0, 260);
    }
}
