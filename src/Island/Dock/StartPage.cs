using System.Drawing;
using System.Numerics;
using Island.Core;
using Island.Core.Dock;
using Island.Interop;
using Island.Rendering;
using Island.Shell;
using Island.Views;
using Windows.UI.Composition;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Island.Dock;

/// <summary>
/// «Пуск», пока в нём ничего не набрали: закреплённые программы сеткой, под ними все остальные по буквам, внизу тот, кто за компьютером, и выключатель. Меню у них, как и у самих программ, встаёт поверх, см. <see cref="CardMenu"/>. Строка сверху и то, что находится по набранному, — от поиска, см. <see cref="SearchCard"/>.
/// Программ бывает полтораста, поэтому ячейки рисуются, только когда до них долистают.
/// </summary>
sealed class StartPage
{
    const float Top = 61, FootHeight = 60, Side = 26, End = SearchCard.Width - Side, IconMiddle = 42, TextLeft = 72;
    const int PinColumns = 6, Columns = 2;
    const float PinsTop = 12, PinHeight = 86, RowHeight = 40, LetterGap = 8, Space = 12;
    /// <summary>На столько колесо листает за один щелчок.</summary>
    const float Notch = 2 * RowHeight;
    /// <summary>Дальше этого нажатый значок не щёлкнули, а понесли.</summary>
    const float DragDistance = 6;
    /// <summary>Столько секунд ответа на вопрос ещё не ждут: это второй щелчок двойного, а слово ответа встаёт прямо под курсор.</summary>
    const double DoubleClick = 0.6;
    /// <summary>Столько секунд после колеса видна полоска прокрутки.</summary>
    const double ThumbTime = 0.9;

    /// <summary>О чём открыто меню. Others — выключить просят компьютер, с которого не вышел кто-то ещё.</summary>
    enum Topic { None, User, Power, Program, Others }

    readonly Painter _painter;
    readonly DockHost _host;
    readonly Action<Found, FoundAction> _run;
    readonly Action<Action> _leave;
    readonly Action<Control> _register, _unregister;
    readonly ContainerVisual _view, _content, _foot;
    readonly SpriteVisual _line, _footLine;
    readonly GlyphButton _power;
    readonly WhoButton _user;
    readonly CardMenu _menu;
    readonly Dictionary<string, StartCell> _pins = new(StringComparer.OrdinalIgnoreCase), _cells = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<char, (TextLabel Label, ContainerVisual Holder)> _letters = [];
    readonly IReadOnlyList<PowerAction> _powers;
    readonly float _height; // сколько места между строкой и низом
    IReadOnlyList<Found> _shownPins = [];
    IReadOnlyList<StartLetter> _shownPrograms = [];
    readonly List<(Found Item, Vector2 Place)> _places = []; // где стоят программы, сверху вниз
    float _allTop, _tall, _scroll;
    StartCell? _chosen; // выбран клавишами
    StartCell? _under; // под курсором
    StartCell? _target; // о нём меню
    PowerAction _asked; // о чём переспрашивают
    double _askedAt;
    Topic _topic;
    bool _isShown = true, _isFirst = true, _isMoved, _isHushed; // _isMoved — под стоячим курсором теперь может быть другое

    /// <param name="height">Высота карточки.</param>
    /// <param name="run">Делает с программой то, что просили.</param>
    /// <param name="leave">Закрывает карточку и делает остальное.</param>
    /// <param name="owner">Карточка, на которой всё это лежит.</param>
    public StartPage(Painter painter, DockHost host, float height, Action<Found, FoundAction> run, Action<Action> leave, Action<Control> register, Action<Control> unregister, DockCard owner)
    {
        (_painter, _host, _run, _leave, _register, _unregister) = (painter, host, run, leave, register, unregister);
        var compositor = painter.Compositor;
        _height = height - Top - FootHeight;
        _powers = Service.Powers;
        Visual = compositor.CreateContainerVisual();
        _view = compositor.CreateContainerVisual();
        (_view.Size, _view.Offset, _view.Clip) = (new(SearchCard.Width, _height), new(painter.Align(new(0, Top)), 0), compositor.CreateInsetClip());
        _content = compositor.CreateContainerVisual();
        _foot = compositor.CreateContainerVisual();
        _view.Children.InsertAtTop(_content);
        Visual.Children.InsertAtTop(_view);
        Visual.Children.InsertAtTop(_foot);
        float hair = MathF.Max(1, MathF.Floor(painter.Scale)) / painter.Scale;
        var ink = compositor.CreateColorBrush(Palette.Line);
        _content.Children.InsertAtTop(_line = painter.CreateSprite(ink, default, new(End - Side, hair)));
        _foot.Children.InsertAtTop(_footLine = painter.CreateSprite(ink, new(Side, height - FootHeight), new(End - Side, hair)));
        float middle = FootMiddle = height - FootHeight / 2;
        _user = AddFoot(new WhoButton(painter, middle, () => Turn(Topic.User)));
        _power = AddFoot(new GlyphButton(painter, new(End - 8, middle), new(36, 44), 18, () => Turn(Topic.Power)));
        _power.Show(_powers.Count > 0);
        if (_powers.Any(IsUpdate)) _foot.Children.InsertAtTop(CardMenu.CreateMark(painter, new(End - 8, middle + 1)));
        _menu = new(painter, owner, OnMenuChanged);
    }

