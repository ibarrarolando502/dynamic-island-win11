using System.Drawing;
using System.Numerics;
using Island.Core.Dock;
using Island.Interop;
using Island.Rendering;
using Island.Views;
using Windows.UI.Composition;

namespace Island.Dock;

/// <summary>Как называется то, что под курсором.</summary>
sealed class NameCard : DockCard
{
    public const float Side = 14, Height = 32, MaxWidth = 320;
    const float MinWidth = 56;

    readonly TextLabel _label;

    public NameCard(Painter painter, string name) : base(painter)
    {
        Name = name;
        name = painter.Shorten(name, TextStyle.Body, MaxWidth);
        Fit(new(MathF.Max(MinWidth, painter.Measure(name, TextStyle.Body) + 2 * Side), Height));
        _label = new TextLabel(painter, TextStyle.Body, new(0, -1), Size, TextAlignment.Center);
        _label.Set(name, Palette.Ink);
        Add(_label.Visual);
    }

    public string Name { get; private set; }

    /// <summary>Меняет надпись на месте: громкость крутят колесом, и число меняется прямо под курсором.</summary>
    /// <returns>false, если новая сюда не помещается.</returns>
    public bool Rename(string name)
    {
        if (Painter.Measure(name, TextStyle.Body) + Side > Size.X) return false;
        _label.Set(Name = name, Palette.Ink);
        return true;
    }
}

/// <param name="Close">Что делает крестик; null — крестика нет.</param>
/// <param name="IsQuiet">Второстепенное: строка тише остальных.</param>
readonly record struct CardRow(string Text, Action Click, Action? Close = null, bool IsQuiet = false);

/// <summary>Строки одна под другой и слова под ними: окна программы и то, что с ней можно сделать. Как и во всех списках острова, под курсором остальные строки притихают.</summary>
sealed class RowsCard : DockCard
{
    const float Side = 18, Edge = 9, RowHeight = 34, WordsHeight = 36, WordGap = 22, CrossRoom = 26, MinWidth = 150, MaxWidth = 340;
    /// <summary>Больше строк в карточку не помещается.</summary>
    public const int MaxRows = 11;

    readonly List<(ClickArea Area, Cross? Cross, ContainerVisual Visual, TextLabel Label, float Room)> _rows = [];
    Control? _lit;
    bool _isLit;

    public RowsCard(Painter painter, IReadOnlyList<CardRow> rows, params IReadOnlyList<CardRow> words) : base(painter)
    {
        rows = [.. rows.Take(MaxRows)];
        float width = words.Sum(word => painter.Measure(word.Text, TextStyle.Small)) + WordGap * (words.Count - 1);
        foreach (var row in rows) width = MathF.Max(width, painter.Measure(row.Text, TextStyle.Body) + (row.Close is null ? 0 : CrossRoom));
        Fit(new(Math.Clamp(width + 2 * Side, MinWidth, MaxWidth), 2 * Edge + rows.Count * RowHeight + (words.Count > 0 ? WordsHeight : 0)));
        width = Size.X;

        float top = Edge;
        foreach (var row in rows)
        {
            var visual = painter.Compositor.CreateContainerVisual();
            float room = width - 2 * Side - (row.Close is null ? 0 : CrossRoom);
            var label = new TextLabel(painter, TextStyle.Body, new(Side, top), new(room, RowHeight));
            label.Set(painter.Shorten(row.Text, TextStyle.Body, room), row.IsQuiet ? Glass.Soft : Palette.Ink);
            visual.Children.InsertAtTop(label.Visual);
            Cross? cross = null;
            if (row.Close is { } close)
            {
                cross = Register(new Cross(painter, new(width - Side - 7, top + RowHeight / 2), Palette.FillLit, hasBelt: false, close)); // раньше самой строки: он лежит поверх неё
                cross.Reveal(false);
                visual.Children.InsertAtTop(cross.Visual);
            }
            _rows.Add((Register(new ClickArea(painter, new(0, top), new(width, RowHeight), row.Click)), cross, visual, label, room));
            Add(visual);
            top += RowHeight;
        }
        float left = Side;
        foreach (var word in words)
        {
            var size = new Vector2(painter.Measure(word.Text, TextStyle.Small), 20);
            Add(new WordButton(painter, new(left, top + (WordsHeight - size.Y) / 2 - 1), size, new(WordGap / 2 - 1, 8), TextStyle.Small, word.Text, word.Click)).Set(Glass.Soft);
            left += size.X + WordGap;
        }
    }

