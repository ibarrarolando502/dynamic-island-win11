using System.Numerics;
using Island.Core;
using Island.Interop;
using Island.Rendering;
using Island.Services;
using Windows.UI.Composition;

namespace Island.Views;

// Свёрнутый остров: чёрная капсула, в ней значок или картинка и одна надпись. Уровни показывает такая же тонкая полоса, как в плеере.

/// <summary>
/// То, что остров показывает подолгу. Частей в нём до трёх, и слева направо они всегда идут в одном порядке: музыка или часы, отсчёт, файлы. Внутри части всё стоит вплотную, между частями — просвет,
/// и раскрывается каждая своей карточкой. Под курсором видно, какой: остальные части притихают. За стопку файлов их ещё и забирают.
/// </summary>
abstract class QuietView : View
{
    protected const float Side = 16;
    /// <summary>Просвет между частями. Внутри части он вдвое уже, иначе непонятно, что к чему относится.</summary>
    protected const float PartGap = 18;
    const float PictureSize = 24, PictureTop = (Capsule.CompactHeight - PictureSize) / 2, StackSide = 8;
    /// <summary>Самое большее, сколько частей бывает на острове.</summary>
    const int MaxParts = 3;
    static readonly TextStyle s_count = TextStyle.Counter(13);

    readonly IShelfService? _shelf;
    readonly List<Part> _parts = []; // слева направо, и те, которых сейчас не видно
    readonly Part _main;
    Part? _files;
    PictureView? _back, _front;
    TextLabel? _count;

    /// <param name="shelf">null — файлов здесь не бывает.</param>
    protected QuietView(Painter painter, IShelfService? shelf) : base(painter, new(120, Capsule.CompactHeight))
    {
        _shelf = shelf;
        _main = AddPart(null); // своей карточки у неё нет: чем раскрыться, решает остров, он мог помнить и ту, с которой курсор только что соскользнул
        _main.Show(0);
    }

    /// <summary>Часть острова со своей карточкой.</summary>
    protected sealed class Part(Painter painter, CardKind? card)
    {
        bool _isAside;

        public CardKind? Card => card;
        public ContainerVisual Visual { get; } = painter.Compositor.CreateContainerVisual();
        /// <summary>Где она начинается; бесконечность, если её сейчас нет.</summary>
        public float Left { get; private set; } = float.PositiveInfinity;
        public bool IsShown => Left < float.PositiveInfinity;

        public void Show(float left) => (Left, Visual.IsVisible) = (left, true);
        public void Hide() => (Left, Visual.IsVisible) = (float.PositiveInfinity, false);

        /// <summary>Курсор на другой части.</summary>
        public void SetAside(bool isAside)
        {
            if (isAside == _isAside) return;
            _isAside = isAside;
            painter.Compositor.Fade(Visual, isAside ? Palette.Aside : 1, 120);
        }
    }

    /// <summary>Добавляет часть справа от прежних.</summary>
    protected Part AddPart(CardKind? card)
    {
        var part = new Part(Painter, card);
        _parts.Add(part);
        Add(part.Visual);
        return part;
    }

    /// <summary>
    /// Чья это карточка. Место части начинается посередине просвета перед ней, а у последней тянется до самого края: под курсором капсула чуть шире содержимого.
    /// Когда остров задвинут за край экрана, частей не видно, и метят наугад, поэтому каждой, кроме первой, отдано не меньше трети острова.
    /// </summary>
    /// <returns>null — это первая часть: плеер, календарь или таймер, как обычно.</returns>
    public CardKind? At(Vector2 point, bool isTucked)
    {
        for (int i = _parts.Count - 1, fromRight = 1; i > 0; i--)
        {
            var part = _parts[i];
            if (!part.IsShown) continue;
            float left = isTucked ? MathF.Min(part.Left, Size.X * (MaxParts - fromRight) / MaxParts) : part.Left;
            if (point.X >= left - PartGap / 2) return part.Card;
            fromRight++;
        }
        return _main.Card;
    }

