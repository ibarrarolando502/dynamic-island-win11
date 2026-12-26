using System.Numerics;
using Island.Core;
using Island.Interop;
using Island.Rendering;
using Windows.UI.Composition;

namespace Island.Views;

/// <summary>
/// Куда вывести звук: значок, имя и галочка у того, где он сейчас. Раскрывается прямо на плеере, под кнопками, как слова под файлами. Если устройств больше, чем строк,
/// список листает колесо.
/// </summary>
/// <param name="choose">Устройство выбрали.</param>
sealed class DeviceList(Painter painter, Action<SoundDevice> choose) : Section(painter, default)
{
    public const int MaxRows = 4;
    public const float RowHeight = 36;
    /// <summary>Столько секунд галочка стоит у выбранного, пока Windows переводит туда звук. Если не вышло, она возвращается.</summary>
    const double SwitchTime = 2;

    readonly Row?[] _rows = new Row?[MaxRows];
    IReadOnlyList<SoundDevice> _items = [];
    string _current = "", _wanted = "";
    double _wantedUntil = double.NegativeInfinity;
    float _top;
    int _first;
    SpriteVisual? _thumb;

    /// <summary>Сколько строк видно.</summary>
    public int Rows => Math.Min(_items.Count, MaxRows);

    /// <summary>Устройств больше, чем строк.</summary>
    public bool CanScroll => _items.Count > MaxRows;

    /// <param name="current">Где звук сейчас.</param>
    /// <param name="top">Откуда начинается список.</param>
    public void Set(IReadOnlyList<SoundDevice> items, SoundDevice? current, float top)
    {
        string before = _current;
        (_items, _current, _top) = (items, current?.Id ?? "", top);
        if (_current == _wanted) _wanted = "";
        if (_current == before) return;
        // Звук перевели клавишей или в самой Windows: строка, где он теперь, могла остаться за краем списка.
        int at = _items.TakeWhile(item => item.Id != _current).Count();
        if (at < _items.Count) _first = Math.Clamp(_first, at - MaxRows + 1, at);
    }

    /// <summary>Открывают список: нынешнее устройство должно быть на виду.</summary>
    public void Rewind()
    {
        _wanted = "";
        _first = Math.Max(0, _items.TakeWhile(item => item.Id != _current).Count() - MaxRows + 1);
    }

    public void Scroll(int steps) => _first += steps;

    public override double Update(double now)
    {
        if (now >= _wantedUntil) _wanted = "";
        _first = Math.Clamp(_first, 0, Math.Max(0, _items.Count - MaxRows));
        string chosen = _wanted.Length > 0 ? _wanted : _current;
        bool isSeen = IsShown; // пока список только открывается, под курсором его строк ещё нет
        for (int i = 0; i < MaxRows; i++)
        {
            var item = _items.ElementAtOrDefault(_first + i);
            if (item is not null) _rows[i] ??= Add(new Row(Painter, Choose));
            if (_rows[i] is not { } row) continue;
            row.Show(item is not null);
            if (item is null) continue;
            row.Place(_top + i * RowHeight, isSeen);
            row.Set(item, item.Id == chosen, isSeen);
        }
        ShowThumb();
        return _wanted.Length > 0 ? _wantedUntil : Never;
    }

    /// <summary>Полоска у края: видно, что список длиннее.</summary>
    void ShowThumb()
    {
        if (_thumb is not null) _thumb.IsVisible = CanScroll;
        if (!CanScroll) return;
        const float inset = 8, track = MaxRows * RowHeight - 2 * inset;
        if (_thumb is null) Add(_thumb = Painter.CreateSprite(Painter.Compositor.CreateColorBrush(Palette.Level), default, default));
        var size = new Vector2(ListArea.ThumbSize, track * MaxRows / _items.Count);
        if (_thumb.Size != size)
        {
            _thumb.Size = size;
            _thumb.Clip = Painter.CreateRoundClip(size, ListArea.ThumbSize / 2);
        }
        _thumb.Offset = new(Painter.Align(new(Card.Width - 10, _top + inset + track * _first / _items.Count)), 0);
    }

