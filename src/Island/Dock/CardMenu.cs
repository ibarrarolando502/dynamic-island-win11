using System.Drawing;
using System.Numerics;
using Island.Core;
using Island.Interop;
using Island.Rendering;
using Island.Views;
using Windows.UI.Composition;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Island.Dock;

/// <summary>Строка меню.</summary>
/// <param name="IsMarked">С янтарной точкой, как у Windows: заодно поставятся обновления.</param>
readonly record struct MenuLine(string Glyph, string Text, Action Click, bool IsMarked = false);

/// <summary>Чьё это меню: картинка, имя и пояснение над строками.</summary>
readonly record struct MenuHead(string Name, string About, Picture? Face);

/// <summary>
/// Меню поверх карточки, как у самой Windows: над кнопкой или у курсора встаёт плашка из того же стекла, в строке значок и слова. Пока оно открыто, мышь и клавиши достаются ему, а щелчок мимо только закрывает его.
/// Подложки под строкой нет: под курсором остальные притихают, как и во всех списках острова.
/// </summary>
sealed class CardMenu
{
    public const float RowHeight = 38;
    const float Edge = 7, IconMiddle = 25, TextLeft = 50, NoteLeft = 17, Side = 24, Radius = 16, MinWidth = 200, NoteWidth = 300, MaxWidth = 380;
    const float FaceSize = 40, FaceLeft = 18, HeadHeight = 76, NoteTop = 13;
    const float FaceMiddle = FaceLeft + FaceSize / 2, NameLeft = FaceLeft + FaceSize + 14; // под картинкой стоят значки строк, а под именем их слова
    /// <summary>С такого расстояния меню приезжает на место.</summary>
    const float Slide = 8;
    /// <summary>Рука дрожит: на столько сдвигается курсор между щелчками двойного.</summary>
    const float Tremble = 4;
    /// <summary>Столько секунд между ними бывает у неторопливой руки. Если курсор сдвинулся, ждать не нужно вовсе.</summary>
    const double DoubleClick = 0.7;

    readonly Painter _painter;
    readonly DockCard _owner;
    readonly Action _changed;
    readonly Area _shield, _body; // всё, что мимо меню, и само оно между строками
    readonly List<Row> _rows = [];
    ContainerVisual? _layer;
    GlassPlate? _plate, _gone;
    RectangleF _place;
    Row? _lit;
    Vector2? _takenAt; // где щёлкнули по строке, из-за которой открылось это меню
    double _shownAt;

    /// <param name="owner">Карточка, поверх которой оно встаёт.</param>
    /// <param name="changed">Открылось или закрылось.</param>
    public CardMenu(Painter painter, DockCard owner, Action changed)
    {
        (_painter, _owner, _changed) = (painter, owner, changed);
        (_shield, _body) = (new(painter, Close) { Owner = owner }, new(painter, () => { }) { Owner = owner });
    }

    public bool IsOpen => _rows.Count > 0;

    /// <summary>Сколько займёт меню из одних строк.</summary>
    public static float TallOf(int lines) => 2 * Edge + lines * RowHeight;

    /// <param name="corner">Угол, у которого оно встаёт, в единицах карточки.</param>
    /// <param name="isAbove">Растёт от угла вверх, а не вниз.</param>
    /// <param name="isLeftward">И влево, а не вправо.</param>
    /// <param name="limits">За эти края оно не выходит.</param>
    /// <param name="note">Что сказать над строками.</param>
    public void Show(Vector2 corner, bool isAbove, bool isLeftward, RectangleF limits, IReadOnlyList<MenuLine> items, string note = "", MenuHead? head = null)
    {
        Remove();
        _shownAt = Clock.Now;
        var (iconMiddle, textLeft) = head is null ? (IconMiddle, TextLeft) : (FaceMiddle, NameLeft);
        float width = MathF.Max(MinWidth, textLeft + items.Max(line => _painter.Measure(line.Text, TextStyle.Body)) + Side);
        if (head is { } who) width = MathF.Max(width, NameLeft + MathF.Max(_painter.Measure(who.Name, TextStyle.Strong), _painter.Measure(who.About, TextStyle.Caption)) + Side);
        if (note.Length > 0) width = MathF.Max(width, NoteWidth);
        width += 1; // при дробном масштабе ширина округляется, и самой длинной строке не хватило бы волоска
        width = MathF.Min(width, MathF.Min(MaxWidth, limits.Width));
        float room = width - NoteLeft - Side, noteTall = 0;
        if (note.Length > 0)
        {
            using var layout = _painter.Layout(note, s_note, new(room, 200), TextAlignment.Left);
            noteTall = MathF.Ceiling(layout.Size.Y);
        }
        float above = head is not null ? HeadHeight : note.Length > 0 ? NoteTop + noteTall + 4 : 0;
        var size = _painter.Align(new(width, 2 * Edge + above + items.Count * RowHeight));
        var place = new Vector2(isLeftward ? corner.X - size.X : corner.X, isAbove ? corner.Y - size.Y : corner.Y);
        place = _painter.Align(new(Math.Clamp(place.X, limits.Left, MathF.Max(limits.Left, limits.Right - size.X)), Math.Clamp(place.Y, limits.Top, MathF.Max(limits.Top, limits.Bottom - size.Y))));
        _place = new(place.X, place.Y, size.X, size.Y);

        var frame = _owner.Frame!;
        if (_layer is null)
        {
            _layer = frame.AddLayer(_owner.Size);
            frame.Shaded += Reshade;
        }
        _plate = new(_painter, frame, size, Radius, isMenu: true);
        var lines = _plate.Content;

        if (head is { } its) AddHead(lines, its, room: size.X - NameLeft - Side, size.X);
        else if (note.Length > 0)
        {
            var label = new TextLabel(_painter, s_note, new(NoteLeft, Edge + NoteTop - 5), new(room, noteTall + 4));
            label.Set(note, Glass.Soft);
            lines.Children.InsertAtTop(label.Visual);
        }
        for (int i = 0; i < items.Count; i++)
        {
            var row = new Row(_painter, this, items[i], place, new(0, Edge + above + i * RowHeight), new(size.X, RowHeight), iconMiddle, textLeft) { Owner = _owner };
            _rows.Add(row);
            lines.Children.InsertAtTop(row.Visual);
        }
        _plate.Visual.Offset = new(place + new Vector2(0, isAbove ? Slide : -Slide), 0);
        _painter.Compositor.Ease(_plate.Visual, "Offset", new(place, 0), 170);
        _plate.Fade(1, 110);
        _layer.Children.InsertAtTop(_plate.Visual);
        _changed();
    }

