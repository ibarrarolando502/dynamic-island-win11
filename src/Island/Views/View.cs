using System.Numerics;
using Island.Rendering;
using Windows.UI.Composition;

namespace Island.Views;

/// <summary>Содержимое острова в одном режиме.</summary>
abstract class View
{
    protected const double Never = double.PositiveInfinity;

    protected View(Painter painter, Vector2 size)
    {
        Painter = painter;
        Visual = painter.Compositor.CreateContainerVisual();
        Resize(size);
    }

    protected Painter Painter { get; }

    public ContainerVisual Visual { get; }

    /// <summary>Каким должен быть остров под это содержимое.</summary>
    public Vector2 Size { get; private set; }

    /// <summary>Визуализатор, если он в этом режиме есть.</summary>
    public virtual Equalizer? Equalizer => null;

    /// <summary>Приводит содержимое в соответствие с данными и возвращает время следующего обновления, если оно нужно само по себе.</summary>
    public abstract double Update(double now);

    /// <summary>
    /// Размер самому содержимому задаёт сцена: на экране он должен меняться вместе с капсулой. Ширина в пикселях чётная:
    /// капсула стоит по середине экрана, и при нечётной оба её края попадали бы между пикселями.
    /// </summary>
    protected void Resize(Vector2 size) => Size = Painter.Align(new(MathF.Ceiling(size.X * Painter.Scale / 2) * 2 / Painter.Scale, size.Y));

    protected void Add(Visual child) => Visual.Children.InsertAtTop(child);
}
