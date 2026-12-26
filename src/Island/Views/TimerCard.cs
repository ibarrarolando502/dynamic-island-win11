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
/// Таймер. Пока он не идёт, время ставят ползунком, колесом, стрелками или просто набирают минуты цифрами. А идущий выглядит, как на острове айфона: пауза, крестик и крупное время.
/// Щелчок по времени раскрывает под ним тот же ползунок, и отсчёт можно подвинуть на ходу.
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
    TimeSpan _time; // на сколько поставят следующий таймер
    string _typed = "";
    double _typedAt = double.NegativeInfinity;

    /// <param name="keyboard">Взять клавиатуру или вернуть; второе — сделано ли то, ради чего её брали.</param>
    /// <param name="close">Таймер отменили, и карточка больше не нужна.</param>
    public TimerCard(Painter painter, Countdown timer, AppSettings settings, Func<bool, bool, bool> keyboard, Action close) : base(painter, TimerSetting.Height)
    {
        (_timer, _settings, _keyboard, _time) = (timer, settings, keyboard, settings.Timer);
        _setting = new(painter, StartOrPause, time => _time = time);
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
    TimerRuler? Ruler => _timer.IsActive ? _running.Ruler : _setting.Ruler;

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
        _timer.Start(_time, Clock.Now);
        _settings.Timer = _time;
        _running.Fold();
        _keyboard(false, true); // дело сделано: дальше человек печатает уже в своём окне
    }

    void Step(int steps, bool isFine) => Ruler?.Glide(_timer.IsActive ? TimerScale.Shift(_timer.Remaining(Clock.Now), steps, isFine) : TimerScale.Move(_time, steps, isFine));

    /// <summary>Идущий отсчёт колесо меняет только над самим ползунком: иначе его сбило бы любое случайное движение.</summary>
    public override void Scroll(int steps)
    {
        if (Ruler is { IsShown: true, IsHeld: false } ruler && (!_timer.IsActive || ruler.IsUnderPointer)) Step(-steps, isFine: false); // от себя — больше
    }

    public override void Type(char letter)
    {
        if (!char.IsAsciiDigit(letter) || _timer.IsActive) return;
        double now = Clock.Now;
        _typed = (now - _typedAt < TypingTime ? _typed : "") + letter;
        _typedAt = now;
        if (int.TryParse(_typed, out int minutes) && minutes > 0) _setting.Ruler.Glide(TimeSpan.FromMinutes(Math.Min(minutes, TimerScale.Longest.TotalMinutes)));
    }

    public override bool Press(VIRTUAL_KEY key)
    {
        bool isFine = Keyboard.IsDown(VIRTUAL_KEY.VK_SHIFT);
        int steps = key switch { VIRTUAL_KEY.VK_RIGHT => 1, VIRTUAL_KEY.VK_LEFT => -1, VIRTUAL_KEY.VK_UP => 5, VIRTUAL_KEY.VK_DOWN => -5, _ => 0 };
        if (steps != 0)
        {
            if (_timer.IsActive) _running.Unfold(); // видно, насколько сдвигают
            Step(steps, isFine);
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
        // Ползунок — раздел внутри раздела, и прятать его нужно вместе с ним: мышь, которая его ещё держит, поменяла бы уже другой таймер.
        _setting.Ruler.Show(current == _setting);
        if (current != _running) _running.Ruler?.Show(false);
        _setting.Time = _time;
        double next = current.Update(now);
        Height = current == _running ? _running.Height : TimerSetting.Height;
        return next;
    }

    /// <summary>«до 17:33»</summary>
    public static string FinishOf(TimeSpan left)
    {
        var (time, end) = (WindowsLook.Now, WindowsLook.Now + left);
        return $"{(end.Date > time.Date ? "завтра" : "до")} {WindowsLook.Time(end)}";
    }
}

/// <summary>Ползунок времени и отметки под ним.</summary>
sealed class TimerRuler : Section
{
    const float Side = 27, SliderHeight = 34, MarkGap = 5, MarkHeight = 18;
    public const float Height = SliderHeight + MarkGap + MarkHeight;

    readonly TimeSlider _slider;
    readonly Action<TimeSpan> _put;
    readonly List<(TimeSpan Time, WordButton Word)> _marks = [];

    /// <param name="put">Время выбрали: ползунком или щелчком по отметке.</param>
    public TimerRuler(Painter painter, float top, Action<TimeSpan> put) : base(painter, default)
    {
        _put = put;
        _slider = Add(new TimeSlider(painter, new(Side, top), new(Card.Width - 2 * Side, SliderHeight), put));
        foreach (int minutes in TimerScale.Marks.Skip(1))
        {
            if (minutes == 480) continue; // рядом с последней отметкой, которая стоит у самого края, ей тесно
            var time = TimeSpan.FromMinutes(minutes);
            string name = TimerScale.NameOf(minutes);
            float length = painter.Measure(name, TextStyle.Caption);
            _marks.Add((time, Add(new WordButton(painter, new(MathF.Min(_slider.XOf(time) - length / 2, Card.Width - Side - length), top + SliderHeight + MarkGap), new(length, MarkHeight), new(6, 2), new(3, 5), TextStyle.Caption, name, () => Glide(time)))));
        }
    }

