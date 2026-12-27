namespace Island.Core;

public enum IslandMode
{
    /// <summary>Острова на экране нет: полноэкранное приложение или пользователь спрятал его.</summary>
    Hidden,
    Rest,
    /// <summary>Идёт работа с файлами: архив, перемещение, превращение.</summary>
    Job,
    Media,
    Timer,
    Volume,
    Brightness,
    Battery,
    /// <summary>Уведомление, напоминание или ответ о файлах.</summary>
    Peek,
    TimerDone,
    Panel,
    /// <summary>Над островом держат файлы, которые можно на него положить.</summary>
    Drop,
}

/// <summary>
/// Решает, что показывать. Приоритет сверху вниз: приём файлов, раскрытая карточка, сигнал таймера, краткий индикатор
/// (громкость, яркость, батарея или сообщение, побеждает последний), работа с файлами, музыка, идущий таймер, покой.
/// Время передаётся снаружи; <see cref="NextChange"/> говорит, когда спросить снова, поэтому в покое ничего не опрашивается.
/// </summary>
public sealed class IslandModel
{
    public const double HoverDelay = 0.25;
    /// <summary>Над чужим окном курсор чаще бывает по дороге к вкладке, поэтому ждать нужно дольше.</summary>
    public const double CoveredHoverDelay = 0.45;
    public const double CloseDelay = 0.30;
    /// <summary>Столько карточка, открытая клавишей, ждёт мыши: взглянули на неё, и она ушла сама.</summary>
    public const double GlanceDuration = 7;
    /// <summary>Столько панель ещё показывает записанное событие, если курсора над ней нет.</summary>
    public const double ResultDelay = 2.5;
    public const double VolumeDuration = 1.8;
    public const double BatteryDuration = 3.5;
    public const double PeekDuration = 6;
    /// <summary>Столько прочитанное сообщение ещё видно, когда курсор с него ушёл.</summary>
    public const double ReadDelay = 1;
    public const double TimerDoneDuration = 20;
    /// <summary>Сколько музыка на паузе ещё остаётся на острове.</summary>
    public const double PausedDuration = 20;

    const double Never = double.PositiveInfinity;

    bool _hidden, _covered, _hasMedia, _playing, _timerActive, _jobActive, _panelOpen, _isHeld, _isDropping, _isPaused, _isAwaited;
    double _pausedAt = double.NegativeInfinity;
    double _openAt = Never, _closeAt = Never;
    double _readUntil = double.NegativeInfinity; // до этого времени карточку ещё читают
    double _awaitedUntil = double.NegativeInfinity;
    double _doneUntil = double.NegativeInfinity, _hudUntil = double.NegativeInfinity;
    IslandMode _hud = IslandMode.Volume;

    public IslandMode Mode { get; private set; } = IslandMode.Rest;

    /// <summary>Раскрываться, когда на острове задержали курсор; иначе только по щелчку и по клавишам.</summary>
    public bool OpensOnHover { get; set; } = true;

    /// <summary>Сообщение ждёт, пока с него не уйдёт курсор, и карточкой под ним не становится: по нему самому щёлкают.</summary>
    public bool HoldsPeek { get; set; }

    /// <summary>Когда режим может смениться сам по себе, без нового события.</summary>
    public double NextChange { get; private set; } = Never;

    /// <summary>Курсор над островом. Свёрнутая капсула при этом чуть увеличивается ещё до раскрытия.</summary>
    public bool IsPointerOver { get; private set; }

    /// <summary>Остров задвинут за край экрана, и виден только его нижний край: под ним окно, а срочного ничего нет.</summary>
    public bool IsTucked => _covered && !_isAwaited && Mode is IslandMode.Rest or IslandMode.Media or IslandMode.Timer or IslandMode.Job;

    /// <summary>
    /// Щелчок нужнее окну под островом: тот задвинут или на пару секунд показал громкость поверх чужих вкладок.
    /// Раскрыть его и тогда можно, задержав курсор. А файл, который несут к острову, сквозь него упасть не должен.
    /// </summary>
    public bool LetsClicksThrough => IsTucked || _covered && !_isAwaited && Mode is IslandMode.Volume or IslandMode.Brightness or IslandMode.Battery;

    /// <summary>Остров на экране и свёрнут: только тогда на нём есть место краткому сообщению.</summary>
    public bool CanShowPeek => !_hidden && !_panelOpen && !_isDropping;