    /// <summary>Показывает, какая часть сейчас раскроется.</summary>
    /// <param name="pointer">Где курсор; null, если он не над островом.</param>
    /// <param name="aimed">Карточка этой части, см. <see cref="At"/>.</param>
    public void Light(Vector2? pointer, CardKind? aimed)
    {
        // Карточку закрыли клавишей, а курсор остался там, где она была: о том, что острова под ним уже нет, Windows скажет чуть позже.
        const float reach = 6;
        bool isPointerOver = pointer is { } at && at.X > -reach && at.X < Size.X + reach && at.Y < Size.Y + reach;
        var lit = _main; // целились в отсчёт, а он кончился: остаётся первая
        foreach (var part in _parts) if (part.IsShown && part.Card == aimed) lit = part;
        foreach (var part in _parts) part.SetAside(isPointerOver && part != lit);
    }

    protected bool HasFiles => _shelf is { Items.Count: > 0 };

    /// <summary>Подгоняет капсулу под содержимое и ставит за ним стопку файлов.</summary>
    /// <param name="right">Где содержимое кончается.</param>
    protected void Fit(float right)
    {
        if (!HasFiles)
        {
            _files?.Hide();
            Resize(new(right + Side, Capsule.CompactHeight));
            return;
        }
        var items = _shelf!.Items;
        if (_files is null)
        {
            _files = AddPart(CardKind.Files);
            _back = new(Painter, new(6, PictureTop + 2), PictureSize - 4, 6);
            _back.Visual.Opacity = 0.5f;
            _front = new(Painter, new(0, PictureTop), PictureSize, 7);
            _count = new(Painter, s_count, new(PictureSize + 10, 0), new(30, Capsule.CompactHeight));
            foreach (var visual in (ReadOnlySpan<Visual>)[_back.Visual, _front.Visual, _count.Visual]) _files.Visual.Children.InsertAtTop(visual);
        }
        bool isMany = items.Count > 1;
        // Пока картинки нет, лежит чистый лист. При запуске их и не загружают: полмегабайта памяти за миниатюру в 24 пикселя — слишком дорого.
        _front!.Set(items[^1].Icon, "", Palette.Paper);
        _back!.Visual.IsVisible = isMany;
        if (isMany) _back.Set(items[^2].Icon, "", Palette.Paper);
        string count = isMany ? $"{items.Count}" : "";
        _count!.Set(count, Palette.Quiet);
        float left = right + PartGap;
        _files.Show(left);
        _files.Visual.Offset = new(Painter.Align(new(left, 0)), 0);
        Resize(new(left + (isMany ? PictureSize + 10 + Painter.MeasureDigits(count, s_count) + 12 : PictureSize + StackSide), Capsule.CompactHeight));
    }

    /// <param name="part">null — первая.</param>
    protected TextLabel Label(TextStyle style, float left, float width, Part? part = null)
    {
        var label = new TextLabel(Painter, style, new(left, 0), new(width, Capsule.CompactHeight));
        Put(label.Visual, part);
        return label;
    }

    /// <param name="part">null — первая.</param>
    protected void Put(Visual visual, Part? part = null) => (part ?? _main).Visual.Children.InsertAtTop(visual);
}

/// <summary>Покой: дата и время, как в настройках Windows.</summary>
sealed class RestView : QuietView
{
    const float DateWidth = 130;
    static readonly TextStyle s_time = TextStyle.Figures(15);

    readonly TextLabel _date, _time;

    /// <param name="shelf">null — файлов здесь не бывает: так часы висят в окне установки.</param>
    public RestView(Painter painter, IShelfService? shelf) : base(painter, shelf)
    {
        _date = Label(TextStyle.Body, Side, DateWidth);
        _time = Label(s_time, 0, 90);
        Update(Clock.Now); // с этого размера остров начинает
    }

    public override double Update(double now)
    {
        var time = WindowsLook.Now;
        string date = WindowsLook.Date(time, isShort: true), clock = WindowsLook.Time(time);
        _date.Set(date, Palette.Quiet);
        _time.Set(clock, Palette.Ink);
        float left = Side + MathF.Min(Painter.Measure(date, TextStyle.Body), DateWidth) + 8;
        _time.Place(new(left, 0));
        Fit(left + Painter.MeasureDigits(clock, s_time));
        return TimeText.NextMinute(now, time);
    }
}