    public bool IsHeld => _slider.IsHeld;
    /// <summary>Мышь задержали, и шаг стал мелким.</summary>
    public bool IsFine => _slider.IsFine;
    public bool IsUnderPointer => Hovered == _slider;
    /// <summary>Какое время выбирают прямо сейчас; null, пока ползунок не сдвинули.</summary>
    public TimeSpan? Dragged => _slider.Dragged;

    /// <summary>Ставит время не рукой: край до него доезжает.</summary>
    public void Glide(TimeSpan time)
    {
        _slider.Glide();
        _put(time);
    }

    /// <summary>Что написать рядом со временем: какой сейчас шаг или когда отсчёт кончится.</summary>
    public string About(TimeSpan time) => _slider.IsFine ? time.TotalHours < 1 ? "шаг 15 секунд" : "шаг 1 минута" : TimerCard.FinishOf(time);

    /// <param name="isRunning">Отсчёт уже идёт: случайный щелчок по отметке или ползунку его не собьёт.</param>
    public double Update(double now, TimeSpan time, Color color, bool isRunning)
    {
        _slider.IsRunning = isRunning;
        foreach (var (mark, word) in _marks) word.Set(!isRunning && mark == time, isEnabled: !isRunning);
        return _slider.Update(now, time, color);
    }

    public override double Update(double now) => Never;
}

/// <summary>Идущий отсчёт, как на острове айфона: слева круглые «пауза» и крестик, справа крупное время. Щелчок по нему раскрывает снизу ползунок.</summary>
sealed class TimerRunning : Section
{
    const float QuietHeight = 84, RulerTop = 82, RulerBottom = 18;
    const float ButtonSize = 52, Inset = (QuietHeight - ButtonSize) / 2, ButtonGap = 10, NumberSize = 46, WordSize = 18, WordGap = 9;
    const float RoomLeft = Inset + 2 * ButtonSize + ButtonGap + 8, Right = Card.Width - 28;
    static readonly TextStyle s_number = TextStyle.Counter(NumberSize, weight: 300), s_word = TextStyle.Strong with { Size = WordSize };

    readonly Countdown _timer;
    readonly Button _pause, _cancel;
    readonly TextLabel _number, _word, _about;
    readonly Plate _plate;
    bool _isOpen; // ползунок раскрыт

    public TimerRunning(Painter painter, Countdown timer, Action cancel) : base(painter, default)
    {
        _timer = timer;
        var button = new Vector2(ButtonSize);
        _pause = Add(new Button(painter, new(Inset), button, TextStyle.Icon(23), ButtonLook.Soft, () => timer.TogglePause(Clock.Now)));
        _cancel = Add(new Button(painter, new(Inset + ButtonSize + ButtonGap, Inset), button, TextStyle.Icon(19), ButtonLook.Soft, cancel, brush => new PlayerGlyphs(painter.Compositor, brush, button / 2).Cross()));
        _plate = Add(new Plate(painter, () =>
        {
            if (_isOpen) _isOpen = false;
            else Unfold();
        }));
        const float room = NumberSize + 12;
        _word = new(painter, s_word, default, new(120, 26));
        _about = new(painter, TextStyle.Body, default, new(130, 22));
        _number = new(painter, s_number, new(RoomLeft, (QuietHeight - room) / 2), new(Right - RoomLeft, room), TextAlignment.Right);
        foreach (var label in (ReadOnlySpan<TextLabel>)[_word, _about, _number]) Add(label.Visual);
    }

    public float Height => _isOpen ? RulerTop + TimerRuler.Height + RulerBottom : QuietHeight;

    /// <summary>Есть, только когда его уже раскрывали.</summary>
    public TimerRuler? Ruler { get; private set; }

    public void Unfold()
    {
        _isOpen = true;
        if (Ruler is not null) return;
        Ruler = new(Painter, RulerTop, time => _timer.Change(time, Clock.Now));
        Ruler.Show(false);
        Ruler.Visual.Opacity = 0;
        Add(Ruler.Visual);
    }

    /// <summary>Прячет ползунок сразу: карточки сейчас не видно.</summary>
    public void Fold()
    {
        _isOpen = false;
        if (Ruler is not { } ruler) return;
        ruler.Show(false);
        ruler.Visual.StopAnimation("Opacity");
        ruler.Visual.Opacity = 0;
    }

    public override Control? Find(Vector2 point) => IsShown ? Ruler?.Find(point) ?? base.Find(point) : null;

