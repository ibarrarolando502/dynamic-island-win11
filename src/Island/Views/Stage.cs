using System.Drawing;
using System.Numerics;
using Island.Core;
using Island.Rendering;
using Windows.UI.Composition;

namespace Island.Views;

/// <summary>Капсула и смена содержимого внутри неё.</summary>
sealed class Stage
{
    /// <summary>Запас вокруг карточки на тень и отскок.</summary>
    const float SideRoom = 69, BottomRoom = 80;
    /// <summary>Отступ капсулы от верхнего края экрана.</summary>
    public const float Top = 8;
    /// <summary>Отступ капсулы от краёв своей полосы и высота самой полосы.</summary>
    public const float StripGap = 4, StripHeight = Capsule.CompactHeight + 2 * StripGap;

    /// <summary>Окно острова: в нём помещается любая карточка, и посреди работы его величина не меняется.</summary>
    public static readonly Vector2 WindowSize = new(Card.Width + 2 * SideRoom, Card.MaxHeight + BottomRoom);

    /// <summary>Место, которое свёрнутый остров занимает подолгу: с часами, музыкой или отсчётом.</summary>
    public static RectangleF CompactPlace => new((WindowSize.X - 200) / 2, Top, 200, Capsule.CompactHeight);
    /// <summary>Насколько остров уходит за край экрана: на виду остаются 4 пикселя, а под курсором 10, капсула там ещё и подрастает.</summary>
    const float TuckedShift = Top + Capsule.CompactHeight - 4, TuckedShiftHovered = TuckedShift - 4;
    /// <summary>Насколько свёрнутая капсула вырастает под курсором, ещё до раскрытия.</summary>
    static readonly Vector2 s_hoverGrowth = new(8, 2);

    readonly Painter _painter;
    readonly ContainerVisual _root;
    readonly Capsule _capsule;
    readonly SizeSpring _spring;
    readonly HashSet<View> _attached = [];
    View _current;
    SizeSpring _content; // размер содержимого, которое сейчас на экране
    readonly SizeSpring _shift = new(default); // насколько остров задвинут за край экрана: по вертикали, со знаком минус

    public Stage(Painter painter, ContainerVisual root, View first)
    {
        (_painter, _root) = (painter, root);
        root.StopAnimation("Offset");
        root.Offset = default;
        _capsule = new(painter, painter.Align(new(WindowSize.X / 2, Top)), first.Size, WindowSize - new Vector2(0, 20));
        _spring = new(first.Size);
        root.Children.InsertAtTop(_capsule.Visual);
        // Тень уходит вместе с островом: иначе от спрятанного на вкладках под ним оставалось бы тёмное пятно.
        var fade = painter.Compositor.CreateExpressionAnimation("Clamp(1 + r.Offset.Y / d, 0, 1)");
        fade.SetReferenceParameter("r", root);
        fade.SetScalarParameter("d", TuckedShift * painter.Scale);
        _capsule.Shadow.StartAnimation("Opacity", fade);
        Attach(first);
        first.Visual.Opacity = 1;
        _current = first;
        first.Visual.Size = first.Size;
        _content = new(first.Size);
    }

    /// <summary>Отбрасывает ли тень свёрнутый остров. В своей полосе не должен: тень ложилась бы на окно под ней.</summary>
    public bool HasCompactShadow { set => _capsule.Shadow.Children.First().IsVisible = value; }

    /// <summary>Визуализатор содержимого, которое сейчас на экране.</summary>
    public Equalizer? Equalizer => _current.Equalizer;

    /// <summary>Остров спускается из-за верхнего края экрана.</summary>
    public void Appear()
    {
        _root.StopAnimation("Offset");
        _root.Offset = new(0, -(Top + Capsule.CompactHeight) * _painter.Scale, 0);
        Slide(_shift.Target, default, SpringSettings.Expand);
    }

    /// <summary>Задвигает остров за верхний край экрана или выдвигает обратно. Повторный вызов с тем же ничего не делает.</summary>
    /// <param name="lift">Насколько за край экрана уже поднято само окно.</param>
    /// <returns>true, если остров начал двигаться.</returns>
    public bool Tuck(bool isTucked, bool isHovered, float lift, double now)
    {
        var target = new Vector2(0, isTucked ? lift - (isHovered ? TuckedShiftHovered : TuckedShift) : 0);
        if (target == _shift.Target) return false;
        var settings = isTucked ? SpringSettings.Collapse : SpringSettings.Expand;
        Slide(target, _shift.Retarget(now, target, settings), settings);
        return true;
    }

