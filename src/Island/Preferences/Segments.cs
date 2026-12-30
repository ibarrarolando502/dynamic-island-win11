using System.Numerics;
using Island.Interop;
using Island.Rendering;
using Island.Views;
using Windows.UI.Composition;

namespace Island.Preferences;

/// <summary>Переключатель страниц: все названия рядом, выбранное лежит на светлой подложке.</summary>
sealed class Segments : Control
{
    public const float Height = 36;
    /// <summary>Все вместе они стоят ровно над группами строк.</summary>
    const float ItemWidth = 110, Margin = 3;
    public const float Radius = 11;

    readonly Painter _painter;
    readonly ContainerVisual _container;
    readonly SpriteVisual _chosen;
    readonly TextLabel[] _labels;
    readonly string[] _names;
    readonly Action<int> _choose;
    int _current = -1, _over = -1;

    public Segments(Painter painter, Vector2 position, string[] names, Action<int> choose) : base(position, SizeOf(names))
    {
        (_painter, _names, _choose) = (painter, names, choose);
        var compositor = painter.Compositor;
        _container = compositor.CreateContainerVisual();
        _container.Offset = new(painter.Align(position), 0);
        var track = painter.CreateSprite(compositor.CreateColorBrush(Tones.Group), default, Size);
        track.Clip = painter.CreateRoundClip(Size, Radius);
        var item = new Vector2(ItemWidth, Height - 2 * Margin);
        _chosen = painter.CreateSprite(compositor.CreateColorBrush(Tones.Chosen), new(Margin), item);
        _chosen.Clip = painter.CreateRoundClip(item, Radius - Margin);
        _container.Children.InsertAtTop(track);
        _container.Children.InsertAtTop(_chosen);
        _labels = [.. names.Select((_, i) => new TextLabel(painter, TextStyle.Strong, new(Margin + i * ItemWidth, -1), new(ItemWidth, Height), TextAlignment.Center))];
        foreach (var label in _labels) _container.Children.InsertAtTop(label.Visual);
    }

    public static Vector2 SizeOf(string[] names) => new(2 * Margin + names.Length * ItemWidth, Height);

    public override Visual Visual => _container;
    protected override Vector2 Padding => Vector2.Zero;

    public void Set(int chosen)
    {
        var place = _painter.Align(new(Margin + chosen * ItemWidth, Margin));
        if (_current < 0) _chosen.Offset = new(place, 0);
        else if (_current != chosen) _painter.Compositor.Glide(_chosen, place);
        _current = chosen;
        Paint();
    }

    void Paint()
    {
        for (int i = 0; i < _labels.Length; i++) _labels[i].Set(_names[i], i == _current || i == _over ? Palette.Ink : Tones.Quiet);
    }

    int At(Vector2 point) => Math.Clamp((int)((point.X - Position.X - Margin) / ItemWidth), 0, _names.Length - 1);

    public override void Move(Vector2 point)
    {
        _over = At(point);
        Paint();
    }

    public override void Hover(bool isOver)
    {
        if (isOver) return;
        _over = -1;
        Paint();
    }

    public override void Release(Vector2? point)
    {
        if (point is { } at && Contains(at)) _choose(At(at));
    }
}
