using System.Numerics;
using Island.Core;
using Island.Core.Calendars;
using Island.Core.Files;
using Island.Core.Keys;
using Island.Core.Phrases;
using Island.Dock;
using Island.Interop;
using Island.Rendering;
using Island.Services;
using Island.Settings;
using Island.Shell;
using Island.Views;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Island;

/// <summary>Связывает службы, логику и экран. Любое событие сводится к одному: пересчитать режим и обновить содержимое.</summary>
sealed class App : IDisposable
{
    /// <summary>Больше шагов в секунду визуализатору не нужно: звук приходит сотней порций, а 360 шагов заняли бы у DWM пятую часть ядра.</summary>
    const double MaxBarsRate = 120;
    /// <summary>Столько секунд курсор должен пробыть над островом, чтобы панель стоило собрать заранее.</summary>
    const double PrepareDelay = 0.06;
    /// <summary>Столько секунд без событий считаются затишьем, в котором можно убрать мусор.</summary>
    const double CalmDelay = 2;
    /// <summary>Как часто убирать, если затишья нет: играет музыка, идёт отсчёт, раскрыта панель.</summary>
    const double BusyCleanup = 300;
    /// <summary>Столько секунд свёрнутый остров помнит свою карточку: курсор мог соскользнуть случайно.</summary>
    const double CardMemory = 10;
    /// <summary>Если столько секунд после напоминания к компьютеру никто не прикасался, его никто и не видел.</summary>
    const double Absence = 30;
    /// <summary>А если не прикасались уже столько секунд до него, за компьютером, скорее всего, пусто.</summary>
    const double Emptiness = 120;
    /// <summary>Раскрытую карточку, к которой столько секунд не прикасались, напоминание закрывает. Недописанная фраза её дождётся.</summary>
    const double Abandoned = 15;
    /// <summary>На столько меняют громкость и яркость одним нажатием; у громкости шаг такой же, как у самой Windows.</summary>
    const float VolumeStep = 0.02f, BrightnessStep = 0.05f;
    /// <summary>Рука дрожит: ближе этого нажатие на стопку файлов остаётся щелчком.</summary>
    const float DragDistance = 5;
    /// <summary>Рука на мыши дрожит: ближе этого курсор стоит на месте.</summary>
    const float Tremble = 3;
    /// <summary>Столько секунд остров не прячется за край после того, как на него положили файлы: видно, куда они легли.</summary>
    const double KeptTime = 2.5;
    /// <summary>Столько секунд остров обходится без своих клавиш, пока в настройках выбирают новые. Если окно настроек за это время пропало, он берёт их обратно сам.</summary>
    const double KeysAbsence = 60;
    /// <summary>Столько секунд уведомление точно видно, если за ним уже ждёт другой человек, и столько — если их собралось много. На раскрытой карточке это одна строка, и её читают дольше.</summary>
    const double SayTime = 2, CrowdTime = 1.2, SayLineTime = 4;
    const int Crowd = 3;
    /// <summary>И последнее слово человека видно не меньше этого, даже если пришло оно перед самой сменой.</summary>
    const double WordTime = 1;
    /// <summary>Мессенджеры убирают свои уведомления через секунду-другую, даже если их никто не видел. О пришедшем так недавно остров всё равно скажет.</summary>
    const double WithdrawnTime = 10;
    /// <summary>Столько секунд программа может открывать звонок, по которому щёлкнули. Если он висит и после, на него так и не ответили, и остров покажет его снова.</summary>
    const double AnswerTime = 6;
    /// <summary>За столько секунд становится ясно, обычное это уведомление или ждёт ответа.</summary>
    const double AwaitTime = 9;
    /// <summary>Слушатель и окошко Windows сообщают об одном и том же уведомлении не дальше стольких секунд друг от друга.</summary>
    const double SameToast = 3;
    /// <summary>То же уведомление, которое Windows вывела снова через столько секунд, стоит сказать ещё раз.</summary>
    const double ToldTime = 60;
    /// <summary>Если слушатель и опаздывает, то не больше.</summary>
    const double Lateness = 20;
    /// <summary>За столько секунд становится известно, чьё окошко вышло на экран: сигнал о нём мог и опоздать.</summary>
    const double OwnerTime = 0.3;
    /// <summary>Столько секунд только что пришедшее уведомление ждёт свой значок: обычно он находится втрое быстрее, а сменяться на глазах ему незачем.</summary>
    const double IconTime = 0.5;
    /// <summary>Больше этого в очереди не ждёт: остальные найдутся в истории.</summary>
    const int MaxWaiting = 6;
    /// <summary>Сколько уже сказанных помнить: длиннее очередь окошек у Windows не бывает.</summary>
    const int MaxTold = 40;
    /// <summary>Под курсором уведомление остаётся, но если мышь столько секунд никто не трогал, его уже не читают: она просто лежит.</summary>
    const double ReadingTime = 30;
    /// <summary>Остров обновился, пока никого не было: через столько секунд проверить ещё раз, не вернулся ли кто.</summary>
    const double NewsDelay = 20;
    /// <summary>Столько секунд после запуска остров висит сам по себе, прежде чем начать с подсказок.</summary>
    const double GreetDelay = 1.2;
    /// <summary>Проводник падает в первые столько секунд после входа — скорее всего, поторопился остров.</summary>
    const double EarlyTrouble = 180;
    /// <summary>Через столько секунд яркость монитора спрашивают заново: её могли поменять кнопками на нём самом, а он об этом не сообщает.</summary>
    const double BrightnessMemory = 60;
    const double Never = double.PositiveInfinity;

    readonly MessageLoop _loop;
    readonly IslandServices _services;
    readonly AppSettings _settings = new();
    readonly bool _isDemo;

    readonly IslandModel _model = new();
    readonly Countdown _timer = new();
    readonly TextEditor _phrase = new();
    readonly Reminders _reminders;
    readonly MessageLoop.Alarm _refresh, _prepare, _spectrum, _cleanup, _presence, _retake, _hideAgain, _idle, _greet;

    readonly IslandWindow _window;
    readonly FileDropTarget _drop;
    readonly DragWatcher _drags;
    readonly ToastWindow _toasts;
    readonly Updater? _updater;
    readonly TrayIcon _tray;
    readonly Hotkeys _keys;
    readonly ScreenStrip _strip;
    readonly WindowWatcher _windows;
    /// <summary>Своя панель задач; null, пока на экране панель Windows.</summary>
    DockHost? _dock;
    readonly SystemTaskbar? _taskbar;

    readonly Painter _painter;
    readonly ContainerVisual _root;
    readonly DesktopWindowTarget _target; // без этой ссылки сборщик мусора уберёт обёртку и остров исчезнет с экрана
    readonly Dictionary<IslandMode, View> _views = [];
    readonly float[] _levels = new float[Equalizer.Bars];
    Stage _stage;
    object? _retired; // прежняя картинка до ближайшей уборки, см. CreateStage
    PowerStatus? _power;
    Peek _peek = new(PeekKind.Notification, "", "");
    AppNotification? _shown; // уведомление, которое сейчас видно
    int? _shownLine; // на какой строке карточки; null — на самой капсуле
    readonly List<(AppNotification Item, double At)> _waiting = []; // а эти ждут своей очереди; At — когда пришли
    readonly List<(AppNotification Item, double At, bool IsQuiet)> _undecided = []; // пришли, но покажет ли их сама Windows, ещё не ясно
    readonly HashSet<string> _outspoken = []; // окошки у них будто бы выключены, а Windows их показывает
    readonly List<(AppNotification Item, double At)> _told = []; // о чём остров сказал или вот-вот скажет; только последние
    AppNotification? _awaited; // ждёт ответа: звонок, будильник
    bool _isOverdue; // окошко Windows не уходит, а что в нём, ещё не известно
    bool _hasCheckedTask; // задание планировщика при этом запуске уже проверено
    readonly HashSet<uint> _silenced = []; // от этих звонков остров спрятали, и сам он с ними больше не выйдет
    double _saidAt = double.NegativeInfinity, _chatAt = double.NegativeInfinity; // когда его показали; с каких пор видно этого человека
    bool _showsNotifications;
    CardKind _lastCard;
    Vector2? _filesPressedAt; // нажали на стопку файлов: сейчас её либо потянут, либо отпустят
    Vector2 _pointer; // где мышь, в координатах окна
    Vector2? _stillAt; // карточка с файлами раскрылась под курсором, который стоял на их стопке, и мышь с тех пор не сдвинули
    CardKind? _aimed; // курсор пришёл на ту часть острова, где лежат файлы или идёт отсчёт: раскроются они; null — на остальном
    double _panelClosedAt = double.NegativeInfinity, _slippedAt = double.NegativeInfinity, _barsStep, _barsDue;
    bool _isCalled; // раскрытую карточку открыли клавишей, а не мышью
    bool _isAimedCard; // её открыло своё место на острове, и на остальном она вспоминаться не должна
    bool _isHiddenByUser, _isListening, _isDropping;
    bool _isGreeting; // остров ещё не рассказал о себе, а показаться ему пока негде
    bool _isAwaited, _isNearDrag, _isForeignDrag; // что-то тащат и остров вышел навстречу; файлы уже рядом с ним; ждать больше нечего: это не файлы или их уже положили
    double _keptUntil = double.NegativeInfinity; // положенные файлы ещё немного видно
    bool _isUrgent; // остров вышел поверх полноэкранной программы: напоминает, показывает громкость или его позвали клавишей
    /// <summary>Напоминания, которые могли прозвучать в пустой комнате или под экраном входа. Видели их, только если к компьютеру прикоснулись не позже Until.</summary>
    readonly List<(CalendarEvent Event, double At, double Until)> _said = [];
    readonly List<CalendarEvent> _repeated = [];
    Placement _placement;

