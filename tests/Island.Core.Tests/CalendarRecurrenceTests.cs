using System.Globalization;

namespace Island.Core.Tests;

public class CalendarRecurrenceTests : CalendarTests
{
    // Примеры раздела 3.8.5.3 RFC 5545. Даты записаны так же, как там; вертикальная черта начинает новый год, многоточие значит «и так далее».
    [Theory]
    [InlineData("19970902T090000", "FREQ=DAILY;COUNT=10", "1997 September 2-11")]
    [InlineData("19970902T090000", "FREQ=DAILY;UNTIL=19971224T000000Z", "1997 September 2-30; October 1-31; November 1-30; December 1-23")]
    [InlineData("19970902T090000", "FREQ=DAILY;INTERVAL=2",
        "1997 September 2,4,6,8,10,12,14,16,18,20,22,24,26,28,30; October 2,4,6,8,10,12,14,16,18,20,22,24,26,28,30; November 1,3,5,7,9,11,13,15,17,19,21,23,25,27,29; December 1,3 ...")]
    [InlineData("19970902T090000", "FREQ=DAILY;INTERVAL=10;COUNT=5", "1997 September 2,12,22; October 2,12")]
    [InlineData("19980101T090000", "FREQ=YEARLY;UNTIL=20000131T140000Z;BYMONTH=1;BYDAY=SU,MO,TU,WE,TH,FR,SA", "1998 January 1-31 | 1999 January 1-31 | 2000 January 1-31")]
    [InlineData("19980101T090000", "FREQ=DAILY;UNTIL=20000131T140000Z;BYMONTH=1", "1998 January 1-31 | 1999 January 1-31 | 2000 January 1-31")]
    [InlineData("19970902T090000", "FREQ=WEEKLY;COUNT=10", "1997 September 2,9,16,23,30; October 7,14,21,28; November 4")]
    [InlineData("19970902T090000", "FREQ=WEEKLY;UNTIL=19971224T000000Z", "1997 September 2,9,16,23,30; October 7,14,21,28; November 4,11,18,25; December 2,9,16,23")]
    [InlineData("19970902T090000", "FREQ=WEEKLY;INTERVAL=2;WKST=SU", "1997 September 2,16,30; October 14,28; November 11,25; December 9,23 | 1998 January 6,20; February 3,17 ...")]
    [InlineData("19970902T090000", "FREQ=WEEKLY;UNTIL=19971007T000000Z;WKST=SU;BYDAY=TU,TH", "1997 September 2,4,9,11,16,18,23,25,30; October 2")]
    [InlineData("19970902T090000", "FREQ=WEEKLY;COUNT=10;WKST=SU;BYDAY=TU,TH", "1997 September 2,4,9,11,16,18,23,25,30; October 2")]
    [InlineData("19970901T090000", "FREQ=WEEKLY;INTERVAL=2;UNTIL=19971224T000000Z;WKST=SU;BYDAY=MO,WE,FR",
        "1997 September 1,3,5,15,17,19,29; October 1,3,13,15,17,27,29,31; November 10,12,14,24,26,28; December 8,10,12,22")]
    [InlineData("19970902T090000", "FREQ=WEEKLY;INTERVAL=2;COUNT=8;WKST=SU;BYDAY=TU,TH", "1997 September 2,4,16,18,30; October 2,14,16")]
    [InlineData("19970905T090000", "FREQ=MONTHLY;COUNT=10;BYDAY=1FR", "1997 September 5; October 3; November 7; December 5 | 1998 January 2; February 6; March 6; April 3; May 1; June 5")]
    [InlineData("19970905T090000", "FREQ=MONTHLY;UNTIL=19971224T000000Z;BYDAY=1FR", "1997 September 5; October 3; November 7; December 5")]
    [InlineData("19970907T090000", "FREQ=MONTHLY;INTERVAL=2;COUNT=10;BYDAY=1SU,-1SU", "1997 September 7,28; November 2,30 | 1998 January 4,25; March 1,29; May 3,31")]
    [InlineData("19970922T090000", "FREQ=MONTHLY;COUNT=6;BYDAY=-2MO", "1997 September 22; October 20; November 17; December 22 | 1998 January 19; February 16")]
    [InlineData("19970928T090000", "FREQ=MONTHLY;BYMONTHDAY=-3", "1997 September 28; October 29; November 28; December 29 | 1998 January 29; February 26 ...")]
    [InlineData("19970902T090000", "FREQ=MONTHLY;COUNT=10;BYMONTHDAY=2,15", "1997 September 2,15; October 2,15; November 2,15; December 2,15 | 1998 January 2,15")]
    [InlineData("19970930T090000", "FREQ=MONTHLY;COUNT=10;BYMONTHDAY=1,-1", "1997 September 30; October 1,31; November 1,30; December 1,31 | 1998 January 1,31; February 1")]
    [InlineData("19970910T090000", "FREQ=MONTHLY;INTERVAL=18;COUNT=10;BYMONTHDAY=10,11,12,13,14,15", "1997 September 10-15 | 1999 March 10-13")]
    [InlineData("19970902T090000", "FREQ=MONTHLY;INTERVAL=2;BYDAY=TU", "1997 September 2,9,16,23,30; November 4,11,18,25 | 1998 January 6,13,20,27; March 3,10,17,24,31 ...")]
    [InlineData("19970610T090000", "FREQ=YEARLY;COUNT=10;BYMONTH=6,7", "1997 June 10; July 10 | 1998 June 10; July 10 | 1999 June 10; July 10 | 2000 June 10; July 10 | 2001 June 10; July 10")]
    [InlineData("19970310T090000", "FREQ=YEARLY;INTERVAL=2;COUNT=10;BYMONTH=1,2,3",
        "1997 March 10 | 1999 January 10; February 10; March 10 | 2001 January 10; February 10; March 10 | 2003 January 10; February 10; March 10")]
    [InlineData("19970519T090000", "FREQ=YEARLY;BYDAY=20MO", "1997 May 19 | 1998 May 18 | 1999 May 17 ...")]
    [InlineData("19970313T090000", "FREQ=YEARLY;BYMONTH=3;BYDAY=TH", "1997 March 13,20,27 | 1998 March 5,12,19,26 | 1999 March 4,11,18,25 ...")]
    [InlineData("19970605T090000", "FREQ=YEARLY;BYDAY=TH;BYMONTH=6,7,8",
        "1997 June 5,12,19,26; July 3,10,17,24,31; August 7,14,21,28 | 1998 June 4,11,18,25; July 2,9,16,23,30; August 6,13,20,27 | 1999 June 3,10,17,24; July 1,8,15,22,29; August 5,12,19,26 ...")]
    [InlineData("19970902T090000", "FREQ=MONTHLY;BYDAY=FR;BYMONTHDAY=13\nEXDATE;TZID=America/New_York:19970902T090000", "1998 February 13; March 13; November 13 | 1999 August 13 | 2000 October 13 ...")]
    [InlineData("19970913T090000", "FREQ=MONTHLY;BYDAY=SA;BYMONTHDAY=7,8,9,10,11,12,13",
        "1997 September 13; October 11; November 8; December 13 | 1998 January 10; February 7; March 7; April 11; May 9; June 13 ...")]
    [InlineData("19961105T090000", "FREQ=YEARLY;INTERVAL=4;BYMONTH=11;BYDAY=TU;BYMONTHDAY=2,3,4,5,6,7,8", "1996 November 5 | 2000 November 7 | 2004 November 2 ...")]
    [InlineData("19970904T090000", "FREQ=MONTHLY;COUNT=3;BYDAY=TU,WE,TH;BYSETPOS=3", "1997 September 4; October 7; November 6")]
    [InlineData("19970929T090000", "FREQ=MONTHLY;BYDAY=MO,TU,WE,TH,FR;BYSETPOS=-2", "1997 September 29; October 30; November 27; December 30 | 1998 January 29; February 26; March 30 ...")]
    [InlineData("19970805T090000", "FREQ=WEEKLY;INTERVAL=2;COUNT=4;BYDAY=TU,SU;WKST=MO", "1997 August 5,10,19,24")]
    [InlineData("19970805T090000", "FREQ=WEEKLY;INTERVAL=2;COUNT=4;BYDAY=TU,SU;WKST=SU", "1997 August 5,17,19,31")]
    [InlineData("20070115T090000", "FREQ=MONTHLY;BYMONTHDAY=15,30;COUNT=5", "2007 January 15,30; February 15; March 15,30")]
    public void Matches_the_examples_of_the_standard(string start, string rule, string expected) =>
        Check($"DTSTART;TZID=America/New_York:{start}\nRRULE:{rule}", NewYorkZone, NewYork, new TimeOnly(9, 0), expected);

