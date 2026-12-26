namespace Island.Core;

/// <summary>
/// Шкала ползунка таймера: от минуты до двенадцати часов. Все шаги на ней одной ширины, и попасть мышью в любой одинаково легко, а сколько в шаге времени, зависит от места:
/// сначала минута, потом пять, десять, полчаса и час. Точнее время ставят самими цифрами, см. <see cref="Add"/>.
/// </summary>
public static class TimerScale
{
    /// <summary>Участки шкалы: до какой минуты тянется и сколько минут в шаге.</summary>
    static readonly (int End, int Step)[] s_parts = [(15, 1), (60, 5), (120, 10), (240, 30), (720, 60)];

    /// <summary>Подписанные отметки, в минутах.</summary>
    public static IReadOnlyList<int> Marks { get; } = [5, 10, 15, 30, 45, 60, 120, 240, 720]; // восьми часам рядом с последней, которая стоит у самого края, тесно

    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(s_parts[^1].End);

    /// <summary>Сколько шагов на всей шкале.</summary>
    public static int Steps { get; } = (int)StepOf(s_parts[^1].End);

    /// <summary>Где на шкале стоит это время: 0 — левый край, 1 — правый.</summary>
    public static double PlaceOf(TimeSpan time) => StepOf(time.TotalMinutes) / Steps;

    /// <summary>Время в этом месте шкалы, целым числом шагов.</summary>
    public static TimeSpan At(double place) => AtStep((int)Math.Round(Math.Clamp(place, 0, 1) * Steps, MidpointRounding.AwayFromZero));

    /// <summary>Время после стольких шагов от левого края; меньше одного не бывает.</summary>
    public static TimeSpan AtStep(int step)
    {
        step = Math.Clamp(step, 1, Steps);
        int start = 0;
        foreach (var (end, size) in s_parts)
        {
            int count = (end - start) / size;
            if (step <= count) return TimeSpan.FromMinutes(start + step * size);
            (step, start) = (step - count, end);
        }
        return Longest;
    }

    static double StepOf(double minutes)
    {
        double passed = 0;
        int start = 0;
        foreach (var (end, size) in s_parts)
        {
            if (minutes <= end) return passed + Math.Max(0, minutes - start) / size;
            passed += (end - start) / size;
            start = end;
        }
        return passed;
    }

    /// <summary>Время на столько шагов шкалы больше или меньше. Стояло оно между шагами — сначала до ближайшего: от 23 минут вверх — 25, вниз — 20.</summary>
    public static TimeSpan Move(TimeSpan time, int steps)
    {
        double at = StepOf(time.TotalMinutes);
        int step = (int)(steps > 0 ? Math.Floor(at + 0.0001) : Math.Ceiling(at - 0.0001)) + steps;
        var next = AtStep(step);
        return steps < 0 && next > time ? time : next;
    }

    /// <summary>
    /// То же для идущего отсчёта, но без округления до целых шагов: он всё время между ними. Иначе после «5:00» следующий шаг вверх снова дал бы пять минут,
    /// ведь осталось уже чуть меньше.
    /// </summary>
    public static TimeSpan Shift(TimeSpan time, int steps)
    {
        for (int i = 0; i < Math.Abs(steps); i++)
        {
            double minutes = time.TotalMinutes;
            time = Add(time, TimeSpan.FromMinutes(steps > 0 ? SizeAt(minutes) : -SizeAt(minutes - 0.001)), canBeZero: false);
        }
        return time;

        static int SizeAt(double minutes) => Array.Find(s_parts, part => minutes < part.End) is { Step: > 0 } its ? its.Step : s_parts[^1].Step;
    }

    /// <summary>Прибавляет ровно столько: так время меняют цифрами. Дальше пределов оно не уходит, а вычесть больше, чем есть, нельзя: от сорока секунд минута не отнимется.</summary>
    /// <param name="canBeZero">Будущий таймер по дороге к нужному числу бывает и нулевым, а идущий от этого кончился бы.</param>
    public static TimeSpan Add(TimeSpan time, TimeSpan by, bool canBeZero)
    {
        var next = time + by;
        return next < TimeSpan.Zero || next == TimeSpan.Zero && !canBeZero ? time : next > Longest ? Longest : next;
    }

    /// <summary>То же время, но с другими часами (0), минутами (1) или секундами (2).</summary>
    public static TimeSpan With(TimeSpan time, int part, int value)
    {
        int[] parts = [(int)time.TotalHours, time.Minutes, time.Seconds];
        parts[part] = Math.Min(value, part == 0 ? (int)Longest.TotalHours : 59);
        var next = new TimeSpan(parts[0], parts[1], parts[2]);
        return next > Longest ? Longest : next;
    }

    /// <summary>«15», «1 ч»: минуты без единиц, а часы с ними, чтобы не спутать.</summary>
    public static string NameOf(int mark) => mark < 60 ? $"{mark}" : $"{mark / 60} {L("ч", "h")}";

    /// <summary>
    /// Время, набранное на клавиатуре: «25» — минуты, «1:30» — минута и тридцать секунд, «1:05:00» — час пять. Двоеточие на русской раскладке далеко, поэтому годится и точка, и запятая.
    /// </summary>
    /// <returns>null, если это ещё не время.</returns>
    public static TimeSpan? Read(string typed)
    {
        string[] parts = typed.Split(':', '.', ',');
        if (parts.Length > 3 || !int.TryParse(parts[0], out int first)) return null;
        int second = 0, third = 0;
        if (parts.Length > 1 && parts[1].Length > 0 && !int.TryParse(parts[1], out second) || parts.Length > 2 && parts[2].Length > 0 && !int.TryParse(parts[2], out third)) return null;
        long seconds = parts.Length == 3 ? first * 3600L + second * 60 + third : first * 60L + second;
        return TimeSpan.FromSeconds(Math.Min(seconds, (long)Longest.TotalSeconds));
    }
}
