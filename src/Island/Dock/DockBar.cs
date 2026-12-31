using System.Drawing;
using System.Numerics;
using Island.Core;
using Island.Core.Dock;
using Island.Interop;
using Island.Rendering;
using Island.Shell;
using Island.Views;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using Windows.Win32;
using Windows.Win32.Graphics.Gdi;

namespace Island.Dock;

/// <summary>Панель одного экрана: окно, картинка и всё, чем она отвечает мыши.</summary>
sealed class DockBar : IDockCarrier, IDisposable
{
    const double Never = double.PositiveInfinity;
    /// <summary>Столько курсор стоит над значком, прежде чем над ним появится название или список окон. Если карточка уже открыта, к соседнему значку она переезжает сразу.</summary>
    const double HoverDelay = 0.4;
    /// <summary>Столько карточка ждёт курсор, который ушёл и с неё, и со своего значка. Открытое щелчком меню его не ждёт вовсе, см. <see cref="Pin"/>, а если Windows не дала панели стать активной, ждёт дольше.</summary>
    const double CloseDelay = 0.25, MenuDelay = 1;
    /// <summary>Как часто проверять, не закрылось ли меню программы; за сколько видно, меню она открыла или окно; и сколько ждать ту, что давно спала.</summary>
    const double MenuStep = 0.1, AnswerTime = 0.2, Patience = 1;
    /// <summary>Отступы панели от краёв экрана, когда программ очень много.</summary>
    const float Side = 12;
    /// <summary>Полоса у самого края, которая зовёт спрятанную панель: на сколько она шире панели и какой высоты. У панели Windows, скрытой автоматически, такая же.</summary>
    const float EdgeReach = 40, EdgeHeight = 2;
    /// <summary>А если под этим экраном стоит другой, курсор у края не остановится, и полоса, которая его ждёт, должна быть выше.</summary>
    const float LooseEdgeHeight = 8;
    /// <summary>О яркости внешний монитор спрашивают по его кабелю, и кадры на это время могут замереть. Поэтому первый раз — вскоре после появления панели, а дальше не чаще раза в минуту и когда карточка уже открылась.</summary>
    const double BrightnessFreshTime = 60, FirstBrightnessDelay = 3, BrightnessDelay = 0.4;
    /// <summary>Монитор, который только что проснулся, мог и промолчать: его переспрашивают раньше.</summary>
    const double SilenceTime = 15;

    readonly DockHost _host;
    readonly DockWindow _window;
    readonly DesktopWindowTarget _target; // без этой ссылки сборщик мусора уберёт обёртку, и панель исчезнет с экрана
    readonly Painter _painter;
    readonly DockBody _body;
    /// <summary>Пока у другой программы открыто меню, стать активной панели нельзя. Меню закрывается по её просьбе, и через столько секунд пробуют ещё раз.</summary>
    const double RetryDelay = 0.05;
    double _retryAt = Never;
    readonly float _edge; // высота полосы, у которой спрятанная панель ждёт курсор
    Rectangle _under; // место карточки, под которым уже посмотрели
    bool _isUnderStale; // но с тех пор там могло стать другое
    readonly DockView _view;
    readonly DockPopup _popup;
    readonly DockModel _model = new();
    readonly WindowWatcher _watcher = new(onlyFilling: true);
    Vector2? _pointer;
    Control? _hovered, _pressed, _owner; // _owner — над чем открыта карточка
    Control? _quiet; // по нему уже щёлкнули, и подсказывать, что это, больше не нужно
    bool _isMenu; // карточку открыли щелчком, и к соседнему значку она не переезжает
    bool _isPinned; // и панель от этого активна: закроет карточку щелчок мимо, а не курсор, который ушёл
    bool _isInCard, _isInBar; // где нажали кнопку мыши: отпускание относится туда же
    MouseButton _button; // какую: под пальцем сжимается только нажатое левой
    double _openAt = Never, _closeAt = Never, _answerAt = Never, _waitUntil;
    /// <summary>Открытый «Пуск» закрылся, потому что вместо него открылось меню самой Windows. Если за столько секунд попросят свой, его хотели закрыть, а не открыть.</summary>
    const double OustedTime = 0.5;
    (bool IsStart, double At) _ousted = (false, double.NegativeInfinity);
    readonly IBrightnessService _brightness; // того экрана, на котором стоит панель
    double _askBrightnessAt = Clock.Now + FirstBrightnessDelay, _brightnessAskedAt = double.NegativeInfinity;