    public App(MessageLoop loop, IslandServices services, bool isDemo)
    {
        (_loop, _services, _isDemo) = (loop, services, isDemo);
        _refresh = loop.CreateAlarm(Refresh);
        _prepare = loop.CreateAlarm(PreparePanel);
        _spectrum = loop.CreateAlarm(UpdateSpectrum);
        _cleanup = loop.CreateAlarm(_ => CleanUp());
        _presence = loop.CreateAlarm(CheckPresence);
        _retake = loop.CreateAlarm(_ => TakeKeys());
        _hideAgain = loop.CreateAlarm(HideAgain);
        _idle = loop.CreateAlarm(CloseIdleCard);
        _greet = loop.CreateAlarm(Greet);

        // О своих событиях остров напоминает и после перезапуска: компьютер могли включить уже после их начала.
        var time = WindowsLook.Now;
        _reminders = new(!isDemo && _settings.RemindedAt is { } mark && mark < time ? mark : time);

        _window = new(Stage.WindowSize);
        var compositor = new Compositor();
        _painter = new(compositor, _window.Scale);
        _root = compositor.CreateContainerVisual();
        _target = CompositionInterop.CreateWindowTarget(compositor, _window.Hwnd);
        _target.Root = _root;
        _stage = CreateStage();

        _window.PointerMoved += point =>
        {
            if (_isDropping) OnFilesLeft(); // пока тащат файлы, обычных движений мыши нет: значит, программа, из которой их тащили, пропала
            OnPointerMoved(point);
        };
        _window.PointerPressed += OnPointerPressed;
        _window.PointerReleased += OnPointerReleased;
        _window.PointerLeft += OnPointerLeft;
        _window.Scrolled += OnScrolled;
        _window.RightClicked += OnRightClicked;
        _window.HotkeyPressed += id => Run(Hotkeys.ActionOf(id));
        _window.Typed += letter =>
        {
            Panel?.Type(letter);
            Refresh();
        };
        _window.KeyPressed += key =>
        {
            if (Panel?.Press(key) != true && key == VIRTUAL_KEY.VK_ESCAPE) CloseCard();
            Refresh();
        };
        _window.KeyboardLost += () =>
        {
            _model.Close(); // щёлкнули в другое окно; недописанное событие дождётся
            Refresh();
        };
        _window.Moved += OnWindowMoved;
        _window.CloseRequested += loop.Quit;
        _window.SettingsChanged += OnSettingsChanged;
        _window.WorkAreaChanged += () => _cleanup.Due = Clock.Now + CalmDelay; // уборка заодно проверит полосу

        (_drags, _drop) = (new(), new(_window.InputHwnd));
        _drop.Moved += OnFilesMoved;
        _drop.Left += OnFilesLeft;
        _drop.Dropped += OnFilesDropped;
        _drop.Refused += () =>
        {
            _isForeignDrag = _drags.IsDragging; // остров только мешал бы бросить это туда, куда несли
            UpdateDrag(isNear: false);
        };
        _drags.Moved += OnDragMoved;
        _drags.Ended += () =>
        {
            _isForeignDrag = false;
            UpdateDrag(isNear: false);
        };

        _keys = new(_window.InputHwnd);
        _tray = new(loop, CreateMenu);
        _tray.Clicked += () => services.Actions.OpenSettings();
        _tray.Signaled += OnSignal;
        _strip = new(_window.Hwnd);
        _tray.ExplorerRestarted += () =>
        {
            _taskbar?.OnExplorerRestarted();
            _strip.Restore();
            HideLevelWindow();
        };

        _toasts = new(loop);
        if (!isDemo)
        {
            _taskbar = new(loop);
            _taskbar.ExplorerKeepsFalling += OnExplorerFalling;
        }
        _windows = new();
        _windows.Changed += Refresh;
        _windows.ForegroundChanged += _window.BringToTop;
        _windows.ForegroundChanged += () => _taskbar?.Check();

        _power = services.Power.Status;
        services.Media.Changed += Refresh;
        services.Microphone.Changed += Refresh;
        services.Devices.Changed += OnSoundDeviceChanged;
        services.Volume.Changed += () =>
        {
            ShowLevel(IslandMode.Volume);
            Refresh();
        };
        services.PlayerVolume.Answered += OnPlayerVolumeAnswered;
        services.Brightness.Loaded += OnBrightnessLoaded;
        services.Brightness.Changed += () =>
        {
            ShowLevel(IslandMode.Brightness);
            Refresh();
        };
        services.Power.Changed += OnPowerChanged;
        services.Power.ScreenTurnedOff += () =>
        {
            _model.Close(); // за погасшим экраном DWM пружин не считает, и раскрытая карточка копила бы их в памяти
            Refresh();
        };
        services.Calendar.Changed += () =>
        {
            Remember(); // только что записанное на уже прошедшее время напоминания не просит
            Refresh();
        };
        services.Holidays.Changed += Refresh;
        services.Shelf.Changed += () =>
        {
            (Panel?.Card as FilesCard)?.Settle();
            Refresh();
        };
        services.Jobs.Changed += OnJobChanged;
        services.Notifications.Changed += OnNotificationsChanged;
        services.Notifications.Arrived += OnNotificationArrived;
        _toasts.Appeared += OnToastAppeared;
        _toasts.Unexplained += ReadToasts;
        _toasts.Awaiting += OnToastAwaiting;
        _toasts.Gone += OnToastGone;
        _window.SessionEnding += services.Notifications.Flush;
        _window.SessionEnding += () => _dock?.Services.Remember();
        if (!isDemo) _window.SessionEnding += SystemTaskbar.Restore; // автоскрытие Windows запоминает, и после входа панель пряталась бы и без острова

        (EventPhrase.IsMonthFirst, EventPhrase.IsTwelveHour) = (WindowsLook.IsMonthFirst, WindowsLook.IsTwelveHour);
        ApplySettings();
        if (isDemo) return;
        if (!_settings.HasSeenTips || _settings.Version != Setup.Installer.Version) _greet.Due = Clock.Now + GreetDelay;
        _updater = new(loop, _settings, IsCalm);
        Task.Run(Setup.Updates.Forget);
    }

    /// <summary>Сюда приводит любое событие. Будильник зовёт сразу второй вариант: ход времени затишья не нарушает.</summary>
    void Refresh()
    {
        Refresh(Clock.Now);
        _cleanup.Due = Clock.Now + CalmDelay;
    }

    void Refresh(double now)
    {
        // Окошек Windows нет нигде, пока уведомления может прочесть остров. Поверх игры или фильма он для этого выходит сам, если Windows решила, что это важно; выходит и спрятанный.
        _toasts.IsHiding = !_isDemo && _showsNotifications && _services.Notifications.Access == NotificationAccess.Granted;
        if (_awaited is not null && !_toasts.IsOnScreen) StopAwaiting();
        if (_timer.TryFinish(now)) OnTimeUp(now);
        var media = _services.Media.Current;
        _model.SetMedia(media is not null, media is { IsPlaying: true }, now);
        _model.SetTimer(_timer.IsActive);
        _model.SetJob(_services.Jobs.Current is { State: FileJobState.Running });
        bool isHidden = _isHiddenByUser || (_windows.IsFullscreen && _settings.HideInFullscreen);
        _model.SetHidden(isHidden && !_isUrgent);
        _model.SetCovered(_windows.IsCovered);

        var before = _model.Mode;
        _model.HoldsPeek = CanHoldPeek(now);
        // Срок вышел, но своё окошко Windows ещё держит. Вдруг в нём звонок: тогда уведомление останется, и пропадать ему на пару секунд незачем.
        if (_awaited is null && IsOnCapsule && now >= _saidAt + IslandModel.PeekDuration && now < _saidAt + AwaitTime && _toasts.IsOnScreen) _model.ExtendPeek(_saidAt + AwaitTime);
        _model.Update(now);
        double nextDecision = Decide(now);
        bool hasMore = _waiting.Count > 0 && _model.Mode is not (IslandMode.TimerDone or IslandMode.Drop); // пришло, пока он был поверх фильма: окошка Windows уже нет
        if (_isUrgent && !hasMore && _model.Mode is not (IslandMode.Peek or IslandMode.Panel or IslandMode.Volume or IslandMode.Brightness or IslandMode.TimerDone))
        {
            _isUrgent = false;
            _model.SetHidden(isHidden);
            _model.Update(now);
        }
        if (before == IslandMode.TimerDone && _model.Mode != before) AlarmSound.Stop(); // раньше напоминания: оно ждало конца сигнала, и его собственный звук обрывать нельзя
        double nextReminder = Math.Min(Math.Min(Remind(now), Announce(now, before)), nextDecision);
        var mode = _model.Mode;
        double next = Math.Min(Math.Min(_model.NextChange, nextReminder), _timer.FinishAt);

        if (mode != IslandMode.Hidden && !_window.IsVisible) _stage.Appear();
        _window.Show(mode != IslandMode.Hidden);

        // Спрятанный остров тем временем сворачивается, чтобы не вернуться со старым содержимым.
        var view = ViewFor(mode == IslandMode.Hidden ? IslandMode.Rest : mode);
        if (before != mode)
        {
            Log.Write("остров", $"{before} → {mode}");
            if (before == IslandMode.Panel)
            {
                Panel!.Close();
                _window.ReturnKeyboard();
                (_lastCard, _panelClosedAt, _slippedAt) = (Panel.Current, now, _isCalled ? double.NegativeInfinity : now);
                _isCalled = false;
            }
            if (view is PanelView opened)
            {
                if (_views.GetValueOrDefault(before) is not QuietView) _aimed = null; // целились ещё в стопку, но на её место успело выйти сообщение
                var card = _called ?? CardFor(before, now);
                _isAimedCard = _called is null && _aimed is not null; // после выбора: он смотрит ещё на прежнюю
                _stillAt = card == CardKind.Files && _aimed == CardKind.Files && !_windows.IsCovered ? _pointer : null;
                opened.Open(card, now);
                if (before == IslandMode.Peek && _peek.Kind == PeekKind.Reminder && opened.Card is CalendarCard calendar) // карточка могла запомнить совсем другой день
                {
                    if (_peek.Day is { } day) calendar.Choose(day, isAnimated: false);
                    else calendar.Reset(isAnimated: false);
                }
            }
            (view as TimerDoneView)?.Ring();
        }
        _called = null;
        if (_isGreeting && mode != IslandMode.Hidden) (_isGreeting, _greet.Due) = (false, now + GreetDelay);
        view.Equalizer?.SetLevels(_levels); // с прошлого показа там остались старые полосы
        if (view is MediaView music) (music.IsTucked, music.IsPointerOver) = (_model.IsTucked, _model.IsPointerOver);
        double viewNext = view.Update(now);
        if (mode != IslandMode.Hidden && !_model.IsTucked) next = Math.Min(next, viewNext); // часам, которых не видно, незачем просыпаться каждую минуту
        bool isMoving = _stage.Show(view, _model.IsPointerOver, now);
        if (view is QuietView quiet)
        {
            Aim(_model.IsPointerOver ? AimAt(_pointer) : null); // сменилось название или кончился отсчёт, и под неподвижным курсором теперь другое
            quiet.Light(_model.IsPointerOver ? _stage.ToContent(_pointer) : null, _aimed);
        }
        if (mode != IslandMode.Hidden) isMoving |= _stage.Tuck(_model.IsTucked, _model.IsPointerOver, _window.Lift, now);
        if (isMoving) UpdateHitShape();
        _window.LetsClicksThrough = _model.LetsClicksThrough;
        if (IsMusicVisible) StartSpectrum(now);
        _refresh.Due = next;
        // Идущий таймер обновляет остров каждую секунду. Откладывай он уборку, она не наступила бы до самого его конца.
        if (before != mode || next > now + CalmDelay) _cleanup.Due = now + CalmDelay;
    }