/// <summary>Музыка: обложка и визуализатор. Название видно пару секунд, когда трек сменился. Если идёт таймер, остаток стоит за ними отдельной частью.</summary>
sealed class MediaView : QuietView
{
    const float CoverSize = 26, Inset = (Capsule.CompactHeight - CoverSize) / 2, TitleLeft = Inset + CoverSize + 10, MaxTextWidth = 190, BarWidth = 2.5f, BarGap = 2.5f, BarHeight = 15;
    /// <summary>Просвет между обложкой и полосами, когда надписи нет. Одна на острове, музыка стоит вольно, а рядом с отсчётом или файлами собирается вместе.</summary>
    const float Loose = 34, Tight = 9;
    const double TitleTime = 4;
    /// <summary>Столько секунд название ещё видно, когда курсор ушёл.</summary>
    const double LeaveTime = 1;
    static readonly TextStyle s_time = TextStyle.Counter(15);

    readonly IMediaService _media;
    readonly Countdown _timer;
    readonly PictureView _cover;
    readonly TextLabel _title, _remaining;
    readonly Equalizer _equalizer;
    readonly Part _countdown;
    string _track = "", _short = "";
    double _titleUntil = double.NegativeInfinity;

    public MediaView(Painter painter, IShelfService shelf, IMediaService media, Countdown timer) : base(painter, shelf)
    {
        (_media, _timer) = (media, timer);
        _cover = new(painter, new(Inset), CoverSize, 7);
        _title = Label(TextStyle.Strong, TitleLeft, MaxTextWidth);
        _equalizer = new(painter, default, BarWidth, BarGap, BarHeight);
        _equalizer.SetColor(Palette.Quiet);
        Put(_cover.Visual);
        Put(_equalizer.Visual);
        _countdown = AddPart(CardKind.Timer); // раньше файлов: они всегда последние
        _remaining = Label(s_time, 0, 100, _countdown);
    }

    public override Equalizer Equalizer => _equalizer;

    /// <summary>Остров задвинут за край экрана: названия там не прочесть, а раздавшись ради него, он потом сузился бы прямо под курсором.</summary>
    public bool IsTucked { private get; set; }
    /// <summary>Курсор над островом: название, которое он застал, не уходит, чтобы капсула не выскользнула из-под него.</summary>
    public bool IsPointerOver { private get; set; }

    public override double Update(double now)
    {
        if (_media.Current is not { } media) return Never; // плеер закрылся: содержимое просто растворится
        if (media.Title != _track) (_track, _short, _titleUntil) = (media.Title, Painter.Shorten(media.Title, TextStyle.Strong, MaxTextWidth), now + TitleTime);
        if (IsTucked) _titleUntil = double.NegativeInfinity;
        else if (IsPointerOver && _title.Visual.IsVisible) _titleUntil = Math.Max(_titleUntil, now + LeaveTime);
        bool hasTimer = _timer.IsActive, hasTitle = !hasTimer && now < _titleUntil; // с названием отсчёт на четыре секунды уезжал бы в сторону
        _cover.Set(media.Cover, Icons.Music);
        _title.Set(_short, Palette.Ink);
        _title.Visual.IsVisible = hasTitle;
        float barsLeft = hasTitle ? TitleLeft + Painter.Measure(_short, TextStyle.Strong) + 13 : Inset + CoverSize + (hasTimer || HasFiles ? Tight : Loose);
        _equalizer.Visual.Offset = new(Painter.Align(new(barsLeft, (Capsule.CompactHeight - BarHeight) / 2)), 0);
        float right = barsLeft + Equalizer.TotalWidth(BarWidth, BarGap);
        if (hasTimer)
        {
            string remaining = TimeText.Remaining(_timer.Remaining(now));
            float left = right + PartGap;
            _remaining.Set(remaining, Palette.ForTimer(_timer));
            _remaining.Place(new(left, 0));
            _countdown.Show(left);
            right = left + Painter.MeasureDigits(remaining, s_time);
        }
        else _countdown.Hide();
        Fit(right);
        return Math.Min(hasTitle ? _titleUntil : Never, _timer.NextTick(now));
    }
}