    void Choose(SoundDevice device)
    {
        if (device.Id == _current && _wanted.Length == 0) return;
        (_wanted, _wantedUntil) = (device.Id, Clock.Now + SwitchTime);
        choose(device);
    }

    /// <summary>Одно устройство. Как и у остальных слов острова, белым написано выбранное и то, что под курсором.</summary>
    sealed class Row : Control
    {
        const float Side = 27, Reach = 13, IconSize = 17, TextLeft = Side + IconSize + 13, Gap = 8, CheckRoom = 26, Radius = 12;

        readonly Painter _painter;
        readonly Action<SoundDevice> _choose;
        readonly ContainerVisual _container;
        readonly CompositionColorBrush _background;
        readonly TextLabel _icon, _what, _whose, _check;
        SoundDevice? _device;
        bool _isChosen, _isOver;

        public Row(Painter painter, Action<SoundDevice> choose) : base(new(Side - Reach, 0), new(Card.Width - 2 * (Side - Reach), RowHeight))
        {
            (_painter, _choose) = (painter, choose);
            _container = painter.Compositor.CreateContainerVisual();
            _background = painter.Compositor.CreateColorBrush(Palette.White(0));
            var plate = painter.CreateSprite(_background, default, Size);
            plate.Clip = painter.CreateRoundClip(Size, Radius);
            const float room = Card.Width - Side - CheckRoom - TextLeft;
            _icon = new(painter, TextStyle.Icon(IconSize), new(Reach, 0), new(IconSize + 4, RowHeight));
            _what = new(painter, TextStyle.Strong, new(TextLeft - Side + Reach, -1), new(room, RowHeight));
            _whose = new(painter, TextStyle.Body, default, new(room, RowHeight));
            _check = new(painter, TextStyle.Icon(14), new(Size.X - Reach - CheckRoom, 0), new(CheckRoom, RowHeight), TextAlignment.Right);
            foreach (var visual in (ReadOnlySpan<Visual>)[plate, _icon.Visual, _what.Visual, _whose.Visual, _check.Visual]) _container.Children.InsertAtTop(visual);
        }

        public override Visual Visual => _container;
        protected override Vector2 Padding => Vector2.Zero;

        /// <summary>Строки сдвигаются, когда трек сменяется эфиром. Начатый щелчок метил тогда в другую.</summary>
        public void Place(float top, bool isSeen)
        {
            if (Position.Y == top) return;
            if (isSeen) Renew();
            Position = new(Side - Reach, top);
            _container.Offset = new(_painter.Align(Position), 0);
        }

        public void Set(SoundDevice device, bool isChosen, bool isSeen)
        {
            if (device == _device && isChosen == _isChosen) return;
            if (isSeen && _device is not null && _device.Id != device.Id) Renew(); // под курсором теперь другое, и начатый щелчок метил не в него
            (_device, _isChosen) = (device, isChosen);
            Paint();
        }

        void Paint()
        {
            const float room = Card.Width - Side - CheckRoom - TextLeft;
            if (_device is not { } device) return;
            var (what, whose) = device.Parts;
            var ink = _isChosen || _isOver ? Palette.Ink : Palette.Quiet;
            what = _painter.Shorten(what, TextStyle.Strong, room);
            float left = _painter.Measure(what, TextStyle.Strong) + Gap;
            whose = room - left > 40 ? _painter.Shorten(whose, TextStyle.Body, room - left) : "";
            _icon.Set(Icons.For(device.Kind), ink);
            _what.Set(what, ink);
            _whose.Place(new(TextLeft - Side + Reach + left, -1));
            _whose.Set(whose, Palette.Quiet);
            _check.Set(_isChosen ? Icons.Check : "", Palette.Ink);
        }

        public override void Hover(bool isOver)
        {
            _isOver = isOver;
            _painter.Compositor.Recolor(_background, isOver ? Palette.Hover : Palette.White(0), 120);
            Paint();
        }

        public override void Release(Vector2? point)
        {
            if (point is { } at && Contains(at) && _device is { } device) _choose(device);
        }
    }
}
