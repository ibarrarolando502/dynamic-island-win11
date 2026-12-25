namespace Island.Core.Tests;

public class EventTextTests
{
    [Theory]
    [InlineData("FREQ=DAILY", "Каждый день")]
    [InlineData("FREQ=DAILY;INTERVAL=3", "Каждые 3 дня")]
    [InlineData("FREQ=DAILY;INTERVAL=10", "Каждые 10 дней")]
    [InlineData("FREQ=DAILY;INTERVAL=21", "Каждый 21 день")]
    [InlineData("FREQ=DAILY;COUNT=5", "5 дней подряд")]
    [InlineData("FREQ=DAILY;UNTIL=20270110T235959", "Каждый день до 10 января")]
    [InlineData("FREQ=WEEKLY", "Каждую неделю")]
    [InlineData("FREQ=WEEKLY;INTERVAL=2", "Каждые 2 недели")]
    [InlineData("FREQ=WEEKLY;INTERVAL=2;BYDAY=FR", "Каждые 2 недели по пятницам")]
    [InlineData("FREQ=WEEKLY;BYDAY=MO", "Каждый понедельник")]
    [InlineData("FREQ=WEEKLY;BYDAY=WE", "Каждую среду")]
    [InlineData("FREQ=WEEKLY;BYDAY=SU", "Каждое воскресенье")]
    [InlineData("FREQ=WEEKLY;BYDAY=TU,TH", "По вторникам и четвергам")]
    [InlineData("FREQ=WEEKLY;BYDAY=TU,TH;COUNT=2", "Во вторник и в четверг")]
    [InlineData("FREQ=WEEKLY;BYDAY=MO,WE,FR", "По понедельникам, средам и пятницам")]
    [InlineData("FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR", "По будням")]
    [InlineData("FREQ=WEEKLY;BYDAY=SA,SU", "По выходным")]
    [InlineData("FREQ=MONTHLY", "Каждый месяц")]
    [InlineData("FREQ=MONTHLY;BYMONTHDAY=5", "Каждый месяц 5-го числа")]
    [InlineData("FREQ=MONTHLY;BYDAY=1MO", "Каждый первый понедельник месяца")]
    [InlineData("FREQ=MONTHLY;BYDAY=2TU", "Каждый второй вторник месяца")]
    [InlineData("FREQ=MONTHLY;BYDAY=3TH", "Каждый третий четверг месяца")]
    [InlineData("FREQ=MONTHLY;BYDAY=3WE", "Каждую третью среду месяца")]
    [InlineData("FREQ=MONTHLY;BYDAY=-1FR", "Каждую последнюю пятницу месяца")]
    [InlineData("FREQ=MONTHLY;BYDAY=-1MO", "Каждый последний понедельник месяца")]
    [InlineData("FREQ=MONTHLY;BYDAY=1SU", "Каждое первое воскресенье месяца")]
    [InlineData("FREQ=MONTHLY;BYDAY=3SU", "Каждое третье воскресенье месяца")]
    [InlineData("FREQ=MONTHLY;BYDAY=-1SU", "Каждое последнее воскресенье месяца")]
    [InlineData("FREQ=MONTHLY;INTERVAL=3", "Каждые 3 месяца")]
    [InlineData("FREQ=YEARLY", "Каждый год")]
    [InlineData("FREQ=MONTHLY;BYMONTHDAY=1,15", "Каждый месяц 1-го и 15-го числа")]
    [InlineData("FREQ=MONTHLY;BYMONTHDAY=-1", "Каждый последний день месяца")]
    public void NamesTheRepetition(string rule, string expected) => Assert.Equal(expected, EventText.Repeat(rule));

    [Theory]
    [InlineData("FREQ=WEEKLY;BYDAY=MO,WE,FR", "По пн, ср и пт")]
    [InlineData("FREQ=WEEKLY;BYDAY=TU,TH;UNTIL=20270531T235959", "По вт и чт до 31 мая")]
    [InlineData("FREQ=WEEKLY;INTERVAL=2;BYDAY=MO", "Каждые 2 недели по пн")]
    [InlineData("FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR", "По будням")]
    [InlineData("FREQ=MONTHLY;BYDAY=-1FR", "Каждую последнюю пт месяца")]
    [InlineData("FREQ=MONTHLY;BYDAY=2MO", "Каждый второй пн месяца")]
    public void NamesTheRepetitionBriefly(string rule, string expected) => Assert.Equal(expected, EventText.Repeat(rule, isShort: true));

