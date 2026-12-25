namespace Island.Core.Tests;

public class MonthGridTests
{
    [Theory]
    [InlineData("2026-12-15", DayOfWeek.Monday, "2026-11-30")] // 1 декабря 2026 — вторник
    [InlineData("2026-12-15", DayOfWeek.Sunday, "2026-11-29")]
    [InlineData("2027-02-01", DayOfWeek.Monday, "2027-02-01")] // ровно четыре недели, и всё равно с первой клетки
    [InlineData("2028-02-29", DayOfWeek.Monday, "2028-01-31")] // високосный год
    [InlineData("2026-11-30", DayOfWeek.Monday, "2026-10-26")] // начинается с воскресенья, шесть строк
    [InlineData("2027-01-01", DayOfWeek.Monday, "2026-12-28")]
    public void Starts_with_the_week_of_the_first_day(string date, DayOfWeek first, string expected)
    {
        var day = DateTime.Parse(date);
        var grid = MonthGrid.For(day.AddHours(13), first);
        Assert.Equal(DateTime.Parse(expected), grid.First);
        Assert.Equal(new DateTime(day.Year, day.Month, 1), grid.Month);
    }

    [Theory]
    [InlineData(DayOfWeek.Monday)]
    [InlineData(DayOfWeek.Sunday)]
    [InlineData(DayOfWeek.Saturday)]
    public void Every_day_of_the_month_has_a_cell_under_its_weekday(DayOfWeek first)
    {
        for (var date = new DateTime(2026, 1, 1); date.Year < 2029; date = date.AddDays(1))
        {
            var grid = MonthGrid.For(date, first);
            int cell = grid.CellOf(date.AddHours(23))!.Value;
            Assert.Equal(date, grid[cell]);
            Assert.Equal(date.DayOfWeek, (DayOfWeek)(((int)first + cell % MonthGrid.Columns) % 7));
            Assert.True(grid.IsOwn(date));
        }
    }

    [Fact]
    public void Neighbouring_months_fill_the_rest()
    {
        var grid = MonthGrid.For(new(2026, 12, 24), DayOfWeek.Monday);
        Assert.False(grid.IsOwn(grid[0]));
        Assert.Equal(new DateTime(2027, 1, 10), grid[MonthGrid.Cells - 1]);
        Assert.Null(grid.CellOf(new(2026, 11, 29)));
        Assert.Null(grid.CellOf(grid.End));
        Assert.False(grid.IsOwn(new(2025, 12, 24)));
    }
}