    public DockBar(DockHost host, nint monitor)
    {
        _host = host;
        _window = new(monitor);
        _painter = host.Painter.For(_window.Scale);
        var compositor = _painter.Compositor;
        var root = compositor.CreateContainerVisual();
        root.Scale = new(_window.Scale, _window.Scale, 1);
        _target = CompositionInterop.CreateWindowTarget(compositor, _window.Hwnd);
        _target.Root = root;
        var foot = new Vector2(_window.Size.X / 2, _window.Size.Y);
        _body = new(_painter, foot, 500);
        _view = new(_painter, _body, this, _window.Size.X - 2 * Side);
        _popup = new(_painter, root, _window.Size);
        root.Children.InsertAtBottom(_body.Visual);

        _window.PointerMoved += OnPointerMoved;
        _window.PointerPressed += OnPointerPressed;
        _window.PointerReleased += OnPointerReleased;
        _window.PointerLeft += OnPointerLeft;
        _window.Scrolled += OnScrolled;
        _window.Cancelled += () => Do(host.Refresh);
        _window.Typed += letter =>
        {
            _popup.Card?.Type(letter);
            host.Refresh();
        };
        _window.KeyPressed += key =>
        {
            if (_popup.Card is { } card) card.IsRepeated = _window.IsRepeated;
            if (_popup.Card?.Press(key) != true && key == Windows.Win32.UI.Input.KeyboardAndMouse.VIRTUAL_KEY.VK_ESCAPE) Close(Clock.Now);
            host.Refresh();
        };
        _window.Deactivated += OnDeactivated;
        _window.KeepsFocus = () => _popup.IsOpen;
        _window.KeyboardLost += () =>
        {
            _popup.Card?.LoseKeyboard();
            host.Refresh();
        };
        _window.TakesFocus = () => ShowsTray && _pointer is { } point && IsOverCard(point) || _window.IsUnderMenu || DockWindow.IsMouseTaken;
        _watcher.Checked += () => // окно под карточкой открыли, закрыли или двигают, а самой панели оно не касается
        {
            _isUnderStale = true;
            if (_popup.IsOpen) LookUnder();
        };
        _watcher.Changed += host.Refresh;
        _watcher.ForegroundChanged += _window.BringToTop;
        _watcher.ForegroundChanged += host.OnForegroundChanged;
        // Место панели, когда на ней несколько программ. Следить за точной шириной незачем: окно во весь экран закрывает и её середину.
        _edge = PInvoke.MonitorFromPoint(new(_window.Screen.Left + _window.Screen.Width / 2, _window.Screen.Bottom), MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONULL).IsNull ? EdgeHeight : LooseEdgeHeight;
        _watcher.Watch(monitor, _window.ToScreen(new RectangleF(foot.X - 200, foot.Y - DockLayout.Gap - DockLayout.Height, 400, DockLayout.Height)));
        SetTransparent(host.IsTransparent);
        _brightness = IsMain ? host.Island.Brightness : host.Services.BrightnessOf(monitor); // об основном остров знает и сам: его яркость меняют и клавишами
        _brightness.Changed += host.Refresh;
        _brightness.Loaded += host.Refresh;
    }

    public DockHost Host => _host;
    public nint Monitor => _window.Monitor;
    public (nint, Rectangle, float) Place => (_window.Monitor, _window.Screen, _window.Scale);
    /// <summary>Основной экран: его угол и есть начало координат.</summary>
    public bool IsMain => _window.Screen.Location == Point.Empty;
    /// <summary>
    /// Где на экране панель и стрелка, за которой лежат значки программ. В физических пикселях. По этому месту программы узнают, у какого края панель, и ставят рядом с ней свои окошки.
    /// Панель Windows начинается от угла экрана, а такой, что висит посередине, иные не знают: LG HUB открывал своё окошко в противоположном углу. Поэтому место тянется до левого и нижнего краёв экрана.
    /// </summary>
    public (Rectangle Panel, Rectangle Icons) Corners
    {
        get
        {
            var panel = _window.ToScreen(new RectangleF(Left, Top, _view.Width, DockLayout.Height));
            return (Rectangle.FromLTRB(_window.Screen.Left, panel.Top, panel.Right, _window.Screen.Bottom), _window.ToScreen(new RectangleF(Left + _view.MiddleOf(_view.More) - 13, Top, 26, DockLayout.Height)));
        }
    }

    // ---- Обновление ----

