using System.Text;
using Island.Core.Phrases;

namespace Island.Core.Calendars;

/// <summary>Событие, записанное в самом острове. Время местное и к поясу не привязано: 17:00 остаётся 17:00 и в поездке.</summary>
/// <param name="Rule">Повторение в записи iCalendar; null, если событие разовое.</param>
/// <param name="Leads">За сколько минут до начала напомнить, см. <see cref="EventPlan"/>.</param>
/// <param name="Skipped">Начала повторений, которые удалили по одному.</param>
public sealed record OwnEvent(string Id, string Title, DateTime Start, DateTime End, bool IsAllDay, string? Rule, IReadOnlyList<int> Leads, IReadOnlyList<DateTime> Skipped);

/// <summary>
/// События, записанные в самом острове. Файл у них обычный, iCalendar: его поймёт и любой другой календарь.
/// Сам предмет не меняется, каждая правка создаёт новый: поэтому прежний можно вернуть, а записывать на диск — из другого потока.
/// </summary>
public sealed class OwnCalendar
{
    const int MaxTitle = 1000;

    readonly OwnEvent[] _items;
    readonly IcsEvent[] _series;

    public OwnCalendar(params IEnumerable<OwnEvent> items)
    {
        _items = [.. items];
        _series = [.. _items.Select(item => new IcsEvent(new(item.Start, null, item.IsAllDay), new(item.End, null, item.IsAllDay), default, item.Rule is { } rule ? Recurrence.Parse(rule) : null, [])
        {
            Title = item.Title,
            Place = "",
            Excluded = [.. item.Skipped.Select(start => new IcsTime(start, null, item.IsAllDay))],
            Own = item,
        })];
    }

    public IReadOnlyList<OwnEvent> Items => _items;

    /// <summary>События, которые к from ещё не закончились, а начинаются раньше to.</summary>
    public IEnumerable<CalendarEvent> Between(DateTime from, DateTime to) => _series.SelectMany(item => item.Between(from, to, time => time));

    /// <summary>То же и ещё события, которые начнутся позже, но напомнить о них просили до to: «паспорт кончается 10 сентября, напомни за полгода».</summary>
    public IEnumerable<CalendarEvent> Upcoming(DateTime from, DateTime to) =>
        _series.SelectMany(item => item.Between(from, to.AddMinutes(item.Own!.Leads.Append(0).Max()), time => time));

    public OwnCalendar With(EventPlan plan) =>
        new([.. _items, new OwnEvent(Guid.NewGuid().ToString("N"), plan.Title, plan.Start, plan.End, plan.IsAllDay, plan.Rule, plan.Leads, [])]);

    /// <param name="isSeries">Убрать все повторения, а не только это.</param>
    public OwnCalendar Without(CalendarEvent item, bool isSeries)
    {
        if (item.Own is not { } own) return this;
        return own.Rule is null || isSeries
            ? new(_items.Where(other => other.Id != own.Id))
            : new(_items.Select(other => other.Id == own.Id ? other with { Skipped = [.. other.Skipped, item.Start] } : other));
    }

    /// <summary>
    /// Выполняет просьбу. Повторение, которое изменили одно, становится отдельным событием. А если меняется вся серия, прошлое остаётся каким было:
    /// прежняя запись кончается на последнем прошедшем повторении, и дальше идёт новая.
    /// </summary>
    public OwnCalendar Apply(EventEdit edit)
    {
        if (edit.Kind == EditKind.Delete) return edit.Targets.Aggregate(this, (calendar, item) => calendar.Without(item, edit.IsSeries));
        if (edit is not { Kind: EditKind.Change, After: { } after, Targets: [{ Own: { } its } item] } || Array.Find(_items, other => other.Id == its.Id) is not { } own) return this;

        var changed = new OwnEvent(own.Id, after.Title, after.Start, after.End, after.IsAllDay, after.Rule, after.Leads, []);
        if (own.Rule is null) return Replace(changed);
        if (!edit.IsSeries) return Replace(own with { Skipped = [.. own.Skipped, item.Start] }, changed with { Id = Guid.NewGuid().ToString("N"), Rule = null });
        if (after.Start == item.Start && after.End == item.End && after.IsAllDay == item.IsAllDay && after.Rule == own.Rule) return Replace(own with { Title = after.Title, Leads = after.Leads });

        var past = new OwnCalendar(own).Between(own.Start, item.Start).Where(other => other.Start < item.Start).Select(other => other.Start).ToList();
        if (after.Rule == own.Rule)
        {
            // Удалённые по одному повторения не возвращаются, а счёт «пять дней подряд» продолжается.
            var shift = after.Start - item.Start;
            string? rule = own.Rule;
            if (CountIn(rule) is { } count) rule = Limit(rule, $"COUNT={Math.Max(1, count - own.Skipped.Count(start => start < item.Start) - past.Count)}");
            changed = changed with { Rule = rule, Skipped = [.. own.Skipped.Where(start => start > item.Start).Select(start => start + shift)] };
        }
        if (past.Count == 0) return Replace(changed);
        string last = own.IsAllDay ? $"{past[^1]:yyyyMMdd}" : $"{past[^1]:yyyyMMdd'T'HHmmss}";
        return Replace(own with { Id = Guid.NewGuid().ToString("N"), Rule = Limit(own.Rule, "UNTIL=" + last), Skipped = [.. own.Skipped.Where(start => start < item.Start)] }, changed);

        OwnCalendar Replace(params OwnEvent[] items) => new(_items.SelectMany(other => other.Id == own.Id ? items : [other]));

        static int? CountIn(string rule) => rule.Split(';').FirstOrDefault(part => part.StartsWith("COUNT=", StringComparison.Ordinal)) is { } part && int.TryParse(part["COUNT=".Length..], out int count) ? count : null;

        static string Limit(string rule, string limit) => string.Join(';', rule.Split(';').Where(part => !part.StartsWith("COUNT=", StringComparison.Ordinal) && !part.StartsWith("UNTIL=", StringComparison.Ordinal)).Append(limit));
    }