    /// <summary>Карточка закрывается.</summary>
    public void Leave()
    {
        _menu.Leave();
        foreach (var cell in _pins.Values.Concat(_cells.Values)) cell.Freeze();
        foreach (var letter in _letters.Values) letter.Holder.StopAnimation("Opacity");
    }

    /// <summary>У краёв списка строка тает, а не обрывается: видно её ровно настолько, насколько она ещё не ушла за край.</summary>
    /// <param name="y">Выражение: где строка стоит в списке. В нём c — то, что передано последним.</param>
    /// <param name="top">Откуда и докуда в ней идёт то, что видно.</param>
    void Melt(Visual target, string y, float top, float bottom, Visual? place = null)
    {
        var melting = _painter.Compositor.CreateExpressionAnimation($"Clamp((l.Offset.Y + {y} + {bottom}) / {bottom - top}, 0, 1) * Clamp(({_height - top} - l.Offset.Y - {y}) / {bottom - top}, 0, 1)");
        melting.SetReferenceParameter("l", _content);
        if (place is not null) melting.SetReferenceParameter("c", place);
        target.StartAnimation("Opacity", melting);
    }

    float FootMiddle { get; }
    IStartService Service => _host.Services.Start;
    public ContainerVisual Visual { get; }

    T AddFoot<T>(T control) where T : Control
    {
        _register(control);
        _foot.Children.InsertAtTop(control.Visual);
        return control;
    }

    // ---- Что видно ----

    /// <param name="isShown">Строка пуста; иначе здесь найденное.</param>
    /// <returns>true, если под стоячим курсором теперь может быть другое.</returns>
    public bool Update(bool isShown, Thumb thumb, double now)
    {
        bool isNew = isShown != _isShown || _isFirst;
        _isFirst = false;
        if (isShown != _isShown)
        {
            _menu.Close();
            Visual.IsVisible = _isShown = isShown;
            _user.Show(isShown);
            _power.Show(isShown && _powers.Count > 0);
            _isMoved = true;
        }
        if (isShown)
        {
            Refresh();
            thumb.Show(_tall > _height ? Top : null, _height, (int)_scroll, (int)_height, (int)_tall, SearchCard.Width - 12);
        }
        if (now >= RestAt || isNew) RestAt = double.PositiveInfinity;
        thumb.Hide(isShown && RestAt == double.PositiveInfinity, isAtOnce: isNew);
        bool isMoved = _isMoved;
        _isMoved = false;
        return isMoved;
    }

    /// <summary>Когда полоска прокрутки погаснет: видна она, только пока листают. Что список длиннее, понятно и без неё, а глаз она притягивает.</summary>
    public double RestAt { get; private set; } = double.PositiveInfinity;

    void Refresh()
    {
        if (!ReferenceEquals(Service.Pins, _shownPins) || !ReferenceEquals(Service.Programs, _shownPrograms)) Arrange();
        _user.Set(Service.User.Name, Service.Face, isOpen: _topic == Topic.User);
        _power.Set(Icons.Power, _topic is Topic.Power or Topic.Others ? Palette.Ink : Glass.Soft);
        foreach (var cell in _pins.Values) cell.Refresh();
        foreach (var cell in _cells.Values) if (IsNear(cell.Place.Y)) cell.Refresh();
    }

