namespace Island.Core.Tests;

public class TimeTextTests
{
    [Theory]
    [InlineData(-5, "0:00")]
    [InlineData(0, "0:00")]
    [InlineData(0.999, "0:00")]
    [InlineData(9, "0:09")]
    [InlineData(59.999, "0:59")]
    [InlineData(60, "1:00")]
    [InlineData(245, "4:05")]
    [InlineData(3599.9, "59:59")]
    [InlineData(3600, "1:00:00")]
    [InlineData(3723, "1:02:03")]
    [InlineData(90_000, "25:00:00")]
    public void Elapsed_time_drops_fractions(double seconds, string expected) =>
        Assert.Equal(expected, TimeText.Elapsed(TimeSpan.FromSeconds(seconds)));

    [Theory]
    [InlineData(-5, "0:00")]
    [InlineData(0, "0:00")]
    [InlineData(0.001, "0:01")]
    [InlineData(59, "0:59")]
    [InlineData(59.001, "1:00")]
    [InlineData(299.5, "5:00")]
    [InlineData(300, "5:00")]
    [InlineData(3599.001, "1:00:00")]
    [InlineData(3600, "1:00:00")]
    [InlineData(3722.1, "1:02:03")]
    public void Remaining_time_rounds_up(double seconds, string expected) =>
        Assert.Equal(expected, TimeText.Remaining(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void Zero_remaining_means_the_very_end()
    {
        Assert.Equal("0:01", TimeText.Remaining(TimeSpan.FromTicks(1)));
        Assert.Equal("0:00", TimeText.Remaining(TimeSpan.Zero));
    }

    [Fact]
    public void Extreme_values_are_formatted()
    {
        Assert.Equal("0:00", TimeText.Elapsed(TimeSpan.MinValue));
        Assert.Equal("256204778:48:05", TimeText.Elapsed(TimeSpan.MaxValue));
    }

    [Theory]
    [InlineData(17, 42, 0, 60)]
    [InlineData(17, 42, 59.5, 0.5)]
    [InlineData(23, 59, 30, 30)]
    public void Clock_wakes_just_after_the_next_minute(int hour, int minute, double second, double expected)
    {
        double wait = TimeText.NextMinute(1000, new DateTime(2026, 12, 23, hour, minute, 0).AddSeconds(second)) - 1000;
        Assert.InRange(wait, expected, expected + 0.05);
    }
}
