using System.Numerics;
using Island.Core;
using Windows.UI;
using Windows.UI.Composition;

namespace Island.Rendering;

/// <summary>То, к размеру чего привязывают остальное; в выражении он доступен как s.Size.</summary>
interface IShape
{
    void Bind(CompositionObject target, string property, string expression);
}

/// <summary>
/// Тело острова. Анимируется одно значение — размер: пружину для него считает DWM, а положение, контур, тень и обрезка содержимого
/// привязаны к нему выражениями. Поэтому они не расходятся, и приложение не рисует ни одного кадра само.
/// </summary>
sealed class Capsule : IShape
{
    public const int CompactHeight = 38;
    public const float MaxRadius = 42;

    /// <summary>Самая малая высота, для которой построен контур, с запасом на отскок.</summary>
    const float MinHeight = 20;

    readonly Compositor _compositor;
    readonly CompositionPropertySet _state;
    readonly Vector2 _limit;

    /// <param name="center">Середина верхнего края капсулы.</param>
    /// <param name="limit">Больше капсула не бывает даже на отскоке: на такой размер рассчитан её контур.</param>
    public Capsule(Painter painter, Vector2 center, Vector2 size, Vector2 limit)
    {
        (_compositor, _limit) = (painter.Compositor, limit);
        _state = _compositor.CreatePropertySet();
        _state.InsertVector2("Size", size);

        Visual = _compositor.CreateContainerVisual();
        Bind(Visual, "Offset", $"Vector3({center.X} - s.Size.X / 2, {center.Y}, 0)");
        Shadow = Rendering.Shadow.Create(painter, this);
        Visual.Children.InsertAtTop(Shadow);
        Visual.Children.InsertAtTop(CreateBody(painter.Scale));

        Content = _compositor.CreateContainerVisual();
        Bind(Content, "Size", "s.Size");
        Content.Clip = CreateContentClip();
        Visual.Children.InsertAtTop(Content);
    }

    public ContainerVisual Visual { get; }

    /// <summary>Тень; нижняя картинка в ней принадлежит свёрнутой капсуле, верхняя раскрытой.</summary>
    public ContainerVisual Shadow { get; }

    /// <summary>Сюда кладётся содержимое; за край капсулы оно не выйдет.</summary>
    public ContainerVisual Content { get; }

    public void Animate(Vector2 to, Vector2 velocity, SpringSettings settings) => Animate(_state, to, velocity, settings);

    /// <summary>Меняет размер содержимого тем же движением, что и у капсулы.</summary>
    public void AnimateContent(Visual content, Vector2 to, Vector2 velocity, SpringSettings settings) => Animate(content, to, velocity, settings);

    void Animate(CompositionObject target, Vector2 to, Vector2 velocity, SpringSettings settings)
    {
        var spring = _compositor.CreateSpringVector2Animation();
        spring.FinalValue = to;
        spring.InitialVelocity = velocity; // сам DWM при смене цели начинает с нулевой скорости
        spring.Period = Animations.SpringPeriod(settings.Response);
        spring.DampingRatio = (float)settings.Damping;
        target.StartAnimation("Size", spring);
    }

    /// <summary>Привязывает свойство к размеру капсулы; в выражении он доступен как s.Size.</summary>
    public void Bind(CompositionObject target, string property, string expression)
    {
        var animation = _compositor.CreateExpressionAnimation(expression);
        animation.SetReferenceParameter("s", _state);
        target.StartAnimation(property, animation);
    }

    ShapeVisual CreateBody(float scale)
    {
        var body = _compositor.CreateShapeVisual();
        body.Size = Vector2.Max(new(1200, 400), _limit); // только граница видимой области
        AddLayer(body, Palette.Edge, inset: 0);
        AddLayer(body, Palette.Body, inset: MathF.Floor(scale) / scale); // кромка в целое число пикселей экрана, иначе она мутная
        return body;
    }

    /// <summary>Левый край, правый край и середина одним цветом. Слои непрозрачные, поэтому небольшое перекрытие убирает швы.</summary>
    void AddLayer(ShapeVisual body, Color color, float inset)
    {
        const float cap = CapsuleOutline.CapWidth, overlap = 1;
        var brush = _compositor.CreateColorBrush(color);

        var outline = _compositor.CreatePathGeometry(CapsuleOutline.CreatePath(CompactHeight, MaxRadius));
        var morph = _compositor.CreatePathKeyFrameAnimation();
        // Время не идёт: положение анимации задаёт высота капсулы. Но DWM округляет его до миллисекунды длительности,
        // и при коротком отрезке контур заметно, на доли пикселя, расходился бы с серединой.
        morph.Duration = TimeSpan.FromHours(1);
        CapsuleOutline.AddKeyFrames(morph, MaxRadius - inset, MinHeight - 2 * inset, _limit.Y - 2 * inset);
        var controller = _compositor.CreateAnimationController();
        controller.Pause();
        outline.StartAnimation("Path", morph, controller);
        Bind(controller, "Progress", $"Clamp((s.Size.Y - {MinHeight}) / {_limit.Y - MinHeight}, 0, 1)");

        var left = _compositor.CreateSpriteShape(outline);
        left.FillBrush = brush;
        left.Offset = new(inset);
        body.Shapes.Add(left);

        var right = _compositor.CreateSpriteShape(outline);
        right.FillBrush = brush;
        right.Scale = new(-1, 1);
        Bind(right, "Offset", $"Vector2(s.Size.X - {inset}, {inset})");
        body.Shapes.Add(right);

        var rectangle = _compositor.CreateRectangleGeometry();
        Bind(rectangle, "Size", $"Vector2(Max(0, s.Size.X - {2 * (inset + cap - overlap)}), s.Size.Y - {2 * inset})");
        var middle = _compositor.CreateSpriteShape(rectangle);
        middle.FillBrush = brush;
        middle.Offset = new(inset + cap - overlap, inset);
        body.Shapes.Add(middle);
    }

    RectangleClip CreateContentClip()
    {
        var clip = _compositor.CreateRectangleClip();
        Bind(clip, "Right", "s.Size.X");
        Bind(clip, "Bottom", "s.Size.Y");
        // Радиусы анимируются только по осям и только под этими именами.
        foreach (string corner in (ReadOnlySpan<string>)["TopLeft", "TopRight", "BottomLeft", "BottomRight"])
            foreach (string axis in (ReadOnlySpan<string>)["X", "Y"])
                Bind(clip, $"{corner}Radius{axis}", $"Min(s.Size.Y / 2, {MaxRadius})");
        return clip;
    }
}
