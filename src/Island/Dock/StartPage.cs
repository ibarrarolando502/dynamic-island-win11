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
/// «Пуск», пока в нём ничего не набрали: закреплённые программы сеткой, под ними все остальные по буквам, внизу тот, кто за компьютером, и выключатель. Список разложен по папкам, и виден он по одной: их имена стоят над ним. Две есть всегда, свои программы и средства самой Windows, а остальные заводит человек, см. <see cref="StartFolders"/>. Программу кладут на имя папки мышью или через её меню. Меню у них, как и у самих программ, встаёт поверх, см. <see cref="CardMenu"/>. Строка сверху и то, что находится по набранному, — от поиска, см. <see cref="SearchCard"/>.
/// Программ бывает полтораста, поэтому ячейки рисуются, только когда до них долистают.
/// </summary>
sealed class StartPage
{
    const float Top = 61, FootHeight = 60, Side = 26, End = SearchCard.Width - Side, IconMiddle = 42, TextLeft = 72;
    const int PinColumns = 6, Columns = 2;
    const float PinsTop = 12, PinHeight = 86, RowHeight = 40, LetterGap = 8, Space = 12, HollowHeight = 56;
    /// <summary>Имена папок: высота строки, просвет между ними, самое длинное имя и поле, в котором его пишут.</summary>
    const float TabsHeight = 36, TabGap = 24, TabRoom = 160, FieldWidth = 200, FieldHeight = 26;
    /// <summary>На столько колесо листает за один щелчок.</summary>
    const float Notch = 2 * RowHeight;
    /// <summary>Дальше этого нажатый значок не щёлкнули, а понесли.</summary>
    const float DragDistance = 6;
    /// <summary>Столько секунд ответа на вопрос ещё не ждут: это второй щелчок двойного, а слово ответа встаёт прямо под курсор.</summary>
    const double DoubleClick = 0.6;
    /// <summary>Столько секунд после колеса видна полоска прокрутки.</summary>
    const double ThumbTime = 0.9;

    /// <summary>О чём открыто меню. Others — выключить просят компьютер, с которого не вышел кто-то ещё.</summary>
    enum Topic { None, User, Power, Program, Folder, Others }

    /// <summary>Папку называют.</summary>
    /// <param name="Id">Какую; null — новую.</param>
    /// <param name="Item">Что в новую сразу положат.</param>
    /// <param name="From">Где список стоял до этого.</param>
    /// <param name="Before">Имя, с которого начали.</param>
    sealed record Naming(string? Id, Found? Item, Spot From, string Before);

    /// <param name="ListTop">Где при этом начинались программы.</param>
    readonly record struct Spot(float Scroll, float ListTop);

    readonly Painter _painter;
    readonly DockHost _host;
    readonly Action<Found, FoundAction> _run;
    readonly Action<Action> _leave;
    readonly Action<Control> _register, _unregister;
    readonly Func<bool> _takeKeyboard;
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
    IReadOnlyList<StartGroup> _shownPrograms = [];
    IReadOnlyList<StartLetter> _shownLetters = []; // из них — той папки, которую смотрят
    string _folder = $"{AppCategory.User}"; // её номер: каждый раз «Пуск» начинает со своих программ
    readonly List<Tab> _tabs = []; // имена папок над списком
    readonly List<ContainerVisual> _tabLines = []; // строки, в которых они стоят: у края списка каждая тает сама
    readonly Tab _add; // «Новая папка», а пока её называют — «Готово»
    readonly ContainerVisual _hollow; // что сказать о пустой папке
    readonly CardMenu.Area _aside; // всё, что мимо имени, которое пишут
    readonly TextEditor _name = new();
    TextField? _field;
    Naming? _naming;
    Vector2 _fieldAt; // от верха имён
    string _tabsTold = ""; // для чего имена расставлены
    float _tabsAt, _tabsTall, _listTop; // _tabsAt — где мышь ищет имена сейчас, на карточке
    double _blinkAt = double.PositiveInfinity, _turnedAt = double.NegativeInfinity; // _turnedAt — когда имя начали или кончили писать
    StartCell? _carried; // эту программу несут
    (Spot List, Vector2 Point, int Place) _from; // где был список, курсор и она сама, когда её подняли
    ContainerVisual? _ghost; // её значок у курсора
    bool _isRaised; // он виден: её несут не по сетке, а к папкам
    Tab? _aim; // куда она попадёт, если отпустить
    readonly List<(Found Item, Vector2 Place)> _places = []; // где стоят программы, сверху вниз
    float _allTop, _tall, _scroll;
    float _tail; // докуда можно пролистать, даже если список короче: см. Go
    StartCell? _chosen; // выбран клавишами
    StartCell? _under; // под курсором
    StartCell? _target; // о нём меню
    PowerAction _asked; // о чём переспрашивают
    double _askedAt;
    Topic _topic;
    bool _isShown = true, _isFirst = true, _isMoved, _isHushed, _isGone; // _isGone — карточка закрыта; _isMoved — под стоячим курсором теперь может быть другое

