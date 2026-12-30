using System.Numerics;
using Island.Core;
using Island.Core.Dock;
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
/// Пока карточку правят, плитка ничего не включает: её несут на другое место, а крестик на углу её убирает.
/// </summary>
sealed class Tile : Control
{
    public const float Height = 56, Gap = 8, Radius = 14;
    const float Badge = 36, BadgeLeft = 10, BadgeRadius = 10, TextLeft = BadgeLeft + Badge + 9, TextRight = 5, Shrunk = 0.92f, ArrowRoom = 16;
    /// <summary>Крестик выступает за угол плитки: так видно, что он к ней приложен, и слов он не закрывает.</summary>
    const float CrossInset = 5, CrossReach = 13;
    /// <summary>Дальше этого нажатую плитку не щёлкнули, а понесли.</summary>
    const float DragDistance = 6;
    const float Lifted = 1.04f;

    readonly Painter _painter;
    readonly Compositor _compositor;
    readonly TileGrid _grid;
    readonly ContainerVisual _container, _badge;
    readonly SpriteVisual _under;
    readonly CompositionColorBrush _plate, _light;
    readonly GlyphPart _icon;
    readonly TextLabel _name, _arrow, _state;
    readonly Action _click;
    readonly Action? _lead;
    Cross? _cross; // нужен, только когда карточку правят
    float _room;
    TileLook _look;
    /// <summary>Курсор хоть раз подходил: за кнопкой пора всё приготовить.</summary>
    public bool WasHovered { get; private set; }
    bool _isOver, _isOnBadge, _isPressed, _isBadgePressed, _isEditing, _isOnCross, _isCrossPressed, _isCarried;
    Vector2? _grip; // за какое место плитку держат

    /// <param name="lead">Что открывают слова; null — ничего.</param>
    public Tile(Painter painter, TileGrid grid, QuickItem item, float width, Action click, Action? lead) : base(default, new(width, Height))
    {
        (_painter, _compositor, _grid, Item, _click, _lead) = (painter, painter.Compositor, grid, item, click, lead);
        _container = _compositor.CreateContainerVisual();
        _plate = _compositor.CreateColorBrush(PlateColor(false));
        _under = painter.CreateSprite(_plate, default, default);
        _container.Children.InsertAtTop(_under);

        _badge = _compositor.CreateContainerVisual();
        (_badge.Size, _badge.Offset, _badge.CenterPoint) = (new(Badge), new(painter.Align(new(BadgeLeft)), 0), new(Badge / 2, Badge / 2, 0));
        var light = painter.CreateSprite(_light = _compositor.CreateColorBrush(Palette.Fill), default, new(Badge));
        light.Clip = painter.CreateRoundClip(new(Badge), BadgeRadius);
        _badge.Children.InsertAtTop(light);
        _icon = new(painter, new(Badge / 2), Badge, 18);
        _badge.Children.InsertAtTop(_icon.Visual);
        _container.Children.InsertAtTop(_badge);

        const float line = 20, most = QuickSheet.Width;
        _name = new(painter, TextStyle.Strong, new(TextLeft, 8), new(most, line));
        _arrow = new(painter, TextStyle.Icon(9), default, new(ArrowRoom, line), TextAlignment.Center);
        _state = new(painter, TextStyle.Caption, new(TextLeft, 27), new(most, line));
        foreach (var label in (ReadOnlySpan<TextLabel>)[_name, _arrow, _state]) _container.Children.InsertAtTop(label.Visual);
        Resize(width);
    }

    public QuickItem Item { get; }
    public override Visual Visual => _container;
    protected override Vector2 Padding => Vector2.Zero;
    /// <summary>Середина плитки на карточке.</summary>
    public Vector2 Heart => Position + Size / 2;

    public override bool Contains(Vector2 point) => base.Contains(point) || _isEditing && IsOnCross(point);

    // ---- Место ----