    /// <summary>Карточка продолжает то, что было на острове: музыка раскрывается плеером, отсчёт — таймером, часы — календарём.</summary>
    CardKind CardFor(IslandMode before, double now) => before switch
    {
        IslandMode.Peek when _peek.Card is { } card => card,
        IslandMode.TimerDone => CardKind.Timer,
        IslandMode.Job => CardKind.Files,
        IslandMode.Rest or IslandMode.Media or IslandMode.Timer when _aimed is { } card && (card == CardKind.Files ? _services.Shelf.Items.Count > 0 : _timer.IsActive) => card, // у файлов и отсчёта на острове свои места, а остальное — плеера или календаря
        _ when now - _slippedAt < CardMemory && !_isAimedCard && _lastCard is not (CardKind.Files or CardKind.Notifications or CardKind.Favorites or CardKind.Tips) => _lastCard, // курсор соскользнул и вернулся
        IslandMode.Timer => CardKind.Timer,
        IslandMode.Media => CardKind.Player,
        _ => _services.Media.Current is { IsPlaying: true } ? CardKind.Player : CardKind.Calendar,
    };

    CardKind? _called; // карточка, которую сейчас открывают клавишей или щелчком по своему месту

    // ---- Клавиши ----

    /// <summary>Делает то, на что назначено сочетание. Работает из любой программы, даже поверх полноэкранной.</summary>
    void Run(IslandAction action)
    {
        double now = Clock.Now;
        switch (action)
        {
            case IslandAction.Player: Toggle(CardKind.Player, now); break;
            case IslandAction.Calendar: Toggle(CardKind.Calendar, now); break;
            case IslandAction.Timer: Toggle(CardKind.Timer, now); break;
            case IslandAction.Files: Toggle(CardKind.Files, now); break;
            case IslandAction.System: Toggle(CardKind.System, now); break;
            case IslandAction.Notifications: Toggle(CardKind.Notifications, now); break;
            case IslandAction.Favorites: Toggle(CardKind.Favorites, now); break;
            case IslandAction.NewEvent:
                Open(CardKind.Calendar, now);
                (Panel?.Card as CalendarCard)?.BeginEvent();
                break;
            case IslandAction.PlayPause: _services.Media.TogglePlayPause(); break;
            case IslandAction.NextTrack: _services.Media.Next(); break;
            case IslandAction.PreviousTrack: _services.Media.Previous(); break;
            case IslandAction.VolumeUp: ChangeVolume(1); break;
            case IslandAction.VolumeDown: ChangeVolume(-1); break;
            case IslandAction.Mute:
                _services.Volume.ToggleMute();
                break;
            case IslandAction.SoundDevice:
                _devicesAsked++;
                _services.Devices.Next();
                break;
            case IslandAction.Microphone: ToggleMicrophone(); break;
            case IslandAction.BrightnessUp: ChangeBrightness(1); break;
            case IslandAction.BrightnessDown: ChangeBrightness(-1); break;
            case IslandAction.Taskbar: TurnDock(_dock is null); break;
            case IslandAction.ToggleIsland: SetHiddenByUser(!_isHiddenByUser || _isUrgent); break; // спрятанный вышел с уведомлением: клавиша прячет его снова
        }
        Refresh();
    }

    /// <summary>Та же клавиша второй раз закрывает карточку.</summary>
    void Toggle(CardKind card, double now)
    {
        if (_model.Mode == IslandMode.Panel && Panel!.Current == card) CloseCard();
        else Open(card, now);
    }

    void Open(CardKind card, double now)
    {
        if (_isHiddenByUser) SetHiddenByUser(false);
        ShowOverFullscreen(now);
        _isCalled = true;
        if (_model.Mode == IslandMode.Panel) Panel!.Show(card, now);
        else _called = card;
        _model.OpenByKey(now, card == CardKind.Tips ? 60 : IslandModel.GlanceDuration);
        Refresh();
        if (_model.Mode != IslandMode.Panel) return;
        if (Panel!.Card.TakesKeyboard) TakeKeyboard(true, false);
        else
        {
            // Прежней карточке клавиатура могла быть нужна, а этой нет: дальше она живёт столько же, сколько любая открытая клавишей.
            _window.ReturnKeyboard();
            _model.Hold(false, now, IslandModel.GlanceDuration);
        }
    }

    /// <summary>Карточку с клавиатурой открыли и забыли: она отдаёт клавиатуру и уходит, чтобы не съесть то, что начнут печатать в другом окне.</summary>
    void CloseIdleCard(double now)
    {
        if (_model.Mode != IslandMode.Panel || !_window.HasKeyboard && Panel!.Card is not TipsCard) return;
        double leavesAt = _window.TouchedAt + Panel!.Card.Patience;
        if (_model.IsPointerOver || Panel.Card.HasDraft || now < leavesAt) _idle.Due = Math.Max(leavesAt, now + 1);
        else CloseCard();
    }

    /// <summary>При первом запуске остров рассказывает о себе сам. Больше он этого не делает, но в меню значка есть «Подсказки».</summary>
    void Greet(double now)
    {
        _isGreeting = _model.Mode == IslandMode.Hidden; // поверх игры или фильма начинать не стоит: подождёт, пока они кончатся
        if (_isGreeting) return;
        if (_isDemo || !_settings.HasSeenTips) Open(CardKind.Tips, now);
        else if (_settings.Version is not null)
        {
            // Сам он обновляется, когда за компьютером никого нет, а сказать об этом стоит тому, кто вернётся.
            if (Keyboard.IdleTime > Absence || _services.Actions.IsLocked)
            {
                _greet.Due = now + NewsDelay;
                return;
            }
            Say(new(PeekKind.Updated, L($"Остров обновлён до {Setup.Installer.Version}", $"Island updated to {Setup.Installer.Version}"), Setup.Updates.News));
        }
        if (!_isDemo) (_settings.HasSeenTips, _settings.Version, _settings.TriedUpdate) = (true, Setup.Installer.Version, null);
        Refresh();
    }

    /// <summary>Можно ли острову сейчас исчезнуть на пару секунд: за компьютером никого, и сам он ничем не занят.</summary>
    bool IsCalm() => !_timer.IsActive && _phrase.Text.Length == 0 && _services.Jobs.Current is not { IsBusy: true } && !_services.Media.IsLooping && _model.Mode is not (IslandMode.Panel or IslandMode.Peek or IslandMode.TimerDone or IslandMode.Drop) && Keyboard.IdleTime > Absence;

    void CloseCard()
    {
        _window.ReturnKeyboard();
        _model.Close();
        Refresh();
        _slippedAt = double.NegativeInfinity; // закрыли нарочно, а не соскользнули: вспоминать её незачем
    }

    /// <summary>Полноэкранной программе остров уступает, но если его зовут клавишей, выходит и поверх неё: окно громкости Windows делало так же.</summary>
    void ShowOverFullscreen(double now)
    {
        if (_model.Mode != IslandMode.Hidden || _isHiddenByUser) return;
        _isUrgent = true;
        _model.SetHidden(false);
        _model.Update(now);
    }

    void ChangeVolume(int steps)
    {
        ShowLevel(IslandMode.Volume); // и на краю шкалы, где громкость уже не меняется: нажатие должно быть видно
        _services.Volume.Step(steps * VolumeStep);
    }

    /// <summary>Колесо над плеером меняет громкость программы, из которой идёт музыка, а общую Windows — только клавиши.</summary>
    void ChangePlayerVolume(int steps)
    {
        if (_services.Media.Current is { } media) _services.PlayerVolume.Step(media, steps * VolumeStep);
    }

    void OnPlayerVolumeAnswered()
    {
        if (_model.Mode != IslandMode.Panel || Panel!.Current != CardKind.Player) return; // плеер успели закрыть или сменить другой карточкой
        var volume = _services.PlayerVolume;
        // У общей громкости на этом месте динамик, а здесь нота: по ней видно, что меняется только музыка.
        if (volume.Level is { } level) Panel.ShowLevel(Icons.Music, level, volume.IsMuted, Clock.Now + IslandModel.VolumeDuration);
        else Note(Icons.Music, _services.Media.Current is { IsPlaying: true } ? L("Громкость этого плеера не меняется", "This player's volume can't be changed") : L("Громкость меняется, пока играет музыка", "Volume can be changed while music is playing"));
        Refresh();
    }

    void ChangeBrightness(int steps)
    {
        double now = Clock.Now;
        if (_services.Brightness.Level is not { } level || now - _brightnessAt > BrightnessMemory)
        {
            _wantedBrightness += steps; // монитор отвечает не сразу, а клавишу могут держать
            _services.Brightness.Load();
            return;
        }
        _brightnessAt = now;
        ShowLevel(IslandMode.Brightness);
        _services.Brightness.SetLevel(Math.Clamp(MathF.Round((level + steps * BrightnessStep) * 20) / 20, 0, 1));
    }

    int _wantedBrightness;
    double _brightnessAt = double.NegativeInfinity;
    int _devicesAsked; // на сколько нажатий служба ещё не ответила
    /// <summary>Столько секунд ответ виден на раскрытой карточке.</summary>
    const double NoteTime = 2.5;

    void OnBrightnessLoaded()
    {
        int steps = _wantedBrightness;
        (_wantedBrightness, _brightnessAt) = (0, Clock.Now);
        if (steps != 0 && _services.Brightness.Level is not null) ChangeBrightness(steps);
        else if (steps != 0) Say(new(PeekKind.Brightness, L("Яркость не меняется", "Brightness can't be changed"), L("Монитор не отвечает", "The monitor isn't responding")));
        Refresh();
    }