    // ---- Файл ----

    /// <param name="utcNow">Когда файл записан: так положено по стандарту.</param>
    public string Write(DateTime utcNow)
    {
        var text = new StringBuilder();
        Line("BEGIN:VCALENDAR");
        Line("VERSION:2.0");
        Line("PRODID:-//DynamicIsland//Calendar//RU");
        foreach (var item in _items)
        {
            string Time(DateTime time) => item.IsAllDay ? $";VALUE=DATE:{time:yyyyMMdd}" : $":{time:yyyyMMdd'T'HHmmss}";
            string title = Escape(item.Title);
            Line("BEGIN:VEVENT");
            Line($"UID:{item.Id}");
            Line($"DTSTAMP:{utcNow:yyyyMMdd'T'HHmmss'Z'}");
            Line("DTSTART" + Time(item.Start));
            if (item.End > item.Start) Line("DTEND" + Time(item.End)); // конец, равный началу, стандарт запрещает
            if (item.Rule is not null) Line("RRULE:" + item.Rule);
            foreach (var start in item.Skipped) Line("EXDATE" + Time(start));
            Line("SUMMARY:" + title);
            foreach (int lead in item.Leads)
            {
                Line("BEGIN:VALARM");
                Line("ACTION:DISPLAY");
                Line("DESCRIPTION:" + title);
                Line($"TRIGGER:{(lead > 0 ? "-" : "")}PT{Math.Abs(lead)}M");
                Line("END:VALARM");
            }
            Line("END:VEVENT");
        }
        Line("END:VCALENDAR");
        return text.ToString();

        // Строки длиннее 75 байт стандарт велит переносить.
        void Line(string line)
        {
            int length = 0;
            foreach (var letter in line.EnumerateRunes())
            {
                if (length + letter.Utf8SequenceLength > 75)
                {
                    text.Append("\r\n ");
                    length = 1;
                }
                text.Append(letter.ToString());
                length += letter.Utf8SequenceLength;
            }
            text.Append("\r\n");
        }
    }

    static string Escape(string text) => text.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\n", "\\n");

    /// <param name="read">Заполняет массив с начала и говорит, сколько прочитано; ноль — файл кончился.</param>
    /// <returns>null, если это не календарь.</returns>
    public static OwnCalendar? Read(Func<byte[], int> read)
    {
        var reader = new IcsReader(read);
        var items = new List<OwnEvent>();
        var known = new HashSet<string>();
        StringBuilder id = new(), title = new();
        IcsTime? start = null, end = null;
        string? rule = null;
        List<int> leads = [];
        List<DateTime> skipped = [];
        bool isCalendar = false;
        while (reader.Next())
        {
            switch (reader.Name)
            {
                case "BEGIN" when reader.ReadKeyword() is var section:
                    if (section is "VCALENDAR") isCalendar = true;
                    if (section is not "VEVENT") break;
                    (start, end, rule, leads, skipped) = (null, null, null, [], []);
                    id.Clear();
                    title.Clear();
                    break;
                case "END" when reader.ReadKeyword() is "VEVENT" && start is { } begins:
                    var ends = end is { } time && time.Value > begins.Value ? time.Value : begins.IsDate ? begins.Value.AddDays(1) : begins.Value;
                    if (rule is not null && Recurrence.Parse(rule) is null) rule = null;
                    // Имя должно быть у каждого своё: по нему событие удаляют. Запись могли размножить в самом файле.
                    string own = id.ToString();
                    if (own.Length == 0 || !known.Add(own)) own = Guid.NewGuid().ToString("N");
                    items.Add(new(own, title.ToString(), begins.Value, ends, begins.IsDate, rule, leads, skipped));
                    start = null;
                    break;
                case "UID": reader.ReadText(id, MaxTitle); break;
                case "SUMMARY": reader.ReadText(title, MaxTitle); break;
                case "DTSTART": start = IcsTime.Parse(reader.ReadValue(), null); break;
                case "DTEND": end = IcsTime.Parse(reader.ReadValue(), null); break;
                case "RRULE": rule = reader.ReadKeyword().ToString(); break;
                case "EXDATE" when IcsTime.Parse(reader.ReadValue(), null) is { } day: skipped.Add(day.Value); break;
                case "TRIGGER" when reader.ReadKeyword() is var lead:
                    int minutes = (int)IcsTime.ParseDuration(lead).TotalMinutes;
                    leads.Add(lead.StartsWith('-') ? minutes : -minutes);
                    break;
            }
        }
        return isCalendar ? new(items) : null;
    }
}
