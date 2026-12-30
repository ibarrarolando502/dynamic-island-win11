using System.Numerics;
using Island.Core;
using Island.Core.Dock;
using Island.Interop;
using Island.Rendering;
using Island.Services;
using Island.Shell;
using Island.Views;
using Windows.UI.Composition;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Island.Dock;

/// <summary>
/// Поиск. Устроен так же, как у Windows: сверху строка, под ней недавнее, а когда набирают — разделы, найденное слева и выбранное крупно справа вместе с тем, что с ним можно сделать.
/// Высота у карточки всегда одна и та же, что у окошек самой Windows, поэтому строка, в которой печатают, не прыгает.
/// Меню «Пуск» — та же карточка: отличается только тем, что в ней видно, пока ничего не набрали, см. <see cref="StartPage"/>.
/// </summary>
sealed class SearchCard : DockCard
{
    public const float Width = 660, Tall = 726;
    const float Side = 26, End = Width - Side, IconMiddle = 42, TextLeft = 72, FieldMiddle = 32, LineTop = 60;
    const float RecentTop = 70, RecentStep = 55, SectionMiddle = 82, FoundTop = 104, FoundStep = 55, Foot = 14, SectionGap = 24;
    const float Divider = 346, ListEnd = Divider - 14;
    /// <summary>Столько курсор стоит на строке, прежде чем она станет выбранной: по дороге к действиям справа он пробегает и по другим.</summary>
    const double RestTime = 0.18;
    static readonly SearchSection[] s_sections = Enum.GetValues<SearchSection>();

    readonly DockHost _host;
    readonly Action<Action> _leave;
    readonly TextEditor _text = new();
    readonly TextField _field;
    readonly TextLabel _glass, _nothing, _nowhere;
    readonly Word _clear;
    readonly GlyphButton _erase;
    readonly Word[] _sections;
    readonly SearchRow[] _recentRows, _foundRows;
    readonly SearchDetails _details;
    readonly SpriteVisual _divider;
    readonly Thumb _thumb;
    readonly StartPage? _start; // у поиска её нет
    string _asked = "";
    SearchSection _section;
    IReadOnlyList<Found> _items = [];
    int _first, _chosen;
    SearchRow? _under; // строка под курсором
    double _restAt = Never;
    IReadOnlyList<Found>? _old; // ответ на прежний вопрос: на нынешний ещё не ответили
    FoundAction? _early; // что просили клавишей раньше, чем пришёл ответ
    bool _isClosed;

    /// <param name="room">Выше этого карточке быть нельзя.</param>
    /// <param name="leave">Закрывает карточку и делает то, что просили.</param>
    /// <param name="keyboard">true — взять клавиатуру, false — вернуть.</param>
    /// <param name="isStart">Это меню «Пуск».</param>
    public SearchCard(Painter painter, DockHost host, float room, Action<Action> leave, Func<bool, bool> keyboard, bool isStart = false) : base(painter)
    {
        (_host, _leave) = (host, leave);
        Fit(new(Width, MathF.Min(Tall, room)));
        var compositor = painter.Compositor;
        Add((_glass = new(painter, TextStyle.Icon(18), new(IconMiddle - 15, FieldMiddle - 15), new(30), TextAlignment.Center)).Visual);
        _clear = Add(new Word(painter, End, FieldMiddle, isRight: true, () => Search.Forget(null)));
        _erase = Add(new GlyphButton(painter, new(End - 8, FieldMiddle), new(36, 40), 14, Erase));
        const float fieldHeight = 40, reach = 130;
        _field = Add(new TextField(painter, new(TextLeft, FieldMiddle - fieldHeight / 2), new(End - TextLeft - reach, fieldHeight), _text, keyboard, text => Clipboard.WriteText(host.Window, text), host.Refresh) { HintColor = Glass.Quiet });
        float hair = MathF.Max(1, MathF.Floor(painter.Scale)) / painter.Scale;
        var line = compositor.CreateColorBrush(Palette.Line);
        Add(painter.CreateSprite(line, new(Side, LineTop), new(End - Side, hair)));
        Add(_divider = painter.CreateSprite(line, new(Divider, FoundTop + 4), new(hair, Size.Y - FoundTop - 4 - Side)));

        float left = TextLeft;
        _sections = [.. s_sections.Select(section =>
        {
            var word = Add(new Word(painter, left, SectionMiddle, isRight: false, () => Choose(section)));
            word.Set(NameOf(section), Glass.Soft);
            left += word.Width + SectionGap;
            return word;
        })];
        _recentRows = [.. Enumerable.Range(0, isStart ? 0 : (int)((Size.Y - RecentTop - Foot) / RecentStep)).Select(i => Add(new SearchRow(painter, this, new(0, RecentTop + i * RecentStep), new(Width, RecentStep), End, isRecent: true)))];
        _foundRows = [.. Enumerable.Range(0, (int)((Size.Y - FoundTop - Foot) / FoundStep)).Select(i => Add(new SearchRow(painter, this, new(0, FoundTop + i * FoundStep), new(Divider, FoundStep), ListEnd, isRecent: false)))];
        Add((_nothing = new(painter, TextStyle.Strong, new(TextLeft, FoundTop + 6), new(ListEnd - TextLeft, 20))).Visual);
        Add((_nowhere = new(painter, TextStyle.Caption, new(TextLeft, FoundTop + 27), new(ListEnd - TextLeft, 20))).Visual);
        _details = new(painter, this, Size.Y);
        Add(_details.Visual);
        foreach (var control in _details.Controls) Register(control);
        if (isStart) Add((_start = new(painter, host, Size.Y, Run, leave, control => Register(control), Unregister, TakeKeyboard, this)).Visual);
        Add((_thumb = new(painter)).Visual);
        host.Services.Search.Open();
        if (isStart) host.Services.Start.Open(StartPage.RowSide(painter), StartPage.TileSide(painter));
    }

