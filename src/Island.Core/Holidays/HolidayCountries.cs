namespace Island.Core.Holidays;

/// <summary>
/// Страны и адреса их праздников. Это открытые календари Google с одними официальными праздниками: на несколько лет назад и вперёд, вместе с переносами выходных.
/// Кроме самой страны, такой запрос ни о чём не говорит.
/// </summary>
public static class HolidayCountries
{
    const string Codes = "AD AE AF AG AI AL AM AO AR AS AT AU AW AZ BA BB BD BE BF BG BH BI BJ BL BM BN BO BR BS BT BW BY BZ CA CD CF CG CH CI CK CL CM CN CO CR CU CV CW CY CZ DE DJ DK DM DO DZ EC EE EG ER ES ET FI FJ FK FM FO FR GA GB GD GE GF GG GH GI GL GM GN GP GQ GR GT GU GW GY "
        + "HK HN HR HT HU ID IE IL IM IN IQ IR IS IT JE JM JO JP KE KG KH KI KM KN KP KR KW KY KZ LA LB LC LI LK LR LS LT LU LV LY MA MC MD ME MF MG MH MK ML MM MN MO MP MQ MR MS MT MU MV MW MX MY MZ NA NC NE NG NI NL NO NP NR NZ OM PA PE PF PG PH PK PL PM PR PT PW PY QA RE RO RS RU RW "
        + "SA SB SC SD SE SG SH SI SK SL SM SN SO SR SS ST SV SX SY SZ TC TD TG TH TJ TL TM TN TO TR TT TV TW TZ UA UG US UY UZ VA VC VE VG VI VN VU WF WS XK YE YT ZA ZM ZW";

    /// <summary>Коды ISO 3166. Список собирается каждый раз: нужен он, только пока страну выбирают.</summary>
    public static string[] All => Codes.Split(' ');

    public static bool IsKnown(string country) => country.Length == 2 && Codes.Contains(country, StringComparison.Ordinal) && Array.IndexOf(All, country) >= 0;

    /// <summary>Календарь с названиями на нынешнем языке острова.</summary>
    public static Uri LinkFor(string country) =>
        new($"https://calendar.google.com/calendar/ical/{L("ru", "en")}.{RegionOf(country)}.official%23holiday%40group.v.calendar.google.com/public/basic.ics");

    /// <summary>
    /// В федеративных странах выходные объявляет каждый край сам, и календарь помечает местными даже Рождество и Страстную пятницу, хотя отдыхает вся страна.
    /// </summary>
    internal static bool IsEverywhere(string country, string name)
    {
        bool Is(params ReadOnlySpan<string> starts)
        {
            foreach (string start in starts)
                if (name.StartsWith(start, StringComparison.Ordinal)) return true;
            return false;
        }
        return country switch
        {
            "CA" => Is("New Year's Day", "Good Friday", "Victoria Day", "Canada Day", "Labour Day", "National Day for Truth", "Thanksgiving Day", "Remembrance Day", "Christmas Day", "Boxing Day"),
            "CH" => Is("New Year's Day", "Good Friday", "Easter Monday", "Ascension Day", "Pentecost Monday", "Christmas Day", "St. Stephen's Day"),
            "AU" => Is("Good Friday", "Easter Monday", "Christmas Day"),
            "GB" => Is("Easter Monday", "Summer Bank Holiday"),
            _ => false,
        };
    }

    /// <summary>Первые календари названы словами, а не кодами.</summary>
    static string RegionOf(string country) => country switch
    {
        "AU" => "australian", "AT" => "austrian", "BR" => "brazilian", "BG" => "bulgarian", "CA" => "canadian", "CN" => "china", "HR" => "croatian", "CZ" => "czech", "DK" => "danish", "FI" => "finnish", "FR" => "french",
        "DE" => "german", "GR" => "greek", "HK" => "hong_kong", "HU" => "hungarian", "IN" => "indian", "ID" => "indonesian", "IE" => "irish", "IL" => "jewish", "IT" => "italian", "JP" => "japanese", "LV" => "latvian", "LT" => "lithuanian",
        "MY" => "malaysia", "MX" => "mexican", "NL" => "dutch", "NZ" => "new_zealand", "NO" => "norwegian", "PH" => "philippines", "PL" => "polish", "PT" => "portuguese", "RO" => "romanian", "RU" => "russian", "SA" => "saudiarabian",
        "SG" => "singapore", "SK" => "slovak", "SI" => "slovenian", "KR" => "south_korea", "ES" => "spain", "SE" => "swedish", "TW" => "taiwan", "TR" => "turkish", "GB" => "uk", "UA" => "ukrainian", "US" => "usa", "VN" => "vietnamese", "ZA" => "sa",
        _ => country.ToLowerInvariant(),
    };
}
