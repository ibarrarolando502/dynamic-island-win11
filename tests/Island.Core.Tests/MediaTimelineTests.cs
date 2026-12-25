namespace Island.Core.Tests;

public class MediaTimelineTests
{
    static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    static MediaTimeline Timeline(double end, double position, double updatedAgo) =>
        new(TimeSpan.Zero, TimeSpan.FromSeconds(end), TimeSpan.FromSeconds(position), Now.AddSeconds(-updatedAgo));

    [Theory]
    [InlineData(200, 200)]
    [InlineData(0, 0)]
    [InlineData(-5, 0)]
    [InlineData(365 * 86400.0, 0)]
    public void Duration_of_a_live_stream_is_zero(double end, double expected) =>
        Assert.Equal(expected, Timeline(end, 0, 0).Duration.TotalSeconds);

    [Theory]
    [InlineData(200, 50, 10, 1, 10)]
    [InlineData(200, 50, -10, 1, 0)]     // время из будущего
    [InlineData(200, 50, 1e10, 1, 0)]    // нулевое время
    [InlineData(200, 50, 154, 1, 154)]   // чуть дальше конца ещё допустимо
    [InlineData(200, 50, 156, 1, 0)]     // трек уже должен был кончиться
    [InlineData(200, 50, 80, 2, 0)]      // то же с учётом скорости
    [InlineData(0, 50, 5000, 1, 5000)]   // у эфира конца нет
    public void Age_is_trusted_only_while_the_track_could_still_play(double end, double position, double updatedAgo, double rate, double expected) =>
        Assert.Equal(expected, Timeline(end, position, updatedAgo).Age(rate, Now), 0.001);
}
