using System.Globalization;
using Island.Core.Calendars;
using Island.Core.Phrases;

namespace Island.Core.Tests;

/// <summary>Английские фразы лежат в English.tsv: сама фраза и ответ. Сейчас — понедельник, 28 декабря 2026 года, 9:15.</summary>
public class EnglishPhraseTests
{
    static readonly DateTime s_now = new(2026, 12, 28, 9, 15, 0);

    static readonly string[][] s_phrases = [.. File.ReadLines(Path.Combine(AppContext.BaseDirectory, "English.tsv")).Where(line => line.Length > 0 && line[0] != '#').Select(line => line.Split('\t'))];

    public static IEnumerable<object[]> Phrases => s_phrases.Select(row => new object[] { row[0], row[1] });

    static string Say(EventPlan plan) => $"{plan.Title} | {plan.Start:yyyy-MM-dd HH:mm} | {plan.End:yyyy-MM-dd HH:mm} | {(plan.IsAllDay ? "day" : "time")} | {plan.Rule ?? "-"} | {(plan.Leads.Count > 0 ? string.Join(',', plan.Leads) : "-")}";

    static EventPlan? Parse(string text, DateTime? day = null) => EventPhrase.Parse(text, s_now, day, utc => utc.AddHours(1));

    [Theory]
    [MemberData(nameof(Phrases))]
    public void Is_understood(string text, string expected) => Assert.Equal(expected, Parse(text) is { } plan ? Say(plan) : "-");

    /// <summary>Подсвечены английские слова, а не их перевод.</summary>
    [Theory]
    [InlineData("dentist tomorrow at 3pm", "tomorrow|at 3pm")]
    [InlineData("  yoga on Mondays and Thursdays at 7pm", "on Mondays and Thursdays|at 7pm")]
    [InlineData("flight on Sunday at 7am, remind me 1 day and 3 hours before", "on Sunday|at 7am, remind me 1 day and 3 hours before")]
    [InlineData("Dentist 15:00", "15:00")]
    public void Marks_stand_on_the_typed_words(string text, string expected) => Assert.Equal(expected, string.Join('|', Parse(text)!.Marks.Select(mark => text[mark.From..mark.To])));

    // Разбор идёт после каждой буквы: недописанное не должно ни ронять его, ни подсвечивать лишнее, ни показывать перевод.
    [Fact]
    public void Unfinished_phrases_are_harmless()
    {
        var own = Calendar();
        CalendarEvent[] known = [.. own.Between(s_now, s_now.AddDays(60))];
        foreach (string text in s_phrases.Select(row => row[0]).Concat(s_edits))
            for (int length = 0; length <= text.Length; length++)
            {
                string typed = text[..length];
                if (!typed.Any(char.IsAsciiLetter)) continue; // «10-15 »: на каком это языке, ещё не ясно
                var plan = Parse(typed);
                var edit = EventPhrase.ParseEdit(typed, s_now, null, null, false, own, known);
                foreach (string title in (string?[])[plan?.Title, edit?.After?.Title]) Assert.DoesNotContain(title ?? "", letter => letter is >= 'Ѐ' and <= 'ӿ');
                foreach (var marks in (IReadOnlyList<(int From, int To)>?[])[plan?.Marks, edit?.Marks])
                {
                    int end = 0;
                    foreach (var (from, to) in marks ?? [])
                    {
                        Assert.True(from >= end && to > from && to <= typed.Length, $"«{typed}»: отмеченные места пересекаются");
                        end = to;
                    }
                }
            }
    }

    static readonly string[] s_edits = ["cancel the dentist", "delete all gym", "move dentist to Friday at 5pm", "rename dentist to Dr. Smith", "extend the meeting with Oleg until 4pm", "bring forward the call with Anna by 30 minutes", "don't remind me about mom's birthday", "standup is now at 11", "remind me about dentist 2 hours before"];

    static DateTime At(int day, int hour, int minute = 0) => s_now.Date.AddDays(day).AddHours(hour).AddMinutes(minute);

    static OwnCalendar Calendar()
    {
        OwnEvent Timed(string title, DateTime start, double hours, string? rule = null) => new(title, title, start, start.AddHours(hours), false, rule, [10, 0], []);
        OwnEvent Days(string title, int from, int count, string? rule = null) => new(title, title, At(from, 0), At(from + count, 0), true, rule, [-540], []);
        return new([Timed("Dentist", At(3, 15), 1), Timed("Gym", At(1, 19), 1.5, "FREQ=WEEKLY;BYDAY=TU,TH"), Timed("Call with Anna", At(1, 10), 0.5), Timed("Meeting with Oleg", At(4, 14), 1),
            Timed("Team standup", At(0, 9, 30), 0.25, "FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR"), Days("Vacation", 8, 7), Days("Mom's birthday", 12, 1, "FREQ=YEARLY"), Days("Trip to Rome", 44, 3)]);
    }

