using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Island.Core;
using Island.Interop;
using Windows.Foundation;
using Windows.Media;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;
using SessionManager = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager;
using Status = Windows.Media.Control.GlobalSystemMediaTransportControlsSessionPlaybackStatus;

namespace Island.Services;

/// <summary>
/// Что играет, по данным Windows. Состояние системы читается в фоне и строго по очереди (<see cref="ReadAsync"/>); команды плееру
/// и загрузка обложки идут параллельно и полей фонового чтения не трогают. Состояние самой службы меняется только в потоке
/// интерфейса, поэтому блокировок здесь нет.
/// События системы лишь помечают, что устарело: их пачки сливаются в одно чтение.
/// </summary>
internal sealed class MediaService : IMediaService, IDisposable
{
    /// <summary>Сколько новый трек ждёт свою обложку, прежде чем показаться без неё.</summary>
    const double CoverGrace = 0.3;
    /// <summary>Сколько прежняя обложка у нового трека считается неубранной старой, а не общей для обоих.</summary>
    const double CoverDoubt = 3;
    /// <summary>Сколько после перемотки плеер может ещё присылать старое место.</summary>
    const double SeekSettle = 1;
    /// <summary>Расхождение, которого на полосе прогресса не видно.</summary>
    const double PositionTolerance = 0.5;
    const int NotReady = unchecked((int)0x80070015);
    static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(5);
    /// <summary>Сколько ждать, что о себе расскажет сам новый сеанс, см. <see cref="Player"/>.</summary>
    static readonly TimeSpan Calm = TimeSpan.FromMilliseconds(120);

    [Flags]
    enum Stale { Nothing = 0, State = 1, Track = 2, Sessions = 4 }

    readonly record struct Track(string Title, string Artist, string Album);
    sealed record Reading(Session Session, string App, bool IsPlaying, double Rate, bool CanPlayPause, bool CanToggle, bool CanNext, bool CanPrevious, bool CanSeek, bool CanRepeat, MediaRepeat Repeat,
        MediaTimeline Timeline, Track? Track, IRandomAccessStreamReference? Thumbnail);

    readonly SemaphoreSlim _signal = new(0);
    int _stale;
    bool _disposed;

    // Эти поля трогает только фоновое чтение, а после него — Disconnect.
    SessionManager? _manager;
    List<Player> _players = []; // первым идёт тот, который текущим считает Windows
    volatile Player? _followed; // смотрят на него и события плееров
    string? _followedApp;
    bool _followedPlays;
    Task _reading = Task.CompletedTask;

    // Остальное — только поток интерфейса.
    Reading? _last;
    int _failures;
    double _retryAt;

    Track _track;
    Cover? _cover, _oldCover, _doubted;
    string _oldAlbum = "";
    double _trackSince, _holdUntil, _settleUntil;
    CancellationTokenSource? _coverLoad;

    MediaTimeline? _timeline;
    TimeSpan _position;
    double _positionTime, _rate, _seekUntil;
    DateTimeOffset _seekedAt;
    bool _playing;
    readonly TrackLoop _loop = new(); // повтор, которого сам плеер не умеет

    public MediaSnapshot? Current { get; private set; }
    public bool IsLooping => _loop.IsOn;
    public event Action? Changed;

    /// <summary>Подключается к системе. Вызывать один раз, в потоке интерфейса; что играет, сообщит <see cref="Changed"/>.</summary>
    // async void: ошибка в самом приложении должна быть видна, а не остаться в забытой задаче.
    public async void Start()
    {
        await RefreshAsync(Stale.Sessions);
        while (!_disposed)
        {
            double wakeAt = double.PositiveInfinity;
            foreach (double time in (ReadOnlySpan<double>)[_retryAt, _holdUntil, _settleUntil, _seekUntil, _doubted is null ? 0 : _trackSince + CoverDoubt])
                if (time > 0) wakeAt = Math.Min(wakeAt, time);
            wakeAt = Math.Min(wakeAt, JumpAt);

            if (double.IsInfinity(wakeAt)) await _signal.WaitAsync();
            else await _signal.WaitAsync(TimeSpan.FromSeconds(Math.Max(0, wakeAt - Clock.Now) + 0.001));
            if (_disposed) return;
            var stale = (Stale)Interlocked.Exchange(ref _stale, 0);
            // После сбоя связи с системой нет, и до назначенной попытки делать нечего.
            if (_retryAt > 0) stale = Clock.Now >= _retryAt ? Stale.Sessions : Stale.Nothing;
            if (stale != Stale.Nothing) await RefreshAsync(stale);
            else Apply(_last);
            if (!_disposed) TurnBack(); // только теперь: плеер мог сообщить, что давно стоит на паузе
        }
    }

