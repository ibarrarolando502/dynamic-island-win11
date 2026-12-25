using System.Numerics;
using Island.Core;
using Windows.UI;
using Windows.UI.Composition;

namespace Island.Rendering;

/// <summary>
/// Заполнение: громкость, заряд, остаток таймера, ход дела. Своей формы у него нет, её даёт капсула, внутри которой оно лежит:
/// шкалой становится весь остров, и уровень видно с другого конца комнаты.
/// </summary>
sealed class Gauge
{
    static readonly SpringSettings s_motion = new(0.22, 0.9);
    /// <summary>Под курсором капсула чуть больше своего содержимого, и по краям не должно быть щелей.</summary>
    const float Reach = 10;

    readonly Painter _painter;
    readonly CompositionColorBrush _brush;
    readonly float _height;
    float _width, _value = -1;
    SizeSpring _position = new(default);

    /// <param name="size">Место, которое занимает полная шкала.</param>
    public Gauge(Painter painter, Vector2 size)
    {
        (_painter, _width, _height) = (painter, size.X, size.Y + Reach);
        _brush = painter.Compositor.CreateColorBrush(Palette.Level);
        Visual = painter.CreateSprite(_brush, default, new(_width + 2 * Reach, _height));
        Set(0, animate: false);
    }

    public SpriteVisual Visual { get; }

    /// <summary>Содержимое капсулы бывает разной ширины, и вместе с ним меняется вся шкала.</summary>
    public float Width
    {
        set
        {
            if (value == _width) return;
            _width = value;
            Visual.Size = new(_width + 2 * Reach, _height);
            Place(animate: false);
        }
    }

    public void SetColor(Color color)
    {
        if (!_brush.Color.Equals(color)) _brush.Color = color;
    }

    /// <param name="value">Доля от 0 до 1.</param>
    public void Set(float value, bool animate)
    {
        value = Math.Clamp(value, 0, 1);
        if (value == _value) return;
        _value = value;
        Place(animate);
    }

    /// <summary>Заполнение не растягивается, а выезжает слева: так его край всегда остаётся ровным.</summary>
    void Place(bool animate)
    {
        float edge = _value <= 0 ? -Reach : _value >= 1 ? _width + Reach : _width * _value;
        var offset = new Vector2(edge - _width - 2 * Reach, 0);
        if (animate)
        {
            // Пока держат клавишу громкости, цель меняется тридцать раз в секунду.
            _painter.Compositor.Spring(Visual, "Offset", new(offset, 0), s_motion, new(_position.Retarget(Clock.Now, offset, s_motion), 0));
            return;
        }
        Visual.StopAnimation("Offset");
        Visual.Offset = new(offset, 0);
        _position = new(offset);
    }
}