    void Slide(Vector2 to, Vector2 velocity, SpringSettings settings) =>
        _painter.Compositor.Spring(_root, "Offset", new(to * _painter.Scale, 0), settings, new(velocity * _painter.Scale, 0));

    /// <summary>Показывает содержимое и подгоняет под него капсулу. Повторный вызов с тем же ничего не делает.</summary>
    /// <returns>true, если капсула начала двигаться.</returns>
    public bool Show(View view, bool isHovered, double now)
    {
        bool isNew = view != _current;
        if (isNew)
        {
            Attach(view);
            var compositor = _painter.Compositor;
            compositor.Fade(_current.Visual, 0, 110);
            // Старое содержимое уходит чуть раньше, чем появляется новое: так они не накладываются друг на друга.
            compositor.Fade(view.Visual, 1, 200, delay: 30);
            _capsule.Content.Children.Remove(view.Visual);
            _capsule.Content.Children.InsertAtTop(view.Visual);
            view.Visual.StopAnimation("Size");
            view.Visual.Size = view.Size;
            _content = new(view.Size);
            _current = view;
        }

        var target = isHovered && view is not (PanelView or DropView) ? view.Size + s_hoverGrowth : view.Size;
        if (target == _spring.Target) return false;
        // Курсор пришёл или ушёл, а сама капсула стоит. Если она ещё сворачивается, медленная пружина растянула бы и это.
        bool isResting = !isNew && view.Size == _content.Target && Vector2.Distance(_spring.At(now).Position, _spring.Target) < 2 * s_hoverGrowth.X;
        var settings = isResting ? SpringSettings.Hover
            : target.X * target.Y >= _spring.Target.X * _spring.Target.Y ? SpringSettings.Expand : SpringSettings.Collapse;
        _capsule.Animate(target, _spring.Retarget(now, target, settings), settings);
        // Название сменилось на более длинное: содержимое уже на экране, и без такой же пружины его масштаб прыгнул бы.
        // Скорость у него своя: капсула в этот момент может ещё сворачиваться из панели.
        if (view.Size != _content.Target) _capsule.AnimateContent(view.Visual, view.Size, _content.Retarget(now, view.Size, settings), settings);
        return true;
    }

    /// <summary>
    /// Кладёт содержимое внутрь капсулы, пока невидимым. Растёт оно вместе с ней, но лишь на пятую часть, а дальше только открывается из-под её края:
    /// мелкий текст, который на ходу меняет размер во много раз, рябит. Капсула больше содержимого его не растягивает.
    /// </summary>
    public void Attach(View view)
    {
        if (!_attached.Add(view)) return;
        view.Visual.Opacity = 0;
        view.Visual.Size = view.Size;
        const string scale = "(1 - 0.2 * (1 - Min(1, s.Size.X / this.Target.Size.X)))";
        _capsule.Bind(view.Visual, "Scale", $"Vector3({scale}, {scale}, 1)");
        _capsule.Bind(view.Visual, "Offset", $"Vector3((s.Size.X - this.Target.Size.X * {scale}) / 2, 0, 0)");
        _capsule.Content.Children.InsertAtTop(view.Visual);
    }

    /// <summary>Убирает содержимое насовсем. Вызывается, когда его на экране уже нет.</summary>
    public void Forget(View view)
    {
        if (_attached.Remove(view)) _capsule.Content.Children.Remove(view.Visual);
    }

    /// <summary>Где капсулу можно трогать мышью: там, где она остановится. Движение длится треть секунды, и гнаться за ним незачем.</summary>
    public (Vector2 Size, float Top, float Radius) HitShape => (_spring.Target, Top + _shift.Target.Y, MathF.Min(_spring.Target.Y / 2, Capsule.MaxRadius));

    /// <summary>Точка окна в координатах содержимого.</summary>
    public Vector2 ToContent(Vector2 point) => point - new Vector2((WindowSize.X - _current.Size.X) / 2, Top);
}