    /// <summary>Возвращает в начало трек, который вот-вот кончится, если его повторяют.</summary>
    void TurnBack()
    {
        double now = Clock.Now, late = now - JumpAt;
        if (late < 0) return;
        if (late < TrackLoop.TooLate)
        {
            _loop.Jumped(now);
            Seek(TimeSpan.Zero);
            return;
        }
        _loop.Stop();
        if (Current is not null && _holdUntil == 0) Show(CreateSnapshot());
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _coverLoad?.Cancel();
        _reading.ContinueWith(_ => Disconnect(), TaskScheduler.Default);
        _signal.Release();
    }

    void Mark(Stale what)
    {
        if (Interlocked.Or(ref _stale, (int)what) == 0) _signal.Release();
    }

    async Task RefreshAsync(Stale stale)
    {
        if (_disposed) return;
        Reading? reading;
        try
        {
            var read = Task.Run(() => ReadAsync(stale));
            _reading = read;
            reading = await read;
            (_failures, _retryAt) = (0, 0);
        }
        catch (Exception)
        {
            // Плеер или служба Windows могут исчезнуть посреди вызова, и CsWinRT превращает коды их ошибок в исключения самых разных типов.
            // Лечение одно: подключиться с начала. Первые две неудачи не видны на экране, дальше попытки всё реже, чтобы не тратить процессор впустую.
            if (_disposed) return;
            _failures++;
            _retryAt = Clock.Now + Math.Min(0.1 * Math.Pow(4, _failures - 1), 15);
            await (_reading = Task.Run(Disconnect));
            if (_failures < 3) return;
            reading = null;
        }
        if (!_disposed) Apply(reading);
    }

    // ---- Фон: чтение системы ----

    async Task<Reading?> ReadAsync(Stale stale)
    {
        if (_manager is null)
        {
            _manager = await SessionManager.RequestAsync().AsTask().WaitAsync(CallTimeout);
            _manager.SessionsChanged += OnSessionsChanged;
            _manager.CurrentSessionChanged += OnSystemSessionChanged;
            stale |= Stale.Sessions;
        }
        if (stale.HasFlag(Stale.Sessions)) ListSessions(_manager);
        if (_players.Exists(player => !player.IsKnown))
        {
            await Task.Delay(Calm);
            foreach (var silent in _players) silent.Ask();
        }

        // Если не играет никто, остаётся тот, кого слушали последним: только что открытый плеер Windows объявляет текущим, даже пока он молчит.
        var player = _players.Find(IsPlaying) ?? _players.Find(IsFollowed) ?? _players.FirstOrDefault();
        if (player != _followed)
        {
            Follow(player);
            stale |= Stale.Track;
        }
        if (player is null) return null;

        var (playback, timeline) = (player.Playback!, player.Timeline);
        bool isPlaying = _followedPlays = IsPlaying(player);
        Track? track = null;
        IRandomAccessStreamReference? thumbnail = null;
        if (stale.HasFlag(Stale.Track)) (track, thumbnail) = await ReadTrackAsync(player.Session);

        return new Reading(player.Session, player.App, isPlaying, playback.Rate, CanPlayPause: playback.CanToggle || (isPlaying ? playback.CanPause : playback.CanPlay),
            playback.CanToggle, playback.CanNext, playback.CanPrevious, playback.CanSeek, playback.CanRepeat, playback.Repeat, timeline, track, thumbnail);
    }

    /// <summary>Что плеер сообщил о себе.</summary>
    sealed record Playback(Status Status, double Rate, bool CanToggle, bool CanPlay, bool CanPause, bool CanNext, bool CanPrevious, bool CanSeek, bool CanRepeat, MediaRepeat Repeat);