    [Theory]
    [InlineData("cancel the dentist", "Delete Dentist 31.12")]
    [InlineData("cancel gym tomorrow", "Delete Gym 29.12")]
    [InlineData("delete all gym", "Delete Gym все")]
    [InlineData("cancel everything on Friday", "Delete Team standup 01.01, Meeting with Oleg 01.01")]
    [InlineData("move dentist to Friday at 5pm", "Change Dentist 31.12 | Dentist | 2027-01-01 17:00 | 2027-01-01 18:00")]
    [InlineData("reschedule the meeting with Oleg to tomorrow", "Change Meeting with Oleg 01.01 | Meeting with Oleg | 2026-12-29 14:00 | 2026-12-29 15:00")]
    [InlineData("push dentist by an hour", "Change Dentist 31.12 | Dentist | 2026-12-31 16:00 | 2026-12-31 17:00")]
    [InlineData("bring forward the call with Anna by 30 minutes", "Change Call with Anna 29.12 | Call with Anna | 2026-12-29 09:30 | 2026-12-29 10:00")]
    [InlineData("move dentist 30 minutes earlier", "Change Dentist 31.12 | Dentist | 2026-12-31 14:30 | 2026-12-31 15:30")]
    [InlineData("rename dentist to Dr. Smith", "Change Dentist 31.12 | Dr. Smith | 2026-12-31 15:00 | 2026-12-31 16:00")]
    [InlineData("extend vacation until January 15", "Change Vacation 05.01 | Vacation | 2027-01-05 00:00 | 2027-01-16 00:00")]
    [InlineData("shorten the call with Anna to 15 minutes", "Change Call with Anna 29.12 | Call with Anna | 2026-12-29 10:00 | 2026-12-29 10:15")]
    [InlineData("standup is now at 11", "Change Team standup все | Team standup | 2026-12-28 11:00 | 2026-12-28 11:15")]
    [InlineData("cancel Thursday's gym", "Delete Gym 31.12")]
    [InlineData("cancel tomorrow's gym", "Delete Gym 29.12")]
    [InlineData("move Thursday's gym to Friday", "Change Gym 31.12 | Gym | 2027-01-01 19:00 | 2027-01-01 20:30")]
    [InlineData("move Thursday dentist to Friday", "Change Dentist 31.12 | Dentist | 2027-01-01 15:00 | 2027-01-01 16:00")]
    [InlineData("move dentist from Thursday to Friday", "Change Dentist 31.12 | Dentist | 2027-01-01 15:00 | 2027-01-01 16:00")]
    [InlineData("move the call with Anna from 10 to 11", "Change Call with Anna 29.12 | Call with Anna | 2026-12-29 11:00 | 2026-12-29 11:30")]
    [InlineData("move dentist up 30 minutes", "Change Dentist 31.12 | Dentist | 2026-12-31 14:30 | 2026-12-31 15:30")]
    [InlineData("move dentist up by an hour", "Change Dentist 31.12 | Dentist | 2026-12-31 14:00 | 2026-12-31 15:00")]
    [InlineData("push dentist back 30 minutes", "Change Dentist 31.12 | Dentist | 2026-12-31 15:30 | 2026-12-31 16:30")]
    [InlineData("bring dentist forward 1 hour", "Change Dentist 31.12 | Dentist | 2026-12-31 14:00 | 2026-12-31 15:00")]
    [InlineData("change the time of dentist to 4pm", "Change Dentist 31.12 | Dentist | 2026-12-31 16:00 | 2026-12-31 17:00")]
    [InlineData("dentist moved to Friday", "Change Dentist 31.12 | Dentist | 2027-01-01 15:00 | 2027-01-01 16:00")]
    [InlineData("gym is cancelled tomorrow", "Delete Gym 29.12")]
    [InlineData("cancel all calls", "Delete Call with Anna 29.12")]
    [InlineData("rename trip to Rome to Vacation", "Change Trip to Rome 10.02 | Vacation | 2027-02-10 00:00 | 2027-02-13 00:00")]
    [InlineData("rename dentist to Go to the clinic", "Change Dentist 31.12 | Go to the clinic | 2026-12-31 15:00 | 2026-12-31 16:00")]
    [InlineData("extend vacation to January 15", "Change Vacation 05.01 | Vacation | 2027-01-05 00:00 | 2027-01-16 00:00")]
    [InlineData("extend dentist to 5pm", "Change Dentist 31.12 | Dentist | 2026-12-31 15:00 | 2026-12-31 17:00")]
    [InlineData("postpone the call with Anna until Wednesday", "Change Call with Anna 29.12 | Call with Anna | 2026-12-30 10:00 | 2026-12-30 10:30")]
    [InlineData("make dentist 30 minutes longer", "Change Dentist 31.12 | Dentist | 2026-12-31 15:00 | 2026-12-31 16:30")]
    [InlineData("gym at 20:00 from now on", "Change Gym все | Gym | 2026-12-29 20:00 | 2026-12-29 21:30")]
    [InlineData("delete the event tomorrow at 10", "Delete Call with Anna 29.12")]
    [InlineData("cancel standup on Tuesday and Thursday", "Delete Team standup 29.12, Team standup 31.12")]
    [InlineData("dentist moved from Thursday to Friday", "Change Dentist 31.12 | Dentist | 2027-01-01 15:00 | 2027-01-01 16:00")]
    [InlineData("call with Anna moved from 10 to 11", "Change Call with Anna 29.12 | Call with Anna | 2026-12-29 11:00 | 2026-12-29 11:30")]
    // Встреча с Олегом — не та, что с Бобом
    [InlineData("cancel meeting with Bob", "Ask Meeting with Oleg 01.01")]
    [InlineData("cancel lunch with Oleg", "Ask Meeting with Oleg 01.01")]
    [InlineData("move call with Bob to Friday", "Ask Call with Anna 29.12")]
    public void Changes_what_is_written(string text, string expected)
    {
        var own = Calendar();
        var edit = EventPhrase.ParseEdit(text, s_now, null, null, false, own, [.. own.Between(s_now, s_now.AddDays(60))])!;
        string targets = string.Join(", ", edit.Targets.Select(item => $"{item.Title} {(edit.IsSeries ? "все" : item.Start.ToString("dd.MM", CultureInfo.InvariantCulture))}"));
        Assert.Equal(expected, $"{edit.Kind} {targets}" + (edit.After is { } after ? $" | {after.Title} | {after.Start:yyyy-MM-dd HH:mm} | {after.End:yyyy-MM-dd HH:mm}" : ""));
    }

