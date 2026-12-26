using System.Numerics;
using Island.Core;
using Island.Interop;
using Island.Rendering;
using Island.Services;
using Island.Settings;
using Island.Shell;
using Windows.UI;
using Windows.UI.Composition;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Island.Views;

/// <summary>
/// Таймер. Пока он не идёт, время ставят ползунком, самими цифрами или набирают на клавиатуре. А идущий выглядит, как на острове айфона: пауза, крестик и крупное время.
/// Его тоже меняют цифрами, а щелчок по ним раскрывает снизу тот же ползунок.
/// </summary>
sealed class TimerCard : Card
{
    /// <summary>Столько секунд между цифрами одного числа: «9» и «0» подряд — это девяносто минут.</summary>
    const double TypingTime = 1.5;

    readonly Countdown _timer;
    readonly AppSettings _settings;
    readonly Func<bool, bool, bool> _keyboard;
    readonly TimerSetting _setting;
    readonly TimerRunning _running;
    string _typed = "";
    int? _typedPart; // над чем стоял курсор, пока набирали: «45» над секундами — это секунды
    double _typedAt = double.NegativeInfinity;

    /// <param name="keyboard">Взять клавиатуру или вернуть; второе — сделано ли то, ради чего её брали.</param>
    /// <param name="close">Таймер отменили, и карточка больше не нужна.</param>
    public TimerCard(Painter painter, Countdown timer, AppSettings settings, Func<bool, bool, bool> keyboard, Action close) : base(painter, TimerSetting.Height)
    {
        (_timer, _settings, _keyboard) = (timer, settings, keyboard);
        _setting = new(painter, StartOrPause) { Time = settings.Timer };
        _running = new(painter, timer, () =>
        {
            timer.Cancel();
            close();
        });
        Add(_setting.Visual);
        Add(_running.Visual);
    }

    public override bool TakesKeyboard => true;

    Section Current => _timer.IsActive ? _running : _setting;

    /// <summary>Карточки ещё не видно, поэтому всё сразу стоит на месте.</summary>
    public override void Open(double now)
    {
        _running.Fold();
        foreach (var part in (ReadOnlySpan<Section>)[_running, _setting])
        {
            part.Show(part == Current);
            part.Visual.StopAnimation("Opacity");
            part.Visual.Opacity = part == Current ? 1 : 0;
        }
    }

    public override Control? Find(Vector2 point) => _running.Find(point) ?? _setting.Find(point);

    void StartOrPause()
    {
        if (_timer.IsActive)
        {
            _timer.TogglePause(Clock.Now);
            return;
        }
        if (_setting.Time <= TimeSpan.Zero) return;
        _timer.Start(_setting.Time, Clock.Now);
        _settings.Timer = _setting.Time;
        _running.Fold();
        _keyboard(false, true); // дело сделано: дальше человек печатает уже в своём окне
    }

    /// <summary>Колесо, от себя — больше: над цифрами оно меняет ту часть, над которой стоит, в другом месте ведёт ползунок. Идущий отсчёт случайным движением не сбить: только над цифрами и над самим ползунком.</summary>
    public override void Scroll(int steps)
    {
        if (_timer.IsActive) _running.Scroll(-steps);
        else _setting.Scroll(-steps);
    }

    public override void Type(char letter)
    {
        if (_timer.IsActive) return;
        double now = Clock.Now;
        var part = _setting.Part;
        if (now - _typedAt >= TypingTime || part != _typedPart || part is not null && _typed.Length >= 2) _typed = "";
        if (!char.IsAsciiDigit(letter) && (part is not null || _typed.Length == 0 || letter is not (':' or '.' or ',')) || _typed.Length >= 8) return;
        (_typed, _typedPart, _typedAt) = (_typed + letter, part, now);
        var time = part is { } its ? TimerScale.With(_setting.Time, its, int.Parse(_typed)) : TimerScale.Read(_typed);
        if (time is { } known) _setting.Put(known);
    }

