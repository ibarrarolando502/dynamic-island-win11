using System.Numerics;
using Windows.UI;
using Windows.UI.Composition;

namespace Island.Rendering;

/// <summary>Полосы визуализатора. В тишине превращаются в точки.</summary>
sealed class Equalizer
{
    public const int Bars = 6;

    readonly CompositionRoundedRectangleGeometry[] _bars = new CompositionRoundedRectangleGeometry[Bars];
    readonly CompositionColorBrush _brush;
    readonly float _width, _gap, _height;

    public Equalizer(Painter painter, Vector2 position, float barWidth, float gap, float height)
    {
        (_width, _gap, _height) = (barWidth, gap, height);
        var compositor = painter.Compositor;
        _brush = compositor.CreateColorBrush(Palette.White());
        Visual = compositor.CreateShapeVisual();
        Visual.Offset = new(position, 0);
        Visual.Size = new(TotalWidth(barWidth, gap), height);
        for (int i = 0; i < Bars; i++)
        {
            var bar = compositor.CreateRoundedRectangleGeometry();
            bar.CornerRadius = new(barWidth / 2);
            var shape = compositor.CreateSpriteShape(bar);
            shape.FillBrush = _brush;
            Visual.Shapes.Add(shape);
            _bars[i] = bar;
        }
        SetLevels(stackalloc float[Bars]);
    }

    public ShapeVisual Visual { get; }

    public static float TotalWidth(float barWidth, float gap) => Bars * barWidth + (Bars - 1) * gap;

    public void SetColor(Color color)
    {
        if (!_brush.Color.Equals(color)) _brush.Color = color;
    }

    public void SetLevels(ReadOnlySpan<float> levels)
    {
        for (int i = 0; i < Bars; i++)
        {
            float height = _width + (_height - _width) * Math.Clamp(levels[i], 0, 1);
            _bars[i].Size = new(_width, height);
            _bars[i].Offset = new(i * (_width + _gap), (_height - height) / 2);
        }
    }
}
