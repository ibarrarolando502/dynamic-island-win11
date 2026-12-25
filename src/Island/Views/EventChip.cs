using System.Numerics;
using Island.Core;
using Island.Rendering;
using Windows.UI;
using Windows.UI.Composition;

namespace Island.Views;

enum ChipLook
{
    Usual,
    /// <summary>Уже прошло.</summary>
    Faded,
    /// <summary>Его вот-вот удалят.</summary>
    Doomed,
    /// <summary>О нём сейчас речь: его выбрали или только что набрали.</summary>
    Marked,
}

/// <summary>Событие, как на образце concept/calendar.png: тёмно-красная подложка, черта слева и две строки.</summary>
sealed class EventChip : Control
{
    public const float Height = 34;
    const float TextLeft = 12, RemoveMiddle = 17;

    readonly Painter _painter;
    readonly ContainerVisual _container;
    readonly CompositionColorBrush _background, _bar;
    readonly TextLabel _title, _detail;
    readonly Action<CalendarEvent> _click;
    ChipLook _look;
    bool _isOver;

    public EventChip(Painter painter, Vector2 position, float width, Action<CalendarEvent> click, Action<CalendarEvent> remove) : base(position, new(width, Height))
    {
        (_painter, _click) = (painter, click);
        var compositor = painter.Compositor;
        _container = compositor.CreateContainerVisual();
        _container.Offset = new(painter.Align(position), 0);
        var shape = painter.CreateSprite(_background = compositor.CreateColorBrush(Palette.Red.Dim(0.11)), default, Size);
        shape.Clip = painter.CreateRoundClip(Size, 9);
        var barSize = new Vector2(3.5f, 24);
        var bar = painter.CreateSprite(_bar = compositor.CreateColorBrush(Palette.Red), new(4.5f, (Height - barSize.Y) / 2), barSize);
        bar.Clip = painter.CreateRoundClip(barSize, barSize.X / 2);
        _title = new(painter, TextStyle.Small, new(TextLeft, 0), new(width - TextLeft - 8, 18));
        _detail = new(painter, TextStyle.Caption, new(TextLeft, 14.5f), new(width - TextLeft - 8, 18));
        foreach (var visual in (ReadOnlySpan<Visual>)[shape, bar, _title.Visual, _detail.Visual]) _container.Children.InsertAtTop(visual);
        Remove = new(painter, position + new Vector2(width - RemoveMiddle, Height / 2), Palette.Red.Dim(0.42), hasBelt: false, () => { if (Item is { } item) remove(item); });
        Remove.Show(false);
        Show(false);
    }

    public override Visual Visual => _container;
    protected override Vector2 Padding => Vector2.Zero;

    /// <summary>Крестик у событий, записанных в самом острове. Виден он только под курсором.</summary>
    public Cross Remove { get; }

    public CalendarEvent? Item { get; private set; }

    /// <summary>Помещается ли название целиком.</summary>
    public bool Fits(string title) => _painter.Measure(title, TextStyle.Small) <= Size.X - TextLeft - 8;

    /// <param name="item">null — места не занимает.</param>
    public void Set(CalendarEvent? item, string detail, ChipLook look, bool isHovered)
    {
        if (item != Item)
        {
            // Под курсором теперь другое событие: второй щелчок двойного не должен достаться ни ему, ни его крестику.
            Renew();
            Remove.Renew();
        }
        (Item, _look) = (item, look);
        Show(item is not null);
        Remove.Show(item?.Own is not null && isHovered);
        if (item is null) return;
        double light = look is ChipLook.Faded or ChipLook.Doomed ? 0.5 : 1;
        _title.Set(item.Title, Palette.Red.Dim(light));
        _detail.Set(detail, Palette.Red.Dim(look switch { ChipLook.Faded => 0.5, ChipLook.Doomed => 1, _ => 0.7 }));
        if (_bar.Color is var bar && !bar.Equals(Palette.Red.Dim(light))) _bar.Color = Palette.Red.Dim(light);
        Recolor();
    }

    public override void Hover(bool isOver)
    {
        _isOver = isOver;
        Recolor();
    }

    void Recolor()
    {
        Color color = Palette.Red.Dim(_look == ChipLook.Marked ? 0.27 : _isOver ? 0.18 : 0.11);
        if (!_background.Color.Equals(color)) _background.Color = color;
    }

    public override void Release(Vector2? point)
    {
        if (point is not { } at || !Contains(at) || Item is not { } item) return;
        Renew(); // второй щелчок двойного снял бы выбор
        _click(item);
    }
}