    /// <summary>Расставляет всё заново. Закреплённые, которые остались, переезжают на глазах.</summary>
    void Arrange()
    {
        bool isFirst = _shownPins.Count == 0 && _shownPrograms.Count == 0;
        string? chosen = _chosen is { IsTile: false } its ? its.Item.Launch : null; // эти строки сейчас нарисуют заново
        var asked = _target;
        _isMoved = true;
        float to = _scroll;
        if (!ReferenceEquals(Service.Programs, _shownPrograms)) Clear();
        (_shownPins, _shownPrograms) = (Service.Pins, Service.Programs);

        foreach (var (key, cell) in _pins.Where(its => !_shownPins.Any(pin => pin.Launch.Equals(its.Key, StringComparison.OrdinalIgnoreCase))).ToArray()) Drop(_pins, key, cell);
        for (int i = 0; i < _shownPins.Count; i++)
        {
            var place = PlaceOfPin(i);
            if (_pins.TryGetValue(_shownPins[i].Launch, out var cell))
            {
                cell.Item = _shownPins[i];
                cell.Paint(); // её могли переименовать
                cell.MoveTo(place, isAnimated: true);
                continue;
            }
            _pins[_shownPins[i].Launch] = Add(new(_painter, this, _shownPins[i], place, new(PinWidth, PinHeight), isTile: true), isFading: !isFirst);
        }

        float top = _shownPins.Count > 0 ? PinsTop + (_shownPins.Count + PinColumns - 1) / PinColumns * PinHeight + Space : 0;
        _line.Offset = new(_painter.Align(new(Side, top)), 0);
        _line.IsVisible = _shownPins.Count > 0;
        float shift = top + Space - _allTop;
        if (_places.Count > 0 && shift != 0) // закреплённых стало на строку больше или меньше
        {
            Clear();
            if (_scroll > _allTop - Space) to += shift; // их не видно, и то, что видно, никуда не едет
        }
        _allTop = top + Space;
        top = _allTop;
        _places.Clear();
        foreach (var letter in _shownPrograms)
        {
            for (int i = 0; i < letter.Items.Count; i++) _places.Add((letter.Items[i], new(TextLeft + i % Columns * RowWidth, top + i / Columns * RowHeight)));
            top += (letter.Items.Count + Columns - 1) / Columns * RowHeight + LetterGap;
        }
        _tall = MathF.Max(top, _allTop);
        Go(to, isAnimated: false);
        if (chosen is not null && _chosen is null) Choose(_cells.GetValueOrDefault(chosen));
        if (asked is not null && _target is null)
        {
            _target = (asked.IsTile ? _pins : _cells).GetValueOrDefault(asked.Item.Launch); // меню открыто о программе, а не о ячейке
            if (_target is null) _menu.Close();
            else _target.Paint();
        }
        if (_menu.IsOpen) Hush(true);
    }

    static float PinWidth => (End - Side) / PinColumns;
    static float RowWidth => (End - TextLeft) / Columns;
    static Vector2 PlaceOfPin(int index) => new(Side + index % PinColumns * PinWidth, PinsTop + index / PinColumns * PinHeight);

    StartCell Add(StartCell cell, bool isFading = false)
    {
        cell.Shift(Top - _scroll);
        _register(cell);
        _content.Children.InsertAtTop(cell.Visual);
        if (isFading)
        {
            cell.Visual.Opacity = 0;
            _painter.Compositor.Fade(cell.Visual, 1, 160, delay: 60);
        }
        return cell;
    }

    void Drop(Dictionary<string, StartCell> from, string key, StartCell cell)
    {
        from.Remove(key);
        _unregister(cell);
        cell.Freeze();
        _content.Children.Remove(cell.Visual);
        if (cell == _chosen) _chosen = null;
        if (cell == _under) _under = null;
        if (cell == _target) _target = null;
    }

    void Clear()
    {
        foreach (var (key, cell) in _cells.ToArray()) Drop(_cells, key, cell);
        foreach (var letter in _letters.Values)
        {
            letter.Holder.StopAnimation("Opacity");
            _content.Children.Remove(letter.Holder);
        }
        _letters.Clear();
        _places.Clear();
    }

    /// <summary>Видно ли это место или вот-вот станет видно.</summary>
    /// <param name="screens">На сколько высот списка вокруг.</param>
    bool IsNear(float y, float screens = 1) => y > _scroll - screens * _height && y < _scroll + (screens + 1) * _height;

    /// <summary>Рисует то, до чего долистали, и забывает то, что осталось далеко.</summary>
    void Fill()
    {
        foreach (var (key, cell) in _cells.Where(its => !IsNear(its.Value.Place.Y, screens: 3) && !its.Value.IsBusy).ToArray()) Drop(_cells, key, cell);
        foreach (var letter in _shownPrograms)
        {
            int at = _places.FindIndex(its => ReferenceEquals(its.Item, letter.Items[0]));
            if (at < 0) continue;
            float top = _places[at].Place.Y;
            if (IsNear(top) && !_letters.ContainsKey(letter.Letter))
            {
                var label = new TextLabel(_painter, TextStyle.Strong, new(IconMiddle - 16, top - 1), new(32, RowHeight), TextAlignment.Center);
                label.Set($"{letter.Letter}", Glass.Idle);
                var holder = _painter.Compositor.CreateContainerVisual();
                holder.Children.InsertAtTop(label.Visual);
                Melt(holder, $"{top}", StartCell.RowTop, StartCell.RowBottom);
                _content.Children.InsertAtTop(holder);
                _letters[letter.Letter] = (label, holder);
            }
        }
        foreach (var (item, place) in _places)
            if (IsNear(place.Y) && !_cells.ContainsKey(item.Launch)) _cells[item.Launch] = Add(new(_painter, this, item, place, new(RowWidth, RowHeight), isTile: false));
    }