    void Resize(float width)
    {
        Size = new(width, Height);
        (_container.Size, _container.CenterPoint, _under.Size, _under.Clip) = (Size, new(Size / 2, 0), Size, _painter.CreateRoundClip(Size, Radius));
        _room = width - TextLeft - TextRight;
        if (_cross is not null) PlaceCross();
    }

    /// <summary>Ставит плитку на её место.</summary>
    /// <param name="corner">Угол в полосе, где она лежит.</param>
    /// <param name="top">Где на карточке сама полоса.</param>
    /// <param name="milliseconds">За сколько она туда переедет.</param>
    public void Place(Vector2 corner, float width, float top, int milliseconds)
    {
        if (width != Size.X)
        {
            Resize(width);
            if (_look.Name is not null) Paint();
        }
        var place = corner + new Vector2(0, top);
        if (place == Position && milliseconds > 1) return;
        Position = place;
        _compositor.Ease(_container, "Offset", new(_painter.Align(corner), 0), milliseconds);
    }

    /// <summary>Держит плитку под рукой.</summary>
    /// <param name="corner">Угол на карточке.</param>
    public void Follow(Vector2 corner, float top)
    {
        Position = corner;
        _container.StopAnimation("Offset");
        _container.Offset = new(_painter.Align(corner - new Vector2(0, top)), 0);
    }

    // ---- Вид ----

    /// <summary>Переключает квадрат вместе с полем вокруг него: в него проще попасть.</summary>
    bool IsOnBadge(Vector2 point) => _lead is null || point.X < Position.X + TextLeft - 4;
    Vector2 CrossMiddle => new(Size.X - CrossInset, CrossInset);
    bool IsOnCross(Vector2 point) => Vector2.Distance(point - Position, CrossMiddle) <= CrossReach;

    public void Set(TileLook look, bool isEditing)
    {
        bool isTurned = isEditing != _isEditing;
        if (look == _look && !isTurned) return;
        bool isFirst = _look.Name is null, isSame = look.IsOn == _look.IsOn;
        (_look, _isEditing) = (look, isEditing);
        if (isTurned) ShowCross(isEditing);
        Paint();
        _icon.SetBusy(look.IsBusy);
        if (isFirst) (_plate.Color, _light.Color) = (PlateColor(look.IsOn), LightColor(look.IsOn)); // карточка только открывается: перекрашивать на глазах нечего
        else if (!isSame)
        {
            if (!_isCarried) _compositor.Recolor(_plate, PlateColor(look.IsOn), 160);
            _compositor.Recolor(_light, LightColor(look.IsOn), 160);
        }
    }

    /// <summary>Пока плитку несут, она чуть крупнее и плотная: слова под ней просвечивать не должны.</summary>
    void Raise(bool isRaised)
    {
        _isCarried = isRaised;
        _compositor.Ease(_container, "Scale", isRaised ? new(Lifted, Lifted, 1) : new(1), isRaised ? 120 : 160);
        _compositor.Recolor(_plate, isRaised ? Palette.Paper : PlateColor(_look.IsOn), 120);
    }

    void ShowCross(bool isShown)
    {
        if (isShown && _cross is null) PlaceCross();
        _cross?.Reveal(isShown);
        (_isOnBadge, _isOnCross) = (false, false);
        _icon.Grow(false);
    }

    void PlaceCross()
    {
        bool isRevealed = _isEditing;
        if (_cross is not null) _container.Children.Remove(_cross.Visual);
        _cross = new(_painter, CrossMiddle, Palette.Paper, hasBelt: false, () => _grid.Remove(this));
        _container.Children.InsertAtTop(_cross.Visual);
        _cross.Reveal(false);
        if (isRevealed) _cross.Reveal(true);
    }

    static Color PlateColor(bool isOn) => Palette.White(isOn ? 0.12 : 0.08);
    static Color LightColor(bool isOn) => isOn ? Palette.Ink : Palette.Fill;

