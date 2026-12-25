using System.Numerics;
using Island.Core;
using Island.Interop;
using Island.Rendering;
using Windows.UI.Composition;

namespace Island.Views;

/// <summary>
/// Плеер, как на образце concept/player.png: обложка с названием, полоса трека и пять значков. У прямого эфира перематывать нечего: полосы нет, и карточка ниже на её строку.
/// </summary>
sealed class PlayerCard : Card
{
    public const float CoverSize = 74;
    const float CoverSide = 23, TextLeft = CoverSide + CoverSize + 22, BarsHeight = 15, BarsRight = Width - 32, BarWidth = 2.5f, BarGap = 2.9f;
    const float SeekMiddle = 124, TimeLeft = 27, TimeGap = 13, ButtonsMiddle = 178, ButtonStep = 76.5f, FullHeight = 230, SeekRow = 44;
    /// <summary>Столько секунд на месте исполнителя написано, куда теперь идёт звук.</summary>
    const double NoticeTime = 2.5;
    /// <summary>Столько секунд строка перемотки ещё стоит без дела: между двумя треками плеер на миг не знает длительности, и кнопки прыгали бы под рукой.</summary>
    const double FoldDelay = 1.2;
    static readonly Vector2 s_button = new(64, 60);
    static readonly TextStyle s_time = TextStyle.Counter(14);

    readonly IMediaService _media;
    readonly ISoundDevices _devices;
    readonly IFavorites _favorites;
    readonly PictureView _cover;
    readonly TextLabel _title, _artist, _elapsed, _remaining;
    readonly SeekBar _seek;
    readonly ContainerVisual _row; // пять кнопок: без полосы трека они поднимаются все вместе
    readonly GlyphButton _star, _back, _play, _forward, _device;
    Visual _playGlyph = null!, _pauseGlyph = null!;
    (string Title, string Artist) _track;
    string _shownDevice = "";
    double _noticeUntil = double.NegativeInfinity;
    double _endlessAt = Never; // когда пропала длительность
    bool _isOpen;

    public PlayerCard(Painter painter, IMediaService media, ISoundDevices devices, IFavorites favorites) : base(painter, FullHeight)
    {
        (_media, _devices, _favorites) = (media, devices, favorites);
        _cover = new(painter, new(CoverSide), CoverSize, 13);
        Add(_cover.Visual);
        float barsLeft = BarsRight - Equalizer.TotalWidth(BarWidth, BarGap);
        _title = Label(TextStyle.Title, TextLeft, 34, barsLeft - 14 - TextLeft, 26);
        _artist = Label(TextStyle.Subtitle, TextLeft, 57, BarsRight - TextLeft, 25);
        Equalizer = new(painter, new(barsLeft, 48 - BarsHeight / 2), BarWidth, BarGap, BarsHeight);
        Equalizer.SetColor(Palette.Quiet);
        Add(Equalizer.Visual);

        _elapsed = Label(s_time, TimeLeft, SeekMiddle - 10, 80, 20);
        _remaining = Label(s_time, Width - TimeLeft - 80, SeekMiddle - 10, 80, 20, TextAlignment.Right);
        _seek = Add(new SeekBar(painter, fraction =>
        {
            if (media.Current is { } current) media.Seek(current.Duration * fraction);
        }));

        _row = painter.Compositor.CreateContainerVisual();
        Add(_row);
        _star = Button(-2, 25, () =>
        {
            if (media.Current is not { } current) return;
            string answer = favorites.Toggle(Favorite.Of(current)) switch
            {
                true => "Сохранено. Список — правый щелчок по звезде",
                false => "Больше не в любимых",
                null => "Не сохранено: список открыт в другой программе",
            };
            _star!.Pop();
            Say!(Icons.Star, answer);
        });
        _back = Button(-1, 0, media.Previous, brush => new PlayerGlyphs(painter.Compositor, brush, s_button / 2).Skip(isBack: true));
        _play = Button(0, 0, media.TogglePlayPause, brush =>
        {
            var glyphs = new PlayerGlyphs(painter.Compositor, brush, s_button / 2);
            var both = painter.Compositor.CreateContainerVisual();
            both.Children.InsertAtTop(_playGlyph = glyphs.Play());
            both.Children.InsertAtTop(_pauseGlyph = glyphs.Pause());
            return both;
        });
        _forward = Button(1, 0, media.Next, brush => new PlayerGlyphs(painter.Compositor, brush, s_button / 2).Skip(isBack: false));
        _device = Button(2, 33, devices.Next);

        GlyphButton Button(int place, float glyph, Action click, Func<CompositionBrush, Visual>? draw = null)
        {
            var button = Register(new GlyphButton(painter, PlaceOf(place), s_button, glyph, click, draw));
            _row.Children.InsertAtTop(button.Visual);
            return button;
        }
    }

    static Vector2 PlaceOf(int place) => new(Width / 2 + place * ButtonStep, ButtonsMiddle);

    /// <summary>У прямого эфира её нет.</summary>
    bool HasDuration => _media.Current is { Duration.Ticks: > 0 };

