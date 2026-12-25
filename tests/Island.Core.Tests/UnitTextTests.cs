namespace Island.Core.Tests;

public class UnitTextTests
{
    [Theory]
    [InlineData(-5, "0 КБ/с")]
    [InlineData(0, "0 КБ/с")]
    [InlineData(700, "1 КБ/с")]
    [InlineData(840 * 1024, "840 КБ/с")]
    [InlineData(999.4 * 1024, "999 КБ/с")]
    [InlineData(999.6 * 1024, "1,0 МБ/с")]
    [InlineData(1.24 * 1024 * 1024, "1,2 МБ/с")]
    [InlineData(9.96 * 1024 * 1024, "10 МБ/с")]
    [InlineData(112.4 * 1024 * 1024, "112 МБ/с")]
    [InlineData(1.25 * 1024 * 1024 * 1024, "1,3 ГБ/с")]
    [InlineData(5000.0 * 1024 * 1024 * 1024, "5000 ГБ/с")]
    public void Speed(double bytes, string expected) => Assert.Equal(expected, UnitText.Speed(bytes));

    [Fact]
    public void Memory()
    {
        Assert.Equal("12,4 ГБ", UnitText.Gigabytes((ulong)(12.4 * (1L << 30))));
        Assert.Equal("32 ГБ", UnitText.Gigabytes((ulong)(31.8 * (1L << 30)), isRound: true));
    }
}
