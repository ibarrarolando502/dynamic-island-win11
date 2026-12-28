using System.Numerics;
using Island.Core;
using Island.Interop;
using Island.Rendering;
using Island.Views;
using Windows.UI;
using Windows.UI.Composition;

namespace Island.Dock;

/// <summary>Что написано на плитке.</summary>
/// <param name="IsBusy">Попросили, а Windows ещё не ответила.</param>
readonly record struct TileLook(string Icon, string Name, string State, bool IsOn, bool IsBusy = false);

/// <summary>
/// Кнопка карточки: Wi-Fi, Bluetooth. Горит у неё квадрат со значком: включённая — белым, выключенная — тёмная, а сама она лишь чуть светлеет, чтобы на чёрной карточке не было белых пятен.
/// Щелчок по квадрату включает и выключает, а по словам рядом — открывает то, что за кнопкой стоит. Если за ней ничего нет, переключает она вся.
/// </summary>
sealed class Tile : Control
{
    public const float Height = 56, Gap = 8;
    const float Radius = 14, Badge = 36, BadgeLeft = 10, BadgeRadius = 10, TextLeft = BadgeLeft + Badge + 9, TextRight = 5, Shrunk = 0.92f, ArrowRoom = 16;

    readonly Painter _painter;
    readonly Compositor _compositor;
    readonly ContainerVisual _container, _badge;
    readonly CompositionColorBrush _plate, _light;
    readonly GlyphPart _icon;
    readonly TextLabel _name, _arrow, _state;
    readonly Action _click;
    readonly Action? _lead;
    readonly float _room;
    TileLook _look;
    /// <summary>Курсор хоть раз подходил: за кнопкой пора всё приготовить.</summary>
    public bool WasHovered { get; private set; }
    bool _isOver, _isOnBadge, _isPressed, _isBadgePressed;

    /// <param name="lead">Что открывают слова; null — ничего.</param>
    public Tile(Painter painter, Vector2 position, float width, Action click, Action? lead) : base(position, new(width, Height))
    {
        (_painter, _compositor, _click, _lead) = (painter, painter.Compositor, click, lead);
        _container = _compositor.CreateContainerVisual();
        (_container.Size, _container.Offset) = (Size, new(painter.Align(position), 0));
        _plate = _compositor.CreateColorBrush(PlateColor(false));
        var plate = painter.CreateSprite(_plate, default, Size);
        plate.Clip = painter.CreateRoundClip(Size, Radius);
        _container.Children.InsertAtTop(plate);

        _badge = _compositor.CreateContainerVisual();
        (_badge.Size, _badge.Offset, _badge.CenterPoint) = (new(Badge), new(painter.Align(new(BadgeLeft)), 0), new(Badge / 2, Badge / 2, 0));
        var light = painter.CreateSprite(_light = _compositor.CreateColorBrush(Palette.Fill), default, new(Badge));
        light.Clip = painter.CreateRoundClip(new(Badge), BadgeRadius);
        _badge.Children.InsertAtTop(light);
        _icon = new(painter, new(Badge / 2), Badge, 18);
        _badge.Children.InsertAtTop(_icon.Visual);
        _container.Children.InsertAtTop(_badge);

        _room = width - TextLeft - TextRight;
        const float line = 20;
        _name = new(painter, TextStyle.Strong, new(TextLeft, 8), new(_room, line));
        _arrow = new(painter, TextStyle.Icon(9), default, new(ArrowRoom, line), TextAlignment.Center);
        _state = new(painter, TextStyle.Caption, new(TextLeft, 27), new(_room, line));
        foreach (var label in (ReadOnlySpan<TextLabel>)[_name, _arrow, _state]) _container.Children.InsertAtTop(label.Visual);
    }

    public override Visual Visual => _container;
    protected override Vector2 Padding => Vector2.Zero;

    /// <summary>Переключает квадрат вместе с полем вокруг него: в него проще попасть.</summary>
    bool IsOnBadge(Vector2 point) => _lead is null || point.X < Position.X + TextLeft - 4;

