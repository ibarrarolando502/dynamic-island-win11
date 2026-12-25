namespace Island.Core.Tests;

public class CountdownTests
{
    const double T = 1_234_567.891;

    readonly Countdown _countdown = new();

    static void AssertSeconds(double expected, TimeSpan actual) => Assert.Equal(expected, actual.TotalSeconds, 0.00001);

    [Fact]
    public void New_countdown_is_idle()
    {
        Assert.False(_countdown.IsActive);
        Assert.Equal(TimeSpan.Zero, _countdown.Remaining(T));
        Assert.Equal(double.PositiveInfinity, _countdown.FinishAt);
        Assert.False(_countdown.TryFinish(T));
        _countdown.TogglePause(T);
        Assert.False(_countdown.IsPaused);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Duration_must_be_positive(int seconds) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => _countdown.Start(TimeSpan.FromSeconds(seconds), T));

    [Fact]
    public void Counts_down_to_zero_and_not_below()
    {
        _countdown.Start(TimeSpan.FromMinutes(5), T);
        AssertSeconds(300, _countdown.Remaining(T));
        AssertSeconds(200.5, _countdown.Remaining(T + 99.5));
        Assert.Equal(TimeSpan.Zero, _countdown.Remaining(T + 301));
    }

    [Fact]
    public void Finishes_exactly_once_and_exactly_at_the_promised_moment()
    {
        _countdown.Start(TimeSpan.FromSeconds(10), T);
        Assert.False(_countdown.TryFinish(T + 9.999));
        Assert.True(_countdown.IsActive);
        Assert.True(_countdown.TryFinish(_countdown.FinishAt));
        Assert.False(_countdown.IsActive);
        Assert.False(_countdown.TryFinish(T + 20));
        Assert.Equal(double.PositiveInfinity, _countdown.FinishAt);
    }

    [Fact]
    public void Finishes_after_the_computer_slept_past_the_end()
    {
        _countdown.Start(TimeSpan.FromSeconds(10), T);
        Assert.True(_countdown.TryFinish(T + 100_000));
    }

    [Fact]
    public void Pause_stops_the_clock_and_resume_continues()
    {
        _countdown.Start(TimeSpan.FromSeconds(60), T);
        _countdown.TogglePause(T + 20);
        Assert.True(_countdown.IsActive && _countdown.IsPaused);
        Assert.Equal(double.PositiveInfinity, _countdown.FinishAt);
        Assert.False(_countdown.TryFinish(T + 1000));
        AssertSeconds(40, _countdown.Remaining(T + 1000));

        _countdown.TogglePause(T + 1000);
        Assert.False(_countdown.IsPaused);
        AssertSeconds(30, _countdown.Remaining(T + 1010));
        Assert.Equal(T + 1040, _countdown.FinishAt, 0.00001);
    }

    [Fact]
    public void Many_pauses_do_not_lose_time()
    {
        _countdown.Start(TimeSpan.FromHours(1), T);
        double now = T;
        for (int i = 0; i < 1000; i++)
        {
            _countdown.TogglePause(now += 0.1);
            _countdown.TogglePause(now += 7.3);
        }
        AssertSeconds(3500, _countdown.Remaining(now));
    }

    [Fact]
    public void Pause_pressed_after_the_end_does_not_lose_the_signal()
    {
        _countdown.Start(TimeSpan.FromSeconds(1), T);
        _countdown.TogglePause(T + 1.01);
        Assert.Equal(TimeSpan.Zero, _countdown.Remaining(T + 2));
        _countdown.TogglePause(T + 5);
        Assert.True(_countdown.TryFinish(T + 5));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Cancel_silences_the_countdown(bool paused)
    {
        _countdown.Start(TimeSpan.FromSeconds(10), T);
        if (paused) _countdown.TogglePause(T + 1);
        _countdown.Cancel();
        Assert.False(_countdown.IsActive || _countdown.IsPaused);
        Assert.Equal(TimeSpan.Zero, _countdown.Remaining(T + 2));
        Assert.False(_countdown.TryFinish(T + 100));
    }

    [Fact]
    public void Start_replaces_a_paused_countdown()
    {
        _countdown.Start(TimeSpan.FromSeconds(10), T);
        _countdown.TogglePause(T + 1);
        _countdown.Start(TimeSpan.FromSeconds(30), T + 2);
        Assert.False(_countdown.IsPaused);
        AssertSeconds(25, _countdown.Remaining(T + 7));
    }

    // Лишняя доля секунды из-за округления показала бы 5:01 вместо 5:00.
    [Theory]
    [InlineData(0.1)]
    [InlineData(98_765.4321)]
    [InlineData(1_234_567.891)]
    [InlineData(31_536_000.7)]
    public void Fresh_countdown_reads_as_the_full_duration(double now)
    {
        for (int minutes = 1; minutes <= 90; minutes++)
        {
            var duration = TimeSpan.FromMinutes(minutes);
            _countdown.Start(duration, now);
            Assert.Equal(TimeText.Remaining(duration), TimeText.Remaining(_countdown.Remaining(now)));
        }
    }

    [Fact]
    public void Ticks_exactly_when_the_shown_second_changes()
    {
        _countdown.Start(TimeSpan.FromSeconds(3), T);
        double now = T;
        var shown = new List<string>();
        while (!_countdown.TryFinish(now))
        {
            shown.Add(TimeText.Remaining(_countdown.Remaining(now)));
            double next = _countdown.NextTick(now);
            Assert.InRange(next - now, 1e-9, 1.0001);
            // За мгновение до срока надпись ещё прежняя.
            Assert.Equal(shown[^1], TimeText.Remaining(_countdown.Remaining(next - 0.001)));
            now = next;
        }
        Assert.Equal(["0:03", "0:02", "0:01"], shown);
    }

    [Fact]
    public void Does_not_tick_while_idle_or_paused()
    {
        Assert.Equal(double.PositiveInfinity, _countdown.NextTick(T));
        _countdown.Start(TimeSpan.FromSeconds(3), T);
        _countdown.TogglePause(T + 1);
        Assert.Equal(double.PositiveInfinity, _countdown.NextTick(T + 1));
    }

    [Fact]
    public void Time_can_be_changed_on_the_run()
    {
        _countdown.Start(TimeSpan.FromMinutes(10), T);
        _countdown.Change(TimeSpan.FromMinutes(20), T + 60);
        AssertSeconds(20 * 60, _countdown.Remaining(T + 60));
        Assert.Equal(T + 60 + 20 * 60, _countdown.FinishAt, 0.001);
        Assert.Equal(0.5, _countdown.Left(T + 60 + 600), 0.0001); // доля считается уже от нового времени
        _countdown.Change(TimeSpan.Zero, T + 100);
        AssertSeconds(20 * 60 - 40, _countdown.Remaining(T + 100)); // до нуля отсчёт доходит только сам
    }

    [Fact]
    public void Changing_a_paused_countdown_does_not_resume_it()
    {
        _countdown.Start(TimeSpan.FromMinutes(10), T);
        _countdown.TogglePause(T + 60);
        _countdown.Change(TimeSpan.FromMinutes(3), T + 100);
        Assert.True(_countdown.IsPaused);
        AssertSeconds(180, _countdown.Remaining(T + 500));
        _countdown.Cancel();
        _countdown.Change(TimeSpan.FromMinutes(1), T + 600);
        Assert.False(_countdown.IsActive);
    }
}