    void Paint()
    {
        bool isOnWords = _isOver && !_isOnBadge && !_isEditing, isLit = _look.IsOn || _isOver, hasArrow = _lead is not null && !_isEditing;
        _icon.Set(_look.Icon, _look.IsOn ? Palette.Body : _isOver && _isOnBadge ? Palette.Ink : Glass.Soft);
        string name = _painter.Shorten(_look.Name, TextStyle.Strong, _room - (hasArrow ? ArrowRoom : 0));
        _name.Set(name, isLit ? Palette.Ink : Glass.Soft);
        if (_lead is not null)
        {
            _arrow.Place(new(TextLeft + _painter.Measure(name, TextStyle.Strong) + 1, 9));
            _arrow.Set(hasArrow ? Icons.Right : "", isOnWords ? Palette.Ink : Glass.Quiet);
        }
        _state.Set(_painter.Shorten(_look.State, TextStyle.Caption, _room), isOnWords ? Palette.Ink : _look.IsOn ? Glass.Soft : Glass.Quiet);
    }

    // ---- Мышь ----

    public override void Hover(bool isOver)
    {
        _isOver = isOver;
        WasHovered |= isOver;
        if (!isOver)
        {
            _isOnBadge = false;
            SetOnCross(false);
        }
        Paint();
        _icon.Grow(_isOver && _isOnBadge);
    }

    void SetOnCross(bool isOnCross)
    {
        if (isOnCross == _isOnCross) return;
        _isOnCross = isOnCross;
        _cross?.Hover(isOnCross);
    }

    public override void Move(Vector2 point)
    {
        if (_isEditing)
        {
            SetOnCross(IsOnCross(point));
            return;
        }
        bool isOnBadge = IsOnBadge(point);
        if (isOnBadge == _isOnBadge) return;
        _isOnBadge = isOnBadge;
        Paint();
        _icon.Grow(_isOver && isOnBadge);
    }

    public override void Press(Vector2 point)
    {
        if (_isEditing)
        {
            _isCrossPressed = IsOnCross(point);
            if (_isCrossPressed) _cross!.Press(point - Position);
            else _grip = point - Position;
            return;
        }
        _isBadgePressed = IsOnBadge(point);
        SetPressed(_isBadgePressed);
    }

    public override void Drag(Vector2 point)
    {
        if (_isCrossPressed) _cross!.Drag(point - Position);
        else if (_grip is { } grip)
        {
            if (!_isCarried && Vector2.Distance(point - Position, grip) > DragDistance)
            {
                Raise(true);
                _grid.Lift(this);
            }
            if (_isCarried) _grid.Carry(this, point - grip);
        }
        else if (!_isEditing) SetPressed(_isBadgePressed && Contains(point) && IsOnBadge(point));
    }

