using Island.Core.Calendars;

namespace Island.Core.Tests;

public class RemindersTests
{
    static readonly DateTime s_noon = new(2026, 12, 23, 12, 0, 0);

    static CalendarEvent At(double minutes, string title = "Встреча") =>
        new(title, "", s_noon.AddMinutes(minutes), s_noon.AddMinutes(minutes + 30), false);

    /// <summary>Событие, записанное в самом острове.</summary>
    static CalendarEvent Own(DateTime start, bool isAllDay, params int[] leads)
    {
        var own = new OwnEvent("1", "Своё", start, isAllDay ? start.AddDays(1) : start.AddHours(1), isAllDay, null, leads, []);
        return new(own.Title, "", own.Start, own.End, isAllDay, own);
    }

    static CalendarEvent? Take(Reminders reminders, IReadOnlyList<CalendarEvent> events, DateTime now)
    {
        reminders.Collect(events, now);
        return reminders.Take();
    }

    /// <summary>На каких минутах после полудня остров напомнит, если спрашивать его каждую.</summary>
    static List<int> Said(CalendarEvent[] events, int minutes)
    {
        var reminders = new Reminders(s_noon);
        return [.. Enumerable.Range(0, minutes).Where(minute => Take(reminders, events, s_noon.AddMinutes(minute)) is not null)];
    }

    [Fact]
    public void SpeaksTenMinutesBeforeAndAtTheStartOnce() => Assert.Equal([20, 30], Said([At(30)], 60));

    // Пока напоминание ждёт очереди, у того же повторяющегося события удалили другой день: запись уже новая, а сказать всё равно пора.
    [Fact]
    public void EditedEventIsStillTheSameOne()
    {
        var (own, reminders) = (Own(s_noon, false, 0), new Reminders(s_noon.AddMinutes(-1)));
        reminders.Collect([own], s_noon);
        Assert.True(reminders.IsWaiting);
        var edited = own with { Own = own.Own! with { Skipped = [s_noon.AddDays(1)] } };
        reminders.Repeat(edited); // оно и так ждёт, и дважды звучать не должно
        Assert.Same(own, Take(reminders, [edited], s_noon.AddMinutes(1)));
        Assert.Null(Take(reminders, [edited], s_noon.AddMinutes(1)));
        Assert.False(reminders.IsWaiting);
    }

    [Fact]
    public void NextIsTheNearestMomentAhead()
    {
        CalendarEvent[] events = [At(5), At(30)];
        Assert.Equal(s_noon.AddMinutes(5), Reminders.Next(events, s_noon)); // десятиминутное напоминание о первом уже прошло
        Assert.Equal(s_noon.AddMinutes(20), Reminders.Next(events, s_noon.AddMinutes(5)));
        Assert.Null(Reminders.Next(events, s_noon.AddMinutes(30)));
    }

    [Fact]
    public void WhatPassedBeforeTheStartOfTheProgramStaysQuiet() =>
        Assert.Null(Take(new(s_noon), [At(0), At(-1), At(9)], s_noon));

    [Fact]
    public void LateReminderIsStillSaidUntilTheEventIsWellUnderWay()
    {
        CalendarEvent[] events = [At(30)];
        var reminders = new Reminders(s_noon);
        Assert.NotNull(Take(reminders, events, s_noon.AddMinutes(27))); // за десять минут компьютер спал, но три минуты ещё есть
        Assert.NotNull(Take(reminders, events, s_noon.AddMinutes(34)));
        Assert.Null(Take(new(s_noon), events, s_noon.AddMinutes(35)));
    }

    [Fact]
    public void MissedRemindersOfOneEventAreSaidOnce()
    {
        var reminders = new Reminders(s_noon);
        CalendarEvent[] events = [At(30)];
        Assert.NotNull(Take(reminders, events, s_noon.AddMinutes(32)));
        Assert.Null(Take(reminders, events, s_noon.AddMinutes(33)));
    }

    [Fact]
    public void SeveralAtOnceAreSaidInTurn()
    {
        var reminders = new Reminders(s_noon);
        CalendarEvent[] events = [At(11, "раньше"), At(12, "позже")];
        Assert.Equal("раньше", Take(reminders, events, s_noon.AddMinutes(3))?.Title);
        Assert.Equal("позже", Take(reminders, events, s_noon.AddMinutes(3))?.Title);
        Assert.Null(Take(reminders, events, s_noon.AddMinutes(4)));
    }