/// <summary>Идущий таймер, когда музыки нет.</summary>
sealed class TimerView : QuietView
{
    static readonly TextStyle s_time = TextStyle.Counter(15);
    readonly Countdown _timer;
    readonly TextLabel _icon, _text;

    public TimerView(Painter painter, IShelfService shelf, Countdown timer) : base(painter, shelf)
    {
        _timer = timer;
        _icon = Label(TextStyle.Icon(16), Side - 2, 22);
        _text = Label(s_time, Side + 24, 100);
    }

    public override double Update(double now)
    {
        string text = TimeText.Remaining(_timer.Remaining(now));
        _icon.Set(Icons.Timer, Palette.ForTimer(_timer));
        _text.Set(text, Palette.ForTimer(_timer));
        Fit(Side + 24 + Painter.MeasureDigits(text, s_time));
        return _timer.NextTick(now);
    }
}

/// <summary>Значок и тонкая полоса: громкость, яркость, заряд, ход работы.</summary>
abstract class BarView : View
{
    protected const float Side = 16, IconSize = 17, BarHeight = 6;

    readonly SpriteVisual _track;
    readonly ContainerVisual _bar;
    readonly Gauge _gauge;
    float _width;

    protected BarView(Painter painter, float width) : base(painter, new(width, Capsule.CompactHeight))
    {
        _bar = painter.Compositor.CreateContainerVisual();
        _track = painter.CreateSprite(painter.Compositor.CreateColorBrush(Palette.Fill), default, new(1, BarHeight));
        _gauge = new(painter, new(1, BarHeight));
        _bar.Children.InsertAtTop(_track);
        _bar.Children.InsertAtTop(_gauge.Visual);
        Add(_bar);
    }

    protected TextLabel Label(TextStyle style, float left, float width, TextAlignment alignment = TextAlignment.Left)
    {
        var label = new TextLabel(Painter, style, new(left, 0), new(width, Capsule.CompactHeight), alignment);
        Add(label.Visual);
        return label;
    }

    protected void Show(float level, Windows.UI.Color color, float left, float width, bool animate)
    {
        if (width != _width)
        {
            _width = width;
            var size = new Vector2(width, BarHeight);
            _bar.Size = _track.Size = size;
            _bar.Clip = Painter.CreateRoundClip(size, BarHeight / 2);
            _gauge.Width = width;
        }
        _bar.Offset = new(Painter.Align(new(left, (Capsule.CompactHeight - BarHeight) / 2)), 0);
        _gauge.SetColor(color);
        _gauge.Set(level, animate);
    }
}

/// <summary>Громкость или яркость. Такое же окно Windows при этом не появляется.</summary>
sealed class LevelView : BarView
{
    readonly Func<(string Icon, float Level, bool IsOff)> _read;
    readonly TextLabel _icon;

    public LevelView(Painter painter, Func<(string Icon, float Level, bool IsOff)> read) : base(painter, 208)
    {
        _read = read;
        _icon = Label(TextStyle.Icon(IconSize), Side - 1, IconSize + 6);
    }

    public override double Update(double now)
    {
        var (icon, level, isOff) = _read();
        _icon.Set(icon, isOff ? Palette.Quiet : Palette.Ink);
        Show(level, isOff ? Palette.Level : Palette.Ink, Side + IconSize + 13, Size.X - 2 * Side - IconSize - 15, animate: true);
        return Never;
    }
}

/// <summary>Работа: что делается и сколько готово.</summary>
sealed class JobView : BarView
{
    const float BarWidth = 84;
    readonly Func<(string Title, double Progress)?> _read;
    readonly TextLabel _title;

