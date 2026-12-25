namespace Island.Core.Tests;

public class MediaSnapshotTests
{
    const double T = 1_234_567.891;

    static MediaSnapshot Track(double position, double duration, bool playing = true, double rate = 1) => new()
    {
        Title = "", Artist = "",
        IsPlaying = playing,
        Position = TimeSpan.FromSeconds(position),
        Duration = TimeSpan.FromSeconds(duration),
        PositionTime = T,
        Rate = rate,
    };

    [Theory]
    [InlineData(1, 0, 60)]
    [InlineData(1, 30, 90)]
    [InlineData(1.5, 30, 105)]
    [InlineData(0.5, 30, 75)]
    [InlineData(0, 30, 60)]
    [InlineData(-2, 10, 40)]
    public void Playing_position_follows_the_clock_and_the_rate(double rate, double elapsed, double expected) =>
        Assert.Equal(expected, Track(60, 200, rate: rate).PositionAt(T + elapsed).TotalSeconds, 0.00001);

    [Fact]
    public void Rate_is_normal_unless_told_otherwise() =>
        Assert.Equal(1, new MediaSnapshot { Title = "", Artist = "" }.Rate);

    [Fact]
    public void Paused_position_stands_still() =>
        Assert.Equal(TimeSpan.FromSeconds(60), Track(60, 200, playing: false).PositionAt(T + 1000));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Position_does_not_pass_the_end(bool playing)
    {
        Assert.Equal(TimeSpan.FromSeconds(200), Track(250, 200, playing).PositionAt(T));
        Assert.Equal(TimeSpan.FromSeconds(200), Track(200, 200, playing).PositionAt(T + 5));
    }

    [Fact]
    public void Position_does_not_go_below_zero()
    {
        Assert.Equal(TimeSpan.Zero, Track(-3, 200, playing: false).PositionAt(T));
        Assert.Equal(TimeSpan.Zero, Track(5, 200, rate: -1).PositionAt(T + 60));
    }

    [Fact]
    public void Unknown_duration_does_not_limit_the_position() =>
        Assert.Equal(7260, Track(60, 0).PositionAt(T + 7200).TotalSeconds, 0.00001);

    [Fact]
    public void Position_reported_for_the_future_is_not_moved_back() =>
        Assert.Equal(TimeSpan.FromSeconds(60), Track(60, 200).PositionAt(T - 5));
}
