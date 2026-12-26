namespace Island.Core.Tests;

public class TimerScaleTests
{
    static TimeSpan M(double minutes) => TimeSpan.FromMinutes(minutes);
    static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public void All_steps_are_equally_wide()
    {
        Assert.Equal(42, TimerScale.Steps);
        for (int step = 1; step <= TimerScale.Steps; step++)
            Assert.Equal(step / 42.0, TimerScale.PlaceOf(TimerScale.AtStep(step)), 0.0001);
        Assert.Equal(1, TimerScale.PlaceOf(M(5000)));
        Assert.Equal(0, TimerScale.PlaceOf(TimeSpan.Zero));
        Assert.All(TimerScale.Marks, mark => Assert.Contains(M(mark), Enumerable.Range(1, 42).Select(TimerScale.AtStep)));
    }

    /// <summary>Самая узкая шкала — 351 пиксель. Раньше между четвертью часа и часом на минуту приходилось два, и попасть в нужную не получалось.</summary>
    [Fact]
    public void Every_step_is_easy_to_hit()
    {
        var widths = Enumerable.Range(0, 352).GroupBy(x => TimerScale.At(x / 351.0)).Select(its => its.Count()).ToArray();
        Assert.Equal(42, widths.Length);
        Assert.All(widths, width => Assert.InRange(width, 4, 13)); // у последнего шага за краем шкалы только половина, а первому достаётся и ноль
        Assert.All(widths[1..^1], width => Assert.InRange(width, 8, 9));
    }

    [Theory]
    [InlineData(-1, 1)]
    [InlineData(0, 1)] // меньше минуты ползунком не поставить: для этого есть цифры
    [InlineData(15 / 42.0, 15)]
    [InlineData(15.4 / 42, 15)]
    [InlineData(15.6 / 42, 20)]
    [InlineData(24 / 42.0, 60)]
    [InlineData(27 / 42.0, 90)]
    [InlineData(34 / 42.0, 240)]
    [InlineData(1, 720)]
    [InlineData(2, 720)]
    public void Place_gives_time(double place, double minutes) => Assert.Equal(M(minutes), TimerScale.At(place));

    /// <summary>Куда поставили ползунок, там он и остаётся.</summary>
    [Fact]
    public void Every_place_holds()
    {
        var last = TimeSpan.Zero;
        for (int x = 0; x <= 351; x++)
        {
            var time = TimerScale.At(x / 351.0);
            Assert.True(time >= last, $"{x}: {time} после {last}");
            Assert.Equal(time, TimerScale.At(TimerScale.PlaceOf(time)));
            last = time;
        }
        Assert.Equal(TimerScale.Longest, last);
    }

    [Theory]
    [InlineData(14, 1, 15)]
    [InlineData(15, 1, 20)]
    [InlineData(15, -1, 14)]
    [InlineData(23, 1, 25)] // стояло между шагами: сначала до ближайшего
    [InlineData(23, -1, 20)]
    [InlineData(23, -2, 15)]
    [InlineData(60, 1, 70)]
    [InlineData(60, -1, 55)]
    [InlineData(120, 1, 150)]
    [InlineData(240, 2, 360)]
    [InlineData(720, 5, 720)]
    [InlineData(1, -3, 1)]
    [InlineData(0.5, -1, 0.5)] // поставленное цифрами колесо не увеличивает
    [InlineData(0, 1, 1)]
    public void Wheel_moves_by_steps(double minutes, int steps, double expected) => Assert.Equal(M(expected), TimerScale.Move(M(minutes), steps));

    [Theory]
    [InlineData(4.6, 1, 5.6)]
    [InlineData(4.6, -2, 2.6)]
    [InlineData(4.6, -9, 0.6)]  // остановить отсчёт колесом нельзя
    [InlineData(1, -1, 1)]
    [InlineData(20.5, 1, 25.5)]
    [InlineData(60, -1, 55)]
    [InlineData(60, 2, 80)]
    [InlineData(715, 3, 720)]
    public void Running_countdown_moves_without_rounding(double minutes, int steps, double expected) =>
        Assert.Equal(expected, TimerScale.Shift(M(minutes), steps).TotalMinutes, 0.0001);

    /// <summary>Щелчки колеса приходят по одному, и между ними время идёт.</summary>
    [Fact]
    public void Wheel_never_sticks_on_a_running_countdown()
    {
        var countdown = new Countdown();
        double now = 100;
        countdown.Start(M(4.7), now);
        for (int i = 0; i < 10; i++)
        {
            var before = countdown.Remaining(now += 0.05);
            countdown.Change(TimerScale.Shift(before, 1), now);
            Assert.Equal(1, (countdown.Remaining(now) - before).TotalMinutes, 0.0001);
        }
    }

    /// <summary>Цифрами время меняют ровно на столько, на сколько просят, и лишнее переходит в соседний разряд.</summary>
    [Theory]
    [InlineData(600, 5, 605)]
    [InlineData(600, -5, 595)]
    [InlineData(3595, 5, 3600)]
    [InlineData(97, 60, 157)]
    [InlineData(40, -60, 40)]  // от сорока секунд минута не отнимется
    [InlineData(60, -60, 0)]
    [InlineData(43190, 60, 43200)]
    public void Digits_change_the_time_exactly(double seconds, double by, double expected) => Assert.Equal(S(expected), TimerScale.Add(S(seconds), S(by), canBeZero: true));

    [Fact]
    public void Digits_do_not_stop_a_running_countdown()
    {
        Assert.Equal(S(60), TimerScale.Add(S(60), S(-60), canBeZero: false));
        Assert.Equal(S(4.3), TimerScale.Add(S(4.3), S(-5), canBeZero: false));
        Assert.Equal(S(1), TimerScale.Add(S(6), S(-5), canBeZero: false));
    }

    [Theory]
    [InlineData("0:15:00", 2, 45, "0:15:45")] // навели на секунды и набрали «45»
    [InlineData("0:15:45", 1, 7, "0:07:45")]
    [InlineData("0:15:45", 0, 2, "2:15:45")]
    [InlineData("0:15:45", 2, 99, "0:15:59")]
    [InlineData("0:15:45", 0, 12, "12:00:00")]
    public void One_part_can_be_typed(string time, int part, int value, string expected) => Assert.Equal(TimeSpan.Parse(expected), TimerScale.With(TimeSpan.Parse(time), part, value));

    [Theory]
    [InlineData("9", 540)]
    [InlineData("90", 5400)]
    [InlineData("1:", 60)]
    [InlineData("1:3", 63)]
    [InlineData("1:30", 90)]
    [InlineData("0.45", 45)]
    [InlineData("2,15", 135)]
    [InlineData("1:05:00", 3900)]
    [InlineData("9999", 43200)]
    public void Typed_time_is_understood(string typed, double seconds) => Assert.Equal(S(seconds), TimerScale.Read(typed));

    [Theory]
    [InlineData(":")]
    [InlineData("1:2:3:4")]
    public void Nonsense_is_not_time(string typed) => Assert.Null(TimerScale.Read(typed));

    [Fact]
    public void Marks_have_names() => Assert.Equal(["5", "10", "15", "30", "45", "1 ч", "2 ч", "4 ч", "12 ч"], TimerScale.Marks.Select(TimerScale.NameOf));
}
