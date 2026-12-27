using Island.Core;
using Island.Services;

namespace Island.Views;

/// <summary>Когда событие, двумя строками. Первая — главное: часы, а у событий без часов день. Вторая уточняет.</summary>
static class EventTimes
{
    /// <summary>В списке ближайших: «15:58–16:28», а под ними «Сегодня».</summary>
    public static (string Main, string Detail) Coming(CalendarEvent item, bool isRunning, DateTime now)
    {
        var day = item.Start.Date > now.Date ? item.Start.Date : now.Date;
        string when = isRunning ? L("Сейчас", "Now") : (day - now.Date).Days switch { 0 => L("Сегодня", "Today"), 1 => L("Завтра", "Tomorrow"), _ => WindowsLook.Date(day, isShort: true) };
        var lastDay = item.End > item.Start ? item.End.AddTicks(-1).Date : item.Start.Date;
        string lastDate = WindowsLook.Day(lastDay);
        // У пропущенной задачи «сегодня» было бы неправдой: она так и стоит на своём дне.
        if (item.IsTask && item.Start.Date < now.Date) return ((item.Task == TaskDay.Deadline ? L("Срок был ", "Was due ") : L("Задача на ", "Task for ")) + WindowsLook.Day(item.Start), "");
        if (item.IsDayTask) return ((item.Task == TaskDay.Deadline ? L("Крайний срок ", "Deadline ") : L("Задача на ", "Task for ")) + (IsEnglish && day > now.Date.AddDays(1) ? when : when.ToLowerInvariant()), "");
        if (item.IsAllDay) return (when, lastDay > item.Start.Date ? L($"до {lastDate}", $"until {lastDate}") : L("весь день", "all day"));
        // Ночь считается продолжением дня, а у более долгих событий важнее дата.
        if (IsLong(item)) return (when, isRunning ? L($"до {lastDate}", $"until {lastDate}") : $"{WindowsLook.Time(item.Start)}–{lastDate}");
        return (Hours(item.Start, item.End), when);
    }

    /// <summary>День уже назван в заголовке, поэтому здесь только часы.</summary>
    public static (string Main, string Detail) OnDay(CalendarEvent item, DateTime day)
    {
        if (item.IsDayTask) return (item.Task == TaskDay.Deadline ? L("Крайний срок", "Deadline") : L("Задача", "Task"), "");
        if (!item.IsAllDay && !IsLong(item) && item.Start >= day) return (Hours(item.Start, item.End), "");
        var lastDay = item.End > item.Start ? item.End.AddTicks(-1).Date : item.Start.Date;
        bool isNight = !item.IsAllDay && !IsLong(item); // ночь считается продолжением дня
        string until = lastDay > day && !isNight ? L($"до {WindowsLook.Day(lastDay)}", $"until {WindowsLook.Day(lastDay)}") : item.IsAllDay || item.End <= item.Start ? "" : L($"до {WindowsLook.Time(item.End)}", $"until {WindowsLook.Time(item.End)}");
        return (item.IsAllDay || item.Start <= day && item.End >= day.AddDays(1) ? L("Весь день", "All day") : item.Start < day ? L("С полуночи", "From midnight") : WindowsLook.Time(item.Start), until);
    }

    /// <summary>То же одной фразой: «Сегодня 15:58–16:28», «Завтра весь день», «Задача на завтра», «Крайний срок завтра».</summary>
    public static string Sentence((string Main, string Detail) when, bool hasDay) =>
        when.Detail.Length == 0 ? when.Main : hasDay && char.IsAsciiDigit(when.Main[0]) ? $"{when.Detail} {when.Main}" : $"{when.Main} {when.Detail}";

    /// <summary>«15:58–16:28» или «15:58», если у события нет длительности.</summary>
    public static string Hours(DateTime start, DateTime end) => end > start ? $"{WindowsLook.Time(start)}–{WindowsLook.Time(end)}" : WindowsLook.Time(start);

    static bool IsLong(CalendarEvent item) => item.End - item.Start >= TimeSpan.FromDays(1);
}