    /// <summary>
    /// Сеанс плеера и последнее, что он сообщил. Спрашивать сеанс, когда вздумается, нельзя: обновляя состояние, Windows уничтожает прежний объект
    /// без всякой блокировки, и взятая в тот же миг ссылка ведёт в освобождённую память. Через минуты сборщик мусора освобождал её второй раз, и остров падал
    /// с порчей кучи (GetPlaybackInfo и GetTimelineProperties в Windows.Media.MediaControl.dll, сборка 26100). Но пока идёт событие об изменении, сеанс
    /// уже не меняется, поэтому состояние читается только там.
    /// </summary>
    sealed class Player
    {
        readonly MediaService _owner;
        volatile Playback? _playback;
        volatile StrongBox<MediaTimeline>? _timeline;
        // Сами последние объекты Windows: пока остров их держит, они не исчезнут и посреди чужого вызова.
        volatile object? _lastInfo, _lastTimeline;

        public Player(MediaService owner, Session session)
        {
            (_owner, Session, App) = (owner, session, session.SourceAppUserModelId);
            session.PlaybackInfoChanged += OnPlaybackChanged;
            session.TimelinePropertiesChanged += OnTimelineChanged;
        }

        public Session Session { get; }
        public string App { get; }
        public Playback? Playback => _playback;
        public MediaTimeline Timeline => _timeline!.Value;

        /// <summary>Сообщил ли он уже всё, что нужно.</summary>
        public bool IsKnown => _playback is not null && _timeline is not null;

        /// <summary>
        /// Спрашивает о том, о чём сеанс ещё не сообщал: например, музыка уже играла, когда остров запустили. Это единственное чтение вне события, поэтому
        /// сначала ждут: если сеанс за это время промолчал, меняться ему сейчас незачем.
        /// </summary>
        public void Ask()
        {
            if (_playback is null) ReadPlayback();
            if (_timeline is null) ReadTimeline();
        }

        public void Forget()
        {
            MediaService.Forget(() => Session.PlaybackInfoChanged -= OnPlaybackChanged);
            MediaService.Forget(() => Session.TimelinePropertiesChanged -= OnTimelineChanged);
        }

        void OnPlaybackChanged(Session sender, PlaybackInfoChangedEventArgs args)
        {
            MediaService.Forget(ReadPlayback); // плеер мог уже закрыться; о нём скажет и сам список
            _owner.Mark(Stale.State);
        }

        void OnTimelineChanged(Session sender, TimelinePropertiesChangedEventArgs args)
        {
            MediaService.Forget(ReadTimeline);
            if (_owner._followed == this) _owner.Mark(Stale.State);
        }

        void ReadPlayback()
        {
            if (Session.GetPlaybackInfo() is not { } info)
            {
                _playback ??= new(Status.Closed, 1, false, false, false, false, false, false, false, default); // Windows и сама ничего о нём не знает: остальным плеерам это не мешает
                return;
            }
            var controls = info.Controls;
            _playback = new(info.PlaybackStatus, info.PlaybackRate is > 0 and < 100 and var rate ? rate : 1, // иногда приходит ноль, хотя трек играет
                controls.IsPlayPauseToggleEnabled, controls.IsPlayEnabled, controls.IsPauseEnabled, controls.IsNextEnabled, controls.IsPreviousEnabled, controls.IsPlaybackPositionEnabled,
                controls.IsRepeatEnabled, info.AutoRepeatMode switch { MediaPlaybackAutoRepeatMode.Track => MediaRepeat.Track, MediaPlaybackAutoRepeatMode.List => MediaRepeat.List, _ => MediaRepeat.None });
            _lastInfo = info;
        }

        void ReadTimeline()
        {
            if (Session.GetTimelineProperties() is not { } timeline)
            {
                _timeline ??= new(default);
                return;
            }
            _timeline = new(new(Limit(timeline.StartTime), Limit(timeline.EndTime), Limit(timeline.Position), timeline.LastUpdatedTime));
            _lastTimeline = timeline;
        }
    }

    /// <summary>Прямые эфиры сообщают и «бесконечность», на которой дальнейшие вычисления переполнились бы.</summary>
    static TimeSpan Limit(TimeSpan time) => TimeSpan.FromTicks(Math.Clamp(time.Ticks, -TimeSpan.TicksPerDay * 365, TimeSpan.TicksPerDay * 365));

    static async Task<(Track, IRandomAccessStreamReference?)> ReadTrackAsync(Session session)
    {
        try
        {
            var properties = await session.TryGetMediaPropertiesAsync().AsTask().WaitAsync(CallTimeout);
            return (new Track(properties.Title.Trim(), properties.Artist.Trim(), properties.AlbumTitle.Trim()), properties.Thumbnail);
        }
        catch (COMException e) when (e.HResult == NotReady)
        {
            return (new Track("", "", ""), null); // плеер открыт, но о треке ещё ничего не сообщил
        }
    }