    public JobView(Painter painter, Func<(string Title, double Progress)?> read) : base(painter, 220)
    {
        _read = read;
        _title = Label(TextStyle.Strong, Side, 180);
    }

    public override double Update(double now)
    {
        if (_read() is not { } job) return Never; // дело кончилось: содержимое просто растворится
        _title.Set(job.Title, Palette.Ink);
        float left = Side + MathF.Min(180, Painter.Measure(job.Title, TextStyle.Strong)) + 14;
        Show((float)job.Progress, Palette.Ink, left, BarWidth, animate: true);
        Resize(new(left + BarWidth + Side + 2, Capsule.CompactHeight));
        return Never;
    }
}

/// <summary>Заряд: зелёный от сети, красный, когда его почти не осталось.</summary>
sealed class BatteryView : BarView
{
    const float BarWidth = 84;
    static readonly TextStyle s_percent = TextStyle.Counter(14);
    readonly IPowerService _power;
    readonly TextLabel _label, _percent;

    public BatteryView(Painter painter, IPowerService power) : base(painter, 220)
    {
        _power = power;
        _label = Label(TextStyle.Strong, Side, 150);
        _percent = Label(s_percent, 0, 56);
    }

    public override double Update(double now)
    {
        if (_power.Status is not { } status) return Never;
        bool isLow = !status.IsPluggedIn && status.Percent <= BatteryNotice.Low;
        string label = status.IsPluggedIn ? L("Зарядка", "Charging") : isLow ? L("Заряд на исходе", "Battery low") : L("От батареи", "On battery");
        var color = status.IsPluggedIn ? Palette.Green : isLow ? Palette.Red : Palette.Ink;
        _label.Set(label, Palette.Ink);
        float left = Side + Painter.Measure(label, TextStyle.Strong) + 14;
        Show(status.Percent / 100f, color, left, BarWidth, animate: false);
        _percent.Place(new(left + BarWidth + 10, 0));
        _percent.Set($"{status.Percent} %", color);
        Resize(new(left + BarWidth + 10 + Painter.MeasureDigits($"{status.Percent} %", s_percent) + Side, Capsule.CompactHeight));
        return Never;
    }
}

/// <summary>Значок и надпись, у которых ничего не меняется.</summary>
abstract class NoteView : View
{
    protected const float Side = 16, IconSize = 17, TextLeft = Side + IconSize + 11;

    protected NoteView(Painter painter, string icon, Windows.UI.Color color, string text, float height) : base(painter, new(TextLeft + painter.Measure(text, TextStyle.Strong) + Side + 2, height))
    {
        Icon = new(painter, TextStyle.Icon(IconSize), new(Side - 4, 0), new(IconSize + 8, height), TextAlignment.Center);
        Icon.Set(icon, color);
        var label = new TextLabel(painter, TextStyle.Strong, new(TextLeft, 0), new(Size.X - TextLeft, height));
        label.Set(text, Palette.Ink);
        Add(Icon.Visual);
        Add(label.Visual);
    }

    protected TextLabel Icon { get; }

    public override double Update(double now) => Never;
}

/// <summary>Над островом держат файлы: отпустишь — и они останутся здесь.</summary>
sealed class DropView(Painter painter) : NoteView(painter, Icons.Shelf, Palette.Ink, L("Оставить на острове", "Keep on the island"), 56);

/// <summary>Время вышло: колокольчик качается.</summary>
sealed class TimerDoneView : NoteView
{
    public TimerDoneView(Painter painter) : base(painter, Icons.Bell, Palette.Amber, L("Время вышло", "Time's up"), Capsule.CompactHeight) =>
        Icon.Visual.CenterPoint = new(Icon.Visual.Size.X / 2, Icon.Visual.Size.Y / 2 - 9, 0); // качается вокруг своей макушки

