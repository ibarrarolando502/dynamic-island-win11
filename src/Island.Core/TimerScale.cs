namespace Island.Core;

/// <summary>
/// Шкала ползунка таймера: от минуты до двенадцати часов. Отметки стоят через равные промежутки, а время между ними разное: первый час, который
/// нужен чаще всего, занимает половину, и каждую минуту на нём легко поймать мышью.
/// </summary>
public static class TimerScale
{
    /// <summary>Отметки в минутах; первая — левый край, последняя — правый.</summary>
    public static IReadOnlyList<int> Marks { get; } = [0, 5, 10, 15, 30, 45, 60, 90, 120, 180, 300, 480, 720];

    /// <summary>Мельче этого время не меняется.</summary>
    public static readonly TimeSpan Fine = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(Marks[^1]);

    /// <summary>Где на шкале стоит это время: 0 — левый край, 1 — правый.</summary>
    public static double PlaceOf(TimeSpan time)
    {
        double minutes = Math.Clamp(time.TotalMinutes, 0, Marks[^1]);
        int i = 1;
        while (minutes > Marks[i]) i++;
        return (i - 1 + (minutes - Marks[i - 1]) / (Marks[i] - Marks[i - 1])) / (Marks.Count - 1);
    }

    /// <summary>Время в этом месте шкалы, целым числом шагов.</summary>
    public static TimeSpan At(double place)
    {
        double position = Math.Clamp(place, 0, 1) * (Marks.Count - 1);
        int i = Math.Min((int)position, Marks.Count - 2);
        double minutes = Marks[i] + (position - i) * (Marks[i + 1] - Marks[i]);
        int step = StepAt(minutes);
        return TimeSpan.FromMinutes(Math.Max(1, Math.Round(minutes / step) * step));
    }

    /// <summary>Время на столько шагов больше или меньше: по минуте, после часа по пять, после трёх часов по пятнадцать.</summary>
    /// <param name="isFine">Мелкий шаг: пятнадцать секунд, а после часа минута.</param>
    public static TimeSpan Move(TimeSpan time, int steps, bool isFine)
    {
        for (int i = 0; i < Math.Abs(steps); i++)
        {
            double minutes = time.TotalMinutes, edge = steps > 0 ? minutes : minutes - 0.001; // вниз от часа шаг уже минутный
            double step = !isFine ? StepAt(edge) : edge < 60 ? Fine.TotalMinutes : 1;
            // К целому числу шагов: от 1:47 вверх — 1:50, вниз — 1:45.
            minutes = steps > 0 ? (Math.Floor(minutes / step + 0.0001) + 1) * step : (Math.Ceiling(minutes / step - 0.0001) - 1) * step;
            time = TimeSpan.FromMinutes(Math.Clamp(minutes, isFine ? Fine.TotalMinutes : Math.Min(1, time.TotalMinutes), Marks[^1]));
        }
        return time;
    }

    /// <summary>
    /// То же для идущего отсчёта, но без округления до целых шагов: он всё время между ними. Иначе после «5:00» следующий шаг вверх снова дал бы пять минут,
    /// ведь осталось уже чуть меньше.
    /// </summary>
    /// <param name="isFine">Мелкий шаг: пятнадцать секунд, а после часа минута.</param>
    public static TimeSpan Shift(TimeSpan time, int steps, bool isFine = false)
    {
        for (int i = 0; i < Math.Abs(steps); i++)
        {
            double minutes = time.TotalMinutes, next = steps > 0 ? minutes + Step(minutes) : minutes - Step(minutes - 0.001);
            if (next <= 0) break; // остановить отсчёт колесом нельзя
            time = TimeSpan.FromMinutes(Math.Min(next, Marks[^1]));
        }
        return time;

        double Step(double minutes) => !isFine ? StepAt(minutes) : minutes < 60 ? Fine.TotalMinutes : 1;
    }

    static int StepAt(double minutes) => minutes < 60 ? 1 : minutes < 180 ? 5 : 15;

    /// <summary>«15», «1 ч», «1:30»: минуты без единиц, а часы с ними, чтобы не спутать.</summary>
    public static string NameOf(int mark) => mark < 60 ? $"{mark}" : mark % 60 == 0 ? $"{mark / 60} ч" : $"{mark / 60}:{mark % 60:00}";
}