    // Правила, которые на самом деле пишут календари, и случаи, о которых в стандарте примеров нет.
    [Theory]
    [InlineData("20260131T090000", "FREQ=MONTHLY", "2026 January 31; March 31; May 31; July 31; August 31; October 31; December 31 | 2027 January 31 ...")]
    [InlineData("20240229T090000", "FREQ=YEARLY", "2024 February 29 | 2028 February 29 ...")]
    [InlineData("20260101T090000", "FREQ=YEARLY;INTERVAL=1;BYMONTH=1", "2026 January 1 | 2027 January 1 | 2028 January 1 ...")]
    [InlineData("20260105T090000", "FREQ=WEEKLY;BYDAY=MO, TU, WE, TH, FR;WKST=SU;INTERVAL=1", "2026 January 5-9,12-16,19-23,26-30; February 2 ...")]
    [InlineData("20260105T090000", "freq=weekly;count=3;byday=mo", "2026 January 5,12,19")]
    [InlineData("20260116T090000", "FREQ=MONTHLY;BYDAY=+3FR", "2026 January 16; February 20; March 20; April 17 ...")]
    [InlineData("20260116T090000", "FREQ=MONTHLY;BYDAY=FR;BYSETPOS=3", "2026 January 16; February 20; March 20; April 17 ...")]
    [InlineData("20260131T090000", "FREQ=MONTHLY;BYMONTHDAY=28,29,30,31;BYSETPOS=-1", "2026 January 31; February 28; March 31; April 30 ...")]
    [InlineData("20260109T090000", "FREQ=WEEKLY;BYDAY=MO,WE,FR;BYSETPOS=1,-1", "2026 January 9,12,16,19,23 ...")]
    [InlineData("20260113T090000", "FREQ=YEARLY;BYMONTHDAY=13", "2026 January 13 | 2027 January 13 | 2028 January 13 ...")]
    [InlineData("20260106T090000", "FREQ=WEEKLY;BYDAY=2TU", "2026 January 6,13,20,27; February 3 ...")] // номер у еженедельного правила ничего не значит
    [InlineData("20260101T090000", "FREQ=YEARLY;BYDAY=-1FR", "2026 January 1; December 25 | 2027 December 31 | 2028 December 29 ...")]
    [InlineData("20260102T090000", "FREQ=DAILY;BYDAY=SA,SU", "2026 January 2,3,4,10,11,17 ...")] // начало не подходит под правило, но событие в этот день всё равно есть
    [InlineData("20260102T090000", "FREQ=DAILY;BYDAY=SA,SU;COUNT=3", "2026 January 2,3,4")]
    [InlineData("20260102T090000", "FREQ=DAILY;COUNT=1", "2026 January 2")]
    [InlineData("20260102T090000", "FREQ=DAILY;UNTIL=20260104", "2026 January 2-4")] // Google пишет и так; последний день входит
    [InlineData("20260102T090000", "FREQ=DAILY;UNTIL=20260104T140000Z", "2026 January 2-4")]
    [InlineData("20260102T090000", "FREQ=DAILY;UNTIL=20260104T135959Z", "2026 January 2-3")]
    [InlineData("20260102T090000", "FREQ=DAILY;UNTIL=20260104T090000", "2026 January 2-4")]
    [InlineData("20260102T090000", "RSCALE=GREGORIAN;FREQ=DAILY;COUNT=2;SKIP=OMIT;X-NEW=1;", "2026 January 2,3")]
    public void Understands_real_rules(string start, string rule, string expected) =>
        Check($"DTSTART;TZID=America/New_York:{start}\nRRULE:{rule}", NewYorkZone, NewYork, new TimeOnly(9, 0), expected);

