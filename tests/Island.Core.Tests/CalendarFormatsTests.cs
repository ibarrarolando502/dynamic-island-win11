using System.Text;

namespace Island.Core.Tests;

/// <summary>
/// Файлы в том виде, в каком их отдают настоящие календари: строение, порядок свойств и описания поясов взяты из опубликованных
/// образцов, сами события вымышлены.
/// </summary>
public class CalendarFormatsTests : CalendarTests
{
    [Fact]
    public void Google()
    {
        var events = Events("""
            PRODID:-//Google Inc//Google Calendar 70.9054//EN
            CALSCALE:GREGORIAN
            METHOD:PUBLISH
            X-WR-CALNAME:Работа
            X-WR-TIMEZONE:Europe/Moscow
            BEGIN:VTIMEZONE
            TZID:Europe/Berlin
            X-LIC-LOCATION:Europe/Berlin
            BEGIN:DAYLIGHT
            TZOFFSETFROM:+0100
            TZOFFSETTO:+0200
            TZNAME:GMT+2
            DTSTART:19700329T020000
            RRULE:FREQ=YEARLY;BYMONTH=3;BYDAY=-1SU
            END:DAYLIGHT
            BEGIN:STANDARD
            TZOFFSETFROM:+0200
            TZOFFSETTO:+0100
            TZNAME:GMT+1
            DTSTART:19701025T030000
            RRULE:FREQ=YEARLY;BYMONTH=10;BYDAY=-1SU
            END:STANDARD
            END:VTIMEZONE
            BEGIN:VEVENT
            DTSTART:20261223T070000Z
            DTEND:20261223T073000Z
            DTSTAMP:20261221T175945Z
            UID:79fs7pkqvht9m5igs0vjv1sfra@google.com
            CREATED:20261204T175920Z
            DESCRIPTION:<b>Повестка</b>\nhttps://meet.google.com/abc-defg-hij
            LAST-MODIFIED:20261204T175928Z
            LOCATION:Переговорная\, 5 этаж
            SEQUENCE:0
            STATUS:CONFIRMED
            SUMMARY:Планёрка
            TRANSP:OPAQUE
            BEGIN:VALARM
            ACTION:EMAIL
            ATTENDEE:mailto:someone@example.com
            TRIGGER:-P0DT0H10M0S
            DESCRIPTION:This is an event reminder
            SUMMARY:Alarm notification
            END:VALARM
            END:VEVENT
            BEGIN:VEVENT
            DTSTART;VALUE=DATE:20261231
            DTEND;VALUE=DATE:20270101
            DTSTAMP:20261221T175945Z
            UID:20261231_mrepbd2l70c1jdcr25u9mc1oh8@google.com
            CLASS:PUBLIC
            STATUS:CONFIRMED
            SUMMARY:Новогодние каникулы
            TRANSP:TRANSPARENT
            END:VEVENT
            BEGIN:VEVENT
            DTSTART;TZID=Europe/Berlin:20250106T100000
            DTEND;TZID=Europe/Berlin:20250106T110000
            RRULE:FREQ=WEEKLY;UNTIL=20270106;BYDAY=MO,WE
            EXDATE;TZID=Europe/Berlin:20261230T100000
            EXDATE;TZID=Europe/Berlin:20250108T100000
            DTSTAMP:20261221T175945Z
            UID:0k8h9s7d6f5g4h3j2k1l@google.com
            STATUS:CONFIRMED
            SUMMARY:Созвон с Берлином
            END:VEVENT
            BEGIN:VEVENT
            DTSTART;TZID=Europe/Berlin:20261229T120000
            DTEND;TZID=Europe/Berlin:20261229T123000
            DTSTAMP:20261221T175945Z
            UID:0k8h9s7d6f5g4h3j2k1l@google.com
            RECURRENCE-ID;TZID=Europe/Berlin:20261228T100000
            STATUS:CONFIRMED
            SUMMARY:Созвон с Берлином (перенос)
            END:VEVENT
            """);

        Assert.Equal(
        [
            new("Созвон с Берлином", "", new(2026, 12, 21, 12, 0, 0), new(2026, 12, 21, 13, 0, 0), false),
            new("Планёрка", "Переговорная, 5 этаж", new(2026, 12, 23, 10, 0, 0), new(2026, 12, 23, 10, 30, 0), false),
            new("Созвон с Берлином", "", new(2026, 12, 23, 12, 0, 0), new(2026, 12, 23, 13, 0, 0), false),
            new("Созвон с Берлином (перенос)", "", new(2026, 12, 29, 14, 0, 0), new(2026, 12, 29, 14, 30, 0), false),
            new("Новогодние каникулы", "", new(2026, 12, 31), new(2027, 1, 1), true),
            new("Созвон с Берлином", "", new(2027, 1, 4, 12, 0, 0), new(2027, 1, 4, 13, 0, 0), false),
            new("Созвон с Берлином", "", new(2027, 1, 6, 12, 0, 0), new(2027, 1, 6, 13, 0, 0), false),
        ], events);
    }

