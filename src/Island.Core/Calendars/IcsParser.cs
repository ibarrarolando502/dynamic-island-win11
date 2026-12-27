using System.Globalization;
using System.Text;

namespace Island.Core.Calendars;

/// <summary>
/// Собирает из строк файла события и задачи, которые ещё понадобятся. Давние отбрасываются сразу, поэтому история за десять лет память
/// не занимает. Файл чужой: испорченное событие пропускается, остальные остаются.
/// </summary>
sealed class IcsParser(IcsReader reader, DateTime from, DateTime to, Func<DateTime, DateTime> toLocal)
{
    /// <summary>Больше событий, а в одном событии больше дат, в настоящих календарях не бывает.</summary>
    const int MaxCount = 10_000;
    /// <summary>То же для поясов и для переводов часов в каждом из них.</summary>
    const int MaxZoneCount = 1000;
    const int MaxText = 300;
    /// <summary>Разница со всемирным временем бывает нужна и для начала давно идущего ряда событий.</summary>
    const int YearsOfZones = 10;

    readonly List<IcsEvent> _events = [];
    readonly Dictionary<string, IcsZone> _zones = new(StringComparer.OrdinalIgnoreCase);
    // Перенесённое повторение — отдельное событие с тем же UID. Идти в файле оно может и раньше основного,
    // а основных бывает и несколько: ряд, продлённый на новый срок, Exchange записывает ещё одним событием с прежним UID.
    readonly List<(string Uid, IcsEvent Event)> _series = [];
    readonly List<(string Uid, IcsTime Time)> _moved = [];

    // То, что читается сейчас: событие или правило пояса. Поля одни на весь файл: заводить новые для тысяч прошедших событий незачем.
    readonly StringBuilder _uid = new(), _title = new(), _place = new(), _zoneName = new();
    readonly List<(IcsTime Start, TimeSpan? Length)> _dates = [], _excluded = [];
    readonly List<IcsZone.Shift> _shifts = [];
    IcsTime? _start, _end, _due, _original;
    TimeSpan _duration;
    TimeSpan? _before, _after;
    Recurrence? _rule;
    bool _isCancelled, _isDone;

    /// <summary>Вложенность разделов, которые не нужны: напоминаний внутри событий, заметок.</summary>
    int _ignored;
    bool _isCalendar, _isComplete;

    /// <returns>null, если это не календарь.</returns>
    /// <exception cref="EndOfStreamException">Файл оборвался на середине.</exception>
    public List<IcsEvent>? Parse()
    {
        while (reader.Next())
        {
            if (reader.Name.IsEmpty) continue;
            if (reader.Name is "BEGIN") Begin();
            else if (reader.Name is "END") End();
            else if (_ignored == 0) ReadProperty();
            if (!_isCalendar) return null; // настоящий календарь начинается с BEGIN:VCALENDAR
        }
        if (!_isCalendar) return null;
        if (!_isComplete) throw new EndOfStreamException();

        foreach (var (name, zone) in _zones) zone.Find(name);
        var moved = _moved.ToLookup(item => item.Uid, item => item.Time);
        foreach (var (uid, series) in _series)
            if (moved.Contains(uid)) series.Excluded = [.. series.Excluded, .. moved[uid]];
        return _events;
    }

    void Begin()
    {
        switch (reader.ReadKeyword())
        {
            case "VCALENDAR": (_isCalendar, _isComplete) = (true, false); break;
            case "VEVENT" or "VTODO" or "STANDARD" or "DAYLIGHT": StartOver(); break;
            case "VTIMEZONE":
                StartOver();
                _zoneName.Clear();
                _shifts.Clear();
                break;
            default: _ignored++; break;
        }
    }