    /// <returns>Когда обновить снова.</returns>
    public double Update(double now)
    {
        bool isFlyoutHere = _host.FlyoutMonitor == Monitor, isCovered = _watcher.IsCovered || _watcher.IsFullscreen;
        _model.SetHidden(IsGameOn);
        _model.SetCovered(isCovered, now, _watcher.IsFullscreen);
        if (now >= _openAt) OpenHovered(now);
        if (now >= _askBrightnessAt)
        {
            (_askBrightnessAt, _brightnessAskedAt) = (Never, now);
            _brightness.Load();
        }
        if (now >= _answerAt)
        {
            _answerAt = Never;
            if (ShowsTray && !_window.IsUnderMenu && DockWindow.IsProgramOpen) Close(now);
        }
        if (now >= _retryAt)
        {
            _retryAt = Never;
            if (_popup.Card is SearchCard card && !_isPinned)
            {
                Pin();
                card.Start();
                if (!_isPinned && _pointer is null) _closeAt = now + CloseDelay; // Windows клавиатуру так и не отдала
            }
        }
        if (now >= _closeAt)
        {
            // Меню программы висело бы без карточки в воздухе. Windows тоже держит её открытой, пока открыто оно.
            // И пока в карточке печатают или отвечают на вопрос, курсор ей не указ.
            if (ShowsTray && (now < _waitUntil || _window.IsUnderMenu) || _popup.Card?.KeepsOpen == true) _closeAt = now + MenuStep;
            else Close(now);
        }
        _model.SetHeld(_popup.IsOpen || isFlyoutHere, now);
        var mode = _model.Update(now);
        if (mode != DockMode.Out)
        {
            Close(now);
            SetHovered(null, now);
        }
        double next = _view.Update(now, isAnimated: mode == DockMode.Out);
        _view.IsStartOpen = isFlyoutHere && _host.IsStartOpen || _popup.Card is SearchCard { IsStart: true };
        _view.IsSearchOpen = _popup.Card is SearchCard { IsStart: false };
        _body.SetOverWindow(_watcher.IsTouched || _watcher.IsFullscreen);
        _body.Show(mode, _view.Width, now);
        _body.Call(mode == DockMode.Tucked && _host.Services.Apps.Items.Any(app => app.IsCalling));
        if (_owner is not null && !_view.Has(_owner)) Close(now); // программа закрылась, и карточка висела бы над пустым местом
        Renew(now);
        next = Math.Min(next, _popup.Update(now));
        LookUnder();
        _window.Show(mode != DockMode.Hidden);
        SetHitShape(mode, isCovered);
        return Math.Min(next, Math.Min(_model.NextChange, Math.Min(Math.Min(Math.Min(_answerAt, _retryAt), _askBrightnessAt), Math.Min(_openAt, _closeAt))));
    }

    /// <summary>Над окнами стекло карточки темнее, чем над обоями, как и у самой панели. Лежит она выше неё, и под ней бывает другое.</summary>
    void LookUnder()
    {
        var place = _popup.IsOpen ? _window.ToScreen(_popup.Shape) : default;
        if (place == _under && !_isUnderStale) return;
        bool wasOpen = !_under.IsEmpty;
        (_under, _isUnderStale) = (place, false);
        if (!place.IsEmpty) _popup.SetOverWindow(WindowWatcher.IsWindowUnder(place), isAtOnce: !wasOpen);
    }

    float Left => (_window.Size.X - _view.Width) / 2;
    float Top => _window.Size.Y - DockLayout.Gap - DockLayout.Height;

    void SetHitShape(DockMode mode, bool isCovered)
    {
        float middle = _window.Size.X / 2, bottom = _window.Size.Y, reach = _view.Width / 2 + EdgeReach;
        var edge = new RectangleF(middle - reach, bottom - _edge, 2 * reach, _edge);
        if (mode == DockMode.Out)
        {
            // Просвет под панелью тоже её: к значкам курсор прилетает от самого края экрана. А полоса, которая её позвала, остаётся и теперь: она шире панели, и та иначе тут же ушла бы.
            var bar = new RectangleF(Left, Top, _view.Width, DockLayout.Height + DockLayout.Gap);
            _window.SetHitShape(bar, _popup.Place, isCovered ? edge : default);
        }
        else if (mode == DockMode.Tucked) _window.SetHitShape(edge); // от самой панели не видно ничего, но у края она ждёт курсор
        else _window.SetHitShape();
    }

    /// <summary>Открыт ли список, в котором видны заголовки окон.</summary>
    public bool ShowsWindows => _popup.Card is RowsCard;
    public bool ShowsTray => _popup.Card is TrayCard;
    /// <summary>Открыта ли карточка звука и сети или одна из её страниц.</summary>
    public bool IsQuickOpen => _popup.Card is QuickSheet;
    /// <summary>Страница звука открыта или до неё один щелчок: с карточки или из слов по правому щелчку. Строки микшера к ней должны быть готовы.</summary>
    public bool NeedsMixer => IsQuickOpen || _popup.Card is RowsCard && _view.IsQuick(_owner);
    public bool ShowsNetworks => _popup.Card is WifiCard;
    /// <summary>Список сетей открыт или вот-вот понадобится: курсор уже подходил к кнопке, которая его открывает.</summary>
    public bool NeedsNetworks => _popup.Card is WifiCard or QuickCard { IsNearNetworks: true };
    /// <summary>Открыт ли поиск новых устройств.</summary>
    public bool ShowsSearch => _popup.Card is NewGadgetCard;
    public nint Hwnd => _window.Hwnd;
    public bool ShowsVolume => _popup.Card is QuickCard { ShowsVolume: true };
    public bool ShowsBrightness => _popup.Card is QuickCard { ShowsBrightness: true };
    /// <summary>Есть что убрать в затишье.</summary>
    public bool HasLitter => _popup.HasLitter || _view.HasLitter;

