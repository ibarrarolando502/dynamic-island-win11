using System.Text;
using Island.Core.Calendars;

namespace Island.Core.Tests;

/// <summary>Общее для проверок календаря: чтение текста и часы, не зависящие от компьютера.</summary>
public abstract class CalendarTests
{
    protected const string Moscow = "Russian Standard Time", Berlin = "W. Europe Standard Time", NewYork = "Eastern Standard Time";

    /// <summary>Полдень понедельника.</summary>
    protected static readonly DateTime Now = new(2026, 12, 21, 12, 0, 0);

    /// <summary>Нью-Йорк в том виде, в каком он описан в самом RFC 5545 (раздел 3.6.5).</summary>
    protected const string NewYorkZone = """
        BEGIN:VTIMEZONE
        TZID:America/New_York
        LAST-MODIFIED:20050809T050000Z
        BEGIN:DAYLIGHT
        DTSTART:19670430T020000
        RRULE:FREQ=YEARLY;BYMONTH=4;BYDAY=-1SU;UNTIL=19730429T070000Z
        TZOFFSETFROM:-0500
        TZOFFSETTO:-0400
        TZNAME:EDT
        END:DAYLIGHT
        BEGIN:STANDARD
        DTSTART:19671029T020000
        RRULE:FREQ=YEARLY;BYMONTH=10;BYDAY=-1SU;UNTIL=20061029T060000Z
        TZOFFSETFROM:-0400
        TZOFFSETTO:-0500
        TZNAME:EST
        END:STANDARD
        BEGIN:DAYLIGHT
        DTSTART:19740106T020000
        RDATE:19750223T020000
        TZOFFSETFROM:-0500
        TZOFFSETTO:-0400
        TZNAME:EDT
        END:DAYLIGHT
        BEGIN:DAYLIGHT
        DTSTART:19760425T020000
        RRULE:FREQ=YEARLY;BYMONTH=4;BYDAY=-1SU;UNTIL=19860427T070000Z
        TZOFFSETFROM:-0500
        TZOFFSETTO:-0400
        TZNAME:EDT
        END:DAYLIGHT
        BEGIN:DAYLIGHT
        DTSTART:19870405T020000
        RRULE:FREQ=YEARLY;BYMONTH=4;BYDAY=1SU;UNTIL=20060402T070000Z
        TZOFFSETFROM:-0500
        TZOFFSETTO:-0400
        TZNAME:EDT
        END:DAYLIGHT
        BEGIN:DAYLIGHT
        DTSTART:20070311T020000
        RRULE:FREQ=YEARLY;BYMONTH=3;BYDAY=2SU
        TZOFFSETFROM:-0500
        TZOFFSETTO:-0400
        TZNAME:EDT
        END:DAYLIGHT
        BEGIN:STANDARD
        DTSTART:20071104T020000
        RRULE:FREQ=YEARLY;BYMONTH=11;BYDAY=1SU
        TZOFFSETFROM:-0400
        TZOFFSETTO:-0500
        TZNAME:EST
        END:STANDARD
        END:VTIMEZONE
        """;

    protected static CalendarFile? Read(byte[] file, DateTime now, string zone = Moscow)
    {
        var stream = new MemoryStream(file);
        var local = TimeZoneInfo.FindSystemTimeZoneById(zone);
        return CalendarFile.Read(buffer => stream.Read(buffer), now, utc => TimeZoneInfo.ConvertTimeFromUtc(utc, local));
    }

    /// <summary>Ближайшие события календаря, в котором есть только эти строки.</summary>
    protected static List<CalendarEvent> Events(string lines, DateTime now, string zone = Moscow) =>
        Read(Encoding.UTF8.GetBytes(Wrap(lines)), now, zone)!.Events(now);

    protected static List<CalendarEvent> Events(string lines) => Events(lines, Now);

    protected static string Wrap(string lines) => $"BEGIN:VCALENDAR\nVERSION:2.0\n{lines}\nEND:VCALENDAR\n".ReplaceLineEndings("\r\n");

    protected static string Event(string lines) => $"BEGIN:VEVENT\nUID:1@example.com\nSUMMARY:Встреча\n{lines}\nEND:VEVENT";

    /// <summary>«24.12 10:00-11:00» через запятую.</summary>
    protected static string Times(IEnumerable<CalendarEvent> events) =>
        string.Join(", ", events.Select(item => $"{item.Start:dd.MM HH:mm}-{item.End:HH:mm}"));
}