    public override void Release(Vector2? point)
    {
        var (wasCrossPressed, wasCarried, wasHeld) = (_isCrossPressed, _isCarried, _grip is not null);
        (_isCrossPressed, _grip) = (false, null);
        if (wasCrossPressed)
        {
            _cross!.Release(point - Position);
            return;
        }
        if (wasCarried)
        {
            Raise(false);
            _grid.Drop(this, isKept: point is not null);
        }
        if (wasHeld || _isEditing) return;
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

/// <summary>Что плитка делает.</summary>
/// <param name="Click">Щелчок по квадрату.</param>
/// <param name="Lead">Что открывают слова рядом; null — ничего.</param>
readonly record struct TileDeed(Action Click, Action? Lead);

/// <summary>
/// Плитки карточки по две в ряд; последняя, которой не нашлось пары, занимает весь ряд. Они не пересоздаются, а переезжают: и когда одну убрали или добавили, и когда её несут на другое место.
/// Пока несут, остальные расступаются, а там, куда плитка встанет, лежит её бледный след.
/// </summary>
sealed class TileGrid : Strip
{
    const int Columns = 2, MoveTime = 200, FadeTime = 100;
    const float Step = Tile.Height + Tile.Gap;
    /// <summary>К скруглению карточки плитка ближе, чем строки.</summary>
    const float FirstTop = -2;

    readonly Compositor _compositor;
    readonly Func<QuickItem, TileDeed> _deed;
    readonly Action<QuickItem, QuickItem> _move;
    readonly Action<QuickItem> _remove;
    readonly Action _refresh;
    readonly Action<Control> _register, _unregister;
    readonly List<Tile> _tiles = []; // в том порядке, в каком видны
    readonly List<(Tile Tile, double At)> _gone = []; // убранные и когда они растают
    IReadOnlyList<QuickItem> _items = [];
    bool _isEditing;
    Tile? _carried;
    int _place; // над каким она местом
    SpriteVisual? _slot;

    /// <param name="deed">Что какая плитка делает.</param>
    /// <param name="move">Переставляет первую на место второй.</param>
    /// <param name="refresh">Просит составить карточку ещё раз.</param>
    public TileGrid(Painter painter, Func<QuickItem, TileDeed> deed, Action<QuickItem, QuickItem> move, Action<QuickItem> remove, Action refresh, Action<Control> register, Action<Control> unregister) : base(painter, 0)
    {
        (_compositor, _deed, _move, _remove, _refresh, _register, _unregister) = (painter.Compositor, deed, move, remove, refresh, register, unregister);
    }

    /// <summary>Плитка, если такая на карточке есть.</summary>
    public Tile? this[QuickItem item] => _tiles.Find(tile => tile.Item == item);

    /// <param name="items">Плитки по порядку.</param>
    /// <param name="tell">Что на какой написано.</param>
    /// <param name="isHeld">На карточке что-то держат нажатым: из-под пальца плитки не уезжают, а новое встанет, когда его отпустят.</param>
    /// <returns>true, если под стоячим курсором теперь может быть другая.</returns>
    public bool Set(IReadOnlyList<QuickItem> items, Func<QuickItem, TileLook> tell, bool isEditing, bool isHeld)
    {
        if (isHeld && !isEditing && !_isEditing && _tiles.Count > 0)
        {
            foreach (var tile in _tiles) tile.Set(tell(tile.Item), isEditing);
            return false;
        }
        bool isFirst = _tiles.Count == 0 && !IsPlaced;
        QuickItem[] before = [.. _tiles.Select(tile => tile.Item)];
        (_items, _isEditing) = (items, isEditing);
        double now = Clock.Now;
        foreach (var (tile, _) in _gone.Where(its => its.At <= now)) Visual.Children.Remove(tile.Visual);
        _gone.RemoveAll(its => its.At <= now);
        foreach (var tile in _tiles.Where(tile => !items.Contains(tile.Item)).ToArray()) Forget(tile);
        var order = Order();
        Height = (order.Count + Columns - 1) / Columns * Step;
        for (int i = 0; i < order.Count; i++)
        {
            var (corner, width) = PlaceOf(i, order.Count);
            int at = _tiles.FindIndex(tile => tile.Item == order[i]);
            bool isNew = at < 0;
            var tile = isNew ? Create(order[i], width, isFading: !isFirst) : _tiles[at];
            if (!isNew) _tiles.RemoveAt(at);
            _tiles.Insert(i, tile);
            tile.Set(tell(order[i]), isEditing);
            if (tile != _carried) tile.Place(corner, width, IsPlaced ? Top : 0, isNew ? 1 : MoveTime);
        }
        Controls.Clear();
        Controls.AddRange(_tiles);
        return !isFirst && !order.SequenceEqual(before);
    }

    Tile Create(QuickItem item, float width, bool isFading)
    {
        var (click, lead) = _deed(item);
        var tile = new Tile(Painter, this, item, width, click, lead);
        Add(tile.Visual);
        if (IsPlaced) _register(tile); // а иначе это сделает страница, когда поставит на место всю полосу
        if (!isFading) return tile;
        tile.Visual.Opacity = 0;
        _compositor.Fade(tile.Visual, 1, 160, delay: 60);
        return tile;
    }

    void Forget(Tile tile)
    {
        if (tile == _carried) Settle(); // убрали под рукой
        _tiles.Remove(tile);
        if (IsPlaced) _unregister(tile);
        _compositor.Fade(tile.Visual, 0, FadeTime);
        _gone.Add((tile, Clock.Now + FadeTime / 1000d));
    }

    /// <summary>Место плитки в полосе. Пока карточку правят, все одной ширины: иначе последняя росла бы и сжималась под рукой.</summary>
    (Vector2 Corner, float Width) PlaceOf(int index, int count)
    {
        const float whole = QuickSheet.Width - 2 * QuickSheet.Inset, half = (whole - Tile.Gap) / Columns;
        bool isAlone = !_isEditing && index == count - 1 && index % Columns == 0;
        return (new(QuickSheet.Inset + index % Columns * (half + Tile.Gap), FirstTop + index / Columns * Step), isAlone ? whole : half);
    }

    // ---- Правка ----

    /// <summary>Порядок, каким он виден: ту, что несут, остальные пропускают.</summary>
    List<QuickItem> Order()
    {
        List<QuickItem> order = [.. _items];
        if (_carried is null) return order;
        order.Remove(_carried.Item);
        _place = Math.Clamp(_place, 0, order.Count);
        order.Insert(_place, _carried.Item);
        return order;
    }

    public void Remove(Tile tile) => _remove(tile.Item);

    public void Lift(Tile tile)
    {
        if (!_tiles.Contains(tile)) return; // пока её держали нажатой, она пропала: вынули Bluetooth
        (_carried, _place) = (tile, _tiles.IndexOf(tile));
        Visual.Children.Remove(tile.Visual);
        Visual.Children.InsertAtTop(tile.Visual);
        if (_slot is null)
        {
            var size = new Vector2(PlaceOf(0, 2).Width, Tile.Height);
            _slot = Painter.CreateSprite(_compositor.CreateColorBrush(Palette.White(0.05)), default, size);
            _slot.Clip = Painter.CreateRoundClip(size, Tile.Radius);
            _slot.Opacity = 0;
            Visual.Children.InsertAtBottom(_slot);
        }
        PlaceSlot(1);
        _compositor.Fade(_slot, 1, 120);
    }

    void PlaceSlot(int milliseconds) => _compositor.Ease(_slot!, "Offset", new(Painter.Align(PlaceOf(_place, _tiles.Count).Corner), 0), milliseconds);

    /// <param name="corner">Где её угол на карточке.</param>
    public void Carry(Tile tile, Vector2 corner)
    {
        if (tile != _carried) return;
        const float reach = 6; // дальше края карточки нести её некуда
        var (first, last) = (PlaceOf(0, _tiles.Count).Corner, PlaceOf(_tiles.Count - 1, _tiles.Count).Corner);
        float right = PlaceOf(1, 2).Corner.X;
        tile.Follow(new(Math.Clamp(corner.X, first.X - reach, right + reach), Math.Clamp(corner.Y, Top + first.Y - reach, Top + last.Y + reach)), Top);
        int column = tile.Heart.X < QuickSheet.Width / 2 ? 0 : 1, row = Math.Max(0, (int)((tile.Heart.Y - Top - FirstTop) / Step));
        int place = Math.Clamp(row * Columns + column, 0, _tiles.Count - 1);
        if (place == _place) return;
        _place = place;
        PlaceSlot(MoveTime);
        _refresh();
    }

    public void Drop(Tile tile, bool isKept)
    {
        if (tile != _carried) return;
        var place = _items[_place];
        Settle();
        if (isKept) _move(tile.Item, place);
        _refresh(); // и та, что осталась на своём месте, должна на него лечь
    }

    void Settle()
    {
        _carried = null;
        _compositor.Fade(_slot!, 0, 160);
    }
}