    /// <summary>Чьи окна стоят в первых строках. Пока они те же, карточку заново не собирают, даже если сменились заголовки.</summary>
    public IReadOnlyList<nint> Windows { get; init; } = [];

    /// <summary>Меняет надписи окон на месте: у иных программ заголовок бежит, и список иначе мигал бы под курсором. Окон бывает больше, чем строк, а под ними стоят и другие: своё у строки окна — крестик.</summary>
    public void Rename(IReadOnlyList<string> names)
    {
        for (int i = 0; i < Math.Min(names.Count, _rows.Count) && _rows[i].Cross is not null; i++) _rows[i].Label.Set(Painter.Shorten(names[i], TextStyle.Body, _rows[i].Room), Palette.Ink);
    }

    public override double Update(double now)
    {
        if (_isLit && Hovered == _lit) return Never;
        (_lit, _isLit) = (Hovered, true);
        bool isOnRow = _rows.Exists(row => row.Area == _lit || row.Cross is not null && row.Cross == _lit);
        foreach (var (area, cross, visual, _, _) in _rows)
        {
            bool isUnder = _lit == area || cross is not null && _lit == cross;
            cross?.Reveal(isUnder);
            Painter.Compositor.Fade(visual, isOnRow && !isUnder ? Palette.Aside : 1, 140);
        }
        return Never;
    }
}

/// <summary>Подпись над карточкой, такая же, как у программ на панели. Лежит она вне карточки: мышь не ловит и места внутри не занимает.</summary>
sealed class CardTip(Painter painter, DockCard owner)
{
    const float Gap = 4, Side = 8;
    /// <summary>Столько секунд первая подпись ждёт: курсор мог идти и мимо. Дальше они сменяются сразу.</summary>
    const double Patience = 0.25;

    ContainerVisual? _layer;
    GlassPlate? _plate, _gone;
    string _text = "";
    float _middle;
    double _since;

    /// <param name="text">Пусто — подписывать нечего.</param>
    /// <param name="middle">Середина того, что подписано, на карточке.</param>
    public void Set(string text, float middle)
    {
        bool isSame = _text.Length > 0 && middle == _middle; // та же вещь, только слова о ней другие: торрент, например, пишет туда скорость
        if (text == _text && (isSame || text.Length == 0)) return;
        double now = Island.Core.Clock.Now;
        if (_text.Length == 0) _since = now;
        Remove(isSame && text.Length > 0 ? 1 : 80);
        (_text, _middle) = (text, middle);
        if (text.Length == 0) return;
        var frame = owner.Frame!;
        if (_layer is null)
        {
            _layer = frame.AddLayer(owner.Size);
            frame.Shaded += Reshade;
        }
        text = painter.Shorten(text, TextStyle.Body, NameCard.MaxWidth);
        var size = painter.Align(new(painter.Measure(text, TextStyle.Body) + 2 * NameCard.Side + 1, NameCard.Height));
        _plate = new(painter, frame, size, NameCard.Height / 2, isMenu: false);
        var label = new TextLabel(painter, TextStyle.Body, new(0, -1), size, TextAlignment.Center);
        label.Set(text, Palette.Ink);
        _plate.Content.Children.InsertAtTop(label.Visual);
        float least = owner.Space.Left + Side, most = owner.Space.Right - Side - size.X;
        _plate.Visual.Offset = new(painter.Align(new(Math.Clamp(middle - size.X / 2, least, MathF.Max(least, most)), -Gap - size.Y)), 0);
        _layer.Children.InsertAtTop(_plate.Visual);
        _plate.Fade(1, isSame ? 1 : 110, delay: (int)(1000 * Math.Max(0, _since + Patience - now)));
    }

    void Remove(int milliseconds)
    {
        if (_gone is not null) _layer!.Children.Remove(_gone.Visual);
        _gone = _plate;
        _plate = null;
        _gone?.Fade(0, milliseconds);
    }

    /// <summary>Карточка закрывается, и подпись вместе с ней.</summary>
    public void Leave()
    {
        Remove(80);
        if (_layer is not null) owner.Frame!.Shaded -= Reshade;
    }

    void Reshade() => _plate?.Reshade();
}

/// <summary>Значки программ, которые живут у часов. Нажатия уходят самим программам, а меню открывают уже они. Чей значок под курсором, написано над карточкой.</summary>
sealed class TrayCard : DockCard
{
    /// <summary>Место одного значка и поле вокруг всех.</summary>
    const float Cell = 32, Edge = 6;
    const float IconSize = 16, EmptySide = 18, EmptyHeight = 40;
    const int Columns = 6;