    /// <summary>Уборка в затишье.</summary>
    public void CleanUp()
    {
        _view.Forget();
        if (!_popup.IsOpen) _popup.Forget();
        _watcher.Update();
    }

    public void SetTransparent(bool isTransparent)
    {
        _body.SetTransparent(isTransparent);
        _popup.SetTransparent(isTransparent);
    }

    // ---- Мышь ----

    Vector2 ToBar(Vector2 point) => point - new Vector2(Left, Top);

    /// <summary>Сменилось активное окно. Если это программа вышла вперёд по щелчку на своём значке, карточка своё дело сделала. А если на значки ещё не нажимали, окно сменила сама панель, закрывая чужое меню.</summary>
    public void OnForegroundChanged()
    {
        if (ShowsTray && _waitUntil > 0) _answerAt = Clock.Now + AnswerTime;
    }

    void OnPointerMoved(Vector2 point)
    {
        double now = Clock.Now;
        bool isNew = !_model.IsPointerOver;
        _pointer = point;
        _model.PointerEnter(now);
        if (_model.Mode == DockMode.Out)
        {
            if (_popup.IsPressed) isNew |= _popup.PointerMoved(point);
            else if (_pressed is not null)
            {
                if (_button == MouseButton.Left) _pressed.Drag(_view.ToLocal(_pressed, ToBar(point)));
            }
            else if (IsOverCard(point))
            {
                isNew |= SetHovered(null, now) | _popup.PointerMoved(point) | _closeAt != Never;
                _closeAt = Never;
            }
            else isNew |= _popup.PointerLeft() | SetHovered(_view.Find(ToBar(point)), now);
        }
        if (isNew) _host.Refresh();
    }

    bool IsOverCard(Vector2 point) => _popup.Place.Contains(point.X, point.Y);

    /// <returns>true, если под курсором теперь другое.</returns>
    bool SetHovered(Control? control, double now)
    {
        if (control == _hovered) return false;
        _hovered?.Hover(false);
        _hovered = control;
        control?.Hover(true);
        if (control != _quiet) _quiet = null;
        if (_view.IsQuick(control)) _host.PrepareQuick();
        _openAt = Never;
        if (control is not null && (control == _owner || IsQuickOpen && _view.IsQuick(control))) _closeAt = Never;
        else if (_popup.IsOpen) (_openAt, _closeAt) = control is null || _isMenu ? (Never, LeaveAt(now)) : (now, Never);
        else if (control is not null && control != _quiet) _openAt = now + HoverDelay;
        return true;
    }

    /// <summary>Когда карточке закрыться, если курсор с неё ушёл.</summary>
    double LeaveAt(double now) => _isPinned ? Never : now + (_isMenu ? MenuDelay : CloseDelay);

    void OnPointerPressed(Vector2 point, MouseButton button)
    {
        (_isInCard, _isInBar, _pressed, _button) = (false, false, null, button);
        if (_model.Mode == DockMode.Tucked) _model.Reveal(Clock.Now);
        else if (IsOverCard(point))
        {
            _isInCard = true;
            _popup.Press(point, button);
        }
        else
        {
            _isInBar = true;
            _pressed = _view.Find(ToBar(point));
            if (button == MouseButton.Left) _pressed?.Press(_view.ToLocal(_pressed, ToBar(point)));
        }
        _host.Refresh();
    }

