using System.Numerics;
using Island.Core;
using Island.Rendering;
using Windows.UI.Composition;

namespace Island.Views;

/// <summary>Часть раскрытой панели со своими элементами.</summary>
abstract class Section
{
    protected const double Never = double.PositiveInfinity;

    readonly List<Control> _controls = [];
    readonly Section? _parent;
    bool _isShown = true;
    double _shownAt = double.NegativeInfinity;

    /// <param name="position">Угол раздела в координатах панели.</param>
    /// <param name="parent">Раздел, частью которого он сам является: спрячут тот — спрячется и этот, и мышь, которая что-то в нём держит, отпустит.</param>
    protected Section(Painter painter, Vector2 position, Section? parent = null)
    {
        (Painter, Position, _parent) = (painter, position, parent);
        Visual = painter.Compositor.CreateContainerVisual();
        Visual.Offset = new(painter.Align(position), 0);
    }

    protected Painter Painter { get; }
    public ContainerVisual Visual { get; }
    public Vector2 Position { get; }

    /// <summary>Спрятанный раздел не отвечает на мышь. Как он исчезает с экрана, решает тот, кто его прячет.</summary>
    public bool IsShown => _isShown && _parent?.IsShown != false;

    /// <summary>Когда раздел сменил собой другой прямо под курсором; у постоянных и у тех, что открываются рядом, — «всегда».</summary>
    public double ShownAt => Math.Max(_shownAt, _parent?.ShownAt ?? double.NegativeInfinity);

    /// <summary>Элемент под курсором; от него зависят подписи.</summary>
    public Control? Hovered { get; set; }

    /// <summary>Приводит раздел в соответствие с данными и возвращает время следующего обновления, если оно нужно само по себе.</summary>
    public abstract double Update(double now);

    public virtual Control? Find(Vector2 point) => IsShown ? _controls.Find(control => control.Contains(point - Position)) : null;

    /// <param name="isBeside">Раздел открывается рядом с курсором, а не под ним. Случайно по нему не щёлкнуть, и самый быстрый щелчок — нарочный.</param>
    public void Show(bool isShown, bool isBeside = false)
    {
        if (isShown && !_isShown) _shownAt = isBeside ? double.NegativeInfinity : Clock.Now;
        _isShown = isShown;
    }

    /// <summary>То же на глазах: новое ждёт, пока остров подрастёт, а прежнее исчезает сразу, ему уже негде стоять.</summary>
    /// <param name="isBeside">См. <see cref="Show"/>.</param>
    public void Reveal(bool isShown, bool isBeside = false)
    {
        Show(isShown, isBeside);
        Painter.Compositor.Fade(Visual, isShown ? 1 : 0, isShown ? 180 : 90, delay: isShown ? 60 : 0);
    }

    protected void Add(Visual visual) => Visual.Children.InsertAtTop(visual);

    protected T Add<T>(T control) where T : Control
    {
        Register(control);
        Add(control.Visual);
        return control;
    }

    /// <summary>Элемента больше нет: мышь его не найдёт.</summary>
    protected void Unregister(Control control) => _controls.Remove(control);

    /// <summary>Элемент, картинка которого лежит в другом месте: например, внутри списка.</summary>
    protected T Register<T>(T control) where T : Control
    {
        control.Owner = this;
        _controls.Add(control);
        return control;
    }
}
