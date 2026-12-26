using System.Numerics;
using Island.Interop;
using Windows.UI.Composition;

namespace Island.Rendering;

/// <summary>Значки плеера и таймера, как на образцах: в шрифте Windows двойные треугольники есть только контуром, а у паузы другие пропорции. Углы скруглены обводкой того же цвета.</summary>
sealed class PlayerGlyphs(Compositor compositor, CompositionBrush brush, Vector2 center)
{
    const float Round = 3.2f;

    public Visual Skip(bool isBack)
    {
        var size = new Vector2(34, 20);
        float half = size.X / 2;
        var triangle = Triangle(new(half + 0.5f, size.Y));
        var visual = Canvas(size);
        for (int i = 0; i < 2; i++)
        {
            var shape = Add(visual, triangle);
            shape.Scale = new(isBack ? -1 : 1, 1);
            shape.Offset = new(isBack ? size.X - i * (half - 0.5f) : i * (half - 0.5f), 0);
        }
        return visual;
    }

    public Visual Play()
    {
        var size = new Vector2(27, 31);
        var visual = Canvas(size, shift: 2); // тяжёлая сторона у треугольника слева, и ровно посередине он казался бы сдвинутым
        Add(visual, Triangle(size));
        return visual;
    }

    public Visual Pause()
    {
        var (size, bar) = (new Vector2(25, 32), new Vector2(10, 32));
        var visual = Canvas(size);
        for (int i = 0; i < 2; i++)
        {
            var outline = compositor.CreateRoundedRectangleGeometry();
            (outline.Size, outline.CornerRadius, outline.Offset) = (bar, new(3), new(i * (size.X - bar.X), 0));
            var shape = compositor.CreateSpriteShape(outline);
            shape.FillBrush = brush;
            visual.Shapes.Add(shape);
        }
        return visual;
    }

    /// <summary>Крестик: в шрифте Windows он вдвое тоньше соседних значков.</summary>
    public Visual Cross()
    {
        const float arm = 6.5f, thickness = 2.3f;
        var size = new Vector2(2 * arm + thickness);
        var visual = Canvas(size);
        foreach (float slope in (ReadOnlySpan<float>)[arm, -arm])
        {
            var line = compositor.CreateLineGeometry();
            (line.Start, line.End) = (size / 2 - new Vector2(arm, slope), size / 2 + new Vector2(arm, slope));
            var stroke = compositor.CreateSpriteShape(line);
            (stroke.StrokeBrush, stroke.StrokeThickness, stroke.StrokeStartCap, stroke.StrokeEndCap) = (brush, thickness, CompositionStrokeCap.Round, CompositionStrokeCap.Round);
            visual.Shapes.Add(stroke);
        }
        return visual;
    }

    /// <summary>Треугольник остриём вправо, который вместе с обводкой занимает ровно столько места.</summary>
    CompositionGeometry Triangle(Vector2 size)
    {
        const float inset = Round / 2;
        return compositor.CreatePathGeometry(GeometrySource.CreatePath([new(inset, inset), new(size.X - inset, size.Y / 2), new(inset, size.Y - inset)]));
    }

    ShapeVisual Canvas(Vector2 size, float shift = 0)
    {
        var visual = compositor.CreateShapeVisual();
        visual.Size = size;
        visual.Offset = new(center - size / 2 + new Vector2(shift, 0), 0);
        return visual;
    }

    CompositionSpriteShape Add(ShapeVisual visual, CompositionGeometry outline)
    {
        var shape = compositor.CreateSpriteShape(outline);
        (shape.FillBrush, shape.StrokeBrush, shape.StrokeThickness, shape.StrokeLineJoin) = (brush, brush, Round, CompositionStrokeLineJoin.Round);
        visual.Shapes.Add(shape);
        return shape;
    }
}
