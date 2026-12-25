using System.Numerics;
using Island.Core;
using Island.Interop;
using Island.Rendering;
using Island.Services;
using Island.Settings;
using Island.Shell;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Island.Views;

/// <summary>
/// Таймер. Время ставят ползунком, колесом, стрелками или просто набирают минуты цифрами. Когда отсчёт идёт, тот же ползунок тает вместе с ним,
/// и подвинуть его можно на ходу.
/// </summary>
sealed class TimerCard : Card
{
    const float Side = 27, NumberSize = 46, Digits = NumberSize * TextStyle.DigitHeight, NumberTop = 25, NumberMiddle = NumberTop + Digits / 2;
    const float SliderTop = 78, SliderHeight = 34, MarksTop = SliderTop + SliderHeight + 5, MarkHeight = 18;
    /// <summary>Столько секунд между цифрами одного числа: «9» и «0» подряд — это девяносто минут.</summary>
    const double TypingTime = 1.5;

    readonly Countdown _timer;
    readonly AppSettings _settings;
    readonly Func<bool, bool, bool> _keyboard;
    readonly TextLabel _number, _finish;
    readonly GlyphButton _start, _stop;
    readonly TimeSlider _slider;
    const float FinishWidth = 120;
    readonly float _finishRight, _finishRightRunning; // справа от надписи стоит одна кнопка или две
    readonly List<(TimeSpan Time, WordButton Word)> _marks = [];
    TimeSpan _time; // на сколько поставят следующий таймер
    string _typed = "";
    double _typedAt = double.NegativeInfinity;

    /// <param name="keyboard">Взять клавиатуру или вернуть; второе — сделано ли то, ради чего её брали.</param>
    public TimerCard(Painter painter, Countdown timer, AppSettings settings, Func<bool, bool, bool> keyboard) : base(painter, MarksTop + MarkHeight + 18)
    {
        (_timer, _settings, _keyboard, _time) = (timer, settings, keyboard, settings.Timer);
        const float numberWidth = 200; // «12:00:00»
        var button = new Vector2(52, 50);
        float buttonMiddle = Width - Side - 14, stopMiddle = buttonMiddle - button.X;
        (_finishRight, _finishRightRunning) = (buttonMiddle - 27, stopMiddle - 20);
        _number = Label(TextStyle.Counter(NumberSize), Side - 2, NumberTop - 5, numberWidth, Digits + 10);
        _finish = Label(TextStyle.Body, 0, NumberMiddle - 11, FinishWidth, 22, TextAlignment.Right);
        _start = Add(new GlyphButton(painter, new(buttonMiddle, NumberMiddle), button, 26, StartOrPause));
        _stop = Add(new GlyphButton(painter, new(stopMiddle, NumberMiddle), button, 17, timer.Cancel));

        _slider = Add(new TimeSlider(painter, new(Side, SliderTop), new(Width - 2 * Side, SliderHeight), Put));
        foreach (int minutes in TimerScale.Marks.Skip(1))
        {
            if (minutes == 480) continue; // рядом с последней отметкой, которая стоит у самого края, ей тесно
            var time = TimeSpan.FromMinutes(minutes);
            string name = TimerScale.NameOf(minutes);
            float length = painter.Measure(name, TextStyle.Caption);
            _marks.Add((time, Add(new WordButton(painter, new(MathF.Min(_slider.XOf(time) - length / 2, Width - Side - length), MarksTop), new(length, MarkHeight), new(6, 2), new(3, 5), TextStyle.Caption, name, () => Glide(time)))));
        }
    }

    public override bool TakesKeyboard => true;

    void StartOrPause()
    {
        if (_timer.IsActive) _timer.TogglePause(Clock.Now);
        else
        {
            _timer.Start(_time, Clock.Now);
            _settings.Timer = _time;
            _start.Renew(); // второй щелчок двойного тут же поставил бы отсчёт на паузу
            _keyboard(false, true); // дело сделано: дальше человек печатает уже в своём окне
        }
    }

    /// <summary>Ставит время будущему таймеру или тому, что уже идёт.</summary>
    void Put(TimeSpan time)
    {
        if (_timer.IsActive) _timer.Change(time, Clock.Now);
        else _time = time;
    }

    void Glide(TimeSpan time)
    {
        _slider.Glide();
        Put(time);
    }

    void Step(int steps, bool isFine) => Glide(_timer.IsActive ? TimerScale.Shift(_timer.Remaining(Clock.Now), steps, isFine) : TimerScale.Move(_time, steps, isFine));

    public override void Scroll(int steps)
    {
        // Идущий отсчёт колесо меняет только над самим ползунком: иначе его сбило бы любое случайное движение.
        if (_slider.IsHeld || _timer.IsActive && Hovered != _slider) return;
        Step(-steps, isFine: false); // от себя — больше
    }

    public override void Type(char letter)
    {
        if (!char.IsAsciiDigit(letter) || _timer.IsActive) return;
        double now = Clock.Now;
        _typed = (now - _typedAt < TypingTime ? _typed : "") + letter;
        _typedAt = now;
        if (int.TryParse(_typed, out int minutes) && minutes > 0) Glide(TimeSpan.FromMinutes(Math.Min(minutes, TimerScale.Longest.TotalMinutes)));
    }

    public override bool Press(VIRTUAL_KEY key)
    {
        bool isFine = Keyboard.IsDown(VIRTUAL_KEY.VK_SHIFT);
        switch (key)
        {
            case VIRTUAL_KEY.VK_RIGHT: Step(1, isFine); return true;
            case VIRTUAL_KEY.VK_LEFT: Step(-1, isFine); return true;
            case VIRTUAL_KEY.VK_UP: Step(5, isFine); return true;
            case VIRTUAL_KEY.VK_DOWN: Step(-5, isFine); return true;
            case VIRTUAL_KEY.VK_RETURN or VIRTUAL_KEY.VK_SPACE: StartOrPause(); return true;
            case VIRTUAL_KEY.VK_DELETE or VIRTUAL_KEY.VK_BACK: _timer.Cancel(); return true;
            default: return false;
        }
    }

    public override double Update(double now)
    {
        bool isActive = _timer.IsActive;
        _slider.IsRunning = isActive;
        var time = _slider.Dragged ?? (isActive ? _timer.Remaining(now) : _time);
        var color = Palette.ForTimer(_timer);
        _number.Set(TimeText.Remaining(time), isActive ? color : Palette.Ink);
        _start.Set(isActive && !_timer.IsPaused ? Icons.Pause : Icons.Play, Palette.Ink);
        _stop.Show(isActive);
        _stop.Set(Icons.Close, Palette.Quiet);
        double next = _slider.Update(now, time, color);
        _finish.Set(_slider.IsFine ? time.TotalHours < 1 ? "шаг 15 секунд" : "шаг 1 минута" : _timer.IsPaused ? "пауза" : FinishOf(time), Palette.Quiet);
        _finish.Place(new((isActive ? _finishRightRunning : _finishRight) - FinishWidth, NumberMiddle - 11));
        foreach (var (mark, word) in _marks) word.Set(!isActive && mark == time, isEnabled: !isActive);
        return Math.Min(next, isActive ? _timer.NextTick(now) : TimeText.NextMinute(now, WindowsLook.Now)); // «до 17:33» сдвигается вместе с часами
    }

    static string FinishOf(TimeSpan left)
    {
        var (time, end) = (WindowsLook.Now, WindowsLook.Now + left);
        return $"{(end.Date > time.Date ? "завтра" : "до")} {WindowsLook.Time(end)}";
    }
}