    public bool IsStart => _start is not null;

    ISearchService Search => _host.Services.Search;
    public DockHost Host => _host;

    bool IsTyped => _asked.Trim().Length > 0;
    SearchRow[] Rows => IsTyped ? _foundRows : _recentRows;
    Found? Chosen => IsStart && !IsTyped ? null : _items.ElementAtOrDefault(_chosen); // в «Пуске» недавнего не видно, и выбрано оно быть не может

    static string NameOf(SearchSection section) => section switch
    {
        SearchSection.All => L("Все", "All"),
        SearchSection.Apps => L("Программы", "Apps"),
        SearchSection.Settings => L("Настройки", "Settings"),
        SearchSection.Documents => L("Документы", "Documents"),
        SearchSection.Folders => L("Папки", "Folders"),
        _ => L("Картинки", "Pictures"),
    };

    public override bool KeepsOpen => _field.IsTyping;

    /// <summary>Строка готова, и клавиатуру пора взять: поиск открывают, чтобы сразу печатать.</summary>
    public void Start() => _field.SetTyping(true);

    // ---- Что видно ----

    public override double Update(double now)
    {
        _field.IsResting = _start?.Field is not null;
        double next = _field.Update(now, L("Программы, файлы, настройки", "Apps, files, settings"), []);
        if (_text.Text != _asked) Ask(_text.Text);
        if (!IsPressed && !ReferenceEquals(Search.Items, _items) && !ReferenceEquals(Search.Items, _old)) Take(Search.Items); // под пальцем строка не меняется
        if (now >= _restAt) ChooseUnder();
        else next = Math.Min(next, _restAt);

        _glass.Set(Icons.Search, IsTyped ? Palette.Ink : Glass.Quiet);
        bool canClear = !IsStart && _text.Text.Length == 0 && Search.HasRecent; // крестик стоит на том же месте
        _clear.Set(canClear ? L("Очистить недавнее", "Clear recent") : "", Glass.Soft);
        _erase.Show(_text.Text.Length > 0);
        _erase.Set(Icons.Close, Glass.Soft);
        for (int i = 0; i < _sections.Length; i++) _sections[i].Set(IsTyped ? NameOf(s_sections[i]) : "", s_sections[i] == _section ? Palette.Ink : Search.Has(s_sections[i]) ? Glass.Soft : Glass.Faint);

        Scroll();
        foreach (var row in _recentRows) row.Show(!IsTyped);
        foreach (var row in _foundRows) row.Show(IsTyped);
        for (int i = 0; i < Rows.Length; i++) Rows[i].Set(_items.ElementAtOrDefault(_first + i), _first + i == _chosen, now);

        bool isEmpty = _items.Count == 0 && !Search.IsBusy && (IsTyped || !IsStart), hasWeb = _items is [{ Kind: FoundKind.Web }] && !Search.IsBusy;
        _nothing.Set(!isEmpty ? "" : IsTyped ? L("Ничего не нашлось", "Nothing found") : L("Недавнего пока нет", "Nothing recent yet"), Glass.Soft);
        _nowhere.Set(!isEmpty ? "" : IsTyped ? L("в этом разделе такого нет", "not in this section") : L("здесь будет то, что вы открываете", "what you open will show up here"), Glass.Quiet);
        _divider.IsVisible = IsTyped && _items.Count > 0 && _items.Count <= Rows.Length; // иначе на её месте полоска прокрутки
        _details.Set(IsTyped ? Chosen : null, hasWeb);
        float step = IsTyped ? FoundStep : RecentStep;
        _thumb.Show(_items.Count > Rows.Length ? IsTyped ? FoundTop : RecentTop : null, Rows.Length * step, _first, Rows.Length, _items.Count, IsTyped ? Divider - 1 : Width - 12);
        if (_start is null) return next;
        HasMoved |= _start.Update(isShown: !IsTyped, _thumb, now);
        return Math.Min(next, _start.NextAt);
    }