    // ---- Листают ----

    public void Scroll(int steps)
    {
        if (_menu.IsOpen) return;
        Lead();
        Go(_scroll + steps * Notch, isAnimated: true);
    }

    void Go(float to, bool isAnimated)
    {
        to = _painter.Align(new(0, Math.Clamp(to, 0, MathF.Max(0, _tall - _height)))).Y;
        float shift = _scroll - to;
        _scroll = to;
        if (shift != 0 && isAnimated) RestAt = Clock.Now + ThumbTime;
        if (shift != 0) foreach (var cell in _pins.Values.Concat(_cells.Values)) cell.Shift(shift);
        Fill();
        _painter.Compositor.Ease(_content, "Offset", new(0, -_scroll, 0), isAnimated ? 180 : 1);
    }

    public bool Contains(Vector2 point) => _isShown && point.Y >= Top && point.Y < Top + _height;

    // ---- Клавиши ----

    /// <returns>false, если клавиша здесь ни к чему.</returns>
    public bool Press(VIRTUAL_KEY key)
    {
        if (_menu.Press(key)) return true;
        switch (key)
        {
            case VIRTUAL_KEY.VK_RETURN when _chosen is { } its: Open(its); return true;
            case VIRTUAL_KEY.VK_DELETE when _chosen is { IsTile: true } pin: Service.Unpin(pin.Item); return true;
            case VIRTUAL_KEY.VK_APPS when _chosen is { } its:
                Ask(its, its.Heart);
                _menu.ChooseFirst();
                return true;
            case VIRTUAL_KEY.VK_RETURN or VIRTUAL_KEY.VK_DELETE: return true; // ничего не выбрано, а поиску под этой страницей отвечать не за что
            case VIRTUAL_KEY.VK_NEXT: Go(_scroll + _height - RowHeight, isAnimated: true); return true;
            case VIRTUAL_KEY.VK_PRIOR: Go(_scroll - _height + RowHeight, isAnimated: true); return true;
            case VIRTUAL_KEY.VK_DOWN or VIRTUAL_KEY.VK_UP or VIRTUAL_KEY.VK_LEFT or VIRTUAL_KEY.VK_RIGHT: Step(key); return true;
            default: return false;
        }
    }

    /// <summary>Вниз и вверх — к ближайшей ячейке соседнего ряда, вбок — к соседней по порядку.</summary>
    void Step(VIRTUAL_KEY key)
    {
        (Found Item, Vector2 Place, bool IsTile)[] all = [.. _shownPins.Select((item, i) => (item, PlaceOfPin(i), true)), .. _places.Select(its => (its.Item, its.Place, false))];
        if (all.Length == 0) return;
        int now = _chosen is null ? -1 : Array.FindIndex(all, its => its.IsTile == _chosen.IsTile && its.Item.Launch.Equals(_chosen.Item.Launch, StringComparison.OrdinalIgnoreCase));
        int next = 0;
        if (now >= 0)
        {
            float middle = MiddleOf(all[now]), y = all[now].Place.Y;
            next = key switch
            {
                VIRTUAL_KEY.VK_LEFT => now - 1,
                VIRTUAL_KEY.VK_RIGHT => now + 1,
                VIRTUAL_KEY.VK_DOWN => Nearest(all.Where(its => its.Place.Y > y).Select(its => (float?)its.Place.Y).Min()),
                _ => Nearest(all.Where(its => its.Place.Y < y).Select(its => (float?)its.Place.Y).Max()),
            };
            if (next < 0 || next >= all.Length) return;

            int Nearest(float? row) => row is null ? -1 : Enumerable.Range(0, all.Length).Where(i => all[i].Place.Y == row).MinBy(i => MathF.Abs(MiddleOf(all[i]) - middle));
        }
        _under?.Dim(); // курсор просто стоит на своём месте
        var (item, place, isTile) = all[next];
        float tall = isTile ? PinHeight : RowHeight;
        Go(Math.Clamp(_scroll, place.Y + tall + Space - _height, MathF.Max(0, place.Y - Space)), isAnimated: true); // выбранное всегда на виду, и ячейка для него уже нарисована
        Choose((isTile ? _pins : _cells).GetValueOrDefault(item.Launch));

        static float MiddleOf((Found, Vector2 Place, bool IsTile) its) => its.Place.X + (its.IsTile ? PinWidth : RowWidth) / 2;
    }

