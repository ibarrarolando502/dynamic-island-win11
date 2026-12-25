using System.Globalization;
using System.Text;
using Island.Core.Calendars;

namespace Island.Core.Holidays;

/// <summary>
/// Праздники одной страны на все известные годы. После чтения не меняется. На диске лежит уже с русскими названиями: таблица перевода нужна один раз,
/// когда праздники загружают, и постоянно держать её в памяти незачем.
/// </summary>
/// <param name="Country">Код страны ISO 3166.</param>
/// <param name="Fetched">Когда их загрузили.</param>
public sealed class HolidayBook(string country, DateTime fetched, IEnumerable<Holiday> items)
{
    const int MaxName = 200;
    /// <summary>Праздники меняются редко, но дни переноса страны объявляют и посреди года.</summary>
    static readonly TimeSpan s_freshness = TimeSpan.FromDays(30);

    readonly Holiday[] _items = Sort([.. items]);

    public string Country => country;
    public DateTime Fetched => fetched;
    public IReadOnlyList<Holiday> Items => _items;

    /// <summary>Последний год, о котором что-то известно.</summary>
    public int LastYear => _items.Length > 0 ? _items[^1].Day.Year : 0;

    /// <summary>Пора загрузить заново: прошёл месяц, часы ушли назад или известные годы кончаются.</summary>
    public bool IsStale(DateTime now) => now - fetched > s_freshness || fetched > now.AddDays(1) || LastYear <= now.Year && now - fetched > TimeSpan.FromDays(1);

    /// <summary>Праздники этого дня; обычно ни одного.</summary>
    public ReadOnlySpan<Holiday> On(DateTime day)
    {
        int from = IndexOf(day.Date), to = from;
        while (to < _items.Length && _items[to].Day == day.Date) to++;
        return _items.AsSpan(from, to - from);
    }

    /// <summary>Ближайший выходной после этого дня; null, если он дальше, чем через столько дней.</summary>
    public Holiday? After(DateTime day, int days)
    {
        for (int i = IndexOf(day.Date.AddDays(1)); i < _items.Length && _items[i].Day <= day.Date.AddDays(days); i++)
            if (_items[i].IsDayOff) return _items[i];
        return null;
    }

    /// <summary>Без OrderBy: сортировку LINQ по датам среда собирала бы на ходу, а это четверть мегабайта памяти.</summary>
    static Holiday[] Sort(Holiday[] items)
    {
        Array.Sort(items, static (a, b) => a.Day != b.Day ? a.Day.CompareTo(b.Day) : a.Kind != b.Kind ? (int)a.Kind - (int)b.Kind : string.CompareOrdinal(a.Name, b.Name));
        return items;
    }

    /// <summary>Где стоят праздники этого дня или, если их нет, следующие.</summary>
    int IndexOf(DateTime day)
    {
        int from = 0, to = _items.Length;
        while (from < to)
        {
            int middle = (from + to) / 2;
            if (_items[middle].Day < day) from = middle + 1;
            else to = middle;
        }
        return from;
    }

    // ---- Загрузка ----

    /// <param name="read">Заполняет массив с начала и говорит, сколько прочитано; ноль — файл кончился.</param>
    /// <returns>null, если это не календарь, он пуст или оборвался на середине.</returns>
    public static HolidayBook? Parse(Func<byte[], int> read, string country, DateTime now)
    {
        var reader = new IcsReader(read);
        var names = new HolidayNames();
        var items = new List<Holiday>();
        StringBuilder name = new(), about = new();
        IcsTime? start = null, end = null;
        bool isWhole = false;
        while (reader.Next())
        {
            switch (reader.Name)
            {
                case "BEGIN" when reader.ReadKeyword() is "VEVENT":
                    (start, end) = (null, null);
                    name.Clear();
                    about.Clear();
                    break;
                case "END":
                    var section = reader.ReadKeyword();
                    if (section is "VCALENDAR") isWhole = true;
                    if (section is not "VEVENT" || start is not { } first || name.Length == 0) break;
                    var kind = KindOf(name.ToString(), about.ToString());
                    if (HolidayCountries.IsEverywhere(country, name.ToString())) kind &= ~HolidayKind.Regional;
                    string translated = names.Translate(name.ToString());
                    var last = end is { } until && until.Value > first.Value ? until.Value.AddDays(-1) : first.Value;
                    for (var day = first.Value.Date; day <= last && (day - first.Value).Days < 31; day = day.AddDays(1)) items.Add(new(day, translated, kind));
                    break;
                case "DTSTART": start = IcsTime.Parse(reader.ReadValue(), null); break;
                case "DTEND": end = IcsTime.Parse(reader.ReadValue(), null); break;
                case "SUMMARY": reader.ReadText(name, MaxName); break;
                case "DESCRIPTION": reader.ReadText(about, MaxName); break;
            }
        }
        return isWhole && items.Count > 0 ? new(country, now, items.Distinct()) : null;
    }

    static HolidayKind KindOf(string name, string about)
    {
        bool Says(params ReadOnlySpan<string> words)
        {
            foreach (string word in words)
                if (name.Contains(word, StringComparison.OrdinalIgnoreCase) || about.Contains(word, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
        return (Says("regional holiday", "public holiday in ", "праздник в ") ? HolidayKind.Regional : 0)
            | (Says("half-day", "half day", "сокращ") ? HolidayKind.Short : 0)
            | (Says("tentative", "может измениться") ? HolidayKind.Tentative : 0);
    }

    // ---- Файл на диске ----

    const string Header = "holidays 1"; // число сменится вместе с форматом, и тогда прежний файл просто загрузится заново

    public string Write()
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{Header}\t{country}\t{fetched:yyyy-MM-dd HH:mm}\n");
        foreach (var item in _items) text.Append(CultureInfo.InvariantCulture, $"{item.Day:yyyyMMdd}\t{(int)item.Kind}\t{item.Name}\n");
        return text.ToString();
    }

    /// <returns>null, если файл испорчен или записан не так.</returns>
    public static HolidayBook? Read(string text)
    {
        string[] lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length < 2 || lines[0].Split('\t') is not [Header, { Length: 2 } country, var time] || !DateTime.TryParseExact(time, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var fetched)) return null;
        var items = new List<Holiday>(lines.Length);
        foreach (string line in lines.AsSpan(1))
        {
            if (line.Split('\t') is not [var date, var kind, { Length: > 0 } name] || !int.TryParse(kind, out int flags)
                || !DateTime.TryParseExact(date, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)) return null;
            items.Add(new(day, name, (HolidayKind)flags));
        }
        return new(country, fetched, items);
    }
}