    void Ask(string text)
    {
        bool wasTyped = IsTyped;
        _asked = text;
        LeaveMouse();
        if (!IsTyped) _section = SearchSection.All;
        (_first, _chosen, _old, _early) = (0, 0, Search.Items, null); // спросили о другом: снова выбрано лучшее
        if (wasTyped != IsTyped) _items = [];
        Search.Ask(text, _section);
    }

    void Choose(SearchSection section)
    {
        if (!IsTyped || section == _section) return;
        (_section, _chosen, _first, _old) = (section, 0, 0, Search.Items);
        Search.Ask(_asked, section);
    }

    /// <summary>Пришёл ответ или к нему добавились файлы. То, что успели выбрать, остаётся выбранным, а само по себе первым становится лучшее.</summary>
    void Take(IReadOnlyList<Found> items)
    {
        string? kept = _chosen > 0 ? Chosen?.Launch : null;
        (_items, _old) = (items, null);
        int at = kept is null ? -1 : items.TakeWhile(its => its.Launch != kept).Count();
        _chosen = at >= 0 && at < items.Count ? at : 0;
        if (_chosen == 0) _first = 0;
        if (_early is { } action) SynchronizationContext.Current!.Post(_ => Enter(action), null); // не отсюда: карточка сейчас как раз обновляется, а от этого закроется
    }

    /// <summary>Открывает выбранное. Кто печатает быстро, нажимает Enter раньше ответа, и открыться должно то, о чём спросили, а не то, что нашлось по прежним буквам. Искать в интернете тоже рано, пока ищут файлы.</summary>
    void Enter(FoundAction action)
    {
        if (_isClosed) return;
        bool isEarly = IsTyped && Search.IsBusy && (_old is not null || Chosen is null or { Kind: FoundKind.Web } && _chosen == 0);
        _early = isEarly ? action : null;
        if (!isEarly && _old is null && Chosen is { } its) Run(its, its.CanElevate ? action : FoundAction.Open);
        _host.Refresh();
    }

    /// <summary>Выбранное всегда на виду.</summary>
    void Scroll() => _first = IsStart && !IsTyped ? 0 : Math.Clamp(Math.Clamp(_first, 0, Math.Max(0, _items.Count - Rows.Length)), Math.Max(0, _chosen - Rows.Length + 1), _chosen);

    // ---- Мышь ----

    /// <summary>Курсор встал на строку или ушёл с неё.</summary>
    public void Point(SearchRow row, bool isOver)
    {
        _under = isOver ? row : _under == row ? null : _under;
        _restAt = _under is null ? Never : Clock.Now + (IsTyped ? RestTime : 0);
    }

    /// <summary>Печатают или выбирают клавишами: курсор, который просто стоит на своей строке, больше ни при чём, пока его не поведут снова.</summary>
    void LeaveMouse()
    {
        _restAt = Never;
        _under?.Dim();
    }

    void ChooseUnder()
    {
        _restAt = Never;
        if (_under is { Item: not null } row && Array.IndexOf(Rows, row) is >= 0 and var at) _chosen = _first + at;
    }

    public override bool Scroll(int steps, Vector2 point)
    {
        if (_start is not null && !IsTyped)
        {
            _start.Scroll(steps);
            return HasMoved = true; // под курсором теперь другая программа
        }
        if (_items.Count <= Rows.Length) return true; // громкость над поиском колесо не меняет: список короткий, а рука уже крутит
        int before = _first;
        _first = Math.Clamp(_first + steps, 0, _items.Count - Rows.Length);
        _chosen = Math.Clamp(_chosen, _first, _first + Rows.Length - 1);
        if (_first != before && _under is not null) _restAt = Clock.Now + RestTime;
        return true;
    }

