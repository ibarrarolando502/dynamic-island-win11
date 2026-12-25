using System.Numerics;
using Island.Core;
using Island.Rendering;
using Island.Services;
using Windows.UI.Composition;

namespace Island.Views;

/// <summary>Переключатель, как в параметрах Windows.</summary>
sealed class Switch : Control
{
    public static readonly Vector2 Dimensions = new(44, 26);
    const float Knob = 18, Margin = (26 - Knob) / 2;

    readonly Compositor _compositor;
    readonly CompositionColorBrush _track, _knobBrush;
    readonly SpriteVisual _knob;
    readonly ContainerVisual _container;
    readonly Action<bool> _change;
    bool? _isOn;
    bool _isOver;

    public Switch(Painter painter, Vector2 position, Action<bool> change) : base(position, Dimensions)
    {
        (_compositor, _change) = (painter.Compositor, change);
        _container = _compositor.CreateContainerVisual();
        _container.Offset = new(painter.Align(position), 0);
        _track = _compositor.CreateColorBrush(Palette.FillLit);
        var track = painter.CreateSprite(_track, default, Dimensions);
        track.Clip = painter.CreateRoundClip(Dimensions, Dimensions.Y / 2);
        _knobBrush = _compositor.CreateColorBrush(Palette.Ink);
        _knob = painter.CreateSprite(_knobBrush, default, new(Knob));
        _knob.Clip = painter.CreateRoundClip(new(Knob), Knob / 2);
        _container.Children.InsertAtTop(track);
        _container.Children.InsertAtTop(_knob);
    }

    public override Visual Visual => _container;
    protected override Vector2 Padding => new(6, 8);

    public void Set(bool isOn)
    {
        if (isOn == _isOn) return;
        var place = new Vector3(isOn ? Dimensions.X - Knob - Margin : Margin, Margin, 0);
        if (_isOn is null) _knob.Offset = place;
        else _compositor.Spring(_knob, "Offset", place, new(0.25, 0.85));
        _isOn = isOn;
        Recolor();
    }

    public override void Hover(bool isOver)
    {
        _isOver = isOver;
        Recolor();
    }

    public override void Release(Vector2? point)
    {
        if (point is { } at && Contains(at) && _isOn is { } isOn) _change(!isOn);
    }

    void Recolor()
    {
        bool isOn = _isOn == true;
        _compositor.Recolor(_track, isOn ? WindowsLook.Accent : _isOver ? Palette.Level : Palette.FillLit, 120);
        _compositor.Recolor(_knobBrush, isOn ? Palette.On(WindowsLook.Accent) : Palette.Ink, 120);
    }
}