    [Fact]
    public void Outlook()
    {
        // Пояса названы как в Windows, правила перевода часов начинаются в 1601 году, RRULE стоит раньше DTSTART.
        var events = Events("""
            METHOD:PUBLISH
            PRODID:Microsoft Exchange Server 2010
            X-WR-CALNAME:Calendar
            BEGIN:VTIMEZONE
            TZID:GMT Standard Time
            BEGIN:STANDARD
            DTSTART:16010101T020000
            TZOFFSETFROM:+0100
            TZOFFSETTO:+0000
            RRULE:FREQ=YEARLY;INTERVAL=1;BYDAY=-1SU;BYMONTH=10
            END:STANDARD
            BEGIN:DAYLIGHT
            DTSTART:16010101T010000
            TZOFFSETFROM:+0000
            TZOFFSETTO:+0100
            RRULE:FREQ=YEARLY;INTERVAL=1;BYDAY=-1SU;BYMONTH=3
            END:DAYLIGHT
            END:VTIMEZONE
            BEGIN:VTIMEZONE
            TZID:Russian Standard Time
            BEGIN:STANDARD
            DTSTART:16010101T000000
            TZOFFSETFROM:+0300
            TZOFFSETTO:+0300
            END:STANDARD
            BEGIN:DAYLIGHT
            DTSTART:16010101T000000
            TZOFFSETFROM:+0300
            TZOFFSETTO:+0300
            END:DAYLIGHT
            END:VTIMEZONE
            BEGIN:VEVENT
            RRULE:FREQ=WEEKLY;UNTIL=20270105T174500Z;INTERVAL=1;BYDAY=TU;WKST=MO
            EXDATE;TZID=GMT Standard Time:20261229T174500,20250930T174500
            UID:040000008200E00074C5B7101A82E008000000004ECDB12BC10FDC01000000000000000
             010000000012DADF723AF8140B35A2E374506E8D9
            SUMMARY:Тренировка
            DTSTART;TZID=GMT Standard Time:20250826T174500
            DTEND;TZID=GMT Standard Time:20250826T183000
            CLASS:PUBLIC
            PRIORITY:5
            DTSTAMP:20261006T181942Z
            TRANSP:OPAQUE
            STATUS:CONFIRMED
            SEQUENCE:0
            LOCATION:
            X-MICROSOFT-CDO-ALLDAYEVENT:FALSE
            X-MICROSOFT-CDO-INSTTYPE:1
            END:VEVENT
            BEGIN:VEVENT
            UID:040000008200E00074C5B7101A82E008000000004ECDB12BC10FDC01000000000000000
             010000000012DADF723AF8140B35A2E374506E8D9
            RECURRENCE-ID;TZID=GMT Standard Time:20270105T174500
            SUMMARY:Тренировка\, последняя
            DTSTART;TZID=Russian Standard Time:20270106T200000
            DTEND;TZID=Russian Standard Time:20270106T210000
            STATUS:CONFIRMED
            X-MICROSOFT-CDO-INSTTYPE:3
            END:VEVENT
            BEGIN:VEVENT
            UID:040000008200E00074C5B7101A82E00800000000AAAA
            SUMMARY:Отпуск
            DTSTART;VALUE=DATE:20261228
            DTEND;VALUE=DATE:20270111
            STATUS:CONFIRMED
            X-MICROSOFT-CDO-ALLDAYEVENT:TRUE
            END:VEVENT
            """);

        Assert.Equal(
        [
            new("Тренировка", "", new(2026, 12, 22, 20, 45, 0), new(2026, 12, 22, 21, 30, 0), false),
            new("Отпуск", "", new(2026, 12, 28), new(2027, 1, 11), true),
            new("Тренировка, последняя", "", new(2027, 1, 6, 20, 0, 0), new(2027, 1, 6, 21, 0, 0), false),
        ], events);
    }