    /// <summary>Вызывается один раз при показе.</summary>
    public void Ring()
    {
        var swing = Painter.Compositor.CreateScalarKeyFrameAnimation();
        foreach (var (at, angle) in (ReadOnlySpan<(float, float)>)[(0, 0), (0.1f, 16), (0.3f, -14), (0.5f, 10), (0.7f, -6), (0.85f, 3), (1, 0)])
            swing.InsertKeyFrame(at, angle);
        swing.Duration = TimeSpan.FromSeconds(1.1);
        swing.IterationBehavior = AnimationIterationBehavior.Count;
        swing.IterationCount = 6;
        Icon.Visual.StartAnimation("RotationAngleInDegrees", swing);
    }
}

/// <summary>Краткое сообщение: две строки, а рядом число, ради которого оно пришло («15:58»), или значок, если числа нет.</summary>
sealed class PeekView : View
{
    /// <summary>Сторона фотографии или значка.</summary>
    public const float PictureSize = 38;
    const float Height = 64, Inset = (Height - PictureSize) / 2, FigureLeft = 24, MaxTextWidth = 320, LineHeight = 17.3f;
    /// <summary>Окошка Windows рядом нет, поэтому длинное сообщение занимает до трёх строк.</summary>
    const int MaxLines = 3;
    static readonly TextStyle s_figure = TextStyle.Counter(26), s_lines = TextStyle.Caption with { IsWrapped = true };

    readonly Func<Peek> _read;
    readonly PictureView _icon;
    readonly TextLabel _figure, _title, _text;

    public PeekView(Painter painter, Func<Peek> read) : base(painter, new(280, Height))
    {
        _read = read;
        _icon = new(painter, new(Inset), PictureSize, 10);
        _figure = new(painter, s_figure, new(FigureLeft, 0), new(120, Height));
        _title = new(painter, TextStyle.Strong, default, new(MaxTextWidth, 20));
        _text = new(painter, s_lines, default, new(MaxTextWidth, MaxLines * LineHeight + 2));
        foreach (var visual in (ReadOnlySpan<Visual>)[_icon.Visual, _figure.Visual, _title.Visual, _text.Visual]) Add(visual);
    }

    public static string GlyphOf(Peek peek) => peek.Kind switch
    {
        PeekKind.Reminder => Icons.Calendar,
        PeekKind.FilesRefused => Icons.Shelf,
        PeekKind.FilesDone or PeekKind.Updated => Icons.Check,
        PeekKind.FilesFailed => Icons.Failed,
        PeekKind.Microphone => peek.Text.Length > 0 ? Icons.MicrophoneOff : Icons.Microphone,
        PeekKind.SoundDevice => Icons.For(peek.Device),
        PeekKind.Brightness => Icons.Brightness,
        PeekKind.TaskbarReturned => Icons.Failed,
        _ => Icons.Bell,
    };

    public override double Update(double now)
    {
        var peek = _read();
        bool hasFigure = peek.Figure.Length > 0;
        _icon.Visual.IsVisible = !hasFigure;
        if (!hasFigure) _icon.Set(peek.Icon, GlyphOf(peek), Palette.Fill, peek.Badge);
        _figure.Set(peek.Figure, Palette.Ink);
        float left = hasFigure ? FigureLeft + Painter.MeasureDigits(peek.Figure, s_figure) + 16 : Inset + PictureSize + 12;
        bool hasText = peek.Text.Length > 0;
        _title.Place(new(left, hasText ? 12 : 22));
        _text.Place(new(left, 33));
        _title.Set(peek.Title, Palette.Ink);
        _text.Set(peek.Text, Palette.Quiet);
        float width = MathF.Max(Painter.Measure(peek.Title, TextStyle.Strong), Painter.Measure(peek.Text, TextStyle.Caption));
        int lines = 1;
        if (width > MaxTextWidth && hasText)
        {
            using var layout = Painter.Layout(peek.Text, s_lines, new(MaxTextWidth, 400), TextAlignment.Left);
            lines = Math.Clamp(layout.Lines, 1, MaxLines);
        }
        float height = Height + MathF.Round((lines - 1) * LineHeight);
        _icon.Visual.Offset = new(Painter.Align(new(Inset, (height - PictureSize) / 2)), 0);
        Resize(new(left + Math.Clamp(width, 90, MaxTextWidth) + 24, height));
        return Never;
    }
}