    public override bool Press(VIRTUAL_KEY key)
    {
        bool isFine = Keyboard.IsDown(VIRTUAL_KEY.VK_SHIFT);
        int direction = key switch { VIRTUAL_KEY.VK_RIGHT or VIRTUAL_KEY.VK_UP => 1, VIRTUAL_KEY.VK_LEFT or VIRTUAL_KEY.VK_DOWN => -1, _ => 0 };
        if (direction != 0)
        {
            bool isBig = key is VIRTUAL_KEY.VK_UP or VIRTUAL_KEY.VK_DOWN;
            var by = direction * (isFine ? TimeSpan.FromSeconds(isBig ? 30 : 5) : TimeSpan.FromMinutes(isBig ? 5 : 1));
            if (_timer.IsActive) _running.Change(by);
            else _setting.Change(by);
            return true;
        }
        switch (key)
        {
            case VIRTUAL_KEY.VK_RETURN or VIRTUAL_KEY.VK_SPACE: StartOrPause(); return true;
            case VIRTUAL_KEY.VK_DELETE or VIRTUAL_KEY.VK_BACK: _timer.Cancel(); return true;
            default: return false;
        }
    }

    public override double Update(double now)
    {
        var current = Current;
        foreach (var part in (ReadOnlySpan<Section>)[_running, _setting])
            if (part.IsShown != (part == current)) part.Reveal(part == current);
        double next = current.Update(now);
        Height = current == _running ? _running.Height : TimerSetting.Height;
        return next;
    }

    /// <summary>«до 17:33»</summary>
    public static string FinishOf(TimeSpan left)
    {
        var (time, end) = (WindowsLook.Now, WindowsLook.Now + left);
        return $"{(end.Date > time.Date ? L("завтра", "tomorrow") : L("до", "until"))} {WindowsLook.Time(end)}";
    }
}

/// <summary>Ползунок времени и отметки под ним.</summary>
sealed class TimerRuler : Section
{
    const float Side = 27, SliderHeight = 34, MarkGap = 5, MarkHeight = 18;
    public const float Height = SliderHeight + MarkGap + MarkHeight;

    readonly TimeSlider _slider;
    readonly Action<TimeSpan> _put;
    readonly bool _isRunning;
    readonly List<(TimeSpan Time, WordButton Word)> _marks = [];

    /// <param name="parent">Раздел, в котором он стоит.</param>
    /// <param name="isRunning">Отсчёт уже идёт: случайный щелчок по отметке или ползунку его не собьёт.</param>
    /// <param name="put">Время выбрали: ползунком или щелчком по отметке.</param>
    public TimerRuler(Painter painter, Section parent, float top, bool isRunning, Action<TimeSpan> put) : base(painter, default, parent)
    {
        (_put, _isRunning) = (put, isRunning);
        _slider = Add(new TimeSlider(painter, new(Side, top), new(Card.Width - 2 * Side, SliderHeight), isRunning, put));
        foreach (int minutes in TimerScale.Marks)
        {
            var time = TimeSpan.FromMinutes(minutes);
            string name = TimerScale.NameOf(minutes);
            float length = painter.Measure(name, TextStyle.Caption);
            _marks.Add((time, Add(new WordButton(painter, new(MathF.Min(_slider.XOf(time) - length / 2, Card.Width - Side - length), top + SliderHeight + MarkGap), new(length, MarkHeight), new(4, 5), TextStyle.Caption, name, () =>
            {
                _slider.Glide();
                _put(time);
            }))));
        }
    }

    public bool IsHeld => _slider.IsHeld;
    public bool IsUnderPointer => Hovered == _slider;
    /// <summary>Какое время выбирают прямо сейчас; null, пока ползунок не сдвинули.</summary>
    public TimeSpan? Dragged => _slider.Dragged;

    /// <summary>Время вот-вот поменяют не рукой: край до него доедет.</summary>
    public void Glide() => _slider.Glide();

    public void Update(double now, TimeSpan time, Color color)
    {
        foreach (var (mark, word) in _marks) word.Set(!_isRunning && mark == time ? Palette.Ink : Palette.Quiet, isEnabled: !_isRunning);
        _slider.Update(now, time, color);
    }

    public override double Update(double now) => Never;
}