    /// <summary>Объект упавшего плеера продолжает отвечать «играет», поэтому верить можно только сеансам из свежего списка.</summary>
    void ListSessions(SessionManager manager)
    {
        List<Session> sessions = [.. manager.GetSessions()];
        // Текущий сеанс Windows отдаёт отдельным объектом, который не равен ни одному из списка, поэтому он узнаётся по приложению.
        string? system = manager.GetCurrentSession()?.SourceAppUserModelId;
        var known = _players;
        _players = [.. sessions.Select(session => known.Find(player => player.Session == session) ?? new(this, session)).OrderBy(player => player.App != system)];
        foreach (var gone in known.Except(_players)) gone.Forget();
    }

    /// <summary>Changing — короткое состояние между треками. Кнопка из-за него мигать не должна.</summary>
    bool IsPlaying(Player player) => player.Playback!.Status switch
    {
        Status.Playing => true,
        Status.Changing => IsFollowed(player) && _followedPlays,
        _ => false,
    };

    /// <summary>По программе, а не по объекту: после любого изменения списка Windows отдаёт новые объекты и для прежних плееров.</summary>
    bool IsFollowed(Player player) => player.App == _followedApp;

    void Follow(Player? player)
    {
        if (_followed is { } old) Forget(() => old.Session.MediaPropertiesChanged -= OnTrackChanged);
        if (player?.App != _followedApp) _followedPlays = false;
        (_followed, _followedApp) = (player, player?.App);
        if (player is not null) player.Session.MediaPropertiesChanged += OnTrackChanged;
    }

    void Disconnect()
    {
        Follow(null);
        foreach (var player in _players) player.Forget();
        if (_manager is { } manager)
        {
            Forget(() => manager.SessionsChanged -= OnSessionsChanged);
            Forget(() => manager.CurrentSessionChanged -= OnSystemSessionChanged);
        }
        (_manager, _players) = (null, []);
    }

    /// <summary>Обращение к объекту, владелец которого мог уже умереть: ошибка здесь означает, что ни отписываться, ни спрашивать не у кого.</summary>
    static void Forget(Action call)
    {
        try { call(); }
        catch (Exception) { }
    }

    void OnSessionsChanged(SessionManager sender, SessionsChangedEventArgs args) => Mark(Stale.Sessions);
    void OnSystemSessionChanged(SessionManager sender, CurrentSessionChangedEventArgs args) => Mark(Stale.Sessions);
    void OnTrackChanged(Session sender, MediaPropertiesChangedEventArgs args) => Mark(Stale.Track);

    // ---- Поток интерфейса: состояние ----

    void Apply(Reading? reading)
    {
        double now = Clock.Now;
        if (reading?.App != _last?.App) // не объекты сеансов, см. IsFollowed
        {
            _coverLoad?.Cancel();
            (_coverLoad, _cover, _oldCover, _doubted, _track, _timeline) = (null, null, null, null, default, null);
            _trackSince = _holdUntil = _settleUntil = _seekUntil = 0;
            _seekedAt = default;
            _loop.Stop();
        }
        else if (_last is not null && reading is not null && _settleUntil == 0 && now - _trackSince > 1
            && (_last.Timeline.Duration - reading.Timeline.Duration).Duration() > TimeSpan.FromSeconds(2))
        {
            // Браузеры при смене трека сначала сообщают его длительность и паузу и лишь потом название:
            // без этой задержки у прежнего трека на мгновение появлялась бы чужая полоса.
            _settleUntil = now + CoverGrace;
        }
        if (reading is null)
        {
            _last = null;
            if (Current is not null) Show(null);
            return;
        }
        _last = reading with { Track = null, Thumbnail = null };

        if (reading.Track is { } track) UpdateTrack(track, reading.Thumbnail, now);
        _loop.Follow(reading.Timeline.Duration);
        UpdatePosition(reading, now);
        Publish(now);
    }