    public void SetHidden(bool hidden)
    {
        _hidden = hidden;
        if (!hidden) return;
        IsPointerOver = _panelOpen = _isHeld = _isDropping = _isPaused = false;
        _openAt = _closeAt = Never;
    }

    /// <summary>Файлы появились над островом или их унесли. Раскрытая карточка место для них уступает.</summary>
    public void SetDropping(bool isDropping)
    {
        if (isDropping && !_hidden) Close();
        _isDropping = isDropping && !_hidden;
    }

    /// <summary>Под островом окно, которое он не должен загораживать.</summary>
    public void SetCovered(bool covered) => _covered = covered;

    /// <summary>Остров нужен прямо сейчас, что бы под ним ни лежало: к нему несут файлы или их только что положили. До этого времени он за край не прячется.</summary>
    public void AwaitFiles(double until) => _awaitedUntil = until;

    public void SetMedia(bool hasSession, bool isPlaying, double now)
    {
        bool playing = hasSession && isPlaying;
        if (_playing && !playing) _pausedAt = now;
        _hasMedia = hasSession;
        _playing = playing;
    }

    public void SetJob(bool isActive) => _jobActive = isActive;

    public void SetTimer(bool isActive)
    {
        // Новый таймер отменяет сигнал прежнего, иначе «Время вышло» закрыло бы идущий отсчёт.
        if (isActive && !_timerActive) _doneUntil = double.NegativeInfinity;
        _timerActive = isActive;
    }

    public void ShowVolume(double now) => ShowHud(IslandMode.Volume, now + VolumeDuration);

    /// <summary>Вместе с источником питания Windows меняет и яркость; только что показанное сообщение о зарядке такая перемена не закрывает.</summary>
    public void ShowBrightness(double now)
    {
        if (_hud != IslandMode.Battery || now > _hudUntil - BatteryDuration + 0.5) ShowHud(IslandMode.Brightness, now + VolumeDuration);
    }

    public void ShowBattery(double now) => ShowHud(IslandMode.Battery, now + BatteryDuration);

    /// <param name="duration">Бесконечность — пока не попросят убрать: на звонок ещё не ответили.</param>
    public void ShowPeek(double now, double duration = PeekDuration) => ShowHud(IslandMode.Peek, now + duration);

    /// <summary>Сообщению нужно остаться хотя бы до этого времени. Если его уже сменила громкость, оно не вернётся.</summary>
    public void ExtendPeek(double until)
    {
        if (_hud == IslandMode.Peek && CanShowPeek) _hudUntil = Math.Max(_hudUntil, until);
    }

    /// <summary>Сообщение под курсором: пока его читают, оно не уйдёт.</summary>
    public bool IsReadingPeek => HoldsPeek && IsPointerOver && Mode == IslandMode.Peek;

    /// <summary>Сообщение прочитали и щёлкнули по нему.</summary>
    public void HidePeek() => _hudUntil = double.NegativeInfinity;

    void ShowHud(IslandMode kind, double until)
    {
        if (CanShowPeek) (_hud, _hudUntil) = (kind, until);
    }

    public void ShowTimerDone(double now) => _doneUntil = now + TimerDoneDuration;

    /// <summary>Время вышло, пока острова на экране не было, а теперь он выходит с другим: того, с чем он вышел, старый сигнал закрыть не должен.</summary>
    public void ForgetTimerDone() => _doneUntil = double.NegativeInfinity;

    public void PointerEnter(double now)
    {
        if (_hidden || IsPointerOver) return;
        IsPointerOver = true;
        _closeAt = Never;
        if (_panelOpen || _isDropping || IsReadingPeek) return;
        if (OpensOnHover) _openAt = now + (LetsClicksThrough ? CoveredHoverDelay : HoverDelay);
        // Сигнал или сообщение не исчезнет под курсором, который за ним и пришёл.
        double until = now + CoveredHoverDelay;
        if (now < _hudUntil) _hudUntil = Math.Max(_hudUntil, until);
        if (now < _doneUntil) _doneUntil = Math.Max(_doneUntil, until);
    }

    /// <summary>
    /// Курсор над тем, за что тянут или щёлкают: раскрывшаяся карточка выскочила бы прямо из-под руки. Стоит сойти с этого места, и ожидание начинается сначала.
    /// Если остров и не собирался раскрываться, например карточку только что закрыли, ничего не меняется.
    /// </summary>
    /// <returns>true, если остров теперь снова ждёт.</returns>
    public bool Linger(bool isPaused, double now)
    {
        if (isPaused && _openAt != Never) (_openAt, _isPaused) = (Never, true);
        if (isPaused || !_isPaused) return false;
        (_openAt, _isPaused) = (now + (LetsClicksThrough ? CoveredHoverDelay : HoverDelay), false);
        return true;
    }