    void Choose(StartCell? cell)
    {
        var before = _chosen;
        _chosen = cell;
        before?.Paint();
        cell?.Paint();
    }

    public bool IsLit(StartCell cell) => cell == _chosen || cell == _target;

    // ---- Мышь ----

    /// <summary>Курсор встал на ячейку или ушёл с неё. Это бывает и само собой: список под ним сменился.</summary>
    public void Point(StartCell cell, bool isOver) => _under = isOver ? cell : _under == cell ? null : _under;

    /// <summary>Выбирают клавишами, и курсор, который просто стоит, ни при чём.</summary>
    public bool IsChoosing => _chosen is not null;

    /// <summary>Мышь повели или крутят колесо: выбранное клавишами больше ни при чём.</summary>
    void Lead()
    {
        if (IsChoosing) Choose(null);
    }

    /// <summary>С Ctrl и Shift — от имени администратора, как и в меню Windows.</summary>
    public void Open(StartCell cell) => _run(cell.Item, cell.Item.CanElevate && Keyboard.IsDown(VIRTUAL_KEY.VK_CONTROL) && Keyboard.IsDown(VIRTUAL_KEY.VK_SHIFT) ? FoundAction.Elevate : FoundAction.Open);

    /// <summary>Значок понесли по сетке: остальные расступаются.</summary>
    /// <param name="point">Где курсор, в единицах карточки.</param>
    public void Carry(StartCell cell, Vector2 point)
    {
        var at = point - new Vector2(Side, Top - _scroll + PinsTop);
        int column = Math.Clamp((int)(at.X / PinWidth), 0, PinColumns - 1), row = Math.Max(0, (int)(at.Y / PinHeight));
        Service.Move(cell.Item, Math.Min(row * PinColumns + column, _shownPins.Count - 1));
    }

    // ---- Меню ----

    /// <summary>Меню уже открыто: мышь сначала ищут в нём. Кнопки внизу сменяют его и без лишнего щелчка.</summary>
    /// <returns>null, если меню здесь ни при чём.</returns>
    public Control? FindInMenu(Vector2 point) => _menu.Find(point) is { } its && !(_menu.IsOutside(its) && (_user.Contains(point) || _power.Contains(point))) ? its : null;

    public bool IsMenuOpen => _menu.IsOpen;

    void OnMenuChanged()
    {
        _isMoved = true;
        Hush(_menu.IsOpen);
        if (_menu.IsOpen) return;
        _topic = Topic.None;
        var before = _target;
        _target = null;
        before?.Paint();
        _host.Refresh();
    }

    /// <summary>Пока открыто меню, список под ним притихает; программа, о которой оно, остаётся яркой.</summary>
    void Hush(bool isHushed)
    {
        const int time = 140;
        bool isAbout = isHushed && _topic == Topic.Program;
        _painter.Compositor.Fade(_view, isHushed && !isAbout ? Palette.Aside : 1, time);
        _painter.Compositor.Fade(_footLine, isHushed && !isAbout ? 0 : 1, time); // меню стоит прямо на ней, и у его скруглённого угла торчал бы её конец
        if (isAbout == _isHushed && !isAbout) return;
        _isHushed = isAbout;
        foreach (var cell in _pins.Values.Concat(_cells.Values)) _painter.Compositor.Fade(cell.Visual, isAbout && cell != _target ? Palette.Aside : 1, time);
        foreach (var letter in _letters.Values) _painter.Compositor.Fade(letter.Label.Visual, isAbout ? Palette.Aside : 1, time);
    }

    /// <summary>Край списка меню закрывает собой: иначе из-под него торчали бы обрезки строки.</summary>
    float MenuFoot => _height + Top + 6;
    RectangleF Limits => new(8, 8, SearchCard.Width - 26, MenuFoot - 8); // справа полоска прокрутки

    void Turn(Topic topic)
    {
        bool isSame = _topic == topic || topic == Topic.Power && _topic == Topic.Others;
        _menu.Close();
        if (isSame) return;
        _topic = topic;
        if (topic == Topic.Power) ShowAtPower([.. _powers.Select(its => new MenuLine(GlyphOf(its), NameOf(its), () => Do(its), IsUpdate(its)))]);
        else
        {
            List<MenuLine> lines = [new(Icons.Settings, L("Изменить параметры учётной записи", "Change account settings"), () => _leave(Service.OpenAccount))];
            if (Service.CanLock && !_powers.Contains(PowerAction.Lock)) lines.Add(new(Icons.Lock, NameOf(PowerAction.Lock), () => Do(PowerAction.Lock))); // выключателя нет, а отойти от компьютера всё равно нужно
            if (Service.CanSignOut) lines.Add(new(Icons.SignOut, NameOf(PowerAction.SignOut), () => Do(PowerAction.SignOut)));
            string about = Service.User.Mail switch { null => "", "" => L("Локальная учётная запись", "Local account"), var mail => mail };
            _menu.Show(new(Side - 8, MenuFoot), isAbove: true, isLeftward: false, Limits, lines, head: new(Service.User.Name, about, Service.Face));
        }
        _host.Refresh();
    }