    /// <summary>Отвечает на нажатую клавишу. Если на острове в этот миг напоминание, оно прозвучит ещё раз: дочитать его могли и не успеть.</summary>
    void Say(Peek peek)
    {
        double now = Clock.Now;
        ShowOverFullscreen(now);
        if (_model.Mode == IslandMode.Panel)
        {
            Panel!.ShowNote(PeekView.GlyphOf(peek), peek.Title, now + NoteTime);
            return;
        }
        if (IsReminding && _said.Count > 0) _reminders.Repeat(_said[^1].Event);
        ShowPeek(peek, now);
    }

    void ToggleMicrophone()
    {
        var microphone = _services.Microphone;
        bool isMuted = microphone.IsAvailable && !microphone.IsMuted; // каким он станет: сама Windows ответит чуть позже
        if (microphone.IsAvailable) microphone.ToggleMute();
        Say(new(PeekKind.Microphone, !microphone.IsAvailable ? L("Микрофона нет", "No microphone") : isMuted ? L("Микрофон выключен", "Microphone off") : L("Микрофон включён", "Microphone on"), isMuted ? L("Вас не слышно", "Nobody can hear you") : ""));
    }

    void OnSoundDeviceChanged()
    {
        // На раскрытом плеере устройство названо и так.
        if (_devicesAsked > 0 && !(_model.Mode == IslandMode.Panel && Panel!.Current == CardKind.Player))
        {
            var device = _services.Devices.Current;
            Say(new(PeekKind.SoundDevice, device?.Name ?? L("Устройств звука нет", "No sound devices"), device is null ? "" : _services.Devices.CanSwitch ? L("Звук теперь здесь", "Sound now plays here") : L("Другого устройства нет", "There is no other device"), Device: device?.Kind ?? default));
        }
        _devicesAsked = Math.Max(0, _devicesAsked - 1);
        Refresh();
    }

    /// <summary>Громкость и яркость показывает остров, а не Windows. Пока он спрятан, это снова её дело: иначе уровня не увидел бы никто.</summary>
    bool ReplacesLevelWindow => !_isDemo && !_isHiddenByUser && _settings.ReplacesLevelWindow;

    /// <summary>Громкость или яркость изменились, и неважно, кто их менял: клавиши, наушники или другая программа.</summary>
    void ShowLevel(IslandMode kind)
    {
        if (_isHiddenByUser) return; // даже если он сейчас вышел с уведомлением: своё окно Windows уже показывает
        if (_dock is not null && (kind == IslandMode.Volume ? _dock.ShowsVolume : _dock.ShowsBrightness))
        {
            HideLevelWindow(); // уровень и так на карточке над панелью, под самой рукой
            return;
        }
        double now = Clock.Now;
        if (ReplacesLevelWindow) ShowOverFullscreen(now); // своё окно Windows показала бы и поверх игры
        if (_model.Mode == IslandMode.Panel)
        {
            var (icon, level, isOff) = kind == IslandMode.Volume ? Volume : Brightness;
            Panel!.ShowLevel(icon, level, isOff, now + IslandModel.VolumeDuration);
        }
        else if (!IsReminding)
        {
            if (kind == IslandMode.Volume) _model.ShowVolume(now);
            else _model.ShowBrightness(now);
        }
        HideLevelWindow();
    }

    (string Icon, float Level, bool IsOff) Volume => (Icons.Volume(_services.Volume.Level, _services.Volume.IsMuted), _services.Volume.Level, _services.Volume.IsMuted);
    (string Icon, float Level, bool IsOff) Brightness => (Icons.Brightness, _services.Brightness.Level ?? 0, false);

    void HideLevelWindow()
    {
        if (ReplacesLevelWindow && !LevelWindow.Hide()) _hideAgain.Due = Clock.Now + HideDelays[_hideAttempt = 0];
    }

    /// <summary>Первое после входа окно громкости Windows создаёт чуть позже, чем сообщает о самой громкости.</summary>
    void HideAgain(double now)
    {
        if (ReplacesLevelWindow && !LevelWindow.Hide() && ++_hideAttempt < HideDelays.Length) _hideAgain.Due = now + HideDelays[_hideAttempt];
    }

    static ReadOnlySpan<double> HideDelays => [0.03, 0.07, 0.15, 0.3, 0.5];
    int _hideAttempt;

    // ---- Настройки: это отдельная программа, и пишет она прямо в реестр ----

    void OnSignal(Signal signal)
    {
        switch (signal)
        {
            case Signal.Show: SetHiddenByUser(false); break;
            case Signal.SettingsChanged: ApplySettings(); break;
            case Signal.ReleaseKeys:
                _keys.Release();
                _retake.Due = Clock.Now + KeysAbsence;
                break;
            case Signal.TakeKeys: TakeKeys(); break;
        }
    }

    void TakeKeys()
    {
        _retake.Due = Never;
        if (_isDemo) return;
        _keys.Take(_settings.Keys, takesVolume: ReplacesLevelWindow);
        if (ReplacesLevelWindow) LevelWindow.Hide();
        else LevelWindow.Restore();
    }

    void ApplySettings()
    {
        if (!_isDemo && Log.Start("остров")) Task.Run(SystemReport.Write);
        if (_settings.IsEnglish is var isEnglish && isEnglish != IsEnglish)
        {
            IsEnglish = isEnglish;
            _model.Close(); // надписи на картинке уже нарисованы, и собрать её нужно заново, как под другой масштаб
            Refresh();
            _stage = CreateStage();
            _tray.Rename();
            _dock?.Rebuild();
        }
        _model.OpensOnHover = _settings.OpensOnHover;
        _showsNotifications = _settings.ShowNotifications;
        SetDock(_isDemo ? Environment.GetCommandLineArgs().Contains("--dock") : _settings.OwnTaskbar);
        _dock?.ReadSettings();
        KeepEarlyStart();
        TakeKeys();
        _services.Calendar.Reload();
        _services.Holidays.Reload();
        _services.Notifications.Reload();
        Arrange();
    }

    /// <summary>
    /// Ставит свою панель задач или возвращает панель Windows. Своя сначала появляется, а потом пропадает прежняя, и наоборот: ни мгновения человек не остаётся совсем без панели.
    /// </summary>
    void SetDock(bool isOn)
    {
        if (_taskbar is not null && !isOn) _taskbar.IsHiding = false; // и при запуске тоже: в прошлый раз остров мог не успеть вернуть панель вместе с компьютером
        if (isOn == _dock is not null) return;
        Log.Write("панель", $"своя: {isOn}");
        if (isOn)
        {
            _dock = new(_loop, _painter, _services, _isDemo ? DockDemo.Create(_loop) : DockServices.CreateForSystem(_loop), Run) { OpenSettings = () => _services.Actions.OpenSettings(ofTaskbar: true), TurnOff = () => TurnDock(false), Worked = () => _cleanup.Due = Math.Min(_cleanup.Due, Clock.Now + CalmDelay) };
            if (_taskbar is not null) _taskbar.IsHiding = true;
            return;
        }
        _retired = (_retired, _dock); // у её пружин должен пройти хотя бы кадр, см. Animations
        _dock!.Dispose();
        _dock = null;
        _cleanup.Due = Clock.Now + CalmDelay; // не раньше: уборка забыла бы и её пружины
    }

    void TurnDock(bool isOn)
    {
        if (!_isDemo) _settings.OwnTaskbar = isOn;
        KeepEarlyStart();
        // Просит об этом обычно сама панель, и закончить она должна раньше, чем исчезнет.
        SynchronizationContext.Current!.Post(_ => SetDock(isOn), null);
    }

    /// <summary>Рядом со своей панелью проводник падает раз за разом. Рабочий стол важнее: панель Windows возвращается, а решать, пробовать ли ещё, человеку.</summary>
    void OnExplorerFalling()
    {
        Log.Write("панель", $"проводник падает, от входа {Setup.SignIn.Age:0} с: панель Windows возвращена");
        if (Setup.SignIn.Age < EarlyTrouble) _settings.LateStart = Setup.Installer.Version;
        TurnDock(false);
        Say(new(PeekKind.TaskbarReturned, L("Панель Windows вернулась", "The Windows taskbar is back"), L("Проводник закрылся дважды подряд. Включить панель острова снова можно в настройках", "File Explorer crashed twice in a row. You can turn the island taskbar on again in settings")));
    }

    /// <summary>
    /// Со своей панелью остров запускается раньше остальных программ, см. <see cref="Setup.SignIn"/>. Задание для этого заводит и убирает помощник: библиотека планировщика осталась бы у острова в памяти.
    /// </summary>
    void KeepEarlyStart()
    {
        if (_isDemo) return;
        string? wanted = Setup.SignIn.Wanted(_settings);
        // Запустил обычный автозапуск, хотя успеть должно было задание: возможно, его убрали или выключили.
        string[] words = _hasCheckedTask ? [] : Environment.GetCommandLineArgs();
        bool isLate = wanted is not null && words.Contains(Setup.SignIn.StartupArgument);
        if (!_hasCheckedTask) Log.Write("запуск", $"от входа {Setup.SignIn.Age:0.00} с, запустили: {(words.Contains(Setup.SignIn.EarlyArgument) ? "посредник" : words.Contains(Setup.SignIn.StartupArgument) ? "автозапуск" : "человек")}");
        _hasCheckedTask = true;
        if ((wanted != _settings.EarlyStart || isLate) && !Setup.SignIn.IsForeign(_settings)) Task.Run(() => Helper.Start(Setup.SignIn.SyncArgument)?.Dispose());
    }