    void UpdateTrack(Track track, IRandomAccessStreamReference? thumbnail, double now)
    {
        // Исполнитель иногда приходит чуть позже названия, это ещё тот же трек.
        bool isNew = _trackSince == 0 || track.Title != _track.Title || (track.Artist != _track.Artist && now - _trackSince > 1);
        if (isNew)
        {
            if (_cover is not null) (_oldCover, _oldAlbum) = (_cover, _track.Album);
            _cover = null;
            _trackSince = now;
            (_settleUntil, _seekUntil, _seekedAt) = (0, 0, default);
            _loop.Stop();
            // Срок не продлевается: при быстром перелистывании названия должны сменяться.
            if (_holdUntil == 0) _holdUntil = now + CoverGrace;
        }
        _track = track;

        _coverLoad?.Cancel();
        _coverLoad = null;
        if (thumbnail is null) UpdateCover(null, now);
        else LoadCover(thumbnail);
    }

    async void LoadCover(IRandomAccessStreamReference thumbnail)
    {
        using var load = new CancellationTokenSource(CallTimeout);
        _coverLoad = load;
        var cover = await Task.Run(() => CoverDecoder.DecodeAsync(thumbnail, load.Token));
        if (_coverLoad != load) return; // уже нужна другая обложка
        _coverLoad = null;
        if (_disposed) return;

        UpdateCover(cover, Clock.Now);
        _signal.Release(); // показать и пересчитать сроки ожидания
    }

    void UpdateCover(Cover? cover, double now)
    {
        _doubted = null;
        // Та же картинка — тот же объект: по нему видно, что перерисовывать обложку не нужно.
        if (SamePicture(cover, _cover)) cover = _cover;
        if (SamePicture(cover, _oldCover))
        {
            cover = _oldCover;
            bool sameAlbum = _track.Album.Length > 0 && _track.Album == _oldAlbum;
            if (!sameAlbum && now < _trackSince + CoverDoubt) (_doubted, cover) = (cover, null);
        }
        if (cover is null && _cover is not null && _holdUntil == 0) _holdUntil = now + CoverGrace;
        _cover = cover;
    }

    static bool SamePicture(Cover? a, Cover? b) => a is not null && b is not null && a.Pixels.AsSpan().SequenceEqual(b.Pixels);

    void UpdatePosition(Reading reading, double now)
    {
        var expected = ExpectedPosition(now);
        bool isNew = _timeline is not { } known || (known.Position, known.Updated) != (reading.Timeline.Position, reading.Timeline.Updated);
        if (isNew && !IsBeforeSeek(reading, expected, now))
        {
            _timeline = reading.Timeline;
            _position = reading.Timeline.Position - reading.Timeline.Start;
            _positionTime = now - (reading.IsPlaying ? reading.Timeline.Age(reading.Rate, DateTimeOffset.UtcNow) : 0);
        }
        else if (reading.IsPlaying != _playing || reading.Rate != _rate)
        {
            // О паузе плеер сообщает, а о том, где он остановился, — не всегда.
            (_position, _positionTime) = (expected, now);
        }
        (_playing, _rate) = (reading.IsPlaying, reading.Rate);
        if (now >= _seekUntil) _seekUntil = 0;
    }

    TimeSpan ExpectedPosition(double now) => _playing ? _position + TimeSpan.FromSeconds((now - _positionTime) * _rate) : _position;

    /// <summary>Сообщение, которое разминулось с нашей перемоткой: показать его значит дёрнуть полосу назад.</summary>
    bool IsBeforeSeek(Reading reading, TimeSpan expected, double now)
    {
        var timeline = reading.Timeline;
        if (timeline.Updated < _seekedAt && _seekedAt - timeline.Updated < MediaTimeline.LongestTrack) return true;
        return now < _seekUntil && (timeline.Position - timeline.Start - expected).Duration() > TimeSpan.FromSeconds(2);
    }

    void Publish(double now)
    {
        if (_doubted is not null && now >= _trackSince + CoverDoubt) (_cover, _doubted) = (_doubted, null);
        if (now < _settleUntil || (_cover is null && now < _holdUntil)) return;
        _holdUntil = _settleUntil = 0;

        var snapshot = CreateSnapshot();
        if (Current is { } shown
            && shown with { Position = default, PositionTime = 0 } == snapshot with { Position = default, PositionTime = 0 }
            && Math.Abs((shown.PositionAt(now) - snapshot.PositionAt(now)).TotalSeconds) < PositionTolerance) return;
        Show(snapshot);
    }