    // ---- Клавиши ----

    public override void Type(char letter) => (_start?.Field ?? _field).Type(letter);

    public override bool Press(VIRTUAL_KEY key)
    {
        if (_start?.Field is not null)
        {
            _start.PressName(key);
            return true;
        }
        bool isShift = Keyboard.IsDown(VIRTUAL_KEY.VK_SHIFT), isControl = Keyboard.IsDown(VIRTUAL_KEY.VK_CONTROL);
        switch (key)
        {
            case VIRTUAL_KEY.VK_ESCAPE when _text.Text.Length > 0 && _start?.IsMenuOpen != true: Erase(); break;
            case var _ when _start is not null && !IsTyped && (_text.Text.Length == 0 || key is not (VIRTUAL_KEY.VK_LEFT or VIRTUAL_KEY.VK_RIGHT or VIRTUAL_KEY.VK_DELETE)) && _start.Press(key): break;
            case VIRTUAL_KEY.VK_ESCAPE: return false;
            case VIRTUAL_KEY.VK_DOWN: Step(1); break;
            case VIRTUAL_KEY.VK_UP: Step(-1); break;
            case VIRTUAL_KEY.VK_NEXT: Step(Rows.Length - 1, isWrapped: false); break;
            case VIRTUAL_KEY.VK_PRIOR: Step(1 - Rows.Length, isWrapped: false); break;
            case VIRTUAL_KEY.VK_TAB when IsTyped: Choose(s_sections[(Array.IndexOf(s_sections, _section) + (isShift ? s_sections.Length - 1 : 1)) % s_sections.Length]); break;
            case VIRTUAL_KEY.VK_DELETE when _text.Text.Length == 0 && !IsRepeated && Chosen is { At: not null } its:
                int at = _chosen;
                Search.Forget(its);
                _chosen = Math.Clamp(at, 0, Math.Max(0, _items.Count - 1)); // выбран сосед, а не снова первый: следующий Delete убрал бы не то
                break;
            case VIRTUAL_KEY.VK_RETURN: Enter(isShift && isControl ? FoundAction.Elevate : FoundAction.Open); break;
            default: _field.Press(key); break;
        }
        return true;
    }

    void Step(int by, bool isWrapped = true)
    {
        if (_items.Count == 0) return;
        LeaveMouse();
        _chosen = isWrapped ? (_chosen + by + _items.Count) % _items.Count : Math.Clamp(_chosen + by, 0, _items.Count - 1);
    }

    void Erase() => _text.Clear();

    // ---- Что с этим делают ----

    public void Run(Found item, FoundAction action)
    {
        if (action is FoundAction.Pin or FoundAction.Unpin)
        {
            Search.Run(item, action); // карточка остаётся: видно, что получилось
            return;
        }
        if (action == FoundAction.CopyPath)
        {
            if (Clipboard.WriteText(_host.Window, item.Path)) _leave(() => { });
            return;
        }
        _leave(() => Search.Run(item, action));
    }

    /// <summary>Открытое меню лежит поверх всего.</summary>
    public override Control? Find(Vector2 point) => IsShown && _start?.FindInMenu(point) is { } its ? its : base.Find(point);

    public override void Click(Control control, MouseButton button, System.Drawing.Point point)
    {
        if (button == MouseButton.Right) _start?.Ask(control, ClickedAt);
    }

    public override void LoseKeyboard()
    {
        _field.SetTyping(false);
        if (!_isClosed) _start?.LoseKeyboard(); // закрываясь, карточка отдаёт клавиатуру сама
    }

    bool TakeKeyboard()
    {
        _field.SetTyping(true);
        return _field.IsTyping;
    }

    public override void Close()
    {
        _isClosed = true;
        _field.SetTyping(false);
        if (_start is not null)
        {
            _start.Leave();
            _host.Services.Start.Close(); // раньше поиска: рисунки у них общие
        }
        Search.Close();
    }

    // ---- Слова ----

    public static string KindOf(FoundKind kind) => kind switch
    {
        FoundKind.App => L("программа", "app"),
        FoundKind.Setting => L("настройки", "settings"),
        FoundKind.Folder => L("папка", "folder"),
        FoundKind.Document => L("документ", "document"),
        FoundKind.Picture => L("картинка", "picture"),
        FoundKind.Music => L("музыка", "music"),
        FoundKind.Video => L("видео", "video"),
        FoundKind.Web => L("искать в интернете", "search the web"),
        _ => L("файл", "file"),
    };