    public void Set(TileLook look)
    {
        if (look == _look) return;
        bool isFirst = _look.Name is null, isSame = look.IsOn == _look.IsOn;
        _look = look;
        Paint();
        _icon.SetBusy(look.IsBusy);
        if (isFirst) (_plate.Color, _light.Color) = (PlateColor(look.IsOn), LightColor(look.IsOn)); // карточка только открывается: перекрашивать на глазах нечего
        else if (!isSame)
        {
            _compositor.Recolor(_plate, PlateColor(look.IsOn), 160);
            _compositor.Recolor(_light, LightColor(look.IsOn), 160);
        }
    }

    static Color PlateColor(bool isOn) => Palette.White(isOn ? 0.12 : 0.08);
    static Color LightColor(bool isOn) => isOn ? Palette.Ink : Palette.Fill;

    void Paint()
    {
        bool isOnWords = _isOver && !_isOnBadge, isLit = _look.IsOn || _isOver;
        _icon.Set(_look.Icon, _look.IsOn ? Palette.Body : _isOver && _isOnBadge ? Palette.Ink : Glass.Soft);
        string name = _painter.Shorten(_look.Name, TextStyle.Strong, _room - (_lead is null ? 0 : ArrowRoom));
        _name.Set(name, isLit ? Palette.Ink : Glass.Soft);
        if (_lead is not null)
        {
            _arrow.Place(new(TextLeft + _painter.Measure(name, TextStyle.Strong) + 1, 9));
            _arrow.Set(Icons.Right, isOnWords ? Palette.Ink : Glass.Quiet);
        }
        _state.Set(_painter.Shorten(_look.State, TextStyle.Caption, _room), isOnWords ? Palette.Ink : _look.IsOn ? Glass.Soft : Glass.Quiet);
    }

    public override void Hover(bool isOver)
    {
        _isOver = isOver;
        WasHovered |= isOver;
        if (!isOver) _isOnBadge = false;
        Paint();
        _icon.Grow(_isOver && _isOnBadge);
    }

    public override void Move(Vector2 point)
    {
        bool isOnBadge = IsOnBadge(point);
        if (isOnBadge == _isOnBadge) return;
        _isOnBadge = isOnBadge;
        Paint();
        _icon.Grow(_isOver && isOnBadge);
    }

    public override void Press(Vector2 point)
    {
        _isBadgePressed = IsOnBadge(point);
        SetPressed(_isBadgePressed);
    }

    public override void Drag(Vector2 point) => SetPressed(_isBadgePressed && Contains(point) && IsOnBadge(point));

    public override void Release(Vector2? point)
    {
        SetPressed(false);
        if (point is not { } at || !Contains(at) || IsOnBadge(at) != _isBadgePressed) return; // нажали на одно, а отпустили на другом
        if (_isBadgePressed) _click();
        else _lead!();
    }

    void SetPressed(bool isPressed)
    {
        if (_isPressed == isPressed) return;
        _isPressed = isPressed;
        _compositor.Ease(_badge, "Scale", new(isPressed ? Shrunk : 1), isPressed ? 90 : 200);
    }
}

/// <summary>Одна или две плитки в ряд.</summary>
sealed class TilesStrip : Strip
{
    readonly Tile[] _tiles;

    /// <param name="tiles">Что делает щелчок по квадрату и что открывают слова; null — ничего.</param>
    public TilesStrip(Painter painter, params (Action Click, Action? Lead)[] tiles) : base(painter, Tile.Height + Tile.Gap)
    {
        float width = (QuickSheet.Width - 2 * QuickSheet.Inset - Tile.Gap * (tiles.Length - 1)) / tiles.Length;
        _tiles = [.. tiles.Select((its, i) => Add(new Tile(painter, new(QuickSheet.Inset + i * (width + Tile.Gap), -2), width, its.Click, its.Lead)))]; // к скруглению карточки плитка ближе, чем строки
    }

    public Tile this[int index] => _tiles[index];
}
