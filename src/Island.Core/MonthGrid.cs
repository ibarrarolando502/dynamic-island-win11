namespace Island.Core;

/// <summary>Раскладка месяца: всегда шесть недель, по краям стоят дни соседних месяцев. Поэтому клетки не прыгают, когда месяц листают.</summary>
/// <param name="Month">Первое число месяца.</param>
/// <param name="First">День в первой клетке.</param>
public readonly record struct MonthGrid(DateTime Month, DateTime First)
{
    public const int Columns = 7, Rows = 6, Cells = Columns * Rows;

    /// <param name="date">Любой день месяца.</param>
    public static MonthGrid For(DateTime date, DayOfWeek firstDayOfWeek)
    {
        var month = new DateTime(date.Year, date.Month, 1);
        return new(month, month.AddDays(-((month.DayOfWeek - firstDayOfWeek + Columns) % Columns)));
    }

    public DateTime this[int cell] => First.AddDays(cell);

    /// <summary>День после последней клетки.</summary>
    public DateTime End => First.AddDays(Cells);

    /// <returns>null, если этого дня среди клеток нет.</returns>
    public int? CellOf(DateTime day) => (day.Date - First).Days is var cell and >= 0 and < Cells ? cell : null;

    /// <summary>Свой ли это день или соседнего месяца.</summary>
    public bool IsOwn(DateTime day) => (day.Year, day.Month) == (Month.Year, Month.Month);
}