    /// <summary>Убирает строку перемотки или возвращает её. Пока карточки не видно, всё сразу встаёт на место.</summary>
    void Fold(bool isFolded)
    {
        float height = FullHeight - (isFolded ? SeekRow : 0);
        if (height == Height) return;
        Height = height;
        var shift = new Vector2(0, height - FullHeight);
        if (_isOpen) Painter.Compositor.Spring(_row, "Offset", new(shift, 0), isFolded ? SpringSettings.Collapse : SpringSettings.Expand);
        else
        {
            _row.StopAnimation("Offset");
            _row.Offset = new(shift, 0);
        }
        GlyphButton[] buttons = [_star, _back, _play, _forward, _device];
        for (int i = 0; i < buttons.Length; i++) buttons[i].Follow(PlaceOf(i - 2) + shift);
    }

    public override Equalizer Equalizer { get; }

    public override void Open(double now)
    {
        _devices.Load();
        _favorites.Reload(); // трек могли вычеркнуть из файла, и звезда гореть не должна
        (_shownDevice, _noticeUntil, _endlessAt) = (_devices.Current?.Name ?? "", double.NegativeInfinity, double.NegativeInfinity);
        Fold(!HasDuration);
        _isOpen = true;
    }

    public override void Close() => _isOpen = false;

    /// <summary>Колесо над плеером меняет громкость: за этим к нему чаще всего и тянутся.</summary>
    public required Action<int> ChangeVolume { get; init; }

    /// <summary>Короткий ответ у нижнего края карточки.</summary>
    public required Action<string, string> Say { get; init; }
    /// <summary>Показать все любимые треки.</summary>
    public required Action OpenFavorites { get; init; }

    public override void RightClick(Control? control)
    {
        if (control == _star) OpenFavorites();
    }

    public override void Scroll(int steps) => ChangeVolume(-steps);

    public override double Update(double now)
    {
        var media = _media.Current;
        var track = (media?.Title ?? "", media?.Artist ?? "");
        if (track != _track)
        {
            _track = track;
            _seek.Cancel();
        }
        _cover.Set(media?.Cover, Icons.Music);
        _title.Set(media?.Title ?? "Ничего не играет", Palette.Ink);

        // Звук переключили, здесь или в самой Windows: на пару секунд написано, куда.
        var device = _devices.Current;
        if (device is { Name: var name } && name != _shownDevice)
        {
            if (_shownDevice.Length > 0) _noticeUntil = now + NoticeTime;
            _shownDevice = name;
        }
        bool hasNotice = now < _noticeUntil;
        _artist.Set(hasNotice ? _shownDevice : media is null ? "Включите музыку" : media.Artist, Palette.Quiet);

        _star.Set(Icons.Star, media is not null && _favorites.Items.Contains(Favorite.Of(media)) ? Palette.Ink : Palette.Quiet, media is not null);
        _back.Set("", Palette.Ink, media is { CanPrevious: true });
        bool isPlaying = media is { IsPlaying: true };
        (_playGlyph.IsVisible, _pauseGlyph.IsVisible) = (!isPlaying, isPlaying);
        _play.Set("", Palette.Ink, media is { CanPlayPause: true });
        _forward.Set("", Palette.Ink, media is { CanNext: true });
        _device.Set(Icons.For(device?.Kind ?? default), Palette.Quiet, _devices.CanSwitch);

        double next = hasNotice ? _noticeUntil : Never;
        bool hasDuration = HasDuration;
        _seek.Show(hasDuration);
        if (hasDuration) _endlessAt = Never;
        else if (_endlessAt == Never) _endlessAt = now;
        Fold(!hasDuration && (!_isOpen || now >= _endlessAt + FoldDelay));
        if (!hasDuration)
        {
            if (now < _endlessAt + FoldDelay) next = Math.Min(next, _endlessAt + FoldDelay);
            _elapsed.Set("", Palette.Quiet);
            _remaining.Set("", Palette.Quiet);
            return next;
        }
        var position = _seek.Dragged is { } fraction ? media!.Duration * fraction : media!.PositionAt(now);
        // Полоса занимает место между двумя временами. Ширина у них по самому длинному, иначе она вздрагивала бы на десятой минуте.
        string longest = TimeText.Elapsed(media.Duration);
        float left = TimeLeft + Painter.MeasureDigits(longest, s_time) + TimeGap, right = Width - TimeLeft - Painter.MeasureDigits("-" + longest, s_time) - TimeGap;
        _seek.Place(new(left, SeekMiddle - SeekBar.Height / 2), right - left);
        _seek.Set((float)(position / media.Duration), media.CanSeek);
        _elapsed.Set(TimeText.Elapsed(position), Palette.Quiet);
        _remaining.Set("-" + TimeText.Remaining(media.Duration - position), Palette.Quiet);
        // Край полосы ползёт примерно на пиксель в секунду: четырёх обновлений хватает, чтобы шагов не было видно.
        return media.IsPlaying && position < media.Duration ? Math.Min(next, now + 0.25) : next;
    }
}