    /// <summary>Просили убрать напоминание, а не само событие.</summary>
    [Theory]
    [InlineData("delete the reminder for the dentist")]
    [InlineData("delete dentist reminder")]
    [InlineData("turn off the reminder for dentist")]
    public void Removes_only_the_reminder(string text)
    {
        var own = Calendar();
        var edit = EventPhrase.ParseEdit(text, s_now, null, null, false, own, [.. own.Between(s_now, s_now.AddDays(60))])!;
        Assert.Equal((EditKind.Change, "Dentist", s_now.Date.AddDays(3).AddHours(15)), (edit.Kind, edit.After!.Title, edit.After.Start));
        Assert.Empty(edit.After.Leads);
    }

    /// <summary>По-английски просьба и новое дело начинаются одинаково. Если ничего похожего не записано, дело новое.</summary>
    [Theory]
    [InlineData("Cancel Netflix subscription on Friday", "Cancel Netflix subscription | 2027-01-01 00:00 | 2027-01-02 00:00 | day | - | -540")]
    [InlineData("Remove snow tires on Friday at 10", "Remove snow tires | 2027-01-01 10:00 | 2027-01-01 11:00 | time | - | 10,0")]
    [InlineData("move to new apartment on January 9", "Move to new apartment | 2027-01-09 00:00 | 2027-01-10 00:00 | day | - | -540")]
    [InlineData("Move on Saturday", "Move | 2027-01-02 00:00 | 2027-01-03 00:00 | day | - | -540")]
    [InlineData("Shift tomorrow 9-5", "Shift | 2026-12-29 09:00 | 2026-12-29 17:00 | time | - | 10,0")]
    [InlineData("cancel gym membership on Monday", "Cancel gym membership | 2027-01-04 00:00 | 2027-01-05 00:00 | day | - | -540")]
    public void Tasks_may_start_like_requests(string text, string expected)
    {
        var own = Calendar();
        Assert.Null(EventPhrase.ParseEdit(text, s_now, null, null, false, own, [.. own.Between(s_now, s_now.AddDays(60))]));
        Assert.Equal(expected, Say(Parse(text)!));
    }

    /// <summary>«Cancel gym membership tomorrow» — может быть, и не о тренировке: записать новым можно по Tab. А «cancel gym tomorrow» сомнений не оставляет.</summary>
    [Theory]
    [InlineData("cancel gym membership tomorrow", true)]
    [InlineData("cancel gym tomorrow", false)]
    public void Extra_words_leave_a_doubt(string text, bool isGuess)
    {
        var own = Calendar();
        Assert.Equal((EditKind.Delete, isGuess), EventPhrase.ParseEdit(text, s_now, null, null, false, own, [.. own.Between(s_now, s_now.AddDays(60))]) is { } edit ? (edit.Kind, edit.IsGuess) : default);
    }

    /// <summary>«Change» бывает и в самом деле: колёса меняют, а не переносят.</summary>
    [Theory]
    [InlineData("change tires tomorrow at 10")]
    [InlineData("change to winter tires on Friday")]
    [InlineData("turn off the lights at 10pm")]
    [InlineData("refund for cancelled flight tomorrow")]
    public void Knows_a_new_event_from_a_request(string text) => Assert.Null(EventPhrase.ParseEdit(text, s_now, null, null, false, Calendar(), []));

    [Fact]
    public void Leaves_russian_phrases_alone()
    {
        Assert.Equal("Zoom с Bob", Parse("Zoom с Bob завтра в 10")!.Title); // смешанную фразу разбирает прежний разбор
        Assert.Equal(("Event", "Reminder"), (Parse("tomorrow at 5pm")!.Title, Parse("remind me tomorrow at 5pm")!.Title)); // названия нет
        Assert.Equal("Take pills and 8pm", Parse("take pills every day at 8am and 8pm")!.Title); // второе время не пригодилось, но и по-русски в названии не осталось
    }
}