    // Файл с событиями можно подменить выгрузкой из другого календаря, а там правила бывают какие угодно.
    [Theory]
    [InlineData("FREQ=YEARLY;BYDAY=20MO", "Каждый год")]
    [InlineData("FREQ=YEARLY;BYDAY=1MO", "Каждый год")]
    [InlineData("FREQ=MONTHLY;INTERVAL=3;BYDAY=-1FR", "Каждые 3 месяца")]
    [InlineData("FREQ=MONTHLY;BYDAY=FR;BYMONTHDAY=13", "Каждый месяц")]
    [InlineData("FREQ=DAILY;COUNT=5;INTERVAL=2", "Каждые 2 дня")]
    [InlineData("FREQ=WEEKLY;BYDAY=MO;UNTIL= 20270531", "Каждый понедельник до 31 мая")]
    [InlineData("FREQ=MONTHLY;BYMONTHDAY=-2", "Каждый месяц")]
    [InlineData("FREQ=MONTHLY;BYDAY=MO,TU,WE,TH,FR;BYSETPOS=-1", "Каждый месяц")]
    [InlineData("FREQ=WEEKLY;COUNT=10;BYDAY=MO", "Каждую неделю")]
    [InlineData("FREQ=DAILY;;", "Каждый день")]
    [InlineData("FREQ=WEEKLY;BYDAY=MO;WKST=SU", "Каждую неделю")]
    public void ForeignRuleIsNotDescribedWrongly(string rule, string expected) => Assert.Equal(expected, EventText.Repeat(rule));

    [Theory]
    [InlineData(new[] { 10, 0 }, false, true, "Напомню за 10 минут и в момент начала")]
    [InlineData(new[] { 60, 0 }, false, true, "Напомню за час и в момент начала")]
    [InlineData(new[] { 90, 0 }, false, true, "Напомню за 1 час 30 минут и в момент начала")]
    [InlineData(new[] { 1440, 60, 0 }, false, true, "Напомню за день, за час и в момент начала")]
    [InlineData(new[] { 0 }, false, true, "Напомню в момент начала")]
    [InlineData(new[] { 0 }, false, false, "Напомню в это время")]
    [InlineData(new int[0], false, true, "Без напоминания")]
    [InlineData(new[] { -540 }, true, true, "Напомню утром, в 9:00")]
    [InlineData(new[] { 900, -540 }, true, true, "Напомню накануне и утром, в 9:00")]
    [InlineData(new[] { 2340, -540 }, true, true, "Напомню за 2 дня и утром, в 9:00")]
    public void NamesTheReminders(int[] leads, bool isAllDay, bool hasLength, string expected) => Assert.Equal(expected, EventText.Reminder(leads, isAllDay, hasLength, "9:00"));

    [Theory]
    [InlineData(1, "1 минуту")]
    [InlineData(2, "2 минуты")]
    [InlineData(15, "15 минут")]
    [InlineData(21, "21 минуту")]
    [InlineData(60, "час")]
    [InlineData(61, "1 час 1 минуту")]
    [InlineData(120, "2 часа")]
    [InlineData(300, "5 часов")]
    [InlineData(1440, "день")]
    [InlineData(2880, "2 дня")]
    public void NamesTheLength(int minutes, string expected) => Assert.Equal(expected, EventText.Length(minutes));

    static readonly DateTime s_start = new(2026, 12, 25, 17, 0, 0);

    [Theory]
    [InlineData(-10, "Через 10 минут")]
    [InlineData(-0.5, "Через 1 минуту")]
    [InlineData(-90, "Через 1 час 30 минут")]
    [InlineData(-1440, "Завтра")]
    [InlineData(-2880, "Через 2 дня")]
    [InlineData(0, "Начинается сейчас")]
    [InlineData(0.9, "Начинается сейчас")]
    [InlineData(3, "Началось")]
    [InlineData(600, "Началось вчера")]
    public void ReminderSaysWhen(double minutes, string expected) =>
        Assert.Equal(expected, EventText.When(new("Встреча", "", s_start, s_start.AddHours(1), false), s_start.AddMinutes(minutes)));

    [Theory]
    [InlineData(0, "Сейчас")]
    [InlineData(30, "Было")]
    public void RequestToRemindHasNoBeginning(double minutes, string expected) =>
        Assert.Equal(expected, EventText.When(new("Выключить духовку", "", s_start, s_start, false), s_start.AddMinutes(minutes)));

    [Theory]
    [InlineData(9, "Сегодня")]
    [InlineData(-15, "Завтра")]
    public void WholeDayIsNamed(double hours, string expected) =>
        Assert.Equal(expected, EventText.When(new("Отпуск", "", s_start.Date, s_start.Date.AddDays(3), true), s_start.Date.AddHours(hours)));
}