    /// <summary>
    /// Напоминания ждут, пока им будет где появиться: раскрытая панель занимает всё место, «Время вышло» их закрыло бы, а друг друга они сменяют по очереди.
    /// Полноэкранная программа не помеха: пропустить встречу из-за игры или фильма обиднее, чем отвлечься на пару секунд.
    /// </summary>
    /// <returns>Когда проверить их снова.</returns>
    double Remind(double now)
    {
        var events = _services.Calendar.Events;
        var time = WindowsLook.Now;
        double again = Never;
        _reminders.Collect(events, time);
        if (_reminders.IsWaiting && _model.Mode == IslandMode.Panel)
        {
            double idle = _isDropping ? 0 : now - _window.TouchedAt;
            if (idle < Abandoned) again = now + Abandoned - idle;
            else
            {
                _model.Close();
                _model.Update(now);
            }
        }
        bool isUnderFullscreen = _model.Mode == IslandMode.Hidden && !_isHiddenByUser;
        // Ответ на только что нажатую клавишу напоминание тоже не перебивает: он короткий, а ждали именно его.
        bool isBusy = _model.Mode == IslandMode.TimerDone || _model.Mode == IslandMode.Peek && _peek.Kind is PeekKind.Reminder or PeekKind.Microphone or PeekKind.SoundDevice or PeekKind.Brightness;
        // Спрятанный остров выходит только с уведомлением, и накопившиеся напоминания его бы вытеснили: они, как и раньше, ждут, пока остров покажут.
        if ((_model.CanShowPeek && !_isHiddenByUser || isUnderFullscreen) && !isBusy && _reminders.Take() is { } item)
        {
            if (isUnderFullscreen)
            {
                _isUrgent = true;
                _model.SetHidden(false);
            }
            string when = EventText.When(item, time);
            ShowPeek(new(PeekKind.Reminder, item.Title, item.Place.Length > 0 ? $"{when}, {item.Place}" : when, Day: CalendarFile.LeavesAt(item) <= time ? item.Start.Date : null, Figure: item.IsAllDay ? "" : WindowsLook.Time(item.Start, withMarker: false)), now);
            _model.Update(now);
            bool isLocked = _services.Actions.IsLocked;
            double idle = Keyboard.IdleTime, touched = now - idle;
            // Человек мог подойти, тронуть мышь и уйти. Повтор, которого никто не видел, — не последний.
            if (_repeated.Remove(item) && !isLocked && idle < Abandoned) Remember();
            else
            {
                // О событии повторяют один раз, сколько бы напоминаний о нём ни было. А увиденные повторять незачем.
                _said.RemoveAll(said => said.Event == item || touched >= said.At && touched <= said.Until);
                _said.Add((item, now, isLocked ? 0 : now + (idle < Emptiness ? Absence : IslandModel.PeekDuration)));
                _presence.Due = now + IslandModel.PeekDuration;
            }
        }
        return Math.Min(again, Reminders.Next(events, time) is { } next ? now + (next - time).TotalSeconds + 0.02 : Never);
    }

    /// <summary>На острове напоминание. Больше о нём никто не скажет, поэтому ни громкость, ни уведомления его не сменяют.</summary>
    bool IsReminding => _model.Mode == IslandMode.Peek && _peek.Kind == PeekKind.Reminder;

    /// <summary>Записывает, до какого момента о событиях уже сказано. Пока неизвестно, видел ли кто последнее напоминание, ждёт: после перезапуска оно прозвучит снова.</summary>
    void Remember()
    {
        if (!_isDemo && _said.Count == 0) _settings.RemindedAt = _reminders.Mark;
    }

    /// <summary>
    /// Напоминание прозвучало, когда за компьютером никого не было или экран был заблокирован: как только кто-то вернётся, оно повторится.
    /// </summary>
    void CheckPresence(double now)
    {
        double at = _said[^1].At, touched = now - Keyboard.IdleTime;
        bool isLocked = _services.Actions.IsLocked;
        if (isLocked) for (int i = 0; i < _said.Count; i++) _said[i] = _said[i] with { Until = 0 }; // после сна остров просыпается раньше, чем появляется экран входа
        if (isLocked || touched < at)
        {
            _presence.Due = now + 5; // реже нельзя: кто подошёл на минуту, ушёл бы, ничего не узнав
            return;
        }
        foreach (var said in _said)
        {
            if (touched <= said.Until) continue;
            _repeated.Add(said.Event);
            _reminders.Repeat(said.Event);
        }
        _said.Clear();
        Remember();
        Refresh(now);
    }

    void OnTimeUp(double now)
    {
        if (IsReminding && _said.Count > 0) _reminders.Repeat(_said[^1].Event); // «Время вышло» займёт его место, а дочитать могли и не успеть
        _model.ShowTimerDone(now);
        if (!_isDemo) AlarmSound.Play();
    }

    void ShowPeek(Peek peek, double now, double duration = IslandModel.PeekDuration)
    {
        _peek = peek;
        _model.HoldsPeek = CanHoldPeek(now);
        _model.ShowPeek(now, duration);
        // Об уведомлении уже просигналила сама Windows, а отказ принять файлы пользователь видит: он только что их бросил.
        if (!_isDemo && peek.Kind == PeekKind.Reminder) AlarmSound.PlayReminder();
    }

    bool CanHoldPeek(double now) => _peek.Kind is PeekKind.Notification or PeekKind.Updated or PeekKind.TaskbarReturned && now - _window.TouchedAt < ReadingTime;

    View ViewFor(IslandMode mode)
    {
        if (!_views.TryGetValue(mode, out var view)) _views[mode] = view = CreateView(mode);
        return view;
    }

    View CreateView(IslandMode mode) => mode switch
    {
        IslandMode.Media => new MediaView(_painter, _services.Shelf, _services.Media, _timer),
        IslandMode.Timer => new TimerView(_painter, _services.Shelf, _timer),
        IslandMode.Job => new JobView(_painter, () => _services.Jobs.Current is { } job ? (job.Title, job.Progress ?? 0) : null),
        IslandMode.Volume => new LevelView(_painter, () => Volume),
        IslandMode.Brightness => new LevelView(_painter, () => Brightness),
        IslandMode.Peek => new PeekView(_painter, () => _peek),
        IslandMode.Battery => new BatteryView(_painter, _services.Power),
        IslandMode.TimerDone => new TimerDoneView(_painter),
        IslandMode.Drop => new DropView(_painter),
        IslandMode.Panel => new PanelView(_painter, CreateCard),
        _ => new RestView(_painter, _services.Shelf),
    };

    Card CreateCard(CardKind kind) => kind switch
    {
        CardKind.Player => new PlayerCard(_painter, _services.Media, _services.Devices) { ChangeVolume = ChangePlayerVolume, Say = Note },
        CardKind.Timer => new TimerCard(_painter, _timer, _settings, TakeKeyboard, CloseCard),
        CardKind.Files => new FilesCard(_painter, _services.Shelf, _services.Jobs, DragOut, TakeKeyboard),
        CardKind.System => new SystemCard(_painter, _services.Monitor),
        CardKind.Favorites => new FavoritesCard(_painter, _services.Favorites, _services.Media, track =>
        {
            _services.Actions.Search($"{track.Artist} {track.Title}".Trim());
            CloseCard();
        }) { Say = Note },
        CardKind.Notifications => new NotificationsCard(_painter, _services.Notifications, EnableNotifications, CloseCard),
        CardKind.Tips => new TipsCard(_painter, _settings.Keys, _services.Notifications, EnableNotifications, CloseCard),
        _ => new CalendarCard(_painter, _services.Calendar, _services.Holidays, _phrase, TakeKeyboard, text => Clipboard.WriteText(_window.Hwnd, text), Refresh),
    };

    /// <summary>Короткий ответ у нижнего края раскрытой карточки.</summary>
    void Note(string icon, string text) => Panel?.ShowNote(icon, text, Clock.Now + NoteTime);

    /// <summary>Собирает картинку заново под текущий масштаб экрана.</summary>
    Stage CreateStage()
    {
        // Сборщик мусора не должен убрать прежнюю картинку сразу, см. Animations. Масштаб бывает и дважды сменится подряд.
        _retired = (_retired, _stage, _views.Values.ToArray());
        _views.Clear();
        _root.Children.RemoveAll();
        _painter.Scale = _window.Scale;
        _root.Scale = new(_window.Scale, _window.Scale, 1);
        CoverDecoder.Size = (int)MathF.Ceiling(PlayerCard.CoverSize * _window.Scale);
        return new Stage(_painter, _root, ViewFor(IslandMode.Rest));
    }

    /// <summary>Ставит остров так, как выбрано в настройках.</summary>
    void Arrange()
    {
        _placement = _settings.Placement;
        _window.Lift = _placement == Placement.Strip ? Stage.Top - Stage.StripGap : 0;
        _window.Place();
        OnWindowMoved();
    }

    void OnWindowMoved()
    {
        _dock?.OnScreensChanged();
        // И в свою полосу окно может залезть: одни программы места панелей не признают, а другие окна туда перетаскивают мышью.
        _windows.Watch(_window.Monitor, _placement == Placement.Over ? default : _window.ToScreen(Stage.CompactPlace));
        if (_painter.Scale != _window.Scale)
        {
            _model.Close(); // раскрытую карточку сначала нужно закрыть: картинка собирается заново вместе с панелью
            Refresh();
            _stage = CreateStage();
        }
        bool hasStrip = _placement == Placement.Strip && !_isHiddenByUser && !_isDemo;
        _strip.Set(hasStrip ? _window.Screen with { Height = (int)MathF.Round(Stage.StripHeight * _window.Scale) } : default);
        _barsStep = Math.Max(1, Math.Ceiling(_window.RefreshRate / MaxBarsRate - 0.01)) / _window.RefreshRate; // целое число кадров, иначе полосы дрожат
        _stage.HasCompactShadow = _placement != Placement.Strip;
        UpdateHitShape();
        Refresh();
    }

    void OnSettingsChanged()
    {
        WindowsLook.Reload();
        _dock?.OnSettingsChanged();
        (EventPhrase.IsMonthFirst, EventPhrase.IsTwelveHour) = (WindowsLook.IsMonthFirst, WindowsLook.IsTwelveHour);
        if (_model.Mode == IslandMode.Panel) _services.Holidays.Refresh(); // сменили страну; закрытой панели они пока ни к чему
        _services.Calendar.Refresh(); // перевели часы или сменили пояс: времена событий нужно пересчитать
        Refresh();
    }

    void UpdateHitShape()
    {
        var (size, top, radius) = _stage.HitShape;
        // Просвет над островом тоже его: в своей полосе курсор попадает туда с размаху, а к раскрытой панели приходит от края экрана.
        float gap = _placement == Placement.Strip || _model.Mode == IslandMode.Panel ? Math.Max(0, top) : 0;
        _window.SetHitShape(size with { Y = size.Y + gap }, top - gap, radius);
    }

    /// <summary>
    /// Курсор задержался над островом, и через мгновение панель раскроется. Она собирается заранее, иначе в самом начале движения
    /// DWM получал бы три десятка новых картинок сразу.
    /// </summary>
    void PreparePanel(double now)
    {
        if (!_model.IsPointerOver || _model.Mode == IslandMode.Panel) return;
        if (!_model.OpensOnHover) return;
        var panel = (PanelView)ViewFor(IslandMode.Panel);
        panel.Prepare(CardFor(_model.Mode, now), now);
        _stage.Attach(panel);
    }

