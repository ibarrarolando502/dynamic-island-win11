namespace Island.Core.Tests;

public class TimerScaleTests
{
    static TimeSpan M(double minutes) => TimeSpan.FromMinutes(minutes);

    [Fact]
    public void Marks_are_evenly_spaced()
    {
        for (int i = 0; i < TimerScale.Marks.Count; i++)
            Assert.Equal(i / 12.0, TimerScale.PlaceOf(M(TimerScale.Marks[i])), 0.0001);
        Assert.Equal(1, TimerScale.PlaceOf(M(5000)));
        Assert.Equal(0, TimerScale.PlaceOf(TimeSpan.Zero));
    }

    [Theory]
    [InlineData(-1, 1)]
    [InlineData(0, 1)]      // меньше минуты ползунком не поставить
    [InlineData(0.25, 15)]
    [InlineData(0.252, 15)]
    [InlineData(0.5, 60)]
    [InlineData(0.6666667, 120)]
    [InlineData(0.7083333, 150)]
    [InlineData(1, 720)]
    [InlineData(2, 720)]
    public void Place_gives_time(double place, double minutes) => Assert.Equal(M(minutes), TimerScale.At(place));

    /// <summary>Куда поставили ползунок, там он и остаётся; а время — всегда целое число шагов.</summary>
    [Fact]
    public void Every_place_holds()
    {
        var last = TimeSpan.Zero;
        for (int x = 0; x <= 645; x++)
        {
            var time = TimerScale.At(x / 645.0);
            Assert.True(time >= last, $"{x}: {time} после {last}");
            Assert.InRange(time, M(1), TimerScale.Longest);
            Assert.Equal(time, TimerScale.At(TimerScale.PlaceOf(time)));
            Assert.Equal(0, time.TotalMinutes % (time.TotalMinutes < 60 ? 1 : time.TotalMinutes < 180 ? 5 : 15));
            last = time;
        }
        Assert.Equal(TimerScale.Longest, last);
    }

    /// <summary>На самой узкой панели каждую минуту первого часа можно выбрать мышью.</summary>
    [Fact]
    public void Every_minute_of_the_first_hour_can_be_hit()
    {
        var hit = Enumerable.Range(0, 646).Select(x => TimerScale.At(x / 645.0)).ToHashSet();
        Assert.All(Enumerable.Range(1, 60), minute => Assert.Contains(M(minute), hit));
    }

    [Theory]
    [InlineData(15, 1, 16)]
    [InlineData(15, -1, 14)]
    [InlineData(1, -3, 1)]
    [InlineData(60, 1, 65)]
    [InlineData(60, -1, 59)]
    [InlineData(107, 1, 110)]
    [InlineData(107, -1, 105)]
    [InlineData(180, 1, 195)]
    [InlineData(180, -1, 175)]
    [InlineData(720, 5, 720)]
    [InlineData(14.5, 1, 15)]
    [InlineData(0.5, -1, 0.5)] // поставленное мелким шагом крупный не портит
    public void Wheel_moves_by_steps(double minutes, int steps, double expected) => Assert.Equal(M(expected), TimerScale.Move(M(minutes), steps, isFine: false));

    [Theory]
    [InlineData(5, 1, 5.25)]
    [InlineData(5, -2, 4.5)]
    [InlineData(1, -10, 0.25)]
    [InlineData(60, 1, 61)]
    [InlineData(60, -1, 59.75)]
    public void Fine_steps_are_fifteen_seconds(double minutes, int steps, double expected) => Assert.Equal(M(expected), TimerScale.Move(M(minutes), steps, isFine: true));

    [Theory]
    [InlineData(4.6, 1, 5.6)]
    [InlineData(4.6, -2, 2.6)]
    [InlineData(4.6, -9, 0.6)]  // ниже нуля колесо не уводит
    [InlineData(1, -1, 1)]
    [InlineData(60, -1, 59)]
    [InlineData(60, 2, 70)]
    [InlineData(715, 3, 720)]
    public void Running_countdown_moves_without_rounding(double minutes, int steps, double expected) =>
        Assert.Equal(expected, TimerScale.Shift(M(minutes), steps).TotalMinutes, 0.0001);

    [Theory]
    [InlineData(5, 1, 5.25)]
    [InlineData(5, -2, 4.5)]
    [InlineData(90, 1, 91)]
    public void Running_countdown_has_a_fine_step_too(double minutes, int steps, double expected) =>
        Assert.Equal(expected, TimerScale.Shift(M(minutes), steps, isFine: true).TotalMinutes, 0.0001);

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

    [Fact]
    public void Marks_have_names() => Assert.Equal(["0", "5", "10", "15", "30", "45", "1 ч", "1:30", "2 ч", "3 ч", "5 ч", "8 ч", "12 ч"], TimerScale.Marks.Select(TimerScale.NameOf));
}
