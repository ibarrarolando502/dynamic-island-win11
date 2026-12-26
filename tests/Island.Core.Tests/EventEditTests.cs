using System.Globalization;
using Island.Core.Calendars;
using Island.Core.Phrases;

namespace Island.Core.Tests;

/// <summary>
/// Просьбы изменить записанное лежат в Edits.tsv: сама фраза, выбранный день, событие, карточка которого открыта, и что должно выйти. Составили их люди и программы,
/// которые самого разбора не видели. Все они об одном календаре и одном утре: среда, 10 марта 2027 года, 09:40.
/// </summary>
public class EventEditTests
{
    static readonly DateTime s_now = new(2027, 3, 10, 9, 40, 0);

    static DateTime Time(string text) => DateTime.Parse(text, CultureInfo.InvariantCulture);

    static OwnEvent Event(string id, string title, string start, string end, string? rule = null, params int[] leads)
    {
        bool isAllDay = start.Length == 10;
        return new(id, title, Time(start), Time(end), isAllDay, rule, leads.Length > 0 ? leads : isAllDay ? [-540] : [10, 0], []);
    }

    static readonly OwnCalendar s_own = new(
        Event("planerka", "Планёрка", "2027-01-11 10:00", "2027-01-11 10:30", "FREQ=WEEKLY;BYDAY=MO"),
        Event("stomatolog", "Стоматолог", "2027-03-11 15:00", "2027-03-11 16:00"),
        Event("oleg", "Встреча с Олегом", "2027-03-12 14:00", "2027-03-12 15:00"),
        Event("oleg_old", "Встреча с Олегом", "2027-03-05 14:00", "2027-03-05 15:00"),
        Event("zakazchik", "Встреча с заказчиком", "2027-03-16 11:00", "2027-03-16 12:30"),
        Event("trenirovka", "Тренировка", "2027-01-05 19:00", "2027-01-05 20:30", "FREQ=WEEKLY;BYDAY=TU,TH"),
        Event("mama", "День рождения мамы", "2026-03-20", "2026-03-21", "FREQ=YEARLY"),
        Event("otpusk", "Отпуск", "2027-04-05", "2027-04-15"),
        Event("bank", "Позвонить в банк", "2027-03-10 16:00", "2027-03-10 16:00", null, 0),
        Event("dizainer", "Созвон с дизайнером", "2027-03-10 11:00", "2027-03-10 11:30"),
        Event("anna", "Созвон с Анной", "2027-03-11 10:00", "2027-03-11 11:00"),
        Event("internet", "Оплатить интернет", "2027-01-15", "2027-01-16", "FREQ=MONTHLY;BYMONTHDAY=15"),
        Event("kino", "Кино с Катей", "2027-03-13 18:30", "2027-03-13 21:00"),
        Event("tabletki", "Таблетки", "2027-03-01 09:00", "2027-03-01 09:00", "FREQ=DAILY", 0),
        Event("otchet", "Сдать отчёт", "2027-03-19", "2027-03-20"),
        Event("angliyskiy", "Английский", "2027-01-04 18:00", "2027-01-04 19:00", "FREQ=WEEKLY;BYDAY=MO,WE"),
        Event("vylet", "Вылет в Стамбул", "2027-04-05 07:15", "2027-04-05 10:30", null, 1440, 180, 0),
        Event("parikmaher", "Парикмахер", "2027-03-27 12:00", "2027-03-27 13:00"));

    static readonly OwnCalendar s_foreign = new(
        Event("standup", "Стендап команды", "2027-01-04 09:30", "2027-01-04 09:45", "FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR"),
        Event("korporativ", "Корпоратив", "2027-03-26 19:00", "2027-03-26 23:00"));

    static readonly List<CalendarEvent> s_known = Known(s_own, s_now);

    static List<CalendarEvent> Known(OwnCalendar own, DateTime now) =>
        CalendarFile.Nearest(own.Upcoming(now - Reminders.OwnLate, CalendarFile.LastDay(now)).Concat(s_foreign.Between(now, CalendarFile.LastDay(now)).Select(item => item with { Own = null })));

    static EventEdit? Parse(string text, DateTime? day = null, CalendarEvent? shown = null, bool isPicked = false) => EventPhrase.ParseEdit(text, s_now, day, shown, isPicked, s_own, s_known);