    void OnPointerReleased(Vector2 point, MouseButton button)
    {
        double now = Clock.Now;
        _host.CloseMenus(except: this); // не раньше: вместе с активным окном Windows отняла бы у нас и мышь, посреди нажатия
        // Чужое меню закрылось ещё от нажатия, и клавиатура панели больше не нужна. Отдать её нужно раньше, чем щелчок что-то откроет: календарь потом вернул бы её тому, у кого взял.
        if (!_popup.IsOpen) _window.GiveFocusBack();
        var control = _pressed;
        bool isInBar = _isInBar && _view.Contains(ToBar(point)), isSame = isInBar && _view.Find(ToBar(point)) == control;
        if (_isInCard)
        {
            if (_popup.Card is TrayCard { Pointed: { } item } && _popup.IsPressed)
            {
                _window.ExpectMenu(_window.ToScreen(point), item.Key.Window);
                _waitUntil = now + Patience;
            }
            _popup.Release(point, button, _window.ToScreen(point));
            // Меню программы, открытое поверх карточки значков, закрыли щелчком по самой карточке: она снова ждёт, как и прежде.
            if (_popup.IsOpen && _isMenu && !_isPinned && _window.IsActive) (_isPinned, _closeAt) = (true, Never);
        }
        (_isInCard, _isInBar, _pressed) = (false, false, null);
        if (control is not null || isInBar)
        {
            _openAt = Never;
            if (button == MouseButton.Left && control is not null)
            {
                bool isSecond = ShowsTray && control == _view.More || _popup.Card is SearchCard { IsStart: var isStart } && (isStart ? _view.IsStart(control) : _view.IsSearch(control)) || IsQuickOpen && _view.IsQuick(control) || _isMenu && ShowsWindows && control == _view.RestButton && control == _owner; // щёлкнули ещё раз: карточка закрывается
                if (!DockWindow.IsTyping || !_view.IsLanguage(control)) Close(now); // раскладку меняют как раз ради пароля, который набирают
                _quiet = control;
                control.Release(isSecond ? null : _view.ToLocal(control, ToBar(point)));
            }
            else if (button == MouseButton.Left && _isMenu) Close(now); // щёлкнули мимо всего
            else if (isSame && button == MouseButton.Right)
            {
                OpenMenu(control, now);
                Pin();
            }
            else if (isSame && button == MouseButton.Middle && control is DockIcon { App: { } app } icon)
            {
                icon.Jump();
                _host.Services.Apps.OpenNew(app);
            }
        }
        _host.Refresh();
    }

    void OnPointerLeft()
    {
        double now = Clock.Now;
        _pointer = null;
        _pressed?.Release(null);
        (_isInCard, _isInBar, _pressed) = (false, false, null);
        _popup.PointerLeft();
        SetHovered(null, now);
        _model.PointerLeave(now);
        if (_popup.IsOpen) _closeAt = LeaveAt(now);
        else _window.GiveFocusBack(); // нажатие могло сорваться
        _host.Refresh();
    }

    void OnScrolled(int steps)
    {
        // Колесо над панелью меняет общую громкость, как у Windows над значком звука. Уровень покажет остров, а если открыта карточка звука, то она.
        if (_pointer is not { } point) return;
        if (IsOverCard(point) && _popup.Scroll(point, steps)) _host.Refresh();
        else if ((IsQuickOpen && IsOverCard(point) || _view.Find(ToBar(point)) is { } control && _view.IsOnSide(control))) _host.ChangeVolume(-steps);
    }

    // ---- Перенос значков ----

    float IDockCarrier.Edge => Left;

    /// <summary>Значок понесли: подсказка или список над ним только мешали бы.</summary>
    void IDockCarrier.Lift(DockIcon icon)
    {
        Close(Clock.Now);
        _view.Lift(icon);
        _host.Refresh();
    }

    void IDockCarrier.Carry(DockIcon icon, float left)
    {
        if (_view.Carry(icon, left)) _host.Refresh();
    }

    void IDockCarrier.Drop(DockIcon icon, bool isKept)
    {
        if (_view.Drop(icon) is >= 0 and var place && isKept) _host.Services.Apps.Move(icon.App!, place);
        _host.Refresh(); // и тот, который остался на своём месте, должен на него лечь
    }

    // ---- Карточки ----

    void Close(double now)
    {
        if (_popup.IsOpen)
        {
            _window.ForgetMenu();
            _window.GiveFocusBack();
            _waitUntil = 0;
        }
        (_owner, _isMenu, _isPinned, _openAt, _closeAt, _answerAt) = (null, false, false, Never, Never, Never);
        _popup.Close(now);
    }

    /// <summary>
    /// Меню открыли щелчком, и, как любое другое, оно ждёт: пока в нём не выберут, не щёлкнут мимо или не нажмут Escape. О щелчке мимо панель узнаёт потому, что активной она быть перестаёт.
    /// </summary>
    void Pin() => _isPinned = _popup.IsOpen && _isMenu && _window.Activate(_model.IsCalled);

    /// <summary>
    /// Активным стало другое окно. Обычно это щелчок мимо, и меню закрывается сразу. Но если курсор на нём, окно сменилось само, или это программа открыла меню своего значка: тогда ждут, пока курсор уйдёт.
    /// Над игрой его не дождаться: вернувшись вперёд, она держит курсор посередине экрана, как раз под «Пуском».
    /// </summary>
    void OnDeactivated()
    {
        if (!_isPinned) return;
        _isPinned = false;
        if (_popup.Card is SearchCard card && WindowsMenus.IsMenu(PInvoke.GetForegroundWindow())) _ousted = (card.IsStart, Clock.Now);
        if (_model.IsCalled && !ShowsTray) _model.Dismiss();
        if (_pointer is not { } point || !IsOverCard(point)) _closeAt = Clock.Now;
        _host.Refresh();
    }