    MediaSnapshot CreateSnapshot()
    {
        var reading = _last!;
        var duration = reading.Timeline.Duration;
        var position = duration > TimeSpan.Zero && _position > duration ? duration : _position;
        return new MediaSnapshot
        {
            Title = _track.Title.Length > 0 ? _track.Title : L("Без названия", "Untitled"),
            Artist = _track.Artist,
            Cover = _cover,
            App = reading.App,
            IsPlaying = _playing,
            CanPlayPause = reading.CanPlayPause,
            CanNext = reading.CanNext,
            CanPrevious = reading.CanPrevious,
            CanSeek = reading.CanSeek && duration > TimeSpan.Zero,
            CanRepeat = reading.CanRepeat || reading.CanSeek && TrackLoop.Fits(duration),
            Repeat = reading.CanRepeat ? reading.Repeat : _loop.IsFor(duration) ? MediaRepeat.Track : MediaRepeat.None,
            Duration = duration,
            Position = position > TimeSpan.Zero ? position : TimeSpan.Zero,
            PositionTime = _positionTime,
            Rate = _rate,
        };
    }

    void Show(MediaSnapshot? snapshot)
    {
        if (snapshot is null != Current is null || snapshot?.IsPlaying != Current?.IsPlaying) Log.Write("плеер", $"{(snapshot is null ? "нет" : snapshot.IsPlaying ? "играет" : "пауза")}");
        Current = snapshot;
        Changed?.Invoke();
    }

    // ---- Команды ----

    public void TogglePlayPause()
    {
        if (_last is not { } reading) return;
        Send(session => reading.CanToggle ? session.TryTogglePlayPauseAsync()
            : reading.IsPlaying ? session.TryPauseAsync()
            : session.TryPlayAsync());
    }

    public void Next() => Send(session => session.TrySkipNextAsync());

    public void Previous() => Send(session => session.TrySkipPreviousAsync());

    public async void Seek(TimeSpan position)
    {
        if (_disposed || _last is not { CanSeek: true } reading || reading.Timeline.Duration is not { Ticks: > 0 } duration) return;
        position = TimeSpan.FromTicks(Math.Clamp(position.Ticks, 0, duration.Ticks));

        // Многие плееры не сообщают новое место сразу после перемотки, поэтому оно показывается без них.
        double now = Clock.Now;
        (_position, _positionTime, _seekUntil, _seekedAt) = (position, now, now + SeekSettle, DateTimeOffset.UtcNow);
        if (Current is not null && _holdUntil == 0) Show(CreateSnapshot());
        _signal.Release(); // учесть новый срок ожидания

        if (await SendAsync(session => session.TryChangePlaybackPositionAsync((reading.Timeline.Start + position).Ticks))) return;
        // Плеер отказал: вернуться к тому, что он сообщал. И повторять трек перемоткой тогда тоже не выйдет.
        _loop.Stop();
        (_timeline, _seekUntil, _seekedAt) = (null, 0, default);
        Mark(Stale.State);
    }

    /// <summary>Когда вернуть трек в начало; бесконечность, если не нужно.</summary>
    double JumpAt => _playing && _last is { CanRepeat: false, CanSeek: true } reading ? _loop.JumpAt(reading.Timeline.Duration, _position, _positionTime, _rate) : double.PositiveInfinity;

    /// <summary>Если плеер умеет повторять сам, повтор включается в нём, и о перемене он сообщит. Остальных перематывает остров.</summary>
    public void SetRepeat(bool isOn)
    {
        if (_disposed || _last is not { } reading) return;
        if (reading.CanRepeat)
        {
            Send(session => session.TryChangeAutoRepeatModeAsync(isOn ? MediaPlaybackAutoRepeatMode.Track : MediaPlaybackAutoRepeatMode.None));
            return;
        }
        var duration = reading.Timeline.Duration;
        if (!isOn) _loop.Stop();
        else if (reading.CanSeek && TrackLoop.Fits(duration)) _loop.Start(duration);
        else return;
        if (Current is not null && _holdUntil == 0) Show(CreateSnapshot());
        _signal.Release(); // учесть новый срок
    }

    async void Send(Func<Session, IAsyncOperation<bool>> command) => await SendAsync(command);

    async Task<bool> SendAsync(Func<Session, IAsyncOperation<bool>> command)
    {
        if (_disposed || _last?.Session is not { } session) return false;
        try
        {
            return await Task.Run(() => command(session).AsTask());
        }
        catch (Exception)
        {
            // Плеер упал или закрылся. Сообщать о неудаче некому, а список сеансов стоит перечитать.
            Mark(Stale.Sessions);
            return false;
        }
    }
}