    /// <summary>Мышь получает только раскрытая панель.</summary>
    PanelView? Panel => _views.GetValueOrDefault(IslandMode.Panel) as PanelView;

    /// <summary>Запоминает, где мышь, и замечает, что её сдвинули. До тех пор карточка, раскрывшаяся под ней вместо стопки, ни на что не отвечает и ничего под курсором не зажигает.</summary>
    void Track(Vector2 point)
    {
        _pointer = point;
        if (_stillAt is { } at && Vector2.Distance(point, at) >= Tremble) _stillAt = null;
    }

    void OnPointerMoved(Vector2 point)
    {
        Track(point);
        bool entered = !_model.IsPointerOver;
        _model.PointerEnter(Clock.Now);
        bool changed = _model.Mode == IslandMode.Panel && _stillAt is null && Panel!.PointerMoved(_stage.ToContent(point));
        entered |= _model.Mode != IslandMode.Panel && Aim(AimAt(point));
        entered |= _model.Linger(_filesPressedAt is not null || !_drop.AcceptsDrop, Clock.Now); // пока стопку держат или уносят, карточка не должна выскочить из-под руки
        if (_filesPressedAt is { } start && Vector2.Distance(point, start) >= DragDistance)
        {
            _filesPressedAt = null;
            DragOut(_services.Shelf.Items); // стопку унесли прямо со свёрнутого острова
        }
        // Спрятанный остров ждёт дольше, и курсор там чаще проходит мимо: собирать панель стоит в последний миг.
        if (entered) _prepare.Due = Clock.Now + (_model.LetsClicksThrough ? IslandModel.CoveredHoverDelay - 0.05 : PrepareDelay);
        if (entered || changed) Refresh();
    }

    void OnPointerPressed(Vector2 point)
    {
        Track(point);
        if (_model.Mode != IslandMode.Panel) _aimed = AimAt(point); // капсула могла сменить ширину и под неподвижным курсором
        if (_model.Mode == IslandMode.Panel && !HasSlippedFromStack(point)) Panel!.PointerPressed(_stage.ToContent(point));
        else if (_model.Mode == IslandMode.Panel || _aimed == CardKind.Files)
        {
            _filesPressedAt = point;
            _model.Linger(true, Clock.Now);
        }
        else if (_model.Mode == IslandMode.Peek && _peek.Kind == PeekKind.Notification)
        {
            if (Clock.Now - _chatAt >= PanelView.DoubleClickTime) OpenNotification(); // иначе метили ещё в капсулу или в прошлое уведомление
        }
        else if (_model.Mode != IslandMode.Peek || _peek.Card is not null) _model.Click();
        Refresh();
    }

    /// <summary>Под курсором другая часть острова: раскрыться теперь должна её карточка, и ожидание начинается сначала.</summary>
    /// <returns>false, если часть та же.</returns>
    bool Aim(CardKind? card)
    {
        if (card == _aimed) return false;
        _aimed = card;
        _model.Restart(Clock.Now);
        return true;
    }

    /// <summary>У файлов и отсчёта на свёрнутом острове свои места.</summary>
    CardKind? AimAt(Vector2 point) => _model.Mode != IslandMode.Hidden && ViewFor(_model.Mode) is QuietView view ? view.At(_stage.ToContent(point), _model.IsTucked) : null;

    /// <summary>
    /// Стопку хотели взять, но карточка с файлами успела раскрыться раньше, чем нажали. Нажатие всё равно относится к стопке: потянут — унесут всю.
    /// Пока мышь стоит, так считается всегда: под ней может лежать крестик одного из файлов, а его ещё и не видно. Если же рука ещё шла к стопке, то только в первый миг и на высоте капсулы:
    /// ниже метят уже в файл. А карточку, которую открыли щелчком, успели увидеть.
    /// И если остров был задвинут за край, стопки никто не видел: целились во вкладку под ним.
    /// </summary>
    bool HasSlippedFromStack(Vector2 point) => Panel!.Current == CardKind.Files && (_stillAt is not null
        || _isAimedCard && _aimed == CardKind.Files && !_windows.IsCovered && Panel.IsFresh(Clock.Now) && point.Y < Stage.Top + Capsule.CompactHeight);

    void OnPointerReleased(Vector2 point)
    {
        _dock?.CloseMenus();
        Track(point);
        if (_filesPressedAt is not null)
        {
            _filesPressedAt = null;
            OpenFiles();
        }
        else Panel?.PointerReleased(_stage.ToContent(point));
        Refresh();
    }

    /// <summary>Щёлкнули по стопке файлов на капсуле. Если карточка с ними уже раскрылась сама, ничего не меняется.</summary>
    void OpenFiles()
    {
        _called = CardKind.Files;
        _model.Click();
        if (_model.Mode == IslandMode.Panel) Panel!.Show(CardKind.Files, Clock.Now);
    }

    /// <summary>Правый щелчок значит что-то только на файлах: остров спрашивает, что с ними сделать.</summary>
    void OnRightClicked(Vector2 point)
    {
        _dock?.CloseMenus();
        Track(point);
        if (_model.Mode != IslandMode.Panel) _aimed = AimAt(point);
        if (_model.Mode == IslandMode.Panel && !HasSlippedFromStack(point))
        {
            if (!_isAimedCard || !Panel!.IsFresh(Clock.Now)) Panel!.RightClicked(_stage.ToContent(point)); // карточка, которая раскрылась сама, могла подвернуться под щелчок по вкладке
        }
        else if (_model.Mode == IslandMode.Panel || _aimed == CardKind.Files)
        {
            _filesPressedAt = null;
            OpenFiles();
            Refresh();
            if (Panel?.Card is FilesCard card) card.AskAll();
        }
        Refresh();
    }

    void OnPointerLeft()
    {
        (_filesPressedAt, _aimed, _stillAt) = (null, null, null);
        _model.PointerLeave(Clock.Now);
        Panel?.PointerLeft();
        Refresh();
    }

    void OnScrolled(int steps)
    {
        if (_model.Mode != IslandMode.Panel) return;
        Panel!.Scroll(steps);
        Refresh();
    }

    /// <summary>Карточка просит клавиатуру или отдаёт её.</summary>
    /// <param name="hasResult">Набранное записано, и результат стоит успеть увидеть.</param>
    /// <returns>У острова ли теперь клавиатура.</returns>
    bool TakeKeyboard(bool isTyping, bool hasResult)
    {
        bool isOurs = isTyping && _window.TakeKeyboard();
        bool stays = isOurs || isTyping && Panel?.Card is TipsCard; // подсказки начинаются сами, и клавиатуру Windows им может не дать. Но уходить из-под курсора они не должны
        _idle.Due = stays ? Clock.Now + (Panel?.Card.Patience ?? 0) : Never;
        if (!isTyping) _window.ReturnKeyboard();
        _model.Hold(stays, Clock.Now, hasResult ? IslandModel.ResultDelay : IslandModel.CloseDelay);
        return isOurs;
    }

    /// <summary>
    /// Где-то что-то тащат. Файлам из проводника остров выходит навстречу сразу, а когда их поднесли ближе, раскрывается. Что тащат из других программ,
    /// заранее не узнать, поэтому к ним он выходит, когда их несут в его сторону. А из браузера — только у самого края: ссылку могли нести и к вкладкам, которые он закрыл бы.
    /// </summary>
    void OnDragMoved(System.Drawing.Point cursor)
    {
        var point = _window.ToLogical(cursor);
        float aside = MathF.Abs(point.X - Stage.WindowSize.X / 2);
        UpdateDrag(isNear: point.Y > -20 && (_drags.Source == DragSource.Browser ? aside < 150 && point.Y < 50 : aside < 330 && point.Y < 190));
    }

    void UpdateDrag(bool isNear)
    {
        bool isFile = _drags.Source == DragSource.Explorer;
        bool isAwaited = _drags.IsDragging && !_isForeignDrag && (isNear || isFile), isNearDrag = isAwaited && isNear && isFile;
        if (isAwaited == _isAwaited && isNearDrag == _isNearDrag) return;
        (_isAwaited, _isNearDrag) = (isAwaited, isNearDrag);
        _model.AwaitFiles(isAwaited ? Never : _keptUntil);
        _model.SetDropping(_isDropping || _isNearDrag);
        Refresh();
    }

    /// <summary>Файлы держат над островом: он говорит, что оставит их у себя.</summary>
    void OnFilesMoved(System.Drawing.Point point)
    {
        if (!_isDropping && _drop.AcceptsDrop)
        {
            _isDropping = true;
            _model.SetDropping(true);
        }
        OnPointerMoved(_window.ToLogical(point));
        Refresh();
    }

    void OnFilesLeft()
    {
        _isDropping = false;
        _model.SetDropping(_isNearDrag); // отошли на шаг в сторону: файлы ещё рядом
        OnPointerLeft();
    }

    void OnFilesDropped(IReadOnlyList<string> paths)
    {
        _isDropping = _isNearDrag = false;
        _isForeignDrag = _drags.IsDragging; // уже положили; пока мышь не отпустит программа, из которой тащили, звать больше некого
        _model.SetDropping(false);
        _keptUntil = Clock.Now + KeptTime;
        _model.AwaitFiles(_keptUntil);
        if (_services.Shelf.Add(paths)) _services.Shelf.Load(); // картинка верхнего файла видна и на свёрнутом острове
        else ShowPeek(new(PeekKind.FilesRefused, L("Файлы не поместились", "The files didn't fit"), L($"На острове помещается не больше {ShelfService.Capacity} файлов", $"The island holds up to {ShelfService.Capacity} files")), Clock.Now);
        Refresh();
        _window.TrackLeave(); // пока файлы тащили, за мышью следила другая программа
    }

    /// <summary>Файлы потащили с острова. Возвращается, когда их отпустят; остров всё это время живёт.</summary>
    void DragOut(IReadOnlyList<ShelfItem> items)
    {
        _drop.AcceptsDrop = false; // иначе они легли бы туда же, откуда их взяли
        _services.Shelf.DragOut(items);
        _drop.AcceptsDrop = true;
        _window.TrackLeave();
    }