    void End()
    {
        switch (reader.ReadKeyword())
        {
            case "VCALENDAR": _isComplete = true; break;
            case "VEVENT": FinishEvent(); break;
            case "VTODO": FinishTask(); break;
            case "STANDARD" or "DAYLIGHT": FinishShift(); break;
            case "VTIMEZONE": Zone(_zoneName.ToString())?.Define(_shifts); break;
            default: _ignored = Math.Max(0, _ignored - 1); break;
        }
    }

    /// <summary>Забывает прочитанное. Конец прежнего раздела мог и потеряться.</summary>
    void StartOver()
    {
        _ignored = 0;
        foreach (var text in (ReadOnlySpan<StringBuilder>)[_uid, _title, _place]) text.Clear();
        _dates.Clear();
        _excluded.Clear();
        (_start, _end, _due, _original, _duration, _before, _after, _rule, _isCancelled, _isDone) = (null, null, null, null, default, null, null, null, false, false);
    }

    void ReadProperty()
    {
        switch (reader.Name)
        {
            case "DTSTART": _start = ReadTime(); break;
            case "DTEND": _end = ReadTime(); break;
            case "DUE": _due = ReadTime(); break;
            case "DURATION": _duration = IcsTime.ParseDuration(reader.ReadKeyword()); break;
            case "RECURRENCE-ID": _original = ReadTime(); break;
            case "RRULE": _rule = Recurrence.Parse(reader.ReadKeyword()); break;
            case "RDATE": ReadDates(_dates); break;
            case "EXDATE": ReadDates(_excluded); break;
            case "STATUS":
                var status = reader.ReadKeyword();
                _isCancelled = status is "CANCELLED";
                _isDone |= status is "COMPLETED";
                break;
            case "COMPLETED": _isDone = true; break; // здесь стоит время, когда задачу сделали
            case "UID": reader.ReadText(_uid, MaxText); break;
            case "SUMMARY": reader.ReadText(_title, MaxText); break;
            case "LOCATION": reader.ReadText(_place, MaxText); break;
            case "TZID": reader.ReadText(_zoneName, MaxText); break;
            case "TZOFFSETFROM": _before = ParseOffset(reader.ReadValue()); break;
            case "TZOFFSETTO": _after = ParseOffset(reader.ReadValue()); break;
        }
    }

    /// <summary>
    /// У задачи бывают два дня: на какой она назначена и к какому её нужно сделать. Раньше может стоять любой: пропущенную задачу переносят,
    /// а крайний срок остаётся прежним. Одного из них может и не быть.
    /// </summary>
    void FinishTask()
    {
        (TaskDay First, TaskDay? Last) days = (TaskDay.Planned, _due is null && _duration == default ? null : TaskDay.Deadline);
        if (_start is not { } start) (_start, _end, _duration, days) = (_due, null, default, (TaskDay.Deadline, null));
        else if (_due is { } due && due.Value < start.Value) (_start, _end, days) = (due, start, (TaskDay.Deadline, TaskDay.Planned));
        else _end = _due;
        _due = null;
        _isCancelled |= _isDone;
        FinishEvent(_uid.ToString(), days);
    }

    /// <param name="taskId">null, если это не задача.</param>
    void FinishEvent(string? taskId = null, (TaskDay, TaskDay?) taskDays = default)
    {
        if (_start is not { } start) return;
        _start = null; // раздел может закрываться и дважды
        // Повторение уходит со своего прежнего места, даже если его отменили или перенесли в прошлое.
        if (_original is { } original && IsNear(original) && _moved.Count < MaxCount) _moved.Add((_uid.ToString(), original));
        if (_isCancelled || _events.Count == MaxCount) return;
        if (_original is not null) _rule = null; // в перенесённом повторении iCloud оставляет копию правила всего ряда

        bool isSeries = _rule is not null || _dates.Count > 0;
        // Прошедшие разовые события — это почти весь файл, поэтому они отсеиваются до того, как для них что-то создано.
        if (!isSeries && (_end?.Value ?? start.Value + _duration) < from.AddDays(-2)) return;
        var item = new IcsEvent(start, _end, _duration, _rule, [.. _dates.Where(date => IsNear(date.Start))])
        {
            Title = ToLine(_title) is { Length: > 0 } title ? title : L("Без названия", "Untitled"),
            Place = ToLine(_place),
            Excluded = [.. _excluded.Select(date => date.Start).Where(IsNear)],
            TaskId = taskId,
            TaskDays = taskDays,
        };
        if (!item.IsWithin(from, to, toLocal)) return;
        _events.Add(item);
        if (isSeries && _original is null) _series.Add((_uid.ToString(), item));
    }