    void ShowAtPower(IReadOnlyList<MenuLine> lines, string note = "") => _menu.Show(new(End + 8, MenuFoot), isAbove: true, isLeftward: true, Limits, lines, note);

    void Do(PowerAction action)
    {
        if (action is PowerAction.Lock or PowerAction.SignOut or PowerAction.Sleep or PowerAction.Hibernate || !Service.HasOthers)
        {
            _leave(() => Service.Do(action, evenOthers: false));
            return;
        }
        (_topic, _asked, _askedAt) = (Topic.Others, action, Clock.Now);
        ShowAtPower([new(GlyphOf(action), AnywayOf(action), Confirm, IsUpdate(action)), new(Icons.Close, L("Отмена", "Cancel"), () => { })], L("На этом компьютере работает другой пользователь. Его несохранённые данные могут пропасть.", "Someone else is still signed in to this PC and may lose unsaved work."));
        _host.Refresh();
    }

    void Confirm()
    {
        if (Clock.Now - _askedAt >= DoubleClick) _leave(() => Service.Do(_asked, evenOthers: true));
        else Do(_asked);
    }

    /// <summary>По карточке щёлкнули правой кнопкой: у курсора встаёт меню программы, которая под ним, а прежнее закрывается.</summary>
    public void Ask(Control control, Vector2 point)
    {
        if (_menu.TakeRight(control)) return;
        _menu.Close();
        if (_isShown && _pins.Values.Concat(_cells.Values).FirstOrDefault(cell => cell.Contains(point)) is { } cell) Ask(cell, point);
    }

    void Ask(StartCell cell, Vector2 point)
    {
        var (item, search) = (cell.Item, _host.Services.Search);
        List<MenuLine> lines = [Service.IsPinned(item) ? new(Icons.Unpin, L("Открепить от «Пуска»", "Unpin from Start"), () => Service.Unpin(item)) : new(Icons.Pin, L("Закрепить в «Пуске»", "Pin to Start"), () => Service.Pin(item))];
        if (item.CanElevate) lines.Add(new(Icons.Admin, SearchCard.NameOf(FoundAction.Elevate), () => _run(item, FoundAction.Elevate)));
        if (item.Path.Length > 0) lines.Add(new(Icons.OpenFolder, SearchCard.NameOf(FoundAction.Reveal), () => _run(item, FoundAction.Reveal)));
        var pin = search.IsPinned(item) ? FoundAction.Unpin : FoundAction.Pin;
        lines.Add(new(Icons.Taskbar, SearchCard.NameOf(pin), () => search.Run(item, pin)));
        if (Service.CanUninstall(item)) lines.Add(new(Icons.Bin, L("Удалить…", "Uninstall…"), () => _leave(Service.OpenUninstall)));
        (_topic, _target) = (Topic.Program, cell);
        cell.Paint();
        float tall = CardMenu.TallOf(lines.Count);
        _menu.Show(point + new Vector2(2), isAbove: point.Y + tall > Limits.Bottom, isLeftward: false, Limits, lines);
        _host.Refresh();
    }

    static string NameOf(PowerAction action) => action switch
    {
        PowerAction.Lock => L("Блокировка", "Lock"),
        PowerAction.SignOut => L("Выйти", "Sign out"),
        PowerAction.Sleep => L("Спящий режим", "Sleep"),
        PowerAction.Hibernate => L("Гибернация", "Hibernate"),
        PowerAction.Restart => L("Перезагрузка", "Restart"),
        PowerAction.UpdateAndRestart => L("Обновить и перезагрузить", "Update and restart"),
        PowerAction.UpdateAndShutDown => L("Обновить и завершить работу", "Update and shut down"),
        _ => L("Завершение работы", "Shut down"),
    };

    static bool IsUpdate(PowerAction action) => action is PowerAction.UpdateAndRestart or PowerAction.UpdateAndShutDown;

    static string AnywayOf(PowerAction action) => action switch
    {
        PowerAction.Restart => L("Всё равно перезагрузить", "Restart anyway"),
        PowerAction.UpdateAndRestart => L("Всё равно обновить и перезагрузить", "Update and restart anyway"),
        PowerAction.UpdateAndShutDown => L("Всё равно обновить и завершить работу", "Update and shut down anyway"),
        _ => L("Всё равно завершить работу", "Shut down anyway"),
    };