    static readonly TextStyle s_note = TextStyle.Caption with { IsWrapped = true };

    void AddHead(ContainerVisual lines, MenuHead head, float room, float width)
    {
        float hair = MathF.Max(1, MathF.Floor(_painter.Scale)) / _painter.Scale;
        const float middle = FaceLeft + FaceSize / 2, line = 20; // сверху до картинки столько же, сколько слева
        var face = new PictureView(_painter, new(FaceLeft, middle - FaceSize / 2), FaceSize, FaceSize / 2) { GlyphColor = Glass.Quiet };
        face.Set(head.Face, Icons.Person);
        var name = new TextLabel(_painter, TextStyle.Strong, new(NameLeft, middle - line - 1), new(room, line));
        name.Set(_painter.Shorten(head.Name, TextStyle.Strong, room), Palette.Ink);
        var about = new TextLabel(_painter, TextStyle.Caption, new(NameLeft, middle), new(room, line));
        about.Set(_painter.Shorten(head.About, TextStyle.Caption, room), Glass.Quiet);
        foreach (var part in (ReadOnlySpan<Visual>)[face.Visual, name.Visual, about.Visual, _painter.CreateSprite(_painter.Compositor.CreateColorBrush(Palette.Line), new(FaceLeft, Edge + HeadHeight - 9), new(width - 2 * FaceLeft, hair))]) lines.Children.InsertAtTop(part);
    }

    public void Close()
    {
        if (!IsOpen) return;
        Remove();
        _changed();
    }

    /// <summary>Карточка закрывается, и меню вместе с ней; говорить об этом некому.</summary>
    public void Leave()
    {
        if (IsOpen) Remove(); // закрытое уже гаснет само
        if (_layer is not null) _owner.Frame!.Shaded -= Reshade;
    }

    void Reshade() => _plate?.Reshade();

    void Remove()
    {
        if (_gone is not null) _layer!.Children.Remove(_gone.Visual);
        _gone = _plate;
        (_plate, _lit, _place) = (null, null, default);
        _rows.Clear();
        _gone?.Fade(0, 80);
    }

    // ---- Мышь и клавиши ----

    /// <returns>Строка под курсором; между строк — само меню, а мимо него — то, что его закроет. null, если оно закрыто.</returns>
    public Control? Find(Vector2 point) => !IsOpen ? null : _rows.Find(row => row.Contains(point)) ?? (Control)(_place.Contains(point.X, point.Y) ? _body : _shield);

    /// <summary>Мимо меню ли это.</summary>
    public bool IsOutside(Control? control) => control == _shield;

    /// <summary>Щёлкнули правой кнопкой. На строке меню она значит то же, что и левая.</summary>
    /// <param name="at">Где.</param>
    /// <returns>false, если щёлкнули не по меню.</returns>
    public bool TakeRight(Control control, Vector2 at)
    {
        if (control is Row row) Take(row, at);
        return control is Row || control == _body;
    }