    [Theory]
    [InlineData("FREQ=SECONDLY")]
    [InlineData("FREQ=MINUTELY;INTERVAL=20;BYHOUR=9,10,11,12,13,14,15,16")]
    [InlineData("FREQ=HOURLY;COUNT=1000000")]
    [InlineData("FREQ=YEARLY;BYWEEKNO=20;BYDAY=MO")]
    [InlineData("FREQ=YEARLY;BYYEARDAY=1,100,200")]
    [InlineData("FREQ=DAILY;BYHOUR=9,10;BYMINUTE=0,20,40")]
    [InlineData("RSCALE=CHINESE;FREQ=YEARLY")]
    [InlineData("FREQ=FORTNIGHTLY")]
    [InlineData("FREQ=")]
    [InlineData("INTERVAL=2")]
    [InlineData("FREQ=DAILY;INTERVAL=0")]
    [InlineData("FREQ=DAILY;INTERVAL=-1")]
    [InlineData("FREQ=DAILY;INTERVAL=99999999999")]
    [InlineData("FREQ=DAILY;COUNT=0")]
    [InlineData("FREQ=DAILY;UNTIL=tomorrow")]
    [InlineData("FREQ=WEEKLY;BYDAY=XX")]
    [InlineData("FREQ=WEEKLY;BYDAY=")]
    [InlineData("FREQ=WEEKLY;BYDAY=M")]
    [InlineData("FREQ=MONTHLY;BYDAY=99MO")]
    [InlineData("FREQ=MONTHLY;BYMONTHDAY=0")]
    [InlineData("FREQ=MONTHLY;BYMONTHDAY=32")]
    [InlineData("FREQ=YEARLY;BYMONTH=13")]
    [InlineData("FREQ=YEARLY;BYMONTH=5L")]
    [InlineData("FREQ=DAILY;WKST=1")]
    [InlineData("")]
    [InlineData(";;;=;=")]
    public void Unknown_rule_still_shows_the_first_occurrence(string rule) =>
        Assert.Equal("24.12 10:00-11:00", Times(Events(Event($"DTSTART:20261224T100000\nDTEND:20261224T110000\nRRULE:{rule}"))));

