using System.Globalization;

namespace Island.Core;

/// <summary>Слова о днях: далеко ли до них и какая это неделя.</summary>
public static class DayText
{
    /// <summary>Сегодня, Завтра, Через 5 дней, 3 дня назад.</summary>
    public static string Distance(DateTime day, DateTime today) => (day.Date - today.Date).Days switch
    {
        0 => "Сегодня",
        1 => "Завтра",
        -1 => "Вчера",
        > 0 and var days => $"Через {Count(days)}",
        var days => $"{Count(-days)} назад",
    };

    /// <summary>1 день, 2 дня, 5 дней.</summary>
    public static string Count(int days) => Count(days, "день", "дня", "дней");

    /// <summary>Число вместе со словом в нужной форме: 1, 2 и 5.</summary>
    public static string Count(int count, string one, string few, string many) =>
        $"{count} " + (IsOne(count) ? one : count % 10 is >= 2 and <= 4 && count % 100 is < 12 or > 14 ? few : many);

    /// <summary>Требует ли число единственного числа: 1, 21, но не 11.</summary>
    public static bool IsOne(int count) => count % 10 == 1 && count % 100 != 11;

    /// <summary>53-я неделя: счёт ISO 8601, недели с понедельника.</summary>
    public static string Week(DateTime day) => $"{ISOWeek.GetWeekOfYear(day)}-я неделя";
}