    /// <returns>false, если клавиша меню ни к чему: начали печатать.</returns>
    public bool Press(VIRTUAL_KEY key)
    {
        if (!IsOpen) return false;
        switch (key)
        {
            case VIRTUAL_KEY.VK_ESCAPE or VIRTUAL_KEY.VK_APPS: Close(); return true;
            case VIRTUAL_KEY.VK_DOWN or VIRTUAL_KEY.VK_TAB: Step(1); return true;
            case VIRTUAL_KEY.VK_UP: Step(-1); return true;
            case VIRTUAL_KEY.VK_RETURN: _lit?.Act(); return true;
            case VIRTUAL_KEY.VK_LEFT or VIRTUAL_KEY.VK_RIGHT or VIRTUAL_KEY.VK_PRIOR or VIRTUAL_KEY.VK_NEXT or VIRTUAL_KEY.VK_DELETE: return true; // список под меню ждёт
            default: return false;
        }
    }

    /// <summary>Меню открыли клавишей: выбрана первая строка, где бы ни стоял курсор.</summary>
    public void ChooseFirst() => Light(_rows[0]);

    /// <summary>Выбирает следующую строку, а из последней — первую.</summary>
    void Step(int by)
    {
        int at = _lit is null ? by > 0 ? -1 : 0 : _rows.IndexOf(_lit);
        Light(_rows[(at + by + _rows.Count) % _rows.Count]);
    }

    void Light(Row? row)
    {
        _lit = row;
        foreach (var its in _rows) its.Light(isLit: its == row, isAside: row is not null && its != row);
    }

    /// <summary>По строке щёлкнули. Меню, которое открылось из меню, встаёт на то же место, и второй щелчок двойного выбрал бы в нём что попало.</summary>
    void Take(Row row, Vector2 at)
    {
        if (_takenAt is { } before && Vector2.Distance(at, before) < Tremble && Clock.Now - _shownAt < DoubleClick) return;
        _takenAt = at;
        Act(row);
        if (!IsOpen) _takenAt = null;
    }

    void Act(Row row)
    {
        if (!_rows.Contains(row)) return; // меню закрыли, пока на строке держали кнопку: человек передумал
        Close(); // раньше самого дела: оно может закрыть карточку или спросить ещё о чём-то
        row.Line.Click();
    }

    /// <summary>Точка у правого нижнего края значка: ждут обновления.</summary>
    /// <param name="icon">Середина значка.</param>
    public static Visual CreateMark(Painter painter, Vector2 icon)
    {
        const float size = 6;
        var mark = painter.CreateSprite(painter.Compositor.CreateColorBrush(Palette.Amber), icon + new Vector2(7, 6) - new Vector2(size / 2), new(size));
        mark.Clip = painter.CreateRoundClip(new(size), size / 2);
        return mark;
    }

    /// <summary>Место, которое ловит щелчки, но ничего не показывает.</summary>
    internal sealed class Area(Painter painter, Action click) : Control(default, default)
    {
        public override Visual Visual { get; } = painter.Compositor.CreateContainerVisual();
        public override bool Contains(Vector2 point) => true;

        public override void Release(Vector2? point)
        {
            if (point is not null) click();
        }
    }

    sealed class Row : Control
    {
        readonly Painter _painter;
        readonly CardMenu _menu;
        readonly ContainerVisual _row;
        readonly GlyphPart _icon;

        /// <param name="menu">Угол меню на карточке.</param>
        /// <param name="position">Место строки в меню.</param>
        public Row(Painter painter, CardMenu owner, MenuLine line, Vector2 menu, Vector2 position, Vector2 size, float iconMiddle, float textLeft) : base(menu + position, size)
        {
            (_painter, _menu, Line) = (painter, owner, line);
            _row = painter.Compositor.CreateContainerVisual();
            _row.Offset = new(painter.Align(position), 0);
            _icon = new(painter, new(iconMiddle, size.Y / 2), 24, 16);
            _icon.Set(line.Glyph, Palette.Ink);
            float room = size.X - textLeft - Side;
            var text = new TextLabel(painter, TextStyle.Body, new(textLeft, -1), new(room, size.Y));
            text.Set(painter.Shorten(line.Text, TextStyle.Body, room), Palette.Ink);
            _row.Children.InsertAtTop(_icon.Visual);
            _row.Children.InsertAtTop(text.Visual);
            if (line.IsMarked) _row.Children.InsertAtTop(CreateMark(painter, new(iconMiddle, size.Y / 2)));
        }

        public MenuLine Line { get; }
        public override Visual Visual => _row;
        protected override Vector2 Padding => Vector2.Zero;

        public void Light(bool isLit, bool isAside)
        {
            _icon.Grow(isLit);
            _painter.Compositor.Fade(_row, isAside ? Palette.Aside : 1, 140);
        }

        public void Act() => _menu.Act(this);

        public override void Hover(bool isOver)
        {
            if (isOver) _menu.Light(this);
            else if (_menu._lit == this) _menu.Light(null);
        }

        /// <summary>Выбирали клавишами, а теперь мышь повели снова, пусть и по той же строке.</summary>
        public override void Move(Vector2 point)
        {
            if (_menu._lit != this) _menu.Light(this);
        }

        public override void Release(Vector2? point)
        {
            if (point is { } at && Contains(at)) _menu.Take(this, at);
        }
    }
}
