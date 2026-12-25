namespace Island.Core;

public static class TimeText
{
    /// <summary>4:05 или 1:02:03. Доли секунды отбрасываются: так показывают прошедшее время.</summary>
    public static string Elapsed(TimeSpan time) => Format((long)Math.Floor(Math.Max(0, time.TotalSeconds)));

    /// <summary>То же для оставшегося времени: округление вверх, чтобы отсчёт начинался с полного числа и ноль означал конец.</summary>
    public static string Remaining(TimeSpan time) => Format((long)Math.Ceiling(Math.Max(0, time.TotalSeconds)));

    /// <summary>Когда часам без секунд пора смениться. Небольшой запас, чтобы не проснуться за мгновение до новой минуты.</summary>
    public static double NextMinute(double now, DateTime time) => now + 60.02 - time.TimeOfDay.TotalSeconds % 60;

    static string Format(long seconds) => seconds >= 3600
        ? $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}"
        : $"{seconds / 60}:{seconds % 60:00}";
}
