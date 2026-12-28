using System.Runtime.InteropServices;
using Windows.UI;
using Windows.UI.ViewManagement;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Globalization;

namespace Island.Services;

/// <summary>То, что остров перенимает у Windows: цвет акцента, формат времени, порядок дня и месяца, первый день недели. Сами дни и месяцы названы на языке острова.</summary>
static unsafe partial class WindowsLook
{
    const int MaxLength = 80;

    static Color? s_accent;

    /// <summary>Светлый оттенок акцента: им Windows отмечает включённое в тёмной теме.</summary>
    public static Color Accent => s_accent ??= new UISettings().GetColorValue(UIColorType.AccentLight2);

    /// <summary>Прозрачность в параметрах Windows не выключена.</summary>
    public static bool IsTransparent => new UISettings().AdvancedEffectsEnabled;

    /// <summary>«Показывать панель задач на всех дисплеях»: так с самого начала, и пока этого не меняли, записи в реестре нет.</summary>
    public static bool HasTaskbarOnEveryScreen
    {
        get
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
            return key?.GetValue("MMTaskbarEnabled") is not 0;
        }
    }

    /// <summary>Пользователь изменил настройки Windows.</summary>
    public static void Reload() => s_accent = null;

    /// <summary>Местное время. DateTime.Now помнит прежний часовой пояс, даже если его сменили.</summary>
    public static DateTime Now
    {
        get
        {
            PInvoke.GetLocalTime(out var time);
            return ToDateTime(time);
        }
    }

    /// <summary>Местное время того же мгновения: пояс нынешний, как и у <see cref="Now"/>, а летнее время — то, что действует в тот день.</summary>
    public static DateTime ToLocal(DateTime utc)
    {
        SYSTEMTIME system = ToSystemTime(utc), local;
        return PInvoke.SystemTimeToTzSpecificLocalTimeEx(null, &system, &local) ? ToDateTime(local) : utc; // не переводится только 1601 год
    }

    /// <summary>17:42 или 5:42 PM: краткое время, как на панели задач.</summary>
    public static string Time(DateTime time, bool withMarker = true)
    {
        string format = Locale(PInvoke.LOCALE_SSHORTTIME);
        // Флаг TIME_NOTIMEMARKER вместе с готовым шаблоном даёт «18:19 PM», поэтому метка убирается из самого шаблона.
        if (!withMarker) format = format.Replace("t", "").Trim();
        var system = ToSystemTime(time);
        var text = stackalloc char[MaxLength];
        fixed (char* picture = format)
            return ToString(text, PInvoke.GetTimeFormatEx(default(PCWSTR), 0, &system, picture, text, MaxLength));
    }

    /// <summary>Windows говорит по-русски или на языке, рядом с которым русский обычно знают. От этого зависит язык острова, пока его не выбрали.</summary>
    public static bool KnowsRussian => (PInvoke.GetUserDefaultUILanguage() & 0x3FF) is 0x19 or 0x22 or 0x23 or 0x28 or 0x2B or 0x2C or 0x37 or 0x3F or 0x40 or 0x43 or 0x44; // русский, украинский, белорусский, таджикский, армянский, азербайджанский, грузинский, казахский, киргизский, узбекский, татарский

    /// <summary>«Ср, 23 дек» или «Среда, 23 декабря»; порядок дня и месяца — как принято в регионе пользователя.</summary>
    public static string Date(DateTime date, bool isShort) => Format(date, isShort ? "ddd, " + ShortDay : "dddd, " + MonthDay);

    /// <summary>«Среда»</summary>
    public static string Weekday(DateTime date) => Format(date, "dddd");

    /// <summary>«23 декабря»</summary>
    public static string LongDay(DateTime date) => Format(date, MonthDay);

    /// <summary>«5 янв», для середины фразы.</summary>
    public static string Day(DateTime date) => Format(date, ShortDay);

    static string ShortDay => MonthDay.Replace("MMMM", "MMM");

    /// <summary>«d MMMM» или «MMMM d». Образец самой Windows годится, только если её регион говорит на языке острова: в испанском, например, между днём и месяцем стоит ещё «de».</summary>
    static string MonthDay => Locale(PInvoke.LOCALE_SISO639LANGNAME) == L("ru", "en") ? Locale(PInvoke.LOCALE_SMONTHDAY) : IsMonthFirst ? "MMMM d" : "d MMMM";

    /// <summary>В числовой дате первым пишут месяц, как в США: 12/26/2026.</summary>
    public static bool IsMonthFirst => Locale(PInvoke.LOCALE_SSHORTDATE).StartsWith('M');

    /// <summary>Сказав «6:30», здесь имеют в виду и утро, и вечер: часы показывают 6:30 PM или, как в Британии, 18:30, но говорят всё равно по-английски.</summary>
    public static bool IsTwelveHour => Locale(PInvoke.LOCALE_SSHORTTIME).Contains('h') || Locale(PInvoke.LOCALE_SISO639LANGNAME) == "en";

    /// <summary>На каком языке называть дни и месяцы.</summary>
    static string Names => L("ru-RU", "en-US");

    /// <summary>«Декабрь», а для другого года «Декабрь 2027».</summary>
    public static string Month(DateTime date) => Format(date, date.Year == Now.Year ? "MMMM" : "MMMM yyyy");

    /// <summary>«Дек»</summary>
    public static string ShortMonth(DateTime date) => Format(date, "MMM").TrimEnd('.');

    static string Format(DateTime date, string format)
    {
        var system = ToSystemTime(date);
        var text = stackalloc char[MaxLength];
        string result;
        fixed (char* picture = format, names = Names)
            result = ToString(text, PInvoke.GetDateFormatEx(names, 0, &system, picture, text, MaxLength, default(PCWSTR)));
        return result.Length == 0 ? result : char.ToUpperInvariant(result[0]) + result[1..];
    }

    public static DayOfWeek FirstDayOfWeek => (DayOfWeek)((LocaleNumber(PInvoke.LOCALE_IFIRSTDAYOFWEEK) + 1) % 7); // у Windows неделя с понедельника = 0

    /// <summary>Самое короткое имя дня: Пн, Вт. В некоторых языках и оно длиннее двух букв, а в клетку календаря больше не помещается.</summary>
    public static string DayName(DayOfWeek day)
    {
        string name = Locale(PInvoke.LOCALE_SSHORTESTDAYNAME1 + ((uint)day + 6) % 7, Names);
        return name.Length > 2 ? name[..2] : name;
    }

    /// <summary>Код страны, которая указана в параметрах Windows: «Страна или регион», а если там не страна, та, чьи форматы выбраны.</summary>
    public static string Country
    {
        get
        {
            var name = stackalloc char[MaxLength];
            string country = ToString(name, PInvoke.GetUserDefaultGeoName(name, MaxLength));
            return country.Length == 2 && char.IsAsciiLetterUpper(country[0]) ? country : Locale(PInvoke.LOCALE_SISO3166CTRYNAME).ToUpperInvariant();
        }
    }

    /// <summary>«Италия»: название страны на языке острова; сам код, если Windows такой страны не знает.</summary>
    public static string CountryName(string code)
    {
        var name = stackalloc char[MaxLength];
        if ((PInvoke.GetUserDefaultUILanguage() & 0x3FF) != (IsEnglish ? 0x09 : 0x19)) // сама Windows назвала бы её на своём языке, а библиотека ICU, которая в неё входит, знает все
        {
            int error = 0, length = GetDisplayCountry("und_" + code, L("ru", "en"), name, MaxLength, &error);
            return error <= 0 && length > 0 ? new(name, 0, length) : code;
        }
        fixed (char* country = code)
            return ToString(name, PInvoke.GetGeoInfoEx(country, SYSGEOTYPE.GEO_FRIENDLYNAME, name, MaxLength)) is { Length: > 0 } text ? text : code;
    }

    [LibraryImport("icu.dll", EntryPoint = "uloc_getDisplayCountry", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int GetDisplayCountry(string locale, string language, char* name, int size, int* error);

    /// <summary>Кодировка, в которой пишут старые программы.</summary>
    public static int CodePage => int.TryParse(Locale(PInvoke.LOCALE_IDEFAULTANSICODEPAGE), out int page) && page > 0 ? page : 1252;

    /// <summary>Как на этом компьютере пишут дроби, даты и списки. Нужно только таблицам: сам остров языковых данных .NET не держит.</summary>
    public static System.Globalization.CultureInfo Culture
    {
        get
        {
            var culture = (System.Globalization.CultureInfo)System.Globalization.CultureInfo.InvariantCulture.Clone();
            if (Locale(PInvoke.LOCALE_SDECIMAL) is { Length: 1 } point) culture.NumberFormat.NumberDecimalSeparator = point;
            if (Locale(PInvoke.LOCALE_SLIST) is { Length: > 0 } separator) culture.TextInfo.ListSeparator = separator;
            if (Locale(PInvoke.LOCALE_SSHORTDATE) is { Length: > 0 } date) culture.DateTimeFormat.ShortDatePattern = date;
            return culture;
        }
    }

    static int LocaleNumber(uint type) => int.TryParse(Locale(type), out int value) ? value : 0;

    /// <param name="locale">null — регион, выбранный в Windows.</param>
    static string Locale(uint type, string? locale = null)
    {
        var text = stackalloc char[MaxLength];
        fixed (char* name = locale) return ToString(text, PInvoke.GetLocaleInfoEx(name, type, text, MaxLength));
    }

    /// <param name="length">Длина вместе с завершающим нулём; 0 — ошибка.</param>
    static string ToString(char* text, int length) => length <= 1 ? "" : new(text, 0, length - 1);

    static DateTime ToDateTime(SYSTEMTIME t) => new(t.wYear, t.wMonth, t.wDay, t.wHour, t.wMinute, t.wSecond, t.wMilliseconds);

    static SYSTEMTIME ToSystemTime(DateTime time) => new()
    {
        wYear = (ushort)time.Year, wMonth = (ushort)time.Month, wDay = (ushort)time.Day, wDayOfWeek = (ushort)time.DayOfWeek,
        wHour = (ushort)time.Hour, wMinute = (ushort)time.Minute, wSecond = (ushort)time.Second,
    };
}