    /// <summary>То, что остров предложит первым: сомнительная правка уступает новому событию.</summary>
    static EventEdit? First(string text, DateTime? day = null, CalendarEvent? shown = null) =>
        Parse(text, day, shown) is { } edit && !(edit.IsUnlikely && EventPhrase.Parse(text, s_now, day, time => time) is not null) ? edit : null;

    /// <summary>Повторение, карточку которого открыли бы: в выбранный день или ближайшее.</summary>
    static CalendarEvent? Shown(string id, DateTime? day)
    {
        if (id == "-") return null;
        bool isOwn = s_own.Items.Any(item => item.Id == id);
        var alone = new OwnCalendar((isOwn ? s_own : s_foreign).Items.First(item => item.Id == id));
        var item = (day is { } on ? alone.Between(on, on.AddDays(1)).FirstOrDefault() : null) ?? alone.Between(s_now, s_now.AddYears(3)).FirstOrDefault() ?? alone.Between(s_now.AddYears(-1), s_now).Last();
        return isOwn ? item : item with { Own = null };
    }

    static string Describe(EventEdit? edit)
    {
        if (edit is null) return "новое событие";
        string who = string.Join(',', edit.Targets.Select(item => item.Own?.Id ?? item.Title).Distinct().Order(StringComparer.Ordinal));
        if (edit.Kind == EditKind.Ask) return edit.Question is EditQuestion.Which or EditQuestion.OtherDay or EditQuestion.How ? $"{edit.Question} {who}" : $"{edit.Question}";
        string what = $"{edit.Kind} {who} " + (edit.IsSeries ? "все" : string.Join(',', edit.Targets.Select(item => $"{item.Start:MM-dd}").Distinct()));
        return edit.After is not { } after ? what
            : $"{what} | {after.Title} | {after.Start:yyyy-MM-dd HH:mm} | {after.End:yyyy-MM-dd HH:mm} | {(after.IsAllDay ? "day" : "time")} | {after.Rule ?? "-"} | {(after.Leads.Count > 0 ? string.Join(',', after.Leads) : "-")}";
    }

