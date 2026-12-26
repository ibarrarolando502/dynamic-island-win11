using System.Globalization;
using Island.Core.Phrases;

namespace Island.Core.Tests;

/// <summary>
/// Фразы с правильными ответами лежат в Phrases.tsv: сама фраза, сейчас, выбранный день, а дальше название, начало, конец, день это или часы,
/// повторение и напоминания. Почти все они составлены теми, кто самого разбора не видел. Ответ «-» значит, что во фразе не сказано когда.
/// </summary>
public class EventPhraseTests
{
    static readonly DateTime s_now = new(2026, 12, 24, 21, 30, 0);

    static DateTime Winter(DateTime utc) => utc.AddHours(1);

    static EventPlan? Parse(string text, DateTime now, DateTime? day = null) => EventPhrase.Parse(text, now, day, Winter);

    static DateTime? Time(string text) => text == "-" ? null : DateTime.Parse(text, CultureInfo.InvariantCulture);

    static readonly string[][] s_phrases = [.. File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Phrases.tsv")).Where(line => line.Length > 0 && line[0] != '#').Select(line => line.Split('\t'))];

    public static IEnumerable<object[]> Phrases => s_phrases.Select(row => new object[] { row[0], row[1], row[2], string.Join(" | ", row[3..]) });

    [Theory]
    [MemberData(nameof(Phrases))]
    public void Is_understood(string text, string now, string day, string expected)
    {
        string actual = Parse(text, Time(now)!.Value, Time(day)) is { } plan
            ? $"{plan.Title} | {plan.Start:yyyy-MM-dd HH:mm} | {plan.End:yyyy-MM-dd HH:mm} | {(plan.IsAllDay ? "day" : "time")} | {plan.Rule ?? "-"} | {(plan.Leads.Count > 0 ? string.Join(',', plan.Leads) : "-")}"
            : "-";
        Assert.Equal(expected, actual);
    }

    // Разбор идёт после каждой буквы, поэтому и недописанная фраза не должна ничего ломать.
    [Fact]
    public void Unfinished_phrases_are_harmless()
    {
        foreach (var row in s_phrases)
            for (int length = 0; length <= row[0].Length; length++) Check(row[0][..length], Time(row[1])!.Value, Time(row[2]));
    }

    [Fact]
    public void Nonsense_is_harmless()
    {
        string[] words = [.. s_phrases.SelectMany(row => row[0].Split(' ')).Distinct(), "0", "00", "-1", "31.02.2027", "99999999999", "7:7", "::", "«", "\"", "\0", "🎄", "ё", "9999-99-99", "лет", "через", "1000000"];
        var random = new Random(1);
        for (int i = 0; i < 60_000; i++)
            Check(string.Join(random.Next(5) == 0 ? "" : " ", Enumerable.Range(0, random.Next(1, 9)).Select(_ => words[random.Next(words.Length)])),
                s_now.AddMinutes(random.Next(2_000_000)), random.Next(3) == 0 ? s_now.Date.AddDays(random.Next(-400, 400)) : null);
    }

    // Те же фразы в другое время и с другим выбранным днём: выбрано 28-е, а пишут «каждый день до 10-го».
    [Fact]
    public void Answers_make_sense_at_any_moment()
    {
        var random = new Random(2);
        for (int i = 0; i < 12; i++)
        {
            var now = s_now.AddMinutes(random.Next(2_000_000));
            DateTime? day = random.Next(2) == 0 ? now.Date.AddDays(random.Next(-20, 120)) : null;
            foreach (var row in s_phrases) Check(row[0], now, day);
        }
    }

    static void Check(string text, DateTime now, DateTime? day)
    {
        try
        {
            if (Parse(text, now, day) is not { } plan) return;
            Assert.NotEmpty(plan.Title);
            Assert.True(plan.End > plan.Start || !plan.IsAllDay && plan.End == plan.Start, "конец раньше начала");
            Assert.True(!plan.IsAllDay || plan.Start.TimeOfDay == default && plan.End.TimeOfDay == default, "день начинается не в полночь");
            int end = 0;
            foreach (var (from, to) in plan.Marks)
            {
                Assert.True(from >= end && to > from && to <= text.Length, "отмеченные места пересекаются");
                end = to;
            }
            if (plan.Rule is not { } rule) return;
            Assert.NotEmpty(EventText.Repeat(rule));
            if (rule.IndexOf("UNTIL=", StringComparison.Ordinal) is >= 0 and var at) Assert.True(string.CompareOrdinal(rule[(at + 6)..(at + 14)], $"{plan.Start:yyyyMMdd}") >= 0, "повторение кончается раньше начала");
        }
        catch (Exception e) { throw new InvalidOperationException($"«{text}», сейчас {now:yyyy-MM-dd HH:mm}, день {day:yyyy-MM-dd}: {e.Message}", e); }
    }

    // Повторение должен понять и сам календарь, а первым в нём стоять то начало, которое показано до записи.
    [Fact]
    public void Repetitions_start_where_they_are_shown()
    {
        foreach (var row in s_phrases)
        {
            if (Parse(row[0], Time(row[1])!.Value, Time(row[2])) is not { Rule: not null } plan) continue;
            var events = new Calendars.OwnCalendar().With(plan).Between(plan.Start.AddYears(-1), plan.Start.AddYears(9)).ToList(); // день рождения 29 февраля бывает раз в четыре года
            Assert.Equal(plan.Start, events[0].Start);
            Assert.True(events.Count > 1, $"«{row[0]}» не повторяется");
            Assert.Equal(plan.End - plan.Start, events[1].End - events[1].Start);
        }
    }

    [Theory]
    [InlineData("напомни через 5 минут выключить плиту", "2026-12-24 21:35:17")]
    [InlineData("завтра в 10 врач", "2026-12-25 10:00:00")]
    [InlineData("сейчас созвон", "2026-12-24 21:30:17")]
    public void Counts_to_the_second_only_from_this_very_moment(string text, string expected) =>
        Assert.Equal(Time(expected), Parse(text, s_now.AddSeconds(17.5))!.Start);

    // Последнее слово ещё набирают. Ответ не должен метаться между «14 янв», «14 янва» и «14 января».
    [Theory]
    [InlineData("врач 14 янв", "2027-01-14")]
    [InlineData("врач 14 янва", "2027-01-14")]
    [InlineData("врач 14 январ", "2027-01-14")]
    [InlineData("встреча в понед", "2026-12-28")]
    [InlineData("встреча в четв", "2026-12-31")]
    [InlineData("встреча в пят", "-")] // может быть, «в пять»
    [InlineData("врач 14 янва завтра", "2026-12-25")] // а это уже не последнее слово
    public void Word_being_typed_is_recognized_ahead(string text, string expected) => Assert.Equal(Time(expected), Parse(text, s_now)?.Start);

    /// <summary>Эти фразы стоят здесь, а не в таблице: от её длины зависит случайный выбор в <see cref="EventEditTests"/>.</summary>
    [Theory]
    [InlineData("плавать каждый день в 8 кроме субботы и воскресенья", "Плавать", "2026-12-25 08:00", "FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR")]
    [InlineData("зарядка каждый день в 7, кроме воскресенья", "Зарядка", "2026-12-25 07:00", "FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR,SA")]
    [InlineData("по будням в 9 планёрка кроме пятницы", "Планёрка", "2026-12-28 09:00", "FREQ=WEEKLY;BYDAY=MO,TU,WE,TH")]
    [InlineData("каждый день в 8 таблетки, кроме пятницы, по 2 штуки", "Таблетки, по 2 штуки", "2026-12-26 08:00", "FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,SA,SU")]
    [InlineData("завтра в 10 обсудить всё кроме пятницы", "Обсудить всё кроме пятницы", "2026-12-25 10:00", null)]
    [InlineData("зарядка каждый день в 7 кроме выходных", "Зарядка", "2026-12-25 07:00", "FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR")]
    [InlineData("йога во вторник и четверг на следующей неделе в 17:00", "Йога", "2026-12-29 17:00", "FREQ=WEEKLY;BYDAY=TU,TH;COUNT=2")]
    public void Exception_may_stand_after_the_hours(string text, string title, string start, string? rule) =>
        Assert.Equal((title, Time(start), rule), Parse(text, s_now) is { } plan ? (plan.Title, plan.Start, plan.Rule) : default);

    /// <summary>Минуты не мешают слову «вечером», а «08:30» утром остаётся утром.</summary>
    [Theory]
    [InlineData("йога завтра вечером в 7:30", "2026-12-25 19:30")]
    [InlineData("завтра вечером позвонить маме в 8:30", "2026-12-25 20:30")]
    [InlineData("завтра утром созвон в 8:30", "2026-12-25 08:30")]
    [InlineData("завтра ночью в 11:30 созвон", "2026-12-25 23:30")]
    [InlineData("завтра вечером в 19:30 йога", "2026-12-25 19:30")]
    [InlineData("завтра созвон с 8 часов 30 минут до 10", "2026-12-25 08:30")]
    [InlineData("завтра в 9:30 врач вечером кино", "2026-12-25 09:30")] // это уже два дела
    [InlineData("завтра в 8:30 отвезти машину вечером забрать", "2026-12-25 08:30")]
    [InlineData("работа завтра с 7 до 4", "2026-12-25 07:00")]
    [InlineData("вечеринка завтра с 7 до 2", "2026-12-25 19:00")]
    [InlineData("концерт New Order завтра в 8", "2026-12-25 20:00")] // «order» — здесь не заказ
    public void Part_of_the_day_counts_even_with_minutes(string text, string start) => Assert.Equal(Time(start), Parse(text, s_now)?.Start);

    [Theory]
    [InlineData("Послезавтра в 17:00 — встреча с коллегами", "Послезавтра|в 17:00")]
    [InlineData("напомни за час о встрече завтра в 15", "напомни за час|завтра|в 15")]
    [InlineData("поздравить маму с 8 марта", "")]
    [InlineData("каждый понедельник в 10 планёрка", "каждый понедельник|в 10")]
    public void Shows_what_it_took_for_time(string text, string expected) =>
        Assert.Equal(expected, string.Join('|', Parse(text, s_now)!.Marks.Select(mark => text[mark.From..mark.To])));
}