    static string GlyphOf(PowerAction action) => action switch
    {
        PowerAction.Lock => Icons.Lock,
        PowerAction.Sleep => Icons.Quiet,
        PowerAction.Hibernate => Icons.Frost,
        PowerAction.Restart or PowerAction.UpdateAndRestart => Icons.Restart,
        _ => Icons.Power,
    };

    public Picture? PictureOf(Found item, float size) => _host.Services.Search.PictureOf(item, SideOf(_painter, size));
    static int SideOf(Painter painter, float size) => (int)MathF.Ceiling(size * painter.Scale);
    public static int RowSide(Painter painter) => SideOf(painter, StartCell.RowIcon);
    public static int TileSide(Painter painter) => SideOf(painter, StartCell.TileIcon);

    /// <summary>Ячейка с программой: в сетке закреплённых имя под значком, в общем списке — справа от него. Подложки нет: под курсором имя белеет, а значок чуть крупнее.</summary>
    internal sealed class StartCell : Control
    {
        public const float TileIcon = 40, RowIcon = 28;
        const float Grown = 1.14f, TileTop = 8, TileGap = 8, RowGap = 12;
        /// <summary>Откуда и докуда в строке стоит значок.</summary>
        public const float RowTop = (RowHeight - RowIcon) / 2, RowBottom = RowTop + RowIcon;

        readonly Painter _painter;
        readonly StartPage _page;
        readonly ContainerVisual _cell, _body, _icon;
        readonly PictureView _picture;
        readonly TextLabel _glyph, _name;
        readonly float _side, _room;
        Vector2? _pressedAt;
        bool _isOver, _isGrown, _isCarried;

        /// <param name="place">Место в списке, а не на карточке: его листают.</param>
        public StartCell(Painter painter, StartPage page, Found item, Vector2 place, Vector2 size, bool isTile) : base(place, size)
        {
            (_painter, _page, Item, Place, IsTile, _side) = (painter, page, item, place, isTile, isTile ? TileIcon : RowIcon);
            var compositor = painter.Compositor;
            _cell = compositor.CreateContainerVisual();
            (_cell.Size, _cell.Offset) = (size, new(painter.Align(place), 0));
            _icon = compositor.CreateContainerVisual();
            var corner = isTile ? new Vector2((size.X - _side) / 2, TileTop) : new Vector2(0, (size.Y - _side) / 2);
            (_icon.Size, _icon.Offset, _icon.CenterPoint) = (new(_side), new(painter.Align(corner), 0), new(_side / 2, _side / 2, 0));
            _picture = new(painter, default, _side, 4);
            _glyph = new(painter, TextStyle.Icon(isTile ? 26 : 18), default, new(_side), TextAlignment.Center);
            _icon.Children.InsertAtTop(_picture.Visual);
            _icon.Children.InsertAtTop(_glyph.Visual);
            var body = _body = compositor.CreateContainerVisual(); // у края списка тает оно, а сама ячейка гаснет, когда открыто меню
            _cell.Children.InsertAtTop(body);
            page.Melt(body, "c.Offset.Y", isTile ? TileTop : RowTop, isTile ? size.Y - 6 : RowBottom, _cell);
            body.Children.InsertAtTop(_icon);
            const float line = 20;
            _room = isTile ? size.X - 6 : size.X - _side - 2 * RowGap;
            _name = isTile ? new(painter, TextStyle.Caption, new(3, TileTop + _side + TileGap - 1), new(_room, line), TextAlignment.Center) : new(painter, TextStyle.Strong, new(_side + RowGap, -1), new(_room, size.Y));
            body.Children.InsertAtTop(_name.Visual);
            Paint();
        }

        public Found Item { get; set; }
        public Vector2 Place { get; private set; }
        public bool IsTile { get; }
        /// <summary>Середина значка на карточке.</summary>
        public Vector2 Heart => Position + new Vector2(IsTile ? Size.X / 2 : _side / 2, IsTile ? TileTop + _side / 2 : Size.Y / 2);
        /// <summary>Нажат, выбран, или под курсором.</summary>
        public bool IsBusy => _pressedAt is not null || _isOver || _page.IsLit(this);
        public override Visual Visual => _cell;
        protected override Vector2 Padding => Vector2.Zero;
        public override bool Contains(Vector2 point) => _page.Contains(point) && base.Contains(point);

        public void MoveTo(Vector2 place, bool isAnimated)
        {
            if (place == Place) return;
            Position += place - Place;
            Place = place;
            _painter.Compositor.Ease(_cell, "Offset", new(_painter.Align(place), 0), isAnimated ? 200 : 1);
        }