    /// <summary>Щёлкнули по острову или по панели другого экрана: активным от этого ничего не становится, а меню пора закрыть и здесь.</summary>
    public void CloseMenu()
    {
        if (_isMenu && _popup.IsOpen) Close(Clock.Now);
    }

    /// <param name="isAnswer">Карточку открыли щелчком по той, что стоит здесь сейчас.</param>
    void Show(DockCard card, Control? owner, bool isMenu, double now, bool isAnswer = false)
    {
        // Карточку могли и пересобрать, а курсор с неё уже ушёл: закроется она в свой срок.
        double closeAt = _popup.IsOpen && owner == _owner ? _closeAt : Never;
        if (_pointer is null && !(_isPinned && isMenu)) closeAt = Math.Min(closeAt, now + CloseDelay);
        (_owner, _isMenu, _openAt, _closeAt) = (owner, isMenu, Never, closeAt);
        if (card is QuickSheet or SearchCard) card.Update(now); // высота страницы известна, только когда она составлена, а поиск иначе показался бы пустым
        float middle = owner is null ? ToBar(_pointer ?? new(_window.Size.X / 2, 0)).X : _view.MiddleOf(owner);
        if (card is QuickSheet) middle = MathF.Min(middle, _view.Width - card.Size.X / 2); // она широкая и свисала бы за край панели
        if (card is SearchCard) middle = _view.Width / 2; // а поиск шире всех, и ему место посередине
        _popup.Show(card, Left + middle, isAnswer, now);
    }

    /// <summary>Над программой с несколькими окнами встаёт их список, над остальным — название.</summary>
    void OpenHovered(double now)
    {
        _openAt = Never;
        if (_hovered is not { } control || control == _quiet) return;
        if (control is DockIcon { App: { Windows.Count: > 1 } app }) Show(ListOf(app), control, isMenu: false, now);
        else if (control.Hint.Length > 0) Show(new NameCard(_painter, control.Hint), control, isMenu: false, now);
        else if (_popup.IsOpen) Close(now);
    }

    /// <summary>Щёлкнули по значку программы.</summary>
    public void Open(DockIcon icon)
    {
        if (!icon.App!.IsRunning) icon.Jump();
        _host.Services.Apps.Open(icon.App);
    }

    public void OpenTray()
    {
        (_host.Services.Tray as TrayHost)?.Sweep();
        Show(new TrayCard(_painter, _host.Services.Tray), _view.More, isMenu: true, Clock.Now);
        Pin();
        Log.Write("панель", $"карточка значков: {_host.Services.Tray.Items.Count}");
    }

    public void PrepareStart() => _host.Services.Start.Prepare(StartPage.RowSide(_painter), StartPage.TileSide(_painter));

    /// <summary>На этом экране идёт игра.</summary>
    /// <summary>На этом экране идёт игра.</summary>
    bool IsGameOn => _watcher.IsFullscreen && Games.IsGame(_watcher.Fullscreen);

    /// <summary>Открыт ли «Пуск» (true) или поиск (false); null, если ни то ни другое или если человек уже занят другим окном.</summary>
    public bool? Opened => _window.IsActive && _popup.Card is SearchCard card ? card.IsStart : null;

    /// <summary>Берёт клавиатуру: сейчас здесь откроют «Пуск» или поиск.</summary>
    public void TakeFocus()
    {
        _window.Show(true);
        _window.Activate(isCalled: true);
    }

    /// <summary>Просят клавишей: открытое ею же и закрывается, а другую карточку «Пуск» или поиск сменяет.</summary>
    public void Toggle(bool isStart)
    {
        bool isSame = _popup.Card is SearchCard card && card.IsStart == isStart || _ousted.IsStart == isStart && Clock.Now - _ousted.At < OustedTime;
        _ousted.At = double.NegativeInfinity;
        Close(Clock.Now);
        if (!isSame)
        {
            _model.SetHidden(IsGameOn); // панель могли собрать только что, и об игре она ещё не слышала
            _model.Call(Clock.Now);
            _window.Show(true); // в игре её на экране не было
            _window.Activate(_model.IsCalled); // раньше, чем карточка собрана: печатать начинают сразу, и первые буквы достались бы прежней программе
            OpenSearch(isStart);
        }
        _host.Refresh();
    }

    public void OpenSearch() => OpenSearch(isStart: false);
    public void OpenStart() => OpenSearch(isStart: true);

