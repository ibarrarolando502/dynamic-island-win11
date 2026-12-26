namespace Island.Core.Tests;

public class LoudnessScaleTests
{
    static double Decibels(float level) => 20 * Math.Log10(LoudnessScale.ToFactor(level));

    [Theory]
    [InlineData(0.41f, -13.5)] // точки сняты с настоящих устройств: столько отвечает сама Windows
    [InlineData(0.28f, -18.8)]
    [InlineData(1, 0)]
    public void Follows_the_scale_of_windows(float level, double decibels) => Assert.Equal(decibels, Decibels(level), tolerance: 0.6);

    [Fact]
    public void Ends_are_silence_and_full_volume()
    {
        Assert.Equal((0, 1), (LoudnessScale.ToFactor(0), LoudnessScale.ToFactor(1)));
        Assert.Equal((0, 1), (LoudnessScale.FromFactor(0), LoudnessScale.FromFactor(1)));
        Assert.Equal((0, 1), (LoudnessScale.ToFactor(-0.3f), LoudnessScale.ToFactor(1.3f)));
    }

    [Fact]
    public void Every_click_of_the_wheel_can_be_heard_and_taken_back()
    {
        float factor = 1;
        for (int i = 49; i >= 0; i--) Step(-0.02f, i * 0.02f);
        for (int i = 1; i <= 50; i++) Step(0.02f, i * 0.02f);
        Assert.Equal(1, factor);

        void Step(float by, float expected) => Assert.Equal(expected, LoudnessScale.FromFactor(factor = LoudnessScale.Step(factor, by)), tolerance: 0.001);
    }

    [Fact]
    public void Turning_down_never_makes_it_louder()
    {
        for (float factor = 0; factor <= 1; factor += 0.0007f) // громкость могли поставить и в самом микшере, на любое место
        {
            Assert.True(LoudnessScale.Step(factor, -0.02f) < factor || factor == 0);
            Assert.True(LoudnessScale.Step(factor, 0.02f) > factor || factor > 0.99f);
        }
    }
}