    public static string NameOf(FoundAction action) => action switch
    {
        FoundAction.Open => L("Открыть", "Open"),
        FoundAction.Elevate => L("Запуск от имени администратора", "Run as administrator"),
        FoundAction.Reveal => L("Показать в папке", "Show in folder"),
        FoundAction.CopyPath => L("Копировать путь", "Copy path"),
        FoundAction.Pin => L("Закрепить на панели задач", "Pin to taskbar"),
        _ => L("Открепить от панели задач", "Unpin from taskbar"),
    };

    public static string GlyphOf(Found item) => item.Glyph.Length > 0 ? item.Glyph : item.Kind switch
    {
        FoundKind.App => Icons.App,
        FoundKind.Setting => Icons.Settings,
        FoundKind.Folder => Icons.Folder,
        FoundKind.Picture => Icons.Picture,
        FoundKind.Music => Icons.Music,
        FoundKind.Video => Icons.Video,
        FoundKind.Web => Icons.Web,
        _ => Icons.File,
    };
}

/// <summary>Строка поиска: картинка, имя и пояснение под ним, а у недавнего справа ещё и время. Белым написано выбранное и то, что под курсором, и картинка у них чуть крупнее.</summary>
sealed class SearchRow : Control
{
    const float IconSize = 32, IconMiddle = 42, TextLeft = 72, Grown = 1.14f, Gap = 8, TimeRoom = 110;

    readonly Painter _painter;
    readonly SearchCard _card;
    readonly ContainerVisual _container, _icon;
    readonly PictureView _picture;
    readonly TextLabel _glyph, _name, _detail, _time;
    readonly float _end;
    readonly bool _isRecent;
    bool _isChosen, _isOver, _isGrown;
    double _minute = double.NegativeInfinity; // «5 мин назад» со временем меняется

    /// <param name="end">Правый край слов.</param>
    public SearchRow(Painter painter, SearchCard card, Vector2 position, Vector2 size, float end, bool isRecent) : base(position, size)
    {
        (_painter, _card, _end, _isRecent) = (painter, card, end, isRecent);
        var compositor = painter.Compositor;
        _container = compositor.CreateContainerVisual();
        _container.Offset = new(painter.Align(position), 0);
        _icon = compositor.CreateContainerVisual();
        const float middle = IconSize / 2 + 10, line = 20;
        (_icon.Size, _icon.Offset, _icon.CenterPoint) = (new(IconSize), new(painter.Align(new(IconMiddle - IconSize / 2, middle - IconSize / 2)), 0), new(IconSize / 2, IconSize / 2, 0));
        _picture = new(painter, default, IconSize, 5);
        _glyph = new(painter, TextStyle.Icon(20), default, new(IconSize), TextAlignment.Center);
        _icon.Children.InsertAtTop(_picture.Visual);
        _icon.Children.InsertAtTop(_glyph.Visual);
        _container.Children.InsertAtTop(_icon);
        float room = end - TextLeft;
        _name = new(painter, TextStyle.Strong, new(TextLeft, 6), new(room, line));
        _detail = new(painter, TextStyle.Caption, new(TextLeft, 27), new(room, line));
        _time = new(painter, TextStyle.Caption, new(end - TimeRoom, middle - line / 2 - 1), new(TimeRoom, line), TextAlignment.Right);
        foreach (var label in (ReadOnlySpan<TextLabel>)[_name, _detail, _time]) _container.Children.InsertAtTop(label.Visual);
    }

    public override Visual Visual => _container;
    protected override Vector2 Padding => Vector2.Zero;
    public Found? Item { get; private set; }
    public override bool Contains(Vector2 point) => Item is not null && base.Contains(point);

    public void Set(Found? item, bool isChosen, double now)
    {
        bool isSame = item == Item && isChosen == _isChosen && now - _minute < 60;
        (Item, _isChosen) = (item, isChosen);
        _container.IsVisible = item is not null && IsVisible;
        if (item is null) return;
        var picture = _card.Host.Services.Search.PictureOf(item, (int)MathF.Ceiling(IconSize * _painter.Scale));
        _picture.Visual.IsVisible = picture is not null;
        if (picture is not null) _picture.Set(picture, "");
        if (!isSame)
        {
            _minute = now;
            Paint(item);
        }
        _glyph.Set(picture is null ? SearchCard.GlyphOf(item) : "", _isChosen || _isOver ? Palette.Ink : Glass.Quiet);
        Grow();
    }