    void OpenSearch(bool isStart)
    {
        var card = new SearchCard(_painter, _host, _popup.Room, Do, Keyboard, isStart);
        Show(card, isStart ? _view.Start : _view.Search, isMenu: true, Clock.Now);
        Pin();
        _closeAt = Never; // позвали клавишей, и курсора здесь может не быть вовсе
        card.Start();
        if (!_isPinned) _retryAt = Clock.Now + RetryDelay;
        Log.Write("панель", $"{(isStart ? "пуск" : "поиск")}");
    }

    /// <summary>Wi-Fi, Bluetooth, яркость и громкость.</summary>
    /// <param name="owner">По какому из значков щёлкнули.</param>
    public void OpenQuick(Control owner)
    {
        _host.PrepareQuick();
        _host.OnQuickOpened();
        Show(CreateQuick(), owner, isMenu: true, Clock.Now);
        Pin();
    }

    /// <param name="isEditing">Её правят: из каталога возвращаются к правке.</param>
    QuickCard CreateQuick(bool isEditing = false)
    {
        // Прежний ответ монитора на карточке уже есть, а если он давний, его уточнят. Приходят к ней и со страницы звука, минуя щелчок по значку.
        if (Clock.Now - _brightnessAskedAt > (_brightness.Level is null ? SilenceTime : BrightnessFreshTime)) _askBrightnessAt = Math.Min(_askBrightnessAt, Clock.Now + BrightnessDelay);
        return new(_painter, _host, _brightness, _popup.Room, Do, new(Wifi: () => ShowInstead(new WifiCard(_painter, _host, Room, Back, Do, Keyboard)), Bluetooth: ShowBluetooth, Sound: () => ShowInstead(CreateSound()), Catalog: ShowCatalog), isEditing);
    }

    void ShowCatalog() => ShowInstead(new QuickCatalogCard(_painter, _host, _brightness, _popup.Room, () => ShowInstead(CreateQuick(isEditing: true))));
    SoundCard CreateSound() => new(_painter, _host, Room, Back);
    void ShowBluetooth() => ShowInstead(new BluetoothCard(_painter, _host, Room, Back, add: () => ShowInstead(new NewGadgetCard(_painter, _host, Room, ShowBluetooth, Keyboard))));
    void Back() => ShowInstead(CreateQuick());

    /// <summary>Выше этого страница быть не может: дальше список листает колесо.</summary>
    float Room => MathF.Min(DockPopup.MaxHeight, _popup.Room);

    /// <summary>Берёт клавиатуру для карточки или возвращает её.</summary>
    /// <returns>У карточки ли она теперь.</returns>
    bool Keyboard(bool isTaken)
    {
        if (isTaken) return _window.TakeKeyboard();
        if (_isPinned) _window.StopTyping();
        else _window.GiveFocusBack();
        return false;
    }

    /// <summary>Страница звука сразу, минуя карточку.</summary>
    void OpenSound()
    {
        _host.PrepareQuick();
        _host.OnQuickOpened();
        ShowInstead(CreateSound());
    }

    /// <summary>Ставит карточку на место той, по которой щёлкнули.</summary>
    void ShowInstead(DockCard card) => Show(card, _owner, isMenu: true, Clock.Now, isAnswer: true);

    /// <summary>Программы, которым на панели не хватило места.</summary>
    public void OpenRest()
    {
        Show(new RowsCard(_painter, [.. _view.Rest.Select(app => new CardRow(app.Info.Name, () => Do(() => _host.Services.Apps.Open(app)), IsQuiet: !app.IsRunning))]), _view.RestButton, isMenu: true, Clock.Now);
        Pin();
    }

    /// <summary>Окна стоят в том порядке, в котором их открыли: переставляй их каждый щелчок, нужное пришлось бы искать заново.</summary>
    static IEnumerable<AppWindow> WindowsOf(DockApp app) => app.Windows.OrderBy(window => window.Number);
    static string NameOf(DockApp app, AppWindow window) => window.Title.Length > 0 ? window.Title : app.Info.Name;
    IReadOnlyList<CardRow> RowsOf(DockApp app) => [.. WindowsOf(app).Select(window => new CardRow(NameOf(app, window), () => Do(() => _host.Services.Apps.Activate(window.Handle)), () => _host.Services.Apps.Close(window.Handle)))];
    RowsCard ListOf(DockApp app) => new(_painter, RowsOf(app)) { Windows = [.. WindowsOf(app).Select(window => window.Handle)] };

    /// <summary>Карточка своё дело сделала.</summary>
    void Do(Action action)
    {
        Close(Clock.Now);
        action();
    }