    /// <summary>Одно правило пояса: когда переводят часы и на сколько.</summary>
    void FinishShift()
    {
        if (_start is not { } start || _before is not { } before || _after is not { } after) return;
        IEnumerable<DateTime> times = [start.Value, .. _dates.Select(date => date.Start.Value)];
        if (_rule is not null)
        {
            // Срок правила записан по всемирному времени. Если он вышел, важен последний перевод: он действует до сих пор.
            var until = _rule.Until is { } end ? end.Value + (end.Zone is null ? default : before) : to;
            if (until > to) until = to;
            var since = from.AddYears(-YearsOfZones);
            times = times.Concat(_rule.Between(start.Value, (until < since ? until : since).AddYears(-1), until));
        }
        foreach (var time in times.Take(MaxZoneCount - _shifts.Count)) _shifts.Add(new(time, before, after));
    }

    /// <summary>Даты вдали от нужного промежутка можно не хранить. Год запаса — на случай, если событие длинное.</summary>
    bool IsNear(IcsTime time) => time.Value > from.AddYears(-1) && time.Value < to.AddYears(1);

    /// <summary>Пояс по имени; он может быть описан и позже, чем упомянут.</summary>
    IcsZone? Zone(ReadOnlySpan<char> name)
    {
        if (name.IsEmpty) return null;
        var zones = _zones.GetAlternateLookup<ReadOnlySpan<char>>();
        if (!zones.TryGetValue(name, out var zone) && _zones.Count < MaxZoneCount) zones[name] = zone = new IcsZone();
        return zone;
    }

    IcsTime? ReadTime()
    {
        var value = reader.ReadValue();
        return IcsTime.Parse(value, Zone(reader.Parameter("TZID")));
    }

    /// <summary>Даты через запятую. У RDATE это могут быть и промежутки: начало/конец или начало/длительность.</summary>
    void ReadDates(List<(IcsTime, TimeSpan?)> dates)
    {
        var value = reader.ReadValue();
        var zone = Zone(reader.Parameter("TZID"));
        foreach (var range in value.Split(','))
        {
            var text = value[range];
            int slash = text.IndexOf('/');
            if (dates.Count == MaxCount || IcsTime.Parse(slash < 0 ? text : text[..slash], zone) is not { } start) continue;
            TimeSpan? length = null;
            if (slash >= 0)
            {
                var end = text[(slash + 1)..];
                length = IcsTime.Parse(end, zone) is { } time ? time.Value - start.Value : IcsTime.ParseDuration(end);
            }
            dates.Add((start, length));
        }
    }

    /// <summary>Показывают текст в одну строку: «Кафе, ул. Ленина, 1».</summary>
    static string ToLine(StringBuilder text) =>
        string.Join(", ", text.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    /// <summary>+0300, -0930, у старых поясов и +023017.</summary>
    static TimeSpan? ParseOffset(ReadOnlySpan<char> text)
    {
        text = text.Trim();
        var digits = text.TrimStart("+-");
        if (digits.Length is not (4 or 6) || !int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int value)) return null;
        if (digits.Length == 4) value *= 100;
        var offset = new TimeSpan(value / 10000, value / 100 % 100, value % 100);
        return offset.Days > 0 ? null : text[0] == '-' ? -offset : offset;
    }
}