    void Paint(Found item)
    {
        var ink = _isChosen || _isOver ? Palette.Ink : Glass.Soft;
        string kind = SearchCard.KindOf(item.Kind), when = item.At is { } at ? AgoText.Of(at, DateTime.Now) : _isRecent ? item.Note : "";
        if (_isRecent)
        {
            _name.Set(ShortenFile(item, _end - TextLeft - TimeRoom), ink);
            _detail.Set(_painter.Shorten(kind, TextStyle.Caption, _end - TextLeft - TimeRoom), Glass.Quiet);
            _time.Set(when, Glass.Quiet);
            return;
        }
        _name.Set(ShortenFile(item, _end - TextLeft), ink);
        _detail.Set(item.IsFile ? DetailOf(item, kind, when, _end - TextLeft) : _painter.Shorten(item.Kind == FoundKind.Setting && item.Note.Length > 0 ? item.Note : kind, TextStyle.Caption, _end - TextLeft), Glass.Quiet);
    }

    /// <summary>«Картинка · Загрузки · вчера»: одинаковых имён бывает много, и различают их папкой. Если всё не помещается, короче становится она.</summary>
    string DetailOf(Found item, string kind, string when, float room)
    {
        const float least = 30;
        const string gap = " · ";
        string end = when.Length > 0 ? gap + when : "";
        float left = room - _painter.Measure(kind + gap + end, TextStyle.Caption);
        return left < least ? kind + end : kind + gap + _painter.Shorten(PlaceText.Nearest(item.Path, Profile), TextStyle.Caption, left) + end;
    }

    public static readonly string Profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>У длинного имени файла пропадает середина: расширение важнее.</summary>
    string ShortenFile(Found item, float room)
    {
        string tail = item.IsFile && item.Kind != FoundKind.Folder ? Path.GetExtension(item.Name) : "";
        if (tail.Length is 0 or > 6 || _painter.Measure(item.Name, TextStyle.Strong) <= room) return _painter.Shorten(item.Name, TextStyle.Strong, room);
        return _painter.Shorten(item.Name[..^tail.Length], TextStyle.Strong, room - _painter.Measure(tail, TextStyle.Strong)) + tail[1..]; // точка расширения после многоточия смотрелась бы четвёртой
    }

    /// <summary>Курсор стоит на месте, а выбирают уже не им.</summary>
    public void Dim()
    {
        if (!_isOver) return;
        _isOver = false;
        Repaint();
    }

    public override void Move(Vector2 point)
    {
        if (_isOver) return;
        Hover(true);
        _card.Host.Refresh();
    }

    void Repaint()
    {
        if (Item is { } item)
        {
            Paint(item);
            if (!_picture.Visual.IsVisible) _glyph.Set(SearchCard.GlyphOf(item), _isChosen || _isOver ? Palette.Ink : Glass.Quiet);
        }
        Grow();
    }

    void Grow()
    {
        bool isGrown = _isChosen || _isOver;
        if (isGrown == _isGrown) return;
        _isGrown = isGrown;
        _painter.Compositor.Ease(_icon, "Scale", new(isGrown ? Grown : 1), 150);
    }

    public override void Hover(bool isOver)
    {
        _isOver = isOver;
        _card.Point(this, isOver);
        Repaint();
    }

    public override void Release(Vector2? point)
    {
        if (point is { } at && Contains(at)) _card.Run(Item!, FoundAction.Open);
    }
}

/// <summary>Выбранное крупно: картинка, имя, подробности и то, что с ним можно сделать. Первое действие — то, что делает Enter.</summary>
sealed class SearchDetails
{
    const float Left = 370, End = SearchCard.Width - 26, Room = End - Left, ActionStep = 36, FactStep = 24, FactLeft = 70;
    const int MostActions = 4, MostFacts = 3;

    readonly Painter _painter;
    readonly SearchCard _card;
    readonly PictureView _picture;
    readonly TextLabel _glyph, _title, _about, _enter;
    readonly (TextLabel Name, TextLabel Value)[] _facts;
    readonly ActionRow[] _actions;
    readonly float _side;
    readonly bool _isLow, _hasFacts;
    Found? _item;
    (Found?, bool, bool) _look; // что показано