    [Fact]
    public void Older_Exchange()
    {
        var events = Events("""
            METHOD:REQUEST
            PRODID:Microsoft CDO for Microsoft Exchange
            BEGIN:VTIMEZONE
            TZID:GMT +0100 (Standard) / GMT +0200 (Daylight)
            BEGIN:STANDARD
            DTSTART:16010101T030000
            TZOFFSETFROM:+0200
            TZOFFSETTO:+0100
            RRULE:FREQ=YEARLY;WKST=MO;INTERVAL=1;BYMONTH=10;BYDAY=-1SU
            END:STANDARD
            BEGIN:DAYLIGHT
            DTSTART:16010101T020000
            TZOFFSETFROM:+0100
            TZOFFSETTO:+0200
            RRULE:FREQ=YEARLY;WKST=MO;INTERVAL=1;BYMONTH=3;BYDAY=-1SU
            END:DAYLIGHT
            END:VTIMEZONE
            BEGIN:VEVENT
            DTSTAMP:20150703T071009Z
            DTSTART;TZID="GMT +0100 (Standard) / GMT +0200 (Daylight)":20260703T100000
            SUMMARY:Daily Standup
            DTEND;TZID="GMT +0100 (Standard) / GMT +0200 (Daylight)":20260703T103000
            RRULE:FREQ=DAILY;UNTIL=20261228T090000Z;INTERVAL=1;BYDAY=MO, TU, WE, TH, FR
             ;WKST=SU
            END:VEVENT
            """);
        Assert.Equal("21.12 12:00-12:30, 22.12 12:00-12:30, 23.12 12:00-12:30, 24.12 12:00-12:30, 25.12 12:00-12:30, 28.12 12:00-12:30", Times(events));
    }

    [Fact]
    public void Yandex()
    {
        // Пояс из набора ical4j. Нынешнее время Москвы задано в нём одной датой, 26 октября 2014 года, спрятанной в разделе 1919 года,
        // а последним идёт отменённое ею время 2011 года.
        var events = Events("""
            PRODID:-//Yandex LLC//Yandex Calendar//EN
            CALSCALE:GREGORIAN
            METHOD:PUBLISH
            BEGIN:VTIMEZONE
            TZID:Europe/Moscow
            TZURL:http://tzurl.org/zoneinfo/Europe/Moscow
            X-LIC-LOCATION:Europe/Moscow
            BEGIN:STANDARD
            TZOFFSETFROM:+023017
            TZOFFSETTO:+023119
            TZNAME:MMT
            DTSTART:19160703T000000
            RDATE:19160703T000000
            END:STANDARD
            BEGIN:STANDARD
            TZOFFSETFROM:+0400
            TZOFFSETTO:+0300
            TZNAME:MSK
            DTSTART:19190816T000000
            RDATE:19190816T000000
            RDATE:19211001T000000
            RDATE:20141026T020000
            END:STANDARD
            BEGIN:DAYLIGHT
            TZOFFSETFROM:+0300
            TZOFFSETTO:+0400
            TZNAME:MSD
            DTSTART:19810401T000000
            RRULE:FREQ=YEARLY;UNTIL=19840331T210000Z
            END:DAYLIGHT
            BEGIN:DAYLIGHT
            TZOFFSETFROM:+0300
            TZOFFSETTO:+0400
            TZNAME:MSD
            DTSTART:19920329T020000
            RRULE:FREQ=YEARLY;UNTIL=20100327T230000Z;BYMONTH=3;BYDAY=-1SU
            END:DAYLIGHT
            BEGIN:STANDARD
            TZOFFSETFROM:+0400
            TZOFFSETTO:+0300
            TZNAME:MSK
            DTSTART:19961027T030000
            RRULE:FREQ=YEARLY;UNTIL=20101030T230000Z;BYMONTH=10;BYDAY=-1SU
            END:STANDARD
            BEGIN:STANDARD
            TZOFFSETFROM:+0300
            TZOFFSETTO:+0400
            TZNAME:MSK
            DTSTART:20110327T020000
            RDATE:20110327T020000
            END:STANDARD
            END:VTIMEZONE
            BEGIN:VEVENT
            DTSTART;TZID=Europe/Moscow:20100106T100000
            DTEND;TZID=Europe/Moscow:20100106T110000
            SUMMARY:Приём
            UID:abcdefghijklmnop@yandex.ru
            SEQUENCE:0
            DTSTAMP:20261221T080000Z
            RRULE:FREQ=WEEKLY;INTERVAL=1;BYDAY=WE;UNTIL=20270105T205959Z
            LOCATION:
            STATUS:CONFIRMED
            END:VEVENT
            """, Now, Berlin);
        Assert.Equal("23.12 08:00-09:00, 30.12 08:00-09:00", Times(events));
    }