    /// <summary>Чем кончилось дело, остров говорит сам.</summary>
    void OnJobChanged()
    {
        if (_services.Jobs.Current is { IsBusy: false } job && !IsReminding)
            ShowPeek(new(job.State == FileJobState.Done ? PeekKind.FilesDone : PeekKind.FilesFailed, job.Title, job.Text), Clock.Now);
        Refresh();
    }

    /// <summary>Согласие читать уведомления; если его мало, дальше спросит сама Windows.</summary>
    void EnableNotifications()
    {
        if (!_isDemo) _settings.ShowNotifications = _showsNotifications = true;
        _services.Notifications.RequestAccess();
    }

    /// <param name="isQuiet">Включено «не беспокоить».</param>
    void OnNotificationArrived(AppNotification notification, bool isQuiet)
    {
        if (!_showsNotifications) return;
        _toasts.Notice();
        if (_told.Exists(told => told.Item.AppId.Length == 0 && Clock.Now - told.At < Lateness && notification.Time <= told.Item.Time && notification.Says(told.Item.Title, told.Item.Text))) return; // остров не дождался слушателя и прочёл это в самом окошке
        Log.Write("очередь", $"№{notification.Id}: окошки {notification.Banner}, не беспокоить: {isQuiet}, остров: {_model.Mode}, окошко на экране: {_toasts.IsOnScreen}, картинки готовы: {notification.IsReady}");
        _undecided.Add((notification, Clock.Now, isQuiet));
        Refresh();
    }

    void OnToastAppeared()
    {
        _services.Notifications.Check();
        if (_undecided.Count > 0) Refresh();
    }

    /// <summary>
    /// Читает само окошко. Человек его не видит, а говорит Windows не обо всех: так приходят, например, её собственные советы. Чаще же в нём то, о чём остров уже сказал.
    /// </summary>
    async void ReadToasts()
    {
        double cameAt = _toasts.AppearedAt;
        var found = await _services.Notifications.ReadToasts();
        if (!_showsNotifications) return;
        double now = Clock.Now;
        // Окошко есть, а прочесть его не вышло. Промолчать хуже: никто и не узнал бы, что Windows хотела что-то сказать.
        if (found.Length == 0 && _toasts.IsUnexplained) found = [new(uint.MaxValue, "Windows", L("Новое уведомление", "New notification"), "", DateTime.UtcNow, null)];
        else if (found.Length > 0) _toasts.Settle();
        foreach (var item in found)
        {
            int at = _told.FindLastIndex(told => IsTold(told.Item, told.At));
            if (at < 0)
            {
                if (item.Banner == BannerState.Off) _outspoken.Add(SenderOf(item));
                _undecided.RemoveAll(its => its.Item.Id == item.Id);
                Enqueue(item, now);
                if (item.AppId.Length == 0) _services.Notifications.Keep(item);
            }
            // Обычное за это время уже ушло бы: значит, это звонок или напоминание, о котором известно лишь то, что в нём написано.
            else if (_awaited is null && item.AppId.Length == 0 && now - _told[at].At > ToastWindow.Lifetime && !_silenced.Contains(_told[at].Item.Id))
                (_awaited, _isOverdue) = (_told[at].Item with { IsWaiting = true }, false);

            // В очереди Windows уведомление может стоять дольше минуты. А слов мало: то же самое программа могла написать и ещё раз, но уже в другом окошке.
            bool IsTold(AppNotification told, double when) =>
                (when >= cameAt - SameToast || now - when < ToldTime) && (told.Id == item.Id && item.Id != 0 || NotificationHistory.IsSame(told, item))
                || when >= cameAt - SameToast && (told.AppId.Length == 0 || item.AppId.Length == 0) && (told.Says(item.Title, item.Text) || item.Says(told.Title, told.Text));
        }
        Refresh();
    }

    /// <summary>
    /// Решает, говорить ли о пришедшем. Среди дел, в игре и о тех, у кого окошки выключены, Windows обычно молчит, а важное показывает.
    /// Поэтому последнее слово за её окошком: вышло оно на экран — скажет и остров.
    /// </summary>
    /// <returns>Когда решать снова.</returns>
    double Decide(double now)
    {
        double next = Never;
        // На экране окошко, а сказать о нём некому, кроме тех, у кого они выключены. Значит, хозяин — тот из них, кто пришёл прямо перед ним.
        if (_undecided.Count > 0 && _toasts.IsUnexplained && _undecided.TrueForAll(its => Latest(its.Item).Banner == BannerState.Off))
        {
            string owner = SenderOf(Latest(_undecided.MinBy(its => Math.Abs(its.At - _toasts.AppearedAt)).Item));
            double sure = Math.Max(_undecided.Where(its => SenderOf(Latest(its.Item)) == owner).Min(its => its.At), _toasts.UnexplainedSince) + OwnerTime;
            if (now >= sure) _outspoken.Add(owner);
            else next = sure;
        }
        for (int i = 0; i < _undecided.Count;)
        {
            var (item, at, isQuiet) = _undecided[i];
            item = Latest(item);
            bool isLate = now >= at + IconTime;
            bool isSaid = item.Banner switch
            {
                BannerState.Off when !_outspoken.Contains(SenderOf(item)) => false,
                BannerState.Unknown when !isLate => false, // а если помощник так и не ответил, промолчать хуже, чем сказать лишнее
                _ => !isQuiet && _model.Mode != IslandMode.Hidden || _toasts.IsOnScreen,
            };
            if (isSaid)
            {
                _undecided.RemoveAt(i);
                Enqueue(item, at);
            }
            else if (now >= at + SameToast)
            {
                // Своё окошко Windows показала бы уже давно.
                Log.Write("очередь", $"№{item.Id} не показано, как и у самой Windows: окошки {item.Banner}, не беспокоить: {isQuiet}, остров: {_model.Mode}");
                _undecided.RemoveAt(i);
            }
            else
            {
                // О самом окошке и об ответе помощника остров узнает сразу, здесь только крайние сроки.
                next = Math.Min(next, isLate ? at + SameToast : at + IconTime);
                i++;
            }
        }
        return next;
    }

    static string SenderOf(AppNotification item) => item.AppId + item.Link;

    /// <summary>Из нескольких сообщений одного человека ждёт только последнее: остальные есть в истории.</summary>
    /// <param name="arrivedAt">Когда оно пришло: своих картинок оно ждёт с этого времени.</param>
    void Enqueue(AppNotification notification, double arrivedAt)
    {
        _toasts.Vouch(notification.Time);
        if (_told.Count > MaxTold) _told.RemoveAt(0);
        _told.Add((notification, Clock.Now));
        int at = _waiting.FindIndex(waiting => NotificationHistory.IsSameChat(waiting.Item, notification));
        if (at >= 0) _waiting[at] = (notification, arrivedAt);
        else _waiting.Add((notification, arrivedAt));
        if (_waiting.Count > MaxWaiting) _waiting.RemoveAt(0);
    }

    /// <summary>Окошко Windows давно должно было уйти, а не уходит. Если в нём звонок или будильник, на острове он останется, пока на него не ответят.</summary>
    void OnToastAwaiting()
    {
        AwaitAnswer();
        ReadToasts(); // а если это очередь, то за известными могло выйти и то, о чём Windows не сказала
    }

    void AwaitAnswer()
    {
        if (_awaited is not null) return; // до второго дойдёт очередь, когда разберутся с первым
        _awaited = _services.Notifications.Items.FirstOrDefault(item => item.IsWaiting && !_silenced.Contains(item.Id));
        _isOverdue = _awaited is null;
        Refresh();
    }

    /// <summary>На звонок ответили, или показывать его больше не острову.</summary>
    void StopAwaiting()
    {
        if (IsOnCapsule && _shown!.Id == _awaited?.Id) HideNotification();
        _awaited = null;
    }

    void OnToastGone()
    {
        _isOverdue = false;
        _silenced.Clear();
        StopAwaiting();
        if (IsOnCapsule && Clock.Now >= _saidAt + IslandModel.PeekDuration && !_model.IsReadingPeek) HideNotification(); // вышел срок и обычному
        Refresh();
    }

    void HideNotification()
    {
        _shown = null;
        _model.HidePeek();
    }

    bool IsOnCapsule => _shown is not null && _shownLine is null && _model.Mode == IslandMode.Peek && _peek.Kind == PeekKind.Notification;