    /// <param name="height">Высота карточки.</param>
    /// <param name="run">Делает с программой то, что просили.</param>
    /// <param name="leave">Закрывает карточку и делает остальное.</param>
    /// <param name="takeKeyboard">Берёт клавиатуру карточке и отвечает, вышло ли: пока «Пуск» открыт, она у строки поиска, но её могли и забрать.</param>
    /// <param name="owner">Карточка, на которой всё это лежит.</param>
    public StartPage(Painter painter, DockHost host, float height, Action<Found, FoundAction> run, Action<Action> leave, Action<Control> register, Action<Control> unregister, Func<bool> takeKeyboard, DockCard owner)
    {
        (_painter, _host, _run, _leave, _register, _unregister, _takeKeyboard) = (painter, host, run, leave, register, unregister, takeKeyboard);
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
        _add = new(painter, this, null, "", End, line: 0, () =>
        {
            if (IsJustTurned) return;
            if (_naming is null) Name(null, null, Here);
            else EndNaming(isKept: true);
        });
        _register(_add);
        LineOf(0).Children.InsertAtTop(_add.Visual);
        _content.Children.InsertAtTop(_hollow = compositor.CreateContainerVisual());
        _hollow.IsVisible = false;
        _aside = new(painter, () =>
        {
            if (!IsJustTurned) EndNaming(IsTouched);
        }) { Owner = owner };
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
        // Щёлкнули мимо карточки, а имя не дописано: как и в проводнике, остаётся то, что есть. Не отсюда: от новой папки панель обновится, а карточка сейчас как раз закрывается.
        if (IsTouched && _naming is { } its) SynchronizationContext.Current!.Post(_ => Settle(its), null);
        (_naming, _isGone) = (null, true);
        _menu.Leave();
        foreach (var cell in _pins.Values.Concat(_cells.Values)) cell.Freeze();
        foreach (var letter in _letters.Values) letter.Holder.StopAnimation("Opacity");
        foreach (var line in _tabLines) line.StopAnimation("Opacity");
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
            _carried?.Release(null);
            Visual.IsVisible = _isShown = isShown;
            _user.Show(isShown);
            _power.Show(isShown && _powers.Count > 0);
            _isMoved = true;
        }
        if (isShown)
        {
            Refresh();
            float tall = MathF.Max(_tall, _scroll + _height);
            thumb.Show(tall > _height ? Top : null, _height, (int)_scroll, (int)_height, (int)tall, SearchCard.Width - 12);
        }
        if (now >= RestAt || isNew) RestAt = double.PositiveInfinity;
        thumb.Hide(isShown && RestAt == double.PositiveInfinity, isAtOnce: isNew);
        _blinkAt = _naming is null ? double.PositiveInfinity : _field!.Update(now, "", []);
        bool isMoved = _isMoved;
        _isMoved = false;
        return isMoved;
    }

    /// <summary>Когда полоска прокрутки погаснет: видна она, только пока листают. Что список длиннее, понятно и без неё, а глаз она притягивает.</summary>
    double RestAt { get; set; } = double.PositiveInfinity;
    /// <summary>Когда странице пора обновиться самой.</summary>
    public double NextAt => Math.Min(RestAt, _blinkAt);

    void Refresh()
    {
        if (!ReferenceEquals(Service.Pins, _shownPins) || !ReferenceEquals(Service.Programs, _shownPrograms)) Arrange();
        _user.Set(Service.User.Name, Service.Face, isOpen: _topic == Topic.User);
        _power.Set(Icons.Power, _topic is Topic.Power or Topic.Others ? Palette.Ink : Glass.Soft);
        foreach (var cell in _pins.Values) cell.Refresh();
        foreach (var cell in _cells.Values) if (IsNear(cell.Place.Y)) cell.Refresh();
    }

    /// <summary>Расставляет всё заново. Закреплённые, которые остались, переезжают на глазах.</summary>
    /// <param name="isTurned">Открыли другую папку: её программы проявляются.</param>
    void Arrange(bool isTurned = false)
    {
        bool isFirst = _shownPins.Count == 0 && _shownPrograms.Count == 0;
        string? chosen = _chosen is { IsTile: false } its ? its.Item.Launch : null; // эти строки сейчас нарисуют заново
        var asked = _target;
        _isMoved = true;
        float to = _scroll;
        bool hadList = _places.Count > 0 || _hollow.IsVisible; // в пустой папке на его месте слова
        if (!ReferenceEquals(Service.Programs, _shownPrograms)) Clear();
        (_shownPins, _shownPrograms) = (Service.Pins, Service.Programs);
        var group = _shownPrograms.FirstOrDefault(its => its.Folder.Id == _folder) ?? _shownPrograms.FirstOrDefault();
        _shownLetters = group?.Letters ?? [];
        if (group is not null) _folder = group.Folder.Id; // ту, что смотрели, могли удалить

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
        var (wasTop, wasList) = (_allTop, _listTop);
        _allTop = top + Space;
        SetTabs();
        float shift = (_listTop = _allTop + _tabsTall) - wasList;
        bool areNamesWhole = _scroll == 0 || _scroll < wasTop - Space - Pixel; // над именами папок ещё что-то видно
        if (hadList && shift != 0) // закреплённых или имён папок стало на строку больше или меньше
        {
            Clear();
            if (!areNamesWhole) // закреплённых не видно, и то, что видно, никуда не едет: имена папок, а если нет и их, то программы
            {
                to = MathF.Max(to + (_scroll < wasList ? _allTop - wasTop : shift), _allTop - Space);
                if (_tail > 0) _tail = to;
            }
        }
        if (isTurned) _tail = to = to < _listTop ? to : _allTop - Space; // имена папок остаются под курсором, а если сменили клавишей, долистав далеко, новый список начинается с начала
        else
        {
            _tail = MathF.Min(_tail, _listTop); // пустота внизу имён папок не прячет
            if (areNamesWhole) to = MathF.Min(to, _allTop - Space); // были видны целиком и остаются на виду, даже если закреплённых над ними больше нет
            if ((_isRaised || _naming is not null) && _scroll <= wasTop - Space) to = InSight(to); // список сменился сам, а на имена папок как раз что-то несут или одно из них пишут
        }
        top = _listTop;
        _places.Clear();
        foreach (var letter in _shownLetters)
        {
            for (int i = 0; i < letter.Items.Count; i++) _places.Add((letter.Items[i], new(TextLeft + i % Columns * RowWidth, top + i / Columns * RowHeight)));
            top += (letter.Items.Count + Columns - 1) / Columns * RowHeight + LetterGap;
        }
        SetHollow(group is { Letters.Count: 0 });
        _tall = MathF.Max(top, _allTop) + (_hollow.IsVisible ? HollowHeight : 0);
        Go(to, isAnimated: false, isTurned);
        if (chosen is not null && _chosen is null) Choose(_cells.GetValueOrDefault(chosen));
        if (asked is not null && _target is null)
        {
            _target = (asked.IsTile ? _pins : _cells).GetValueOrDefault(asked.Item.Launch); // меню открыто о программе, а не о ячейке
            if (_target is null) _menu.Close();
            else _target.Paint();
        }
        if (_menu.IsOpen) Hush(true);
    }

    // ---- Папки ----

    IEnumerable<Tab> Names => _tabs.Append(_add);

    ContainerVisual LineOf(int index)
    {
        while (_tabLines.Count <= index)
        {
            var line = _painter.Compositor.CreateContainerVisual();
            Melt(line, "c.Offset.Y", TabsHeight / 2 - 8, TabsHeight / 2 + 8, line);
            _content.Children.InsertAtTop(line);
            _tabLines.Add(line);
        }
        return _tabLines[index];
    }

    /// <summary>Расставляет над списком имена папок. Не поместились в строку — встают в следующую, а вместо того, которое пишут, стоит поле.</summary>
    void SetTabs()
    {
        StartFolder[] all = [.. _shownPrograms.Select(its => its.Folder)];
        bool isShown = all.Length > 0;
        string add = !isShown ? "" : _naming is not null ? L("Готово", "Done") : Service.Folders.CanAdd ? L("Новая папка", "New folder") : "";
        _add.Say(add);
        string told = string.Join('\n', [_add.Name, _naming is null ? "" : _naming.Id ?? "new", .. all.Select(its => its.Id + NameOf(its))]);
        if (told != _tabsTold)
        {
            _tabsTold = told;
            foreach (var tab in _tabs)
            {
                _unregister(tab);
                _tabLines[tab.Line].Children.Remove(tab.Visual);
            }
            _tabs.Clear();
            var (left, end, line) = (TextLeft, End - (_add.Width > 0 ? _add.Width + TabGap : 0), 0);
            foreach (var folder in all)
            {
                string name = _painter.Shorten(NameOf(folder), TextStyle.Small, TabRoom);
                if (folder.Id == _naming?.Id)
                {
                    PutField();
                    continue;
                }
                float at = Take(_painter.Measure(name, TextStyle.Small));
                var tab = new Tab(_painter, this, folder, name, at, line, () => Show(folder.Id));
                tab.Say(name);
                tab.Shift(line * TabsHeight + _tabsAt); // остальные мышь уже ищет там
                _register(tab);
                LineOf(line).Children.InsertAtTop(tab.Visual);
                _tabs.Add(tab);
            }
            if (_naming is { Id: null }) PutField();
            _tabsTall = isShown ? (line + 1) * TabsHeight : 0;

            float Take(float width)
            {
                if (left > TextLeft && left + width > end) (left, end, line) = (TextLeft, End, line + 1);
                float at = left;
                left += width + TabGap;
                return at;
            }

            void PutField() => _fieldAt = new(Take(FieldWidth), line * TabsHeight + (TabsHeight - FieldHeight) / 2 - 1);
        }
        PaintTabs();
        for (int i = 0; i < _tabLines.Count; i++) _tabLines[i].Offset = new(_painter.Align(new(0, _allTop + i * TabsHeight)), 0);
        ShiftTabs();
    }

    /// <summary>Белым — папка, которую смотрят. Пока программу несут, белое имя у той, в которую она попадёт, а та, где она и так лежит, бледнее всех.</summary>
    void PaintTabs()
    {
        string? home = _isRaised ? Service.Folders.Of(_carried!.Item) : null;
        foreach (var tab in Names) tab.Paint(tab == _aim || home is null && tab.Id == _folder ? Palette.Ink : home is not null && tab.Id == home ? Glass.Faint : home is not null || _naming is not null && tab == _add ? Glass.Soft : Glass.Quiet);
    }

    /// <summary>Мышь ищет их там, куда их увёз список.</summary>
    void ShiftTabs()
    {
        float at = Top + _allTop - _scroll;
        foreach (var tab in Names) tab.Shift(at - _tabsAt);
        _tabsAt = at;
        _field?.Place(new(_fieldAt.X, at + _fieldAt.Y));
    }

    /// <summary>Имена папок должны быть на виду: на одно из них сейчас положат программу или одно из них напишут. А если открытая папка пуста, то и то, что о ней сказано.</summary>
    void ShowTabs() => Go(InSight(_scroll), isAnimated: true);

    /// <summary>Ближайшее место прокрутки, при котором видны имена всех папок.</summary>
    float InSight(float scroll) => Math.Clamp(scroll, MathF.Min((_hollow.IsVisible ? _tall : _listTop) - _height, _allTop - Space), _allTop - Space);

    /// <summary>Где список стоит сейчас.</summary>
    Spot Here => new(_scroll, _listTop);

    /// <summary>Возвращает список туда, где он стоял, даже если имён папок над ним стало на строку больше или меньше.</summary>
    void GoBack(Spot to) => Go(to.Scroll > _allTop - Space + Pixel ? to.Scroll + _listTop - to.ListTop : to.Scroll, isAnimated: true);

    /// <summary>Точка экрана: прокрутка стоит только на целых, а места в списке посчитаны точно.</summary>
    float Pixel => 1 / _painter.Scale;

    /// <summary>Открывает другую папку; закреплённые над списком остаются на месте.</summary>
    void Show(string folder)
    {
        if (folder == _folder || !_tabs.Exists(tab => tab.Id == folder)) return;
        _folder = folder;
        Choose(null);
        Clear();
        Arrange(isTurned: true);
        _host.Refresh();
    }

    void SetHollow(bool isHollow)
    {
        if (isHollow && _hollow.Children.Count == 0)
        {
            var name = new TextLabel(_painter, TextStyle.Strong, new(TextLeft, 6), new(End - TextLeft, 20));
            name.Set(L("В папке пока пусто", "This folder is empty"), Glass.Soft);
            var hint = new TextLabel(_painter, TextStyle.Caption, new(TextLeft, 27), new(End - TextLeft, 20));
            hint.Set(_painter.Shorten(L("Перетащите программу на имя папки или выберите в её меню «Положить в папку…»", "Drag an app onto the folder name, or pick “Add to folder…” in its menu"), TextStyle.Caption, End - TextLeft), Glass.Quiet);
            _hollow.Children.InsertAtTop(name.Visual);
            _hollow.Children.InsertAtTop(hint.Visual);
        }
        _hollow.Offset = new(_painter.Align(new(0, _listTop)), 0);
        _hollow.IsVisible = isHollow;
    }

    static string NameOf(StartFolder folder) => folder.IsOwn ? folder.Name : folder.Id == $"{AppCategory.System}" ? L("Система", "System") : L("Программы", "Apps");

    void Put(Found item, string folder) => Service.Sort(folders => folders.Put(item, folder));

    // ---- Имя папки ----

    /// <summary>«Новая папка» только что стала словом «Готово» или наоборот, и щелчок по ней — второй от двойного.</summary>
    bool IsJustTurned => Clock.Now - _turnedAt < DoubleClick;

    /// <summary>Строка, в которой имя сейчас пишут; null, если не пишут.</summary>
    public TextField? Field => _naming is null ? null : _field;

    /// <summary>На месте имени встаёт поле, и в нём, как в проводнике, уже что-то написано и выделено.</summary>
    /// <param name="id">Какую папку переименовывают; null — заводят новую.</param>
    /// <param name="item">Что в новую сразу положат.</param>
    /// <param name="from">Куда потом вернуть список.</param>
    void Name(string? id, Found? item, Spot from)
    {
        _menu.Close();
        Choose(null);
        _turnedAt = Clock.Now;
        _naming = new(id, item, from, id is null ? FreshName() : Service.Folders.All.First(its => its.Id == id).Name);
        _name.Forget();
        _name.Insert(_naming.Before);
        _name.SelectAll();
        if (_field is null)
        {
            _register(_field = new(_painter, default, new(FieldWidth, FieldHeight), _name, isTaken => isTaken && _takeKeyboard(), text => Clipboard.WriteText(_host.Window, text), _host.Refresh));
            float hair = MathF.Max(1, MathF.Floor(_painter.Scale)) / _painter.Scale;
            ((ContainerVisual)_field.Visual).Children.InsertAtBottom(_painter.CreateSprite(_painter.Compositor.CreateColorBrush(Glass.Faint), new(0, FieldHeight - hair), new(FieldWidth, hair)));
            Visual.Children.InsertAtTop(_field.Visual);
        }
        _field.Show(true);
        _field.SetTyping(true);
        Arrange();
        ShowTabs();
        _host.Refresh();
    }

    /// <summary>«Новая папка», а если такая уже есть, то с номером.</summary>
    string FreshName()
    {
        string name = L("Новая папка", "New folder"), its = name;
        for (int i = 2; Service.Folders.All.Any(folder => folder.Name.Equals(its, StringComparison.CurrentCultureIgnoreCase)); i++) its = $"{name} ({i})";
        return its;
    }

    /// <summary>Клавиша, пока пишут имя.</summary>
    public void PressName(VIRTUAL_KEY key)
    {
        if (key is VIRTUAL_KEY.VK_RETURN or VIRTUAL_KEY.VK_TAB) EndNaming(isKept: true);
        else if (key == VIRTUAL_KEY.VK_ESCAPE) EndNaming(isKept: false);
        else _field!.Press(key);
    }

    /// <param name="isKept">false — передумали.</param>
    void EndNaming(bool isKept)
    {
        if (_naming is not { } its) return;
        (_naming, _turnedAt) = (null, Clock.Now);
        _field!.SetTyping(false);
        _field.Show(false);
        string? made = isKept ? Settle(its) : null;
        if (_isGone) return; // папка стала другой, панель обновилась и карточку, которую больше ничего не держит, закрыла
        bool isTurned = made is not null && its.Item is null; // она новая и пустая: её и показывают
        if (isTurned)
        {
            _folder = made!;
            Clear();
        }
        Arrange(isTurned);
        if (isTurned) ShowTabs();
        else GoBack(its.From);
        _host.Refresh();
    }

    /// <summary>Клавиатуру забрало другое окно: остаётся то, что успели написать.</summary>
    public void LoseKeyboard() => EndNaming(IsTouched);

    /// <summary>Имя уже меняли, или в папку пора положить программу. Нетронутая новая папка никому не нужна.</summary>
    bool IsTouched => _naming is { } its && (its.Item is not null || _name.Text != its.Before);

    /// <summary>Запоминает то, что написали.</summary>
    /// <returns>Номер новой папки, если её завели.</returns>
    string? Settle(Naming its)
    {
        string? made = null;
        string name = string.IsNullOrWhiteSpace(_name.Text) ? its.Before : _name.Text; // папок без имени не бывает
        Service.Sort(folders =>
        {
            if (its.Id is { } id) return folders.Rename(id, name);
            made = folders.Add(name)?.Id;
            if (made is not null && its.Item is { } item) folders.Put(item, made);
            return made is not null;
        });
        return made;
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
    void Fill(bool isFading)
    {
        foreach (var (key, cell) in _cells.Where(its => !IsNear(its.Value.Place.Y, screens: 3) && !its.Value.IsBusy).ToArray()) Drop(_cells, key, cell);
        foreach (var letter in _shownLetters)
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
            if (IsNear(place.Y) && !_cells.ContainsKey(item.Launch)) _cells[item.Launch] = Add(new(_painter, this, item, place, new(RowWidth, RowHeight), isTile: false), isFading);
    }

    // ---- Листают ----

    public void Scroll(int steps)
    {
        if (_menu.IsOpen || _naming is not null || _isRaised) return; // имена папок не должны уехать из-под того, что на них кладут
        Lead();
        Go(_scroll + steps * Notch, isAnimated: true);
    }

    /// <summary>
    /// Пролистывает список. Дальше его конца не уйти, но если открыли папку короче прежней, всё остаётся на месте, с пустотой внизу: иначе имена папок уезжали бы из-под курсора, и второй щелчок попадал бы в закреплённую программу.
    /// Стоит пролистать назад, и пустота пропадает.
    /// </summary>
    void Go(float to, bool isAnimated, bool isFading = false)
    {
        to = _painter.Align(new(0, Math.Clamp(to, 0, MathF.Max(_tail, _tall - _height)))).Y;
        _tail = MathF.Min(_tail, to);
        float shift = _scroll - to;
        _scroll = to;
        if (shift != 0 && isAnimated) RestAt = Clock.Now + ThumbTime;
        if (shift != 0) foreach (var cell in _pins.Values.Concat(_cells.Values)) cell.Shift(shift);
        ShiftTabs();
        Fill(isFading);
        _painter.Compositor.Ease(_content, "Offset", new(0, -_scroll, 0), isAnimated ? 180 : 1);
    }

    public bool Contains(Vector2 point) => _isShown && point.Y >= Top && point.Y < Top + _height;

    // ---- Клавиши ----

    /// <returns>false, если клавиша здесь ни к чему.</returns>
    public bool Press(VIRTUAL_KEY key)
    {
        if (_menu.Press(key)) return true;
        if (_carried is { } carried)
        {
            if (key == VIRTUAL_KEY.VK_ESCAPE) carried.Release(null); // передумали нести, а «Пуск» остаётся
            return true;
        }
        switch (key)
        {
            case VIRTUAL_KEY.VK_RETURN when _chosen is { } its: Open(its); return true;
            case VIRTUAL_KEY.VK_DELETE when _chosen is { IsTile: true } pin: Service.Unpin(pin.Item); return true;
            case VIRTUAL_KEY.VK_APPS when _chosen is { } its:
                Ask(its, its.Heart);
                _menu.ChooseFirst();
                return true;
            case VIRTUAL_KEY.VK_RETURN or VIRTUAL_KEY.VK_DELETE: return true; // ничего не выбрано, а поиску под этой страницей отвечать не за что
            case VIRTUAL_KEY.VK_TAB when _tabs.Count > 0: // как и разделы в поиске
                int at = _tabs.FindIndex(tab => tab.Id == _folder), by = Keyboard.IsDown(VIRTUAL_KEY.VK_SHIFT) ? -1 : 1;
                Show(_tabs[(at + by + _tabs.Count) % _tabs.Count].Id!);
                ShowTabs(); // мыши здесь нет, и видно должно быть, которая открыта
                return true;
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
        float tall = isTile ? PinHeight : RowHeight, above = Space + (!isTile && place.Y == _places[0].Place.Y ? _tabsTall : 0); // над первым рядом видны и имена папок
        float most = MathF.Max(0, place.Y - above);
        Go(Math.Clamp(_scroll, MathF.Min(place.Y + tall + Space - _height, most), most), isAnimated: true); // выбранное всегда на виду, и ячейка для него уже нарисована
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

    // ---- Несут ----

    /// <summary>Программу понесли. Закреплённая ищет себе место в сетке, и остальные расступаются. А ниже сетки она, как и любая из списка, ждёт, в какую папку её положат.</summary>
    /// <param name="point">Где курсор, в единицах карточки.</param>
    public void Carry(StartCell cell, Vector2 point)
    {
        if (_carried != cell)
        {
            Lead();
            (_carried, _from) = (cell, (Here, point, _shownPins.TakeWhile(its => its.Launch != cell.Item.Launch).Count()));
        }
        bool isAway = !cell.IsTile || _tabsTall > 0 && point.Y > Top + _allTop - Space - _scroll;
        if (cell.IsTile) Service.Move(cell.Item, isAway ? _from.Place : PlaceAt(point));
        if (_carried != cell) return; // панель от этого обновилась и могла закрыть карточку
        if (isAway != _isRaised) Raise(isAway);
        if (!isAway) return;
        _ghost!.Offset = new(_painter.Align(point + s_beside), 0);
        var aim = Vector2.Distance(point, _from.Point) < 2 * DragDistance ? null : Names.FirstOrDefault(tab => tab.Contains(point)) ?? (Contains(point) && point.Y > Top + _listTop - _scroll ? _tabs.Find(tab => tab.Id == _folder) : null); // список под именами — это открытая папка
        if (aim?.Id == Service.Folders.Of(cell.Item)) aim = null; // она и так здесь
        if (aim == _aim) return;
        _aim = aim;
        PaintTabs();
        _painter.Compositor.Ease(_ghost, "Scale", new(aim is null ? 1 : 0.75f), 140);
    }

    /// <summary>Значок идёт за курсором чуть в стороне: имя папки, на которое его несут, должно быть видно.</summary>
    static readonly Vector2 s_beside = new(10, 12);

    int PlaceAt(Vector2 point)
    {
        var at = point - new Vector2(Side, Top - _scroll + PinsTop);
        int column = Math.Clamp((int)(at.X / PinWidth), 0, PinColumns - 1), row = Math.Max(0, (int)(at.Y / PinHeight));
        return Math.Min(row * PinColumns + column, _shownPins.Count - 1);
    }

    /// <summary>Её отпустили.</summary>
    /// <param name="isPut">false — передумали или мышь отняли, и всё встаёт, как было.</param>
    public void Drop(StartCell cell, bool isPut)
    {
        if (_carried != cell) return;
        var (aim, from, wasRaised) = (isPut ? _aim : null, _from, _isRaised);
        if (!isPut && cell.IsTile) Service.Move(cell.Item, from.Place);
        if (wasRaised) Raise(false);
        _carried = null;
        if (aim is { Id: null })
        {
            Name(null, cell.Item, from.List);
            return;
        }
        if (aim is { Id: { } id }) Put(cell.Item, id);
        Refresh();
        if (wasRaised) GoBack(from.List);
    }

    /// <summary>Поднимает программу над списком: у курсора появляется её значок, а сама она бледнеет. Или опускает.</summary>
    void Raise(bool isRaised)
    {
        const int time = 140;
        (_isRaised, _aim) = (isRaised, null);
        var cell = _carried!;
        _painter.Compositor.Fade(cell.Visual, isRaised ? Palette.Aside : 1, time);
        if (isRaised)
        {
            if (_ghost is not null) Visual.Children.Remove(_ghost);
            var picture = new PictureView(_painter, default, cell.Side, 4) { GlyphColor = Glass.Faint };
            picture.Set(PictureOf(cell.Item, cell.Side), Icons.App, Palette.White(0));
            _ghost = _painter.Compositor.CreateContainerVisual();
            (_ghost.Size, _ghost.CenterPoint) = (new(cell.Side), new(cell.Side / 2, cell.Side / 2, 0));
            _ghost.Children.InsertAtTop(picture.Visual);
            Visual.Children.InsertAtTop(_ghost);
            ShowTabs();
        }
        else _painter.Compositor.Fade(_ghost!, 0, time);
        PaintTabs();
    }

    // ---- Меню ----

    /// <summary>Меню уже открыто: мышь сначала ищут в нём. Пока пишут имя папки, щелчок мимо него только заканчивает это. Кнопки внизу сменяют его и без лишнего щелчка.</summary>
    /// <returns>null, если меню здесь ни при чём.</returns>
    public Control? FindInMenu(Vector2 point) => _naming is not null ? _field!.Contains(point) ? _field : _add.Contains(point) ? _add : _aside : _menu.Find(point) is { } its && !(_menu.IsOutside(its) && (_user.Contains(point) || _power.Contains(point))) ? its : null;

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
        foreach (var tab in Names) _painter.Compositor.Fade(tab.Visual, isAbout ? Palette.Aside : 1, time);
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
        if (_naming is not null)
        {
            if (control == _aside && !IsJustTurned) EndNaming(IsTouched);
            return;
        }
        if (_menu.TakeRight(control, point)) return;
        _menu.Close();
        if (!_isShown) return;
        if (_pins.Values.Concat(_cells.Values).FirstOrDefault(cell => cell.Contains(point)) is { } cell) Ask(cell, point);
        else if (_tabs.Find(tab => tab.Contains(point)) is { IsOwn: true, Id: { } id }) AskFolder(id, point);
    }

    void Ask(StartCell cell, Vector2 point)
    {
        var (item, search) = (cell.Item, _host.Services.Search);
        List<MenuLine> lines = [Service.IsPinned(item) ? new(Icons.Unpin, L("Открепить от «Пуска»", "Unpin from Start"), () => Service.Unpin(item)) : new(Icons.Pin, L("Закрепить в «Пуске»", "Pin to Start"), () => Service.Pin(item))];
        if (_tabsTall > 0) lines.Add(new(Icons.MoveTo, L("Положить в папку…", "Add to folder…"), () => AskWhere(cell, point)));
        if (item.CanElevate) lines.Add(new(Icons.Admin, SearchCard.NameOf(FoundAction.Elevate), () => _run(item, FoundAction.Elevate)));
        if (item.Path.Length > 0) lines.Add(new(Icons.OpenFolder, SearchCard.NameOf(FoundAction.Reveal), () => _run(item, FoundAction.Reveal)));
        var pin = search.IsPinned(item) ? FoundAction.Unpin : FoundAction.Pin;
        lines.Add(new(Icons.Taskbar, SearchCard.NameOf(pin), () => search.Run(item, pin)));
        if (Service.CanUninstall(item)) lines.Add(new(Icons.Bin, L("Удалить…", "Uninstall…"), () => _leave(Service.OpenUninstall)));
        ShowAbout(cell, point, lines);
    }

    /// <summary>Меню о программе встаёт у курсора.</summary>
    void ShowAbout(StartCell cell, Vector2 point, IReadOnlyList<MenuLine> lines)
    {
        (_topic, _target) = (Topic.Program, cell);
        cell.Paint();
        ShowAt(point, lines);
    }

    void ShowAt(Vector2 point, IReadOnlyList<MenuLine> lines, string note = "")
    {
        _menu.Show(point + new Vector2(2), isAbove: point.Y + CardMenu.TallOf(lines.Count) > Limits.Bottom, isLeftward: false, Limits, lines, note);
        _host.Refresh();
    }

    /// <summary>На месте меню программы встают папки; та, в которой она лежит, отмечена.</summary>
    void AskWhere(StartCell cell, Vector2 point)
    {
        var (item, folders) = (cell.Item, Service.Folders);
        cell = (cell.IsTile ? _pins : _cells).GetValueOrDefault(item.Launch) ?? cell; // пока меню было открыто, список могли нарисовать заново
        string home = folders.Of(item);
        List<MenuLine> lines = [.. folders.All.Select(its => new MenuLine(its.Id == home ? Icons.Check : Icons.Folder, NameOf(its), () => Put(item, its.Id)))];
        if (folders.CanAdd) lines.Add(new(Icons.NewFolder, L("Новая папка", "New folder"), () => Name(null, item, Here)));
        int most = Math.Max(2, (int)((Limits.Height - CardMenu.TallOf(0)) / CardMenu.RowHeight)); // на низком экране все не поместятся
        ShowFrom(0);

        void ShowFrom(int first)
        {
            var rest = lines[first..];
            ShowAbout(cell, point, rest.Count <= most ? rest : [.. rest[..(most - 1)], new(Icons.More, L("Ещё", "More"), () => ShowFrom(first + most - 1))]);
        }
    }

    void AskFolder(string id, Vector2 point)
    {
        _topic = Topic.Folder;
        ShowAt(point, [new(Icons.Rename, L("Переименовать", "Rename"), () => Name(id, null, Here)), new(Icons.Bin, L("Удалить папку", "Delete folder"), () => Service.Sort(folders => folders.Remove(id)))],
            L("Сами программы останутся: они вернутся в «Программы» и «Систему».", "The apps themselves stay: they go back to Apps and System."));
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

    /// <summary>Имя папки над списком: такое же слово, как у разделов в поиске. Без папки это «Новая папка» у правого края.</summary>
    /// <param name="edge">Край, к которому оно прижато.</param>
    /// <param name="line">В которой строке.</param>
    sealed class Tab(Painter painter, StartPage page, StartFolder? folder, string name, float edge, int line, Action click) : Word(painter, edge, TabsHeight / 2, isRight: folder is null, click)
    {
        public string? Id => folder?.Id;
        public bool IsOwn => folder?.IsOwn == true;
        public string Name { get; private set; } = name;
        public int Line => line;

        public void Say(string name) => Set(Name = name, Glass.Quiet);
        public void Paint(Windows.UI.Color color) => Set(Name, color);
        public override bool Contains(Vector2 point) => page.Contains(point) && base.Contains(point); // уехавшее под строку не нажимается
    }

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
        /// <summary>Сторона значка.</summary>
        public float Side => _side;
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
            if (_pressedAt is not { } start) return;
            _isCarried |= Vector2.Distance(point, start) > DragDistance;
            if (_isCarried) _page.Carry(this, point);
        }

        public override void Release(Vector2? point)
        {
            var (isCarried, isClick) = (_isCarried, _pressedAt is not null && !_isCarried && point is { } at && Contains(at));
            (_pressedAt, _isCarried) = (null, false);
            if (isCarried) _page.Drop(this, isPut: point is not null);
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