    /// <param name="height">Высота карточки. На низком экране картинка меньше, и имя стоит справа от неё, а на совсем низком нет и подробностей.</param>
    public SearchDetails(Painter painter, SearchCard card, float height)
    {
        const float whole = 500, least = 394; // столько занимает всё это вместе с длинным именем и столько же в низком виде
        bool isLow = height < whole;
        (_painter, _card, _isLow, _hasFacts, _side) = (painter, card, isLow, height >= least, isLow ? 56 : 80);
        Visual = painter.Compositor.CreateContainerVisual();
        _picture = new(painter, new(Left, 112), _side, 8);
        _glyph = new(painter, TextStyle.Icon(isLow ? 32 : 44), new(Left - 2, 112), new(_side), TextAlignment.Left);
        const float line = 20;
        float left = isLow ? Left + _side + 14 : Left;
        _title = new(painter, TextStyle.Title with { IsWrapped = true }, new(left, isLow ? 113 : 206), new(End - left, isLow ? 28 : 54));
        _about = new(painter, TextStyle.Caption, default, new(End - left, line));
        _enter = new(painter, TextStyle.Icon(14), default, new(line), TextAlignment.Center);
        Visual.Children.InsertAtTop(_picture.Visual);
        foreach (var label in (ReadOnlySpan<TextLabel>)[_glyph, _title, _about, _enter]) Visual.Children.InsertAtTop(label.Visual);
        _facts = [.. Enumerable.Range(0, MostFacts).Select(_ => (new TextLabel(painter, TextStyle.Caption, default, new(FactLeft, line)), new TextLabel(painter, TextStyle.Caption, default, new(Room - FactLeft, line))))];
        foreach (var (name, value) in _facts)
        {
            Visual.Children.InsertAtTop(name.Visual);
            Visual.Children.InsertAtTop(value.Visual);
        }
        _actions = [.. Enumerable.Range(0, MostActions).Select(i => new ActionRow(painter, isFirst: i == 0, action => { if (_item is { } its) card.Run(its, action); }))];
        foreach (var action in _actions) Visual.Children.InsertAtTop(action.Visual);
        Set(null, false);
    }

    public ContainerVisual Visual { get; }
    public IEnumerable<Control> Controls => _actions;

    /// <param name="isAlone">Кроме поиска в интернете, предложить нечего: на компьютере такого нет.</param>
    public void Set(Found? item, bool isAlone)
    {
        Visual.IsVisible = item is not null;
        if (item is null)
        {
            (_item, _look) = (null, default);
            foreach (var action in _actions) action.Show(false);
            return;
        }
        var picture = _card.Host.Services.Search.PictureOf(item, (int)MathF.Ceiling(_side * _painter.Scale));
        _picture.Visual.IsVisible = picture is not null;
        if (picture is not null) _picture.Set(picture, "");
        _glyph.Set(picture is null ? SearchCard.GlyphOf(item) : "", Palette.Ink);
        bool isPinned = item.Kind == FoundKind.App && _card.Host.Services.Search.IsPinned(item);
        if (_look == (item, isAlone, isPinned)) return;
        (_item, _look) = (item, (item, isAlone, isPinned));

        float left = _isLow ? Left + _side + 14 : Left, room = End - left, top = _isLow ? 113 : 206;
        string title = Fit(item.Name, room, out float tall);
        _title.Set(title, Palette.Ink);
        top += tall + 3;
        _about.Place(new(left, top));
        string kind = SearchCard.KindOf(item.Kind);
        _about.Set(_painter.Shorten(item.Kind switch
        {
            FoundKind.App => item.At is { } at ? L($"программа, открывали {AgoText.Of(at, DateTime.Now)}", $"app, opened {AgoText.Of(at, DateTime.Now)}") : kind,
            FoundKind.Setting when item.Note.Length > 0 => item.Note,
            FoundKind.Web => isAlone ? L("на компьютере такого нет", "nothing like that on this PC") : kind,
            _ => kind,
        }, TextStyle.Caption, room), Glass.Quiet);
        top = _isLow ? 188 : top + 35;

        var facts = _hasFacts ? FactsOf(item) : [];
        for (int i = 0; i < MostFacts; i++)
        {
            var (name, value) = facts.ElementAtOrDefault(i);
            _facts[i].Name.Place(new(Left, top));
            _facts[i].Value.Place(new(Left + FactLeft, top));
            _facts[i].Name.Set(name ?? "", Glass.Quiet);
            _facts[i].Value.Set(value is null ? "" : _painter.Shorten(value, TextStyle.Caption, Room - FactLeft), Glass.Soft);
            if (name is not null) top += FactStep;
        }
        if (facts.Length > 0) top += 12;

        var actions = ActionsOf(item, isPinned);
        for (int i = 0; i < MostActions; i++)
        {
            bool isHere = i < actions.Length;
            _actions[i].Show(isHere);
            if (!isHere) continue;
            _actions[i].Place(new(Left, top + i * ActionStep));
            _actions[i].Set(actions[i], isWeb: item.Kind == FoundKind.Web);
        }
        _enter.Place(new(End - 18, top + 8));
        _enter.Set(Icons.Enter, Glass.Quiet);
    }