/// <summary>Идущий отсчёт, как на острове айфона: слева круглые «пауза» и крестик, справа крупное время. Щелчок по нему раскрывает снизу ползунок.</summary>
sealed class TimerRunning : Section
{
    const float QuietHeight = 84, RulerTop = 82, RulerBottom = 18;
    const float ButtonSize = 52, Inset = (QuietHeight - ButtonSize) / 2, ButtonGap = 10, NumberSize = 46, WordSize = 18, WordGap = 9;
    const float RoomLeft = Inset + 2 * ButtonSize + ButtonGap + 8, Right = Card.Width - 28;
    static readonly TextStyle s_word = TextStyle.Strong with { Size = WordSize };

    readonly Countdown _timer;
    readonly Button _pause, _cancel;
    readonly TextLabel _word, _about;
    readonly TimeDigits _digits;
    readonly ClickArea _area; // слово рядом с цифрами
    TimerRuler? _ruler; // есть, только когда его уже раскрывали
    bool _isOpen; // ползунок раскрыт

    public TimerRunning(Painter painter, Countdown timer, Action cancel) : base(painter, default)
    {
        _timer = timer;
        var button = new Vector2(ButtonSize);
        _pause = Add(new Button(painter, new(Inset), button, TextStyle.Icon(23), ButtonLook.Soft, () => timer.TogglePause(Clock.Now)));
        _cancel = Add(new Button(painter, new(Inset + ButtonSize + ButtonGap, Inset), button, TextStyle.Icon(19), ButtonLook.Soft, cancel, brush => new PlayerGlyphs(painter.Compositor, brush, button / 2).Cross()));
        _area = Add(new ClickArea(painter, default, default, Toggle));
        _word = new(painter, s_word, default, new(120, 26));
        _about = new(painter, TextStyle.Body, default, new(130, 22));
        Add(_word.Visual);
        Add(_about.Visual);
        _digits = new(painter, this, TextStyle.Counter(NumberSize, weight: 300), isFull: false, Right, 0, QuietHeight / 2, QuietHeight, Change, Toggle);
        Add(_digits.Visual);
    }

    public float Height => _isOpen ? RulerTop + TimerRuler.Height + RulerBottom : QuietHeight;

    void Toggle()
    {
        _isOpen = !_isOpen;
        if (!_isOpen || _ruler is not null) return;
        _ruler = new(Painter, this, RulerTop, isRunning: true, time => _timer.Change(time, Clock.Now));
        _ruler.Show(false);
        _ruler.Visual.Opacity = 0;
        Add(_ruler.Visual);
    }

    /// <summary>Прячет ползунок сразу: карточки сейчас не видно.</summary>
    public void Fold()
    {
        _isOpen = false;
        if (_ruler is not { } ruler) return;
        ruler.Show(false);
        ruler.Visual.StopAnimation("Opacity");
        ruler.Visual.Opacity = 0;
    }

    public void Change(TimeSpan by) => Put(TimerScale.Add(_timer.Remaining(Clock.Now), by, canBeZero: false), Math.Sign(by.Ticks));

    void Put(TimeSpan time, int direction)
    {
        _digits.Roll(direction);
        _ruler?.Glide();
        _timer.Change(time, Clock.Now);
    }

    public void Scroll(int steps)
    {
        if (!_digits.Turn(steps) && _ruler is { IsShown: true, IsHeld: false, IsUnderPointer: true }) Put(TimerScale.Shift(_timer.Remaining(Clock.Now), steps), Math.Sign(steps));
    }

    public override Control? Find(Vector2 point) => IsShown ? _ruler?.Find(point) ?? _digits.Find(point) ?? base.Find(point) : null;