    [Fact]
    public void Apple()
    {
        // Окончание записано раньше начала, правило — раньше даты, а пояс здесь ещё и после событий: порядок разделов стандарт не задаёт.
        var events = Events("""
            METHOD:PUBLISH
            X-WR-CALNAME:Дом
            PRODID:-//Apple Inc.//Mac OS X 10.15.4//EN
            X-APPLE-CALENDAR-COLOR:#F64F00
            X-WR-TIMEZONE:Europe/Berlin
            CALSCALE:GREGORIAN
            BEGIN:VEVENT
            CREATED:20190801T112629Z
            UID:DD5E3484-E37A-4A5B-AA5D-31B8394DBF7B
            RRULE:FREQ=MONTHLY;INTERVAL=1;BYDAY=MO,TU,WE,TH,FR;BYSETPOS=-1
            DTEND;TZID=America/Argentina/Buenos_Aires:20190731T110000
            TRANSP:OPAQUE
            X-APPLE-TRAVEL-ADVISORY-BEHAVIOR:AUTOMATIC
            SUMMARY:Отчёт
            DTSTART;TZID=America/Argentina/Buenos_Aires:20190731T100000
            DTSTAMP:20190801T113222Z
            LOCATION:Roadstar 16\n12764 Happyville\nDenmark
            SEQUENCE:0
            X-APPLE-STRUCTURED-LOCATION;VALUE=URI;X-ADDRESS="Röadstar 16\n12764 Happyvi
             lle\nDenmark";X-APPLE-RADIUS=49.91;X-TITLE="Дом: 1; кв. 2":geo:52.382762,7.528319
            BEGIN:VALARM
            X-WR-ALARMUID:5F0E6A1C
            UID:5F0E6A1C
            TRIGGER;VALUE=DATE-TIME:19760401T005545Z
            ACTION:NONE
            END:VALARM
            END:VEVENT
            BEGIN:VTIMEZONE
            TZID:America/Argentina/Buenos_Aires
            BEGIN:DAYLIGHT
            TZOFFSETFROM:-0300
            DTSTART:20071230T000000
            TZNAME:GMT-3
            TZOFFSETTO:-0200
            RDATE:20071230T000000
            RDATE:20081019T000000
            END:DAYLIGHT
            BEGIN:STANDARD
            TZOFFSETFROM:-0200
            RRULE:FREQ=YEARLY;UNTIL=20090315T020000Z;BYMONTH=3;BYDAY=3SU
            DTSTART:20080316T000000
            TZNAME:GMT-3
            TZOFFSETTO:-0300
            END:STANDARD
            END:VTIMEZONE
            """);
        Assert.Equal(
        [
            new("Отчёт", "Roadstar 16, 12764 Happyville, Denmark", new(2026, 12, 31, 16, 0, 0), new(2026, 12, 31, 17, 0, 0), false),
            new("Отчёт", "Roadstar 16, 12764 Happyville, Denmark", new(2027, 1, 29, 16, 0, 0), new(2027, 1, 29, 17, 0, 0), false),
        ], events);
    }

    [Fact]
    public void Apple_holidays()
    {
        var events = Events("""
            PRODID:icalendar-ruby
            CALSCALE:GREGORIAN
            X-WR-CALNAME:Праздники России
            X-APPLE-LANGUAGE:ru
            X-APPLE-REGION:RU
            BEGIN:VEVENT
            DTSTAMP;VALUE=DATE:19760401
            UID:e4928aff-334b-3d33-9ff8-cbe74b0ea009
            DTSTART;VALUE=DATE:20240101
            CLASS:PUBLIC
            SUMMARY;LANGUAGE=ru:Новый год
            TRANSP:TRANSPARENT
            RRULE:FREQ=YEARLY;COUNT=6
            CATEGORIES:каникулы
            X-APPLE-UNIVERSAL-ID:42902458-1dd4-5105-04d0-2dccc0194c5f
            END:VEVENT
            """);
        Assert.Equal([new("Новый год", "", new(2027, 1, 1), new(2027, 1, 2), true)], events);
    }

    [Fact]
    public void Ten_years_of_history_leave_only_what_is_ahead()
    {
        var text = new StringBuilder();
        for (var day = new DateTime(2017, 1, 1); day < new DateTime(2027, 3, 1); day = day.AddDays(1))
        {
            text.AppendLine(Event($"DTSTART:{day:yyyyMMdd}T070000Z\nDTEND:{day:yyyyMMdd}T080000Z\nDESCRIPTION:{new string('о', 5000)}"));
        }
        var file = Read(Encoding.UTF8.GetBytes(Wrap(text.ToString())), Now)!;
        Assert.Equal(new DateTime(2026, 12, 22, 10, 0, 0), file.Events(Now)[0].Start);
        Assert.Equal(new DateTime(2027, 2, 20, 10, 0, 0), file.Events(Now)[^1].Start);
        Assert.Equal(61, file.Events(Now).Count);
    }
}