    [Fact]
    public void Birthdays_without_a_year_come_every_year() // Apple пишет для них 1604 год
    {
        var birthday = Assert.Single(Events(Event("DTSTART;VALUE=DATE:16041231\nRRULE:FREQ=YEARLY")));
        Assert.Equal(new CalendarEvent("Встреча", "", new(2026, 12, 31), new(2027, 1, 1), true), birthday);
    }

    /// <summary>Сверяет список на каждый момент: события не должны зависеть от того, когда на календарь смотрят.</summary>
    static void Check(string lines, string timeZone, string local, TimeOnly time, string expected)
    {
        bool isEndless = expected.EndsWith("...");
        var dates = Dates(expected.TrimEnd('.')).Select(date => date.Add(time.ToTimeSpan())).ToList();
        // После последней перечисленной даты бесконечного правила сверять уже не с чем.
        for (var now = dates[0].AddDays(-65); now < dates[^1].AddDays(isEndless ? -70 : 70); now = now.AddDays(17.3))
        {
            var actual = Events($"{timeZone}\n{Event(lines + "\nDURATION:PT1H")}", now, local).Select(item => item.Start);
            Assert.Equal(dates.Where(date => date.AddHours(1) > now && date < now.Date.AddMonths(2)), actual);
        }
        var last = isEndless ? dates[^1] : dates[^1].AddYears(1);
        var fromLast = Events($"{timeZone}\n{Event(lines)}", dates[^1], local).Select(item => item.Start).TakeWhile(start => start <= last);
        Assert.Equal([dates[^1]], fromLast);
    }

    /// <summary>«1997 September 2,9-11; October 3 | 1998 January 2».</summary>
    static IEnumerable<DateTime> Dates(string text) =>
        from year in text.Split('|', StringSplitOptions.TrimEntries)
        from month in year[5..].Split(';', StringSplitOptions.TrimEntries)
        let first = DateTime.ParseExact($"{year[..4]} {month.Split(' ')[0]}", "yyyy MMMM", CultureInfo.InvariantCulture)
        from days in month.Split(' ')[1].Split(',')
        let range = days.Split('-').Select(int.Parse).ToArray()
        from day in Enumerable.Range(range[0], range[^1] - range[0] + 1)
        select first.AddDays(day - 1);
}
