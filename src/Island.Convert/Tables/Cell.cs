namespace Island.Convert.Tables;

public enum CellKind : byte { Empty, Text, Number, Percent, /// <summary>Число дней, как их считает Excel.</summary>
    Date, DateTime, Time }

public readonly record struct Cell(CellKind Kind, string Text = "", double Number = 0)
{
    public static Cell Of(string text) => text.Length == 0 ? default : new(CellKind.Text, text);
}

/// <summary>Лист таблицы. Строки читаются по одной, чтобы миллион их не лежал в памяти.</summary>
public sealed record Sheet(string Name, IEnumerable<Cell[]> Rows);