    static readonly string[][] s_phrases = [.. File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Edits.tsv")).Where(line => line.Length > 0 && line[0] != '#').Select(line => line.Split('\t'))];

    public static IEnumerable<object[]> Phrases => s_phrases.Select(row => (object[])row);

    [Theory]
    [MemberData(nameof(Phrases))]
    public void Is_understood(string text, string day, string shown, string expected)
    {
        DateTime? selected = day == "-" ? null : Time(day);
        Assert.Equal(expected, Describe(First(text, selected, Shown(shown, selected))));
    }

    // Обычные новые события просьбами не становятся, даже если похожие уже записаны. В этих сказано, что менять, или названо то же событие в то же время.
    [Fact]
    public void New_events_stay_new()
    {
        string[] edits = ["планерку перенесли на 1130", "созвон с дизайнером перенесли на вторник на полчетвёртого", "завтра в 10 созвон напомни за час до начала", "созвон завтра в 10, напоминания за час и за 10 минут", "созвон завтра в 10 напомни за день, за час и за 10 минут"];
        var wrong = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Phrases.tsv")).Where(line => line.Length > 0 && line[0] != '#').Select(line => line.Split('\t')[0]).Except(edits).Where(text => First(text) is not null).ToList();
        Assert.Empty(wrong);
    }

    // В календаре уже есть похожие события, и всё равно «завтра на 11 маникюр» — новая запись. Правками остались фразы, где о ней сказано, и точные повторы записанного.
    [Fact]
    public void Similar_events_do_not_get_in_the_way()
    {
        string[] edits = ["Оплатить страховку дома 8700, напомни за день", "ипотека 38700 17 числа каждого месяца, напоминать за 2 дня", "олю перенесла на завтра 16ч", "перенесли совещание на среду в 12", "планерку перенесли на 1130", "приём перенесли с 15 марта на 22 марта в 14:00", "созвон с дизайнером перенесли на вторник на полчетвёртого"];
        string[] phrases = [.. File.ReadLines(Path.Combine(AppContext.BaseDirectory, "Phrases.tsv")).Where(line => line.Length > 0 && line[0] != '#').Select(line => line.Split('\t')[0]).Distinct()];
        var wrong = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(0, 6, seed =>
        {
            var random = new Random(seed);
            string[] chosen = [.. Enumerable.Range(0, 120).Select(_ => phrases[random.Next(phrases.Length)])];
            var own = new OwnCalendar(chosen.Select(text => EventPhrase.Parse(text, s_now, null, time => time)).OfType<EventPlan>().Select((plan, i) => new OwnEvent($"{i}", plan.Title, plan.Start, plan.End, plan.IsAllDay, plan.Rule, plan.Leads, [])));
            var known = Known(own, s_now);
            foreach (string text in phrases.Except(chosen).Except(edits))
                if (EventPhrase.ParseEdit(text, s_now, null, null, false, own, known) is { IsUnlikely: false } edit && !(edit.Kind == EditKind.Change && EventPhrase.Parse(text, s_now, null, time => time)?.Start.Date == edit.Targets[0].Start.Date)) wrong.Add($"{text} => {edit.Kind} «{edit.Targets.FirstOrDefault()?.Title}»");
        });
        Assert.Empty(wrong);
    }

    /// <summary>Названо несколько дней: раньше отменялось ближайшее повторение, хотя о нём никто не говорил.</summary>
    [Theory]
    [InlineData("отмени тренировку во вторник и в четверг", "Delete 11.03, 16.03")]
    [InlineData("отмени таблетки в пятницу и субботу", "Delete 12.03, 13.03")]
    [InlineData("отмени тренировку во вторник и четверг на следующей неделе", "Delete 16.03, 18.03")]
    [InlineData("отмени тренировку в пятницу и субботу", "Ask 11.03")] // в эти дни её нет
    [InlineData("перенеси тренировку во вторник и в четверг на 20:00", "Ask 11.03")] // разом меняется или одно повторение, или все
    public void Several_days_are_not_the_nearest_one(string text, string expected)
    {
        var edit = Parse(text)!;
        Assert.Equal(expected, $"{edit.Kind} {string.Join(", ", edit.Targets.Select(item => item.Start.ToString("dd.MM", CultureInfo.InvariantCulture)))}");
    }

    // ---- Ничего не ломается ----

    static void Check(string text, DateTime now, DateTime? day, CalendarEvent? shown, OwnCalendar own, IReadOnlyList<CalendarEvent> known)
    {
        try
        {
            if (EventPhrase.ParseEdit(text, now, day, shown, isPicked: false, own, known) is not { } edit) return;
            int end = 0;
            foreach (var (from, to) in edit.Marks)
            {
                Assert.True(from >= end && to > from && to <= text.Length, "отмеченные места пересекаются");
                end = to;
            }
            Assert.Equal(edit.Kind == EditKind.Ask, edit.Question != EditQuestion.None);
            Assert.Equal(edit.Kind == EditKind.Change, edit.After is not null);
            foreach (var variant in (EventEdit?[])[edit, edit.Other])
            {
                if (variant is null || variant.Kind == EditKind.Ask) continue;
                Assert.NotEmpty(variant.Targets);
                Assert.All(variant.Targets, item => Assert.Contains(own.Items, other => other.Id == item.Own!.Id));
                var after = own.Apply(variant);
                if (variant.After is not { } plan) continue;
                Assert.NotEmpty(plan.Title);
                Assert.True(plan.End > plan.Start || !plan.IsAllDay && plan.End == plan.Start, "конец раньше начала");
                Assert.True(!plan.IsAllDay || plan.Start.TimeOfDay == default && plan.End.TimeOfDay == default, "день начинается не в полночь");
                if (plan.Rule is { } rule) Assert.NotEmpty(EventText.Repeat(rule));
                // То, что показано, должно оказаться и в календаре.
                Assert.Contains(after.Between(plan.Start.AddDays(-1), plan.End.AddDays(1)), item => item.Title == plan.Title && item.Start == plan.Start && item.End == plan.End);
            }
        }
        catch (Exception e) { throw new InvalidOperationException($"«{text}», сейчас {now:yyyy-MM-dd HH:mm}, день {day:yyyy-MM-dd}, открыто {shown?.Title}: {e.Message}", e); }
    }

    // Разбор идёт после каждой буквы.
    [Fact]
    public void Unfinished_phrases_are_harmless() => Parallel.ForEach(s_phrases, row =>
    {
        DateTime? day = row[1] == "-" ? null : Time(row[1]);
        for (int length = 0; length <= row[0].Length; length++) Check(row[0][..length], s_now, day, Shown(row[2], day), s_own, s_known);
    });

    [Fact]
    public void Nonsense_is_harmless()
    {
        string[] words = [.. s_phrases.SelectMany(row => row[0].Split(' ')).Distinct(), "0", "31.02.2027", "99999999999", "::", "«", "\"", "\0", "🎄", "→", "->", "не", "а", "на", "лет", "1000000"];
        CalendarEvent[] shown = [.. s_own.Items.Select(item => Shown(item.Id, null)!), Shown("korporativ", null)!];
        Parallel.For(0, 8, part =>
        {
            var random = new Random(part);
            for (int i = 0; i < 3000; i++)
                Check(string.Join(random.Next(5) == 0 ? "" : " ", Enumerable.Range(0, random.Next(1, 9)).Select(_ => words[random.Next(words.Length)])),
                    s_now, random.Next(3) == 0 ? s_now.Date.AddDays(random.Next(-60, 60)) : null, random.Next(3) == 0 ? shown[random.Next(shown.Length)] : null, s_own, s_known);
        });
    }

    // Те же просьбы в другое время года и суток.
    [Fact]
    public void Answers_make_sense_at_any_moment() => Parallel.For(0, 10, part =>
    {
        var random = new Random(part);
        var now = s_now.AddMinutes(random.Next(-60_000, 60_000));
        var known = Known(s_own, now);
        DateTime? day = random.Next(2) == 0 ? now.Date.AddDays(random.Next(-20, 60)) : null;
        foreach (var row in s_phrases) Check(row[0], now, day, Shown(row[2], day), s_own, known);
    });

    [Fact]
    public void Empty_calendar_only_asks()
    {
        var empty = new OwnCalendar();
        foreach (var row in s_phrases) Assert.True(EventPhrase.ParseEdit(row[0], s_now, null, null, false, empty, []) is null or { Kind: EditKind.Ask }, row[0]);
    }

    // ---- Ответ на вопрос ----

    [Fact]
    public void Picked_event_answers_the_question()
    {
        var edit = Parse("перенеси встречу на среду")!;
        Assert.Equal(EditQuestion.Which, edit.Question);
        var picked = edit.Targets.Single(item => item.Own!.Id == "zakazchik");
        Assert.Equal("Change zakazchik 03-16 | Встреча с заказчиком | 2027-03-17 11:00 | 2027-03-17 12:30 | time | - | 10,0", Describe(Parse("перенеси встречу на среду", shown: picked, isPicked: true)));
        // Названо одно, а выбрали другое: слова в просьбе уже ничего не значат.
        Assert.Equal("Delete zakazchik 03-16", Describe(Parse("удали экзамен по матану", shown: picked, isPicked: true)));
    }

    // ---- Что остаётся в календаре ----

    static List<string> Days(OwnCalendar calendar, string title, DateTime from, DateTime to) => [.. calendar.Between(from, to).Where(item => item.Title == title).OrderBy(item => item.Start).Select(item => $"{item.Start:MM-dd HH:mm}")];

    static OwnCalendar After(string text, DateTime? day = null, bool isOther = false)
    {
        var edit = Parse(text, day)!;
        return s_own.Apply(isOther ? edit.Other! : edit);
    }

    static readonly DateTime s_from = new(2027, 2, 24), s_to = new(2027, 3, 31);

    [Fact]
    public void Moved_event_stays_the_same_event()
    {
        var moved = After("перенеси стоматолога на пятницу в 17").Items.Single(item => item.Title == "Стоматолог");
        Assert.Equal(("stomatolog", new DateTime(2027, 3, 12, 17, 0, 0), new DateTime(2027, 3, 12, 18, 0, 0)), (moved.Id, moved.Start, moved.End));
        Assert.Equal(s_own.Items.Count, After("перенеси стоматолога на пятницу в 17").Items.Count);
    }

    [Fact]
    public void One_repetition_moves_alone() =>
        Assert.Equal(["03-01 10:00", "03-08 10:00", "03-16 15:00", "03-22 10:00", "03-29 10:00"], Days(After("планёрку в понедельник перенеси на вторник в 15"), "Планёрка", s_from, s_to));

    [Fact]
    public void Series_changes_from_now_on_and_keeps_its_past()
    {
        var calendar = After("планёрка теперь по вторникам в 11");
        Assert.Equal(["03-01 10:00", "03-08 10:00", "03-16 11:00", "03-23 11:00", "03-30 11:00"], Days(calendar, "Планёрка", s_from, s_to));
        // Дальше эта новая серия живёт своей жизнью, а прошлое остаётся.
        var edit = EventPhrase.ParseEdit("удали планёрку совсем", s_now, null, null, false, calendar, Known(calendar, s_now))!;
        Assert.Equal(["03-01 10:00", "03-08 10:00"], Days(calendar.Apply(edit), "Планёрка", s_from, s_to));
    }

    [Fact]
    public void Deleted_repetitions_do_not_come_back_when_the_series_moves()
    {
        var calendar = s_own.Apply(Parse("отмени тренировку", new DateTime(2027, 3, 18))!);
        Assert.Equal(["03-11 19:00", "03-16 19:00", "03-23 19:00"], Days(calendar, "Тренировка", s_now, new(2027, 3, 25)));
        calendar = calendar.Apply(EventPhrase.ParseEdit("тренировки теперь в 20:00", s_now, null, null, false, calendar, Known(calendar, s_now))!);
        Assert.Equal(["03-11 20:00", "03-16 20:00", "03-23 20:00"], Days(calendar, "Тренировка", s_now, new(2027, 3, 25)));
    }

    [Fact]
    public void Renamed_series_keeps_its_days()
    {
        var calendar = After("назови тренировку кроссфит");
        Assert.Equal(Days(s_own, "Тренировка", s_from, s_to), Days(calendar, "Кроссфит", s_from, s_to));
        Assert.Equal(s_own.Items.Count, calendar.Items.Count);
    }

    [Fact]
    public void Several_days_in_a_row_stay_as_many()
    {
        var calendar = new OwnCalendar(Event("ukoly", "Уколы", "2027-03-08 10:00", "2027-03-08 10:15", "FREQ=DAILY;COUNT=5"));
        calendar = calendar.Apply(EventPhrase.ParseEdit("уколы теперь в 12", s_now, null, null, false, calendar, Known(calendar, s_now))!);
        Assert.Equal(["03-08 10:00", "03-09 10:00", "03-10 12:00", "03-11 12:00", "03-12 12:00"], Days(calendar, "Уколы", s_from, s_to));
    }

    [Fact]
    public void Both_choices_are_offered_for_a_repeating_event()
    {
        Assert.Equal(["03-11 20:00", "03-16 19:00"], Days(After("перенеси тренировку завтра на 20:00"), "Тренировка", s_now, new(2027, 3, 17)));
        Assert.Equal(["03-11 20:00", "03-16 20:00"], Days(After("перенеси тренировку завтра на 20:00", isOther: true), "Тренировка", s_now, new(2027, 3, 17)));
        Assert.Null(Parse("перенеси стоматолога на 20:00")!.Other);
    }

    [Fact]
    public void Changed_calendar_survives_the_file()
    {
        foreach (string text in (string[])["планёрка теперь по вторникам в 11", "отпуск сдвинь на неделю позже", "про кино напомни за час", "тренировки теперь ещё и по субботам", "планёрку в понедельник перенеси на вторник в 15"])
        {
            var calendar = After(text);
            using var stream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(calendar.Write(s_now)));
            var read = OwnCalendar.Read(buffer => stream.Read(buffer))!;
            Assert.Equal(calendar.Between(s_from, s_to.AddMonths(2)).Select(item => (item.Title, item.Start, item.End, string.Join(',', item.Leads))), read.Between(s_from, s_to.AddMonths(2)).Select(item => (item.Title, item.Start, item.End, string.Join(',', item.Leads))));
        }
    }
}
