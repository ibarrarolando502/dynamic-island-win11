using System.Numerics;
using Island.Rendering;
using Windows.UI.Composition;

namespace Island.Preferences;

/// <summary>Место, на котором останавливается Tab. Координаты — содержимого страницы.</summary>
/// <param name="act">Что делают пробел и Enter.</param>
sealed class Stop(Vector2 corner, Vector2 size, float radius, Action act)
{
    public Vector2 Corner => corner;
    public Vector2 Size => size;
    public float Radius => radius;
    public Action Act => act;

    public bool IsShown { get; set; } = true;
    /// <summary>Общее у вариантов одного выбора: Tab проходит их все разом, а внутри ходят стрелками.</summary>
    public object? Choice { get; init; }
    public bool IsChosen { get; set; }
    /// <summary>Сюда пришли или отсюда ушли: строка ввода так берёт и отдаёт клавиатуру.</summary>
    public Action<bool>? Focused { get; init; }

    public bool Contains(Vector2 point) => IsShown && point.X >= corner.X && point.Y >= corner.Y && point.X < corner.X + size.X && point.Y < corner.Y + size.Y;
}

/// <summary>Рамка вокруг места, где сейчас клавиатура. Появляется, только когда по окну ходят клавишами.</summary>
sealed class FocusRing
{
    const float Thickness = 2;

    readonly Painter _painter;
    readonly CompositionRoundedRectangleGeometry _shape;
    Stop? _shown;

    public FocusRing(Painter painter)
    {
        _painter = painter;
        var compositor = painter.Compositor;
        _shape = compositor.CreateRoundedRectangleGeometry();
        var line = compositor.CreateSpriteShape(_shape);
        line.StrokeBrush = compositor.CreateColorBrush(Palette.Ink);
        line.StrokeThickness = Thickness;
        Visual = compositor.CreateShapeVisual();
        Visual.Shapes.Add(line);
        Visual.IsVisible = false;
    }

    public ShapeVisual Visual { get; }

    public void Show(Stop? stop)
    {
        if (stop == _shown) return;
        _shown = stop;
        Visual.IsVisible = stop is not null;
        if (stop is null) return;
        Visual.Offset = new(_painter.Align(stop.Corner), 0);
        Visual.Size = stop.Size;
        _shape.Offset = new(Thickness / 2);
        _shape.Size = stop.Size - new Vector2(Thickness);
        _shape.CornerRadius = new(stop.Radius - Thickness / 2);
    }
}