    [Fact]
    public void WhatWaitsForItsTurnIsForgottenWhenItIsDeletedOrOver()
    {
        CalendarEvent[] events = [At(10), At(12)];
        var reminders = new Reminders(s_noon);
        reminders.Collect(events, s_noon.AddMinutes(2));
        reminders.Collect([events[1]], s_noon.AddMinutes(3));
        Assert.Equal(events[1], reminders.Take());
        Assert.Null(reminders.Take());

        reminders = new(s_noon);
        reminders.Collect(events, s_noon.AddMinutes(2));
        reminders.Collect(events, s_noon.AddMinutes(16)); // первое началось уже шесть минут назад
        Assert.Equal(events[1], reminders.Take());
        Assert.Null(reminders.Take());
    }

    [Fact]
    public void WhileTheIslandCannotSpeakAnEventIsNotCollectedTwice()
    {
        CalendarEvent[] events = [At(30)];
        var reminders = new Reminders(s_noon);
        for (int minute = 0; minute <= 32; minute++) reminders.Collect(events, s_noon.AddMinutes(minute));
        Assert.NotNull(reminders.Take());
        Assert.Null(reminders.Take());
    }

    [Fact]
    public void AllDayEventsOfAForeignCalendarAreSilent()
    {
        var day = new CalendarEvent("Отпуск", "", s_noon.Date.AddDays(1), s_noon.Date.AddDays(2), true);
        Assert.Null(Reminders.Next([day], s_noon));
        Assert.Null(Take(new(s_noon), [day], s_noon.Date.AddDays(1)));
    }

    // Просьба «напомни за два часа» и «без напоминания».
    [Theory]
    [InlineData(new[] { 120, 0 }, new[] { 60, 180 })]
    [InlineData(new[] { 0 }, new[] { 180 })]
    [InlineData(new int[0], new int[0])]
    public void OwnEventSaysWhenToRemind(int[] leads, int[] expected) => Assert.Equal(expected, Said([Own(s_noon.AddHours(3), false, leads)], 240));

    [Fact]
    public void OwnDayIsRemindedInTheMorning()
    {
        var day = Own(s_noon.Date.AddDays(1), true, -540);
        Assert.Equal(s_noon.Date.AddDays(1).AddHours(9), Reminders.Next([day], s_noon));
        var reminders = new Reminders(s_noon);
        Assert.Null(Take(reminders, [day], s_noon.Date.AddDays(1).AddHours(8.9)));
        Assert.NotNull(Take(reminders, [day], s_noon.Date.AddDays(1).AddHours(15))); // компьютер включили после обеда
        Assert.Null(Take(new(s_noon), [day], s_noon.Date.AddDays(1).AddHours(21)));
    }

    [Fact]
    public void OwnEventIsRemindedEvenHoursLater()
    {
        var item = Own(s_noon.AddHours(1), false, 10, 0);
        Assert.NotNull(Take(new(s_noon), [item], s_noon.AddHours(12.9)));
        Assert.Null(Take(new(s_noon), [item], s_noon.AddHours(13)));
    }

    [Fact]
    public void AfterRestartOnlyTheUnsaidIsSaid()
    {
        CalendarEvent[] events = [Own(s_noon.AddMinutes(5), false, 0), Own(s_noon.AddMinutes(6), false, 0) with { Title = "Второе" }];
        var reminders = new Reminders(s_noon);
        reminders.Collect(events, s_noon.AddMinutes(10));
        Assert.Equal("Своё", reminders.Take()?.Title);
        reminders = new(reminders.Mark); // компьютер выключили раньше, чем дошла очередь второго
        reminders.Collect(events, s_noon.AddMinutes(60));
        Assert.Equal("Второе", reminders.Take()?.Title);
        Assert.Null(reminders.Take());
        Assert.Equal(s_noon.AddMinutes(60), reminders.Mark);
    }

    [Fact]
    public void ClockSetBackDoesNotRepeat()
    {
        var reminders = new Reminders(s_noon);
        CalendarEvent[] events = [At(15)];
        Assert.NotNull(Take(reminders, events, s_noon.AddMinutes(6)));
        Assert.Null(Take(reminders, events, s_noon.AddMinutes(4)));
        Assert.Null(Take(reminders, events, s_noon.AddMinutes(6)));
    }

    // Другой часовой пояс или исправленная дата: отметка о сказанном осталась в будущем.
    [Theory]
    [InlineData(60)]
    [InlineData(24 * 60)]
    public void ClockSetFarBackDoesNotSilenceWhatIsAhead(int minutes)
    {
        var reminders = new Reminders(s_noon);
        CalendarEvent[] events = [At(30)];
        Assert.Null(Take(reminders, events, s_noon.AddMinutes(minutes)));
        Assert.Null(Take(reminders, events, s_noon.AddMinutes(1)));
        Assert.NotNull(Take(reminders, events, s_noon.AddMinutes(20)));
        Assert.NotNull(Take(reminders, events, s_noon.AddMinutes(30)));
    }
}