    public override double Update(double now)
    {
        var time = Ruler?.Dragged ?? _timer.Remaining(now);
        var color = Palette.ForTimer(_timer);
        _pause.Set(_timer.IsPaused ? Icons.Play : Icons.Pause, accent: Palette.Amber.Dim(0.3), ink: Palette.Amber);
        _cancel.Set("", accent: Palette.Ink.Dim(0.23), ink: Palette.Ink);

        double next = _timer.NextTick(now);
        if (Ruler is { } ruler)
        {
            if (ruler.IsShown != _isOpen) ruler.Reveal(_isOpen, isBeside: true);
            if (_isOpen) next = Math.Min(next, ruler.Update(now, time, color, isRunning: true)); // раньше подписи: шаг становится мелким здесь
        }

        string number = TimeText.Remaining(time);
        _number.Set(number, color);
        // Подпись кончается внизу вровень с цифрами. Пока время меняют, вместо неё стоит, когда отсчёт кончится.
        string word = _isOpen ? "" : _timer.IsPaused ? "Пауза" : "Таймер", about = !_isOpen ? "" : _timer.IsPaused && !Ruler!.IsFine ? "пауза" : Ruler!.About(time);
        float edge = Right - Painter.Measure(number, s_number), bottom = QuietHeight / 2 + NumberSize * TextStyle.DigitHeight / 2;
        float left = edge - WordGap - (_isOpen ? Painter.Measure(about, TextStyle.Body) : Painter.Measure(word, s_word));
        bool fits = left > RoomLeft + 8;
        _word.Set(fits ? word : "", color);
        _about.Set(fits ? about : "", Palette.Quiet);
        _word.Place(new(left, bottom - WordSize * 0.42f - 13));
        _about.Place(new(left, bottom - TextStyle.Body.Size * 0.42f - 11));
        _plate.Place((fits ? left : edge) - 16, Right + 16, QuietHeight / 2);
        return next;
    }

    /// <summary>Подложка времени: видна только под курсором и облегает то, что написано.</summary>
    sealed class Plate : Control
    {
        const float Tall = 58;

        readonly Painter _painter;
        readonly Action _click;
        readonly CompositionColorBrush _light;
        readonly SpriteVisual _sprite;

        public Plate(Painter painter, Action click) : base(default, new(1, Tall))
        {
            (_painter, _click) = (painter, click);
            _light = painter.Compositor.CreateColorBrush(Palette.White(0));
            _sprite = painter.CreateSprite(_light, default, Size);
        }

        public override Visual Visual => _sprite;
        protected override Vector2 Padding => Vector2.Zero;

        public void Place(float left, float right, float middle)
        {
            var (position, size) = (new Vector2(left, middle - Tall / 2), new Vector2(right - left, Tall));
            if (position == Position && size == Size) return;
            (Position, Size) = (position, size);
            _sprite.Offset = new(_painter.Align(position), 0);
            _sprite.Size = size;
            _sprite.Clip = _painter.CreateRoundClip(size, Tall / 2);
        }

        public override void Hover(bool isOver) => _painter.Compositor.Recolor(_light, isOver ? Palette.Hover : Palette.White(0), 120);

        public override void Release(Vector2? point)
        {
            if (point is not { } at || !Contains(at)) return;
            Renew(); // второй щелчок двойного вернул бы всё как было
            _click();
        }
    }
}

/// <summary>Время будущего таймера и кнопка, которая его запускает.</summary>
sealed class TimerSetting : Section
{
    const float Side = 27, NumberSize = 46, Digits = NumberSize * TextStyle.DigitHeight, NumberTop = 25, NumberMiddle = NumberTop + Digits / 2, NumberWidth = 200; // «12:00:00»
    const float RulerTop = 78, ButtonMiddle = Card.Width - Side - 14, FinishWidth = 120, FinishRight = ButtonMiddle - 27;
    public const float Height = RulerTop + TimerRuler.Height + 18;

    readonly TextLabel _number, _finish;
    readonly GlyphButton _start;

    /// <param name="put">Выбрали другое время.</param>
    public TimerSetting(Painter painter, Action start, Action<TimeSpan> put) : base(painter, default)
    {
        _number = new(painter, TextStyle.Counter(NumberSize), new(Side - 2, NumberTop - 5), new(NumberWidth, Digits + 10));
        _finish = new(painter, TextStyle.Body, new(FinishRight - FinishWidth, NumberMiddle - 11), new(FinishWidth, 22), TextAlignment.Right);
        Add(_number.Visual);
        Add(_finish.Visual);
        _start = Add(new GlyphButton(painter, new(ButtonMiddle, NumberMiddle), new(52, 50), 26, start));
        Ruler = new(painter, RulerTop, put);
        Add(Ruler.Visual);
    }

    public TimerRuler Ruler { get; }
    public TimeSpan Time { private get; set; }

    public override Control? Find(Vector2 point) => IsShown ? Ruler.Find(point) ?? base.Find(point) : null;

    public override double Update(double now)
    {
        var time = Ruler.Dragged ?? Time;
        _number.Set(TimeText.Remaining(time), Palette.Ink);
        _start.Set(Icons.Play, Palette.Ink);
        double next = Ruler.Update(now, time, Palette.Amber, isRunning: false);
        _finish.Set(Ruler.About(time), Palette.Quiet);
        return Math.Min(next, TimeText.NextMinute(now, WindowsLook.Now)); // «до 17:33» сдвигается вместе с часами
    }
}