    /// <summary>Пока карточка открыта, окно могли закрыть, его заголовок смениться, а громкость покрутить колесом. Нажатое из-под пальца не убирают: до отпускания всё остаётся как было.</summary>
    void Renew(double now)
    {
        if (_popup.IsPressed) return;
        if (_popup.Card is NameCard name && _owner is { } its && its.Hint != name.Name && !name.Rename(its.Hint)) Show(new NameCard(_painter, its.Hint), its, isMenu: false, now);
        else if (_popup.Card is TrayCard { IsStale: true }) Show(new TrayCard(_painter, _host.Services.Tray), _view.More, isMenu: true, now);
        else if (_popup.Card is RowsCard card && _owner is DockIcon { App: { } app })
        {
            if (card.Windows.SequenceEqual(WindowsOf(app).Select(window => window.Handle))) card.Rename([.. WindowsOf(app).Select(window => NameOf(app, window))]);
            else if (_isMenu) OpenMenu(_owner, now);
            else if (app.IsRunning) Show(ListOf(app), _owner, isMenu: false, now);
            else Close(now);
        }
    }

    void OpenMenu(Control? control, double now)
    {
        var actions = _host.Services.Actions;
        if (_view.IsStart(control))
        {
            Close(now);
            actions.OpenStartMenu();
        }
        else if (control is DockIcon { App: { } app }) OpenAppMenu(control, app, [], now);
        else if (_view.SettingsOf(control) is var (page, name))
        {
            List<CardRow> rows = [new(name, () => Do(() => actions.OpenWindowsSettings(page)))];
            if (page == "sound") rows.InsertRange(0,
            [
                new(_host.Island.Volume.IsMuted ? L("Включить звук", "Unmute") : L("Выключить звук", "Mute"), () => Do(_host.Island.Volume.ToggleMute)),
                new(L("Громкость программ", "App volume"), OpenSound),
            ]);
            Show(new RowsCard(_painter, rows), control, isMenu: true, now);
        }
        else
            Show(new RowsCard(_painter,
            [
                new(L("Диспетчер задач", "Task Manager"), () => Do(actions.OpenTaskManager)),
                new(L("Показать рабочий стол", "Show the desktop"), () => Do(actions.ShowDesktop)),
                new(L("Настройки панели", "Taskbar settings"), () => Do(_host.OpenSettings)),
                new(L("Вернуть панель Windows", "Bring back the Windows taskbar"), () => Do(_host.TurnOff)),
            ]), null, isMenu: true, now);
    }

    /// <param name="tasks">То, что программа предлагает сама. Узнаётся это не сразу, и карточка подрастает, когда ответ придёт.</param>
    async void OpenAppMenu(Control icon, DockApp app, IReadOnlyList<AppTask> tasks, double now)
    {
        var apps = _host.Services.Apps;
        List<CardRow> words = [new(app.IsRunning ? L("Новое окно", "New window") : L("Открыть", "Open"), () => Do(() => apps.OpenNew(app))), new(app.IsPinned ? L("Открепить", "Unpin") : L("Закрепить", "Pin"), () => Do(() => apps.Pin(app, !app.IsPinned)))];
        if (app.IsRunning) words.Add(new(app.Windows.Count > 1 ? L("Закрыть все", "Close all") : L("Закрыть", "Close"), () => Do(() => { foreach (var window in app.Windows) apps.Close(window.Handle); })));
        CardRow[] rows = [.. app.IsRunning ? RowsOf(app) : [new(app.Info.Name, () => Do(() => apps.Open(app)))], .. tasks.Select(task => new CardRow(task.Title, () => Do(() => apps.Run(task)), IsQuiet: true))];
        if (app.IsRunning) rows = [.. rows.Take(RowsCard.MaxRows - 1), new(L("Завершить задачу", "End task"), () => Do(() => apps.End(app)), IsQuiet: true)]; // сколько бы ни было окон, место ей есть: зависшее иначе не закрыть
        Show(new RowsCard(_painter, rows, words) { Windows = [.. WindowsOf(app).Select(window => window.Handle)] }, icon, isMenu: true, now);
        if (tasks.Count > 0) return;
        var card = _popup.Card;
        var found = await apps.TasksOf(app);
        if (found.Count == 0 || _popup.Card != card) return; // карточку уже закрыли или сменили другой
        OpenAppMenu(icon, app, found, Clock.Now);
        _host.Refresh();
    }

    public void Dispose()
    {
        Close(Clock.Now); // карточка может держать помощника или искать устройства, а клавиатуру пора вернуть
        _brightness.Changed -= _host.Refresh;
        _brightness.Loaded -= _host.Refresh;
        if (_brightness != _host.Island.Brightness) (_brightness as IDisposable)?.Dispose();
        _watcher.Dispose();
        _window.Close();
        _target.Dispose();
        _window.Dispose();
    }
}
