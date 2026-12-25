namespace Island.Core.Tests;

public class BatteryNoticeTests
{
    [Theory]
    [InlineData(50, false, 50, true, true)]   // подключили зарядку
    [InlineData(50, true, 50, false, true)]   // отключили
    [InlineData(21, false, 20, false, true)]  // порог 20 %
    [InlineData(25, false, 8, false, true)]   // проскочили порог после сна
    [InlineData(6, false, 5, false, true)]    // порог 5 %
    [InlineData(50, false, 49, false, false)] // обычный расход
    [InlineData(20, false, 19, false, false)] // о пороге уже сказали
    [InlineData(19, false, 21, false, false)] // заряд не падает
    [InlineData(21, true, 20, true, false)]   // на зарядке пороги не важны
    public void Speaks_only_when_it_matters(int oldPercent, bool oldPlugged, int newPercent, bool newPlugged, bool expected) =>
        Assert.Equal(expected, BatteryNotice.IsNeeded(new PowerStatus(oldPercent, oldPlugged), new PowerStatus(newPercent, newPlugged)));

    [Fact]
    public void Silent_when_the_battery_appears_or_disappears()
    {
        Assert.False(BatteryNotice.IsNeeded(null, new PowerStatus(10, false)));
        Assert.False(BatteryNotice.IsNeeded(new PowerStatus(10, false), null));
        Assert.False(BatteryNotice.IsNeeded(null, null));
    }
}