    /// <summary>Курсор перешёл на другую часть острова, и раскрыться должно другое: ожидание начинается сначала. Если остров и не собирался раскрываться, ничего не меняется.</summary>
    public void Restart(double now)
    {
        if (_openAt != Never) _openAt = now + (LetsClicksThrough ? CoveredHoverDelay : HoverDelay);
    }

    public void PointerLeave(double now)
    {
        if (!IsPointerOver) return;
        IsPointerOver = _isPaused = false;
        _openAt = Never;
        if (_panelOpen && !_isHeld) _closeAt = Math.Max(now + CloseDelay, _readUntil);
    }

    /// <summary>Пока в острове печатают, панель не закрывается, где бы ни был курсор.</summary>
    /// <param name="delay">
    /// Сколько панель остаётся на экране потом, если курсора над ней нет. Результат успеют прочесть и тогда, когда курсор с неё уйдёт сразу: карточка,
    /// которая стала ниже, может выскользнуть из-под него сама.
    /// </param>
    public void Hold(bool isHeld, double now, double delay = CloseDelay)
    {
        if (isHeld == _isHeld || !_panelOpen) return;
        _isHeld = isHeld;
        _readUntil = isHeld ? double.NegativeInfinity : now + Math.Min(delay, ResultDelay);
        _closeAt = isHeld || IsPointerOver ? Never : now + delay;
    }

    /// <summary>Щелчок по свёрнутому острову раскрывает его сразу.</summary>
    public void Click()
    {
        if (_hidden || _panelOpen || _isDropping) return;
        // Остров мог появиться прямо под неподвижным курсором, и тогда о курсоре мы узнаём только из щелчка.
        IsPointerOver = true;
        Open();
    }

    /// <summary>
    /// Раскрывает остров по клавише, а уже раскрытый оставляет на экране ещё ненадолго. Курсора над ним нет, поэтому, если мышь не придёт
    /// и в острове не печатают, закроется он сам.
    /// </summary>
    /// <param name="duration">Сколько карточка ждёт мыши.</param>
    public void OpenByKey(double now, double duration = GlanceDuration)
    {
        if (_hidden || _isDropping) return;
        if (!_panelOpen) Open();
        if (!IsPointerOver && !_isHeld) _closeAt = now + duration;
    }

    /// <summary>Сворачивает панель, даже если курсор ещё над ней. Снова она раскроется по щелчку или после возвращения курсора.</summary>
    public void Close()
    {
        _panelOpen = _isHeld = _isPaused = false;
        _openAt = _closeAt = Never;
        _readUntil = double.NegativeInfinity;
    }

    void Open()
    {
        (_panelOpen, _isPaused) = (true, false);
        _openAt = Never;
        // Панель показывает всё сама, поэтому краткие сообщения после неё уже не нужны.
        _doneUntil = _hudUntil = double.NegativeInfinity;
    }

    /// <summary>Пересчитывает режим на момент <paramref name="now"/>.</summary>
    public IslandMode Update(double now)
    {
        if (IsReadingPeek)
        {
            (_openAt, _isPaused) = (Never, false); // курсор мог прийти раньше сообщения, и карточка раскрылась бы поверх него
            if (_hudUntil > double.NegativeInfinity) _hudUntil = Math.Max(_hudUntil, now + ReadDelay);
        }
        if (now >= _openAt) Open();
        if (now >= _closeAt) (_panelOpen, _closeAt) = (false, Never);

        _isAwaited = now < _awaitedUntil;
        double mediaUntil = _playing ? Never : _pausedAt + PausedDuration;
        bool showMedia = _hasMedia && now < mediaUntil;

        Mode = _hidden ? IslandMode.Hidden
            : _isDropping ? IslandMode.Drop
            : _panelOpen ? IslandMode.Panel
            : now < _doneUntil ? IslandMode.TimerDone
            : now < _hudUntil ? _hud
            : _jobActive ? IslandMode.Job
            : showMedia ? IslandMode.Media
            : _timerActive ? IslandMode.Timer
            : IslandMode.Rest;

        NextChange = Math.Min(_openAt, _closeAt);
        foreach (double until in (ReadOnlySpan<double>)[_doneUntil, _hudUntil, _awaitedUntil, showMedia ? mediaUntil : Never])
            if (until > now) NextChange = Math.Min(NextChange, until);
        return Mode;
    }
}