        /// <summary>Ячейка больше не нужна. Выражение ссылается на неё саму и на список, в котором она лежит, а они на него: без него отпустить их можно наверняка.</summary>
        public void Freeze() => _body.StopAnimation("Opacity");

        /// <summary>Значок мог прийти от помощника.</summary>
        public void Refresh()
        {
            var picture = _page.PictureOf(Item, _side);
            _picture.Visual.IsVisible = picture is not null;
            if (picture is not null) _picture.Set(picture, "");
            _glyph.Set(picture is null ? Icons.App : "", Glass.Faint);
        }

        public void Paint()
        {
            bool isLit = _isOver || _page.IsLit(this);
            var style = IsTile ? TextStyle.Caption : TextStyle.Strong;
            _name.Set(_painter.Shorten(Item.Name, style, _room), isLit ? Palette.Ink : Glass.Soft);
            if (isLit == _isGrown) return;
            _isGrown = isLit;
            _painter.Compositor.Ease(_icon, "Scale", new(isLit ? Grown : 1), 150);
        }

        public override void Hover(bool isOver)
        {
            _isOver = isOver && !_page.IsChoosing;
            _page.Point(this, isOver);
            Paint();
        }

        public override void Move(Vector2 point)
        {
            _page.Lead();
            if (!_isOver) Hover(true);
        }

        /// <summary>Начали выбирать клавишами: пока мышь не поведут снова, эта ячейка не под курсором.</summary>
        public void Dim()
        {
            _isOver = false;
            Paint();
        }

        public override void Press(Vector2 point) => _pressedAt = point;

        public override void Drag(Vector2 point)
        {
            if (!IsTile || _pressedAt is not { } start) return;
            _isCarried |= Vector2.Distance(point, start) > DragDistance;
            if (_isCarried) _page.Carry(this, point);
        }

        public override void Release(Vector2? point)
        {
            bool isClick = !_isCarried && point is { } at && Contains(at);
            (_pressedAt, _isCarried) = (null, false);
            if (isClick) _page.Open(this);
        }
    }

    /// <summary>Тот, кто за компьютером: круглая картинка и имя, как внизу «Пуска» самой Windows.</summary>
    sealed class WhoButton : Control
    {
        const float Face = 32, Tall = 44, NameRoom = 300, Grown = 1.08f;

        readonly Painter _painter;
        readonly Action _click;
        readonly ContainerVisual _container, _face;
        readonly PictureView _picture;
        readonly TextLabel _name;
        string _text = "", _shown = "";
        bool _isOver, _isOpen;

        /// <param name="middle">Середина строки.</param>
        public WhoButton(Painter painter, float middle, Action click) : base(new(IconMiddle - Face / 2, middle - Tall / 2), new(Face, Tall))
        {
            (_painter, _click) = (painter, click);
            var compositor = painter.Compositor;
            _container = compositor.CreateContainerVisual();
            _face = compositor.CreateContainerVisual();
            (_face.Size, _face.Offset, _face.CenterPoint) = (new(Face), new(painter.Align(new(IconMiddle - Face / 2, middle - Face / 2)), 0), new(Face / 2, Face / 2, 0));
            _picture = new(painter, default, Face, Face / 2) { GlyphColor = Glass.Quiet };
            _face.Children.InsertAtTop(_picture.Visual);
            _name = new(painter, TextStyle.Strong, new(TextLeft, middle - Tall / 2 - 1), new(NameRoom, Tall));
            _container.Children.InsertAtTop(_face);
            _container.Children.InsertAtTop(_name.Visual);
        }

        public override Visual Visual => _container;
        protected override Vector2 Padding => new(8, 0);

        /// <param name="isOpen">Меню над ним открыто.</param>
        public void Set(string name, Picture? face, bool isOpen)
        {
            if (name != _text)
            {
                (_text, _shown) = (name, _painter.Shorten(name, TextStyle.Strong, NameRoom));
                Size = new(TextLeft - Position.X + _painter.Measure(_shown, TextStyle.Strong), Tall);
            }
            _picture.Set(face, Icons.Person);
            _isOpen = isOpen;
            Paint();
        }

        void Paint() => _name.Set(_shown, _isOver || _isOpen ? Palette.Ink : Glass.Soft);

        public override void Hover(bool isOver)
        {
            _isOver = isOver;
            Paint();
            _painter.Compositor.Ease(_face, "Scale", new(isOver ? Grown : 1), 150);
        }

        public override void Release(Vector2? point)
        {
            if (point is { } at && Contains(at)) _click();
        }
    }
}