    readonly ITrayIcons _tray;
    readonly List<TrayCell> _cells = [];
    readonly CardTip _tip;
    TrayCell? _pressed; // по этому значку щёлкнули, и подпись только мешала бы меню программы

    public TrayCard(Painter painter, ITrayIcons tray) : base(painter)
    {
        _tray = tray;
        _tip = new(painter, this);
        int count = _tray.Items.Count, columns = Math.Clamp(count, 1, Columns);
        if (count == 0)
        {
            string empty = L("Значков нет", "No icons");
            Fit(new(painter.Measure(empty, TextStyle.Body) + 2 * EmptySide, EmptyHeight));
            var label = new TextLabel(painter, TextStyle.Body, new(0, -1), Size, TextAlignment.Center);
            label.Set(empty, Glass.Quiet);
            Add(label.Visual);
            return;
        }
        Fit(new(columns * Cell + 2 * Edge, (count + Columns - 1) / Columns * Cell + 2 * Edge));
        for (int i = 0; i < count; i++) _cells.Add(Add(new TrayCell(painter, new((Size.X - columns * Cell) / 2 + i % Columns * Cell, Edge + i / Columns * Cell))));
    }

    /// <summary>Значков стало больше или меньше, и карточку пора собрать заново.</summary>
    public bool IsStale => _tray.Items.Count != _cells.Count;

    /// <summary>Значок под курсором.</summary>
    public TrayItem? Pointed => (Hovered as TrayCell)?.Item;

    public override double Update(double now)
    {
        var items = _tray.Items;
        for (int i = 0; i < Math.Min(items.Count, _cells.Count); i++) _cells[i].Set(items[i]);
        var cell = Hovered as TrayCell;
        if (cell != _pressed) _pressed = null;
        _tip.Set(_pressed is null ? cell?.Item?.Tip.ReplaceLineEndings(", ") ?? "" : "", cell?.Middle ?? 0);
        return Never;
    }

    public override void Click(Control control, MouseButton button, Point point)
    {
        if (control is not TrayCell { Item: { } item } cell) return;
        _pressed = cell;
        _tray.Press(item, button switch { MouseButton.Right => TrayPress.RightClick, MouseButton.Middle => TrayPress.MiddleClick, _ => cell.IsDouble() ? TrayPress.DoubleClick : TrayPress.Click }, point);
    }

    public override void Close() => _tip.Leave();

    sealed class TrayCell : Control
    {
        readonly Painter _painter;
        readonly ContainerVisual _container;
        SpriteVisual? _picture;
        CompositionDrawingSurface? _surface;
        Island.Core.Picture? _shown;
        double _clickedAt = double.NegativeInfinity;

        public TrayCell(Painter painter, Vector2 position) : base(position, new(Cell))
        {
            _painter = painter;
            _container = painter.Compositor.CreateContainerVisual();
            (_container.Size, _container.Offset, _container.CenterPoint) = (new(Cell), new(painter.Align(position), 0), new(Cell / 2, Cell / 2, 0));
        }

        public override Visual Visual => _container;
        protected override Vector2 Padding => Vector2.Zero;
        public TrayItem? Item { get; private set; }

        /// <summary>Второй щелчок двойного: программы отличают его от двух обычных.</summary>
        public bool IsDouble()
        {
            double now = Island.Core.Clock.Now;
            bool isDouble = now - _clickedAt < PanelView.DoubleClickTime;
            _clickedAt = isDouble ? double.NegativeInfinity : now;
            return isDouble;
        }

        public void Set(TrayItem item)
        {
            Item = item;
            if (ReferenceEquals(item.Icon, _shown) && _picture is not null) return;
            _shown = item.Icon;
            if (_picture is not null) _picture.IsVisible = _shown is not null;
            if (_shown is null) return;
            // Все одного размера, как и у самой Windows. Рисуют такие значки чаще всего под него, и тогда они ложатся пиксель в пиксель; кто-то даёт вдвое крупнее, и его значок уменьшается.
            float side = MathF.Round(IconSize * _painter.Scale);
            if (_surface is null || (float)_surface.Size.Width != side)
            {
                if (_picture is not null) _container.Children.Remove(_picture);
                _surface = _painter.CreateSurface(new(side), scale: 1);
                _container.Children.InsertAtTop(_picture = _painter.CreateSprite(_surface, new((Cell - side / _painter.Scale) / 2)));
            }
            CompositionInterop.Draw(_surface, 1, context => context.DrawPixels(_shown.Pixels, _shown.Size, _shown.Size, default, new(side)));
        }

        public override void Hover(bool isOver) => _painter.Compositor.Ease(_container, "Scale", new(isOver ? 1.18f : 1), 150);
    }
}
