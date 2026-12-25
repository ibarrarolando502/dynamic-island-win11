namespace Island.Core.Tests;

public class DayTextTests
{
    static readonly DateTime s_today = new(2026, 12, 24, 21, 30, 0);

    [Theory]
    [InlineData(0, "Сегодня")]
    [InlineData(1, "Завтра")]
    [InlineData(-1, "Вчера")]
    [InlineData(2, "Через 2 дня")]
    [InlineData(5, "Через 5 дней")]
    [InlineData(11, "Через 11 дней")]
    [InlineData(21, "Через 21 день")]
    [InlineData(112, "Через 112 дней")]
    [InlineData(-3, "3 дня назад")]
    [InlineData(-14, "14 дней назад")]
    [InlineData(-101, "101 день назад")]
    public void Says_how_far_a_day_is(int days, string expected) => Assert.Equal(expected, DayText.Distance(s_today.Date.AddDays(days), s_today));

    [Fact]
    public void Time_of_day_does_not_matter() => Assert.Equal("Завтра", DayText.Distance(s_today.Date.AddDays(1).AddMinutes(1), s_today));

    [Theory]
    [InlineData("2026-12-24", "52-я неделя")]
    [InlineData("2026-12-31", "53-я неделя")]
    [InlineData("2027-01-03", "53-я неделя")] // первые дни января относятся ещё к прошлому году
    [InlineData("2027-01-04", "1-я неделя")]
    public void Counts_weeks_as_iso_does(string day, string expected) => Assert.Equal(expected, DayText.Week(DateTime.Parse(day)));
}