    /// <summary>Имя в одну строку или в две; дальше оно обрывается.</summary>
    string Fit(string name, float room, out float tall)
    {
        const float line = 26;
        tall = line;
        if (_isLow || _painter.Measure(name, TextStyle.Title) <= room) return _painter.Shorten(name, TextStyle.Title, room);
        tall = 2 * line;
        using var layout = _painter.Layout(name, TextStyle.Title with { IsWrapped = true }, new(room, 400), TextAlignment.Left);
        return layout.Size.Y <= 2 * line + 4 ? name : _painter.Shorten(name, TextStyle.Title, 1.7f * room); // при переносе теряется конец первой строки
    }

    static (string Name, string Value)[] FactsOf(Found item)
    {
        if (!item.IsFile || Path.GetPathRoot(item.Path) == item.Path) return []; // о диске так не расскажешь
        List<(string, string)> facts = [(L("Где", "Where"), PlaceText.Of(item.Path, SearchRow.Profile))];
        if (item.Size > 0 && item.Kind != FoundKind.Folder) facts.Add((L("Размер", "Size"), UnitText.Bytes(item.Size)));
        if (item.At is { } at) facts.Add((L("Изменён", "Modified"), AgoText.Exact(at, DateTime.Now)));
        return [.. facts];
    }

    static FoundAction[] ActionsOf(Found item, bool isPinned)
    {
        List<FoundAction> actions = [FoundAction.Open];
        if (item.CanElevate) actions.Add(FoundAction.Elevate);
        if (item.Path.Length > 0) actions.Add(FoundAction.Reveal);
        if (item.IsFile) actions.Add(FoundAction.CopyPath);
        if (item.Kind == FoundKind.App) actions.Add(isPinned ? FoundAction.Unpin : FoundAction.Pin);
        return [.. actions];
    }

    /// <summary>Действие: значок и слово.</summary>
    sealed class ActionRow : Control
    {
        readonly Painter _painter;
        readonly ContainerVisual _container;
        readonly GlyphPart _icon;
        readonly TextLabel _word;
        readonly bool _isFirst;
        readonly Action<FoundAction> _run;
        FoundAction _action;
        bool _isOver, _isWeb;

        public ActionRow(Painter painter, bool isFirst, Action<FoundAction> run) : base(default, new(Room, ActionStep))
        {
            (_painter, _isFirst, _run) = (painter, isFirst, run);
            _container = painter.Compositor.CreateContainerVisual();
            _icon = new(painter, new(9, ActionStep / 2), 24, 16);
            _word = new(painter, TextStyle.Small, new(32, -1), new(Room - (isFirst ? 60 : 32), ActionStep)); // у первого справа ещё и знак Enter
            _container.Children.InsertAtTop(_icon.Visual);
            _container.Children.InsertAtTop(_word.Visual);
        }

        public override Visual Visual => _container;
        protected override Vector2 Padding => Vector2.Zero;

        public void Place(Vector2 position)
        {
            Position = position;
            _container.Offset = new(_painter.Align(position), 0);
        }

        public void Set(FoundAction action, bool isWeb)
        {
            (_action, _isWeb) = (action, isWeb);
            Paint();
        }

        void Paint()
        {
            string glyph = _action switch
            {
                FoundAction.Open => _isWeb ? Icons.Search : Icons.Open,
                FoundAction.Elevate => Icons.Admin,
                FoundAction.Reveal => Icons.OpenFolder,
                FoundAction.CopyPath => Icons.Copy,
                _ => Icons.Taskbar,
            }, word = _isWeb ? L("Искать", "Search") : SearchCard.NameOf(_action);
            _icon.Set(glyph, _isOver || _isFirst ? Palette.Ink : Glass.Quiet);
            _word.Set(word, _isOver || _isFirst ? Palette.Ink : Glass.Soft);
        }

        public override void Hover(bool isOver)
        {
            _isOver = isOver;
            Paint();
            _icon.Grow(isOver);
        }

        public override void Release(Vector2? point)
        {
            if (point is { } at && Contains(at)) _run(_action);
        }
    }
}