    public override double Update(double now)
    {
        double next = _digits.Update(now); // стрелку держат: сначала шаг, потом картинка
        var time = _ruler?.Dragged ?? _timer.Remaining(now);
        var color = Palette.ForTimer(_timer);
        _pause.Set(_timer.IsPaused ? Icons.Play : Icons.Pause, accent: Palette.Amber.Dim(0.3), ink: Palette.Amber);
        _cancel.Set("", accent: Palette.Ink.Dim(0.23), ink: Palette.Ink);
        if (_ruler is { } ruler)
        {
            if (ruler.IsShown != _isOpen) ruler.Reveal(_isOpen, isBeside: true);
            if (_isOpen) ruler.Update(now, time, color);
        }

        _digits.Set(time, color);
        // Подпись кончается внизу вровень с цифрами. Пока время меняют, вместо неё стоит, когда отсчёт кончится.
        string word = _isOpen ? "" : _timer.IsPaused ? L("Пауза", "Paused") : L("Таймер", "Timer"), about = !_isOpen ? "" : _timer.IsPaused ? L("пауза", "paused") : TimerCard.FinishOf(time);
        float edge = Right - _digits.Width, bottom = QuietHeight / 2 + NumberSize * TextStyle.DigitHeight / 2;
        float left = edge - WordGap - (_isOpen ? Painter.Measure(about, TextStyle.Body) : Painter.Measure(word, s_word));
        bool fits = left > RoomLeft + 8;
        _word.Set(fits ? word : "", _area.IsOver ? color.Lit() : color);
        _about.Set(fits ? about : "", _area.IsOver ? Palette.Ink : Palette.Quiet);
        _word.Place(new(left, bottom - WordSize * 0.42f - 13));
        _about.Place(new(left, bottom - TextStyle.Body.Size * 0.42f - 11));
        _area.Place(new(left - 10, 0), new(edge - left + 10, QuietHeight));
        return Math.Min(next, _timer.NextTick(now));
    }
}

/// <summary>Время будущего таймера и кнопка, которая его запускает.</summary>
sealed class TimerSetting : Section
{
    const float Side = 27, NumberSize = 46, NumberMiddle = 43, ButtonMiddle = Card.Width - Side - 14, FinishWidth = 120, FinishRight = ButtonMiddle - 27, RulerTop = 86;
    public const float Height = RulerTop + TimerRuler.Height + 18;

    readonly TextLabel _finish;
    readonly GlyphButton _start;
    readonly TimeDigits _digits;
    readonly TimerRuler _ruler;

    public TimerSetting(Painter painter, Action start) : base(painter, default)
    {
        _finish = new(painter, TextStyle.Body, new(FinishRight - FinishWidth, NumberMiddle - 11), new(FinishWidth, 22), TextAlignment.Right);
        Add(_finish.Visual);
        _start = Add(new GlyphButton(painter, new(ButtonMiddle, NumberMiddle), new(52, 50), 26, start));
        _digits = new(painter, this, TextStyle.Counter(NumberSize), isFull: true, Side - 1, 0, NumberMiddle, RulerTop, Change);
        _ruler = new(painter, this, RulerTop, isRunning: false, time => Time = time);
        Add(_digits.Visual);
        Add(_ruler.Visual);
    }

    /// <summary>На сколько поставят следующий таймер.</summary>
    public TimeSpan Time { get; set; }

    /// <summary>Часы, минуты или секунды, на которые навели.</summary>
    public int? Part => _digits.Part;

    public void Change(TimeSpan by) => Put(TimerScale.Add(Time, by, canBeZero: true));

    /// <summary>Ставит время не рукой: край ползунка до него доезжает, а сменившиеся цифры въезжают.</summary>
    public void Put(TimeSpan time)
    {
        _digits.Roll(time.CompareTo(Time));
        _ruler.Glide();
        Time = time;
    }

    public void Scroll(int steps)
    {
        if (!_digits.Turn(steps) && !_ruler.IsHeld) Put(TimerScale.Move(Time, steps));
    }

    public override Control? Find(Vector2 point) => IsShown ? _ruler.Find(point) ?? _digits.Find(point) ?? base.Find(point) : null;

    public override double Update(double now)
    {
        double next = _digits.Update(now); // стрелку держат: сначала шаг, потом картинка
        var time = _ruler.Dragged ?? Time;
        bool isReady = time > TimeSpan.Zero;
        _digits.Set(time, Palette.Ink);
        _start.Set(Icons.Play, Palette.Ink, isReady);
        _ruler.Update(now, time, Palette.Amber);
        _finish.Set(isReady ? TimerCard.FinishOf(time) : "", Palette.Quiet);
        return Math.Min(next, TimeText.NextMinute(now, WindowsLook.Now)); // «до 17:33» сдвигается вместе с часами
    }
}