    /// <summary>
    /// Показывает уведомления. Окошек Windows нет, поэтому ни одно не должно пропасть из-за того, что остров занят:
    /// на раскрытой карточке оно встаёт строкой у нижнего края, а всё остальное пережидает. По очереди идут только разные люди:
    /// новое сообщение того, кто и так на виду, сразу сменяет прежнее.
    /// </summary>
    /// <param name="before">Чем остров был занят мгновение назад.</param>
    /// <returns>Когда проверить снова. Конец любого другого режима остров заметит и сам.</returns>
    double Announce(double now, IslandMode before)
    {
        bool isOnCapsule = IsOnCapsule, isOpening = before != IslandMode.Panel; // если карточка раскрыта, то раскрылась только что
        bool isVisible = _shownLine is { } line ? _model.Mode == IslandMode.Panel && !isOpening && Panel!.Line == line : isOnCapsule;
        if (_shown is not null && !isVisible)
        {
            bool isDismissed = _isHiddenByUser && _model.Mode == IslandMode.Hidden; // его видели и спрятали клавишей
            if (now < _saidAt + SayTime && !isDismissed && !_waiting.Exists(waiting => NotificationHistory.IsSameChat(waiting.Item, _shown))) _waiting.Insert(0, (_shown, _saidAt)); // его тут же сменила громкость или карточка, и прочесть его не успели
            _shown = null;
            if (_model.Mode is IslandMode.Drop or IslandMode.TimerDone or IslandMode.Hidden) _model.HidePeek(); // иначе на капсулу оно бы ещё вернулось, а щелчок его уже не открыл бы
        }
        if (_model.Mode == IslandMode.Hidden && before != IslandMode.Hidden && !_isHiddenByUser) _waiting.Clear(); // начался фильм или игра: пришедшее раньше поверх них ни к чему, оно есть в истории
        if (_awaited is not null && _shown?.Id != _awaited.Id && !_waiting.Exists(waiting => waiting.Item.Id == _awaited.Id)) _waiting.Add((_awaited, double.NegativeInfinity)); // с острова его согнали, а ответа всё нет: вернётся, как только дадут договорить другому
        if (_waiting.Count == 0) return Never;
        var items = _services.Notifications.Items;
        _waiting.RemoveAll(waiting => now - waiting.At > WithdrawnTime && waiting.Item.AppId.Length > 0 && !items.Any(item => item.Id == waiting.Item.Id)); // пока оно ждало, его прочли на телефоне
        if (_model.Mode == IslandMode.Panel && !isOpening && Panel!.Current == CardKind.Notifications) _waiting.Clear(); // на карточке уведомлений они и так первые
        if (_waiting.Count == 0) return Never;

        int next = _shown is null ? -1 : _waiting.FindIndex(waiting => NotificationHistory.IsSameChat(waiting.Item, _shown));
        bool isSameChat = next >= 0;
        next = Math.Max(0, next);
        // Тот, кто пишет без остановки, остальных всё-таки пропускает.
        double say = _model.Mode == IslandMode.Panel ? SayLineTime : _waiting.Count >= Crowd ? CrowdTime : SayTime;
        double at = _waiting[next].At, turn = Math.Min(Math.Max(_chatAt + say, _saidAt + WordTime), _chatAt + 2 * say);
        var fresh = Latest(_waiting[next].Item);
        if (!fresh.IsReady && now < at + IconTime) return at + IconTime;

        switch (_model.Mode)
        {
            case IslandMode.Panel when isOpening: return now + 0.05; // какая это карточка, станет известно через мгновение
            case IslandMode.Panel when _shown is not null && !isSameChat && now < turn: return turn;
            case IslandMode.Peek when !isOnCapsule: // напоминание или ответ на клавишу
            case IslandMode.TimerDone or IslandMode.Drop or IslandMode.Volume or IslandMode.Brightness or IslandMode.Battery: return Never;
            case IslandMode.Peek when !isSameChat && now < turn: return turn;
            case IslandMode.Peek when !isSameChat && _model.IsReadingPeek: return Never; // под курсором один человек другого не сменит
            case IslandMode.Hidden:
                _isUrgent = true;
                _model.SetHidden(false);
                _model.ForgetTimerDone();
                break;
        }
        _waiting.RemoveAt(next);
        if (!isSameChat && _shown is not null && now < _saidAt + WordTime) _waiting.Add((_shown, _saidAt)); // договорит потом
        if (!isSameChat) _chatAt = now;
        (_shown, _shownLine, _saidAt) = (fresh, null, now);
        Log.Write("очередь", $"№{fresh.Id} на острове, {(_model.Mode == IslandMode.Panel ? "строкой на карточке" : "на капсуле")}; ещё ждут {_waiting.Count}");
        if (fresh.AppId == NotificationCheck.App) _settings.CheckAnswer = NotificationCheck.Shown;
        if (_model.Mode == IslandMode.Panel)
        {
            var said = ToPeek(fresh);
            Panel!.ShowNote(Icons.Bell, $"{said.Title}: {said.Text}", now + SayLineTime);
            _shownLine = Panel.Line;
        }
        else
        {
            ShowPeek(ToPeek(fresh), now, fresh.Id == _awaited?.Id ? Never : IslandModel.PeekDuration);
            _model.Update(now);
        }
        return _waiting.Count > 0 || _awaited is not null && _awaited.Id != fresh.Id ? now + WordTime / 2 : Never;
    }

    void OnNotificationsChanged()
    {
        if (_awaited is { AppId.Length: > 0 } && !_services.Notifications.Items.Any(item => item.Id == _awaited.Id)) // прочитанного в окошке там нет никогда
        {
            StopAwaiting();
            _toasts.CheckAgain();
        }
        if (_isOverdue && _toasts.IsOnScreen) AwaitAnswer(); // узналось, что это всё-таки звонок
        if (IsOnCapsule) _peek = ToPeek(_shown = Latest(_shown!));
        Refresh();
    }

    /// <summary>Сайт и значок узнаются чуть позже самого уведомления. Мессенджер тем временем может его и убрать, но в истории оно остаётся.</summary>
    AppNotification Latest(AppNotification item) =>
        item.Id == 0 ? item : _services.Notifications.Items.FirstOrDefault(known => known.Id == item.Id) ?? _services.Notifications.History.FirstOrDefault(known => known.Id == item.Id) ?? item;

    static Peek ToPeek(AppNotification item)
    {
        var (title, text) = item.Title.Length > 0 ? (item.Title, item.Text) : (item.App, item.Text);
        var (main, badge) = item.Pictures;
        return new(PeekKind.Notification, title, text.Length > 0 ? text : item.App, main, Badge: badge);
    }

    void OnPowerChanged()
    {
        var status = _services.Power.Status;
        if (BatteryNotice.IsNeeded(_power, status) && !IsReminding) _model.ShowBattery(Clock.Now);
        _power = status;
        Refresh();
    }

    /// <summary>Щелчок по уведомлению открывает его: чат или письмо, а если Windows своё окошко уже убрала — программу, которая его прислала.</summary>
    void OpenNotification()
    {
        if (_shown is not null) _services.Notifications.Open(_shown);
        if (_shown is { IsWaiting: true } || _awaited is not null && _shown?.Id == _awaited.Id) // по звонку щёлкнули, может быть, раньше, чем остров понял, что окошко само не уйдёт
        {
            if (_awaited?.Id == _shown!.Id) _awaited = null; // отвечают на него уже в самой программе
            _toasts.CheckAgain(AnswerTime);
        }
        HideNotification();
    }

    /// <summary>В затишье возвращает системе память. Сами по себе среда .NET и Direct2D держат про запас несколько мегабайт, а вся уборка занимает около двух миллисекунд.</summary>
    void CleanUp()
    {
        double forgetAt = _panelClosedAt + CardMemory;
        if (_model.Mode != IslandMode.Panel && Clock.Now >= forgetAt && _views.Remove(IslandMode.Panel, out var panel)) _stage.Forget(panel); // заново она создаётся за один кадр
        _retired = null;
        _strip.Check(_window.WorkTop);
        _dock?.CleanUp();
        _taskbar?.Check();
        _windows.Update(); // место под остров проводник раздаёт не сразу, и окна могли сдвинуться без нашего ведома
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        _painter.Trim();
        // Сообщения плеера, отсчёт и раскрытая панель мусорят и без событий, а сама среда .NET взялась бы за уборку только через десяток мегабайт.
        if (_isListening || _refresh.Due < Clock.Now + CalmDelay) _cleanup.Due = Clock.Now + BusyCleanup;
        if (_model.Mode != IslandMode.Panel && _views.ContainsKey(IslandMode.Panel)) _cleanup.Due = Math.Min(_cleanup.Due, forgetAt + 0.1); // курсор мог соскользнуть, и страница ещё пригодится
    }

    /// <summary>
    /// Пока играет музыка, звук слушаем не прерываясь: краткий показ громкости не повод открывать поток заново.
    /// Когда под островом окно, визуализатор виден только на раскрытой панели.
    /// </summary>
    bool IsMusicVisible => _model.Mode != IslandMode.Hidden && (_model.Mode == IslandMode.Panel || !_windows.IsCovered) && _services.Media.Current is { IsPlaying: true };

    void StartSpectrum(double now)
    {
        if (_isListening) return;
        _isListening = true;
        _services.Spectrum.Start();
        _spectrum.Due = _barsDue = now;
    }

    void UpdateSpectrum(double now)
    {
        bool isPlaying = IsMusicVisible;
        if (isPlaying) _services.Spectrum.Read(_levels);
        else for (int i = 0; i < _levels.Length; i++) _levels[i] *= (float)Math.Exp(-13 * _barsStep); // пауза: полосы опадают до точек

        _stage.Equalizer?.SetLevels(_levels); // не через ViewFor: поиск в словаре мусорит, и за час таких кадров набралось бы 10 МБ
        // Срок отсчитывается от прошлого срока, а не от пробуждения: иначе опоздания копились бы, и шагов выходило бы меньше.
        if (isPlaying || _levels.Max() > 0.01f) _spectrum.Due = _barsDue = Math.Max(_barsDue + _barsStep, now);
        else
        {
            _isListening = false;
            _services.Spectrum.Stop();
        }
    }

    void SetHiddenByUser(bool hidden)
    {
        _isHiddenByUser = hidden;
        if (hidden)
        {
            _isUrgent = false; // и поверх полноэкранной программы тоже
            // Иначе звонок тут же вернул бы остров на экран. Мог он и уступить место другому сообщению, поэтому помнить нужно все.
            foreach (var item in (ReadOnlySpan<AppNotification?>)[_awaited, _shown, .. _services.Notifications.Items.Where(item => item.IsWaiting)])
                if (item is not null) _silenced.Add(item.Id);
            _awaited = null;
        }
        else if (_silenced.Count > 0)
        {
            _silenced.Clear();
            _toasts.CheckAgain(0); // звонит ли ещё
        }
        TakeKeys();
        Arrange();
    }

    /// <summary>Меню значка в трее. У самого острова меню нет.</summary>
    IEnumerable<MenuItem> CreateMenu() =>
    [
        new(L("Настройки", "Settings"), () => _services.Actions.OpenSettings()),
        new(L("Подсказки", "Tips"), () => Open(CardKind.Tips, Clock.Now)),
        new(_dock is null ? L("Своя панель задач (BETA)", "Island taskbar (BETA)") : L("Вернуть панель Windows", "Bring back the Windows taskbar"), () => TurnDock(_dock is null)),
        new(_isHiddenByUser ? L("Показать остров", "Show the island") : L("Спрятать остров", "Hide the island"), () => SetHiddenByUser(!_isHiddenByUser)),
        MenuItem.Separator,
        new(L("Выход", "Quit"), _loop.Quit),
    ];

    public void Dispose()
    {
        SetDock(false); // первой: без острова человек обойдётся, а без панели задач нет
        _taskbar?.Dispose();
        _keys.Dispose();
        if (!_isDemo) LevelWindow.Restore();
        _services.Spectrum.Stop();
        _drags.Dispose();
        _drop.Dispose();
        _windows.Dispose();
        _toasts.Dispose();
        _target.Dispose();
        _strip.Set(default); // заранее: проводник иногда отвечает не сразу, и ждать его лучше, когда остров с экрана уже исчез
        _window.Dispose();
        _tray.Dispose();
        _strip.Dispose();
        Thread.Sleep(100); // вместе с программой исчезнут и предметы только что запущенных пружин, см. Animations
    }
}
