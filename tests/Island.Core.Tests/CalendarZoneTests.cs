namespace Island.Core.Tests;

public class CalendarZoneTests : CalendarTests
{
    static string Start(string value, string zone, DateTime now, string local) =>
        $"{Assert.Single(Events($"{zone}\n{Event($"DTSTART;TZID=America/New_York:{value}")}", now, local)).Start:dd.MM.yyyy HH:mm}";

    // Последние два — примеры раздела 3.3.5 RFC 5545: повторённый осенью час берётся первый, пропущенный весной считается по прежнему времени.
    [Theory]
    [InlineData("20261224T100000", "24.12.2026 15:00")]
    [InlineData("20070704T100000", "04.07.2007 14:00")]
    [InlineData("20071104T005959", "04.11.2007 04:59")]
    [InlineData("20071104T020000", "04.11.2007 07:00")]
    [InlineData("20070311T015959", "11.03.2007 06:59")]
    [InlineData("20070311T030000", "11.03.2007 07:00")]
    [InlineData("20050704T100000", "04.07.2005 14:00")] // прежние правила: лето с апреля
    [InlineData("20050320T100000", "20.03.2005 15:00")]
    [InlineData("20071104T013000", "04.11.2007 05:30")]
    [InlineData("20070311T023000", "11.03.2007 07:30")]
    public void Clock_changes_are_taken_from_the_file(string value, string utc)
    {
        var now = DateTime.ParseExact(value[..8], "yyyyMMdd", null).AddDays(-3);
        Assert.Equal(utc, Start(value, NewYorkZone, now, "UTC"));
        // Без описания пояса помогает Windows: там те же правила.
        Assert.Equal(utc, $"{Assert.Single(Events(Event($"DTSTART;TZID=Eastern Standard Time:{value}"), now, "UTC")).Start:dd.MM.yyyy HH:mm}");
    }

    [Fact]
    public void Weekly_event_keeps_the_time_of_its_own_city()
    {
        // Америка переводит часы на три недели раньше Европы.
        var now = new DateTime(2027, 3, 1);
        string weekly = Event("DTSTART;TZID=America/New_York:20260105T090000\nDTEND;TZID=America/New_York:20260105T093000\nRRULE:FREQ=WEEKLY;COUNT=66");
        Assert.Equal("01.03 15:00-15:30, 08.03 15:00-15:30, 15.03 14:00-14:30, 22.03 14:00-14:30, 29.03 15:00-15:30, 05.04 15:00-15:30",
            Times(Events($"{NewYorkZone}\n{weekly}", now, Berlin)));
    }

    [Fact]
    public void Night_shift_ends_at_the_same_time_when_the_clocks_change()
    {
        string shift = Event("DTSTART;TZID=W. Europe Standard Time:20270326T220000\nDTEND;TZID=W. Europe Standard Time:20270327T060000\nRRULE:FREQ=DAILY;COUNT=3");
        Assert.Equal("26.03 22:00-06:00, 27.03 22:00-06:00, 28.03 22:00-06:00", Times(Events(shift, new(2027, 3, 20), Berlin)));
    }

    [Fact]
    public void Last_meeting_is_kept_until_its_zone_is_known()
    {
        // Срок записан по всемирному времени: в Берлине это 20:00, а по часам события, которые при чтении ещё неизвестны, 22:00.
        string weekly = Event("DTSTART;TZID=Russian Standard Time:20261203T220000\nDTEND;TZID=Russian Standard Time:20261203T230000\nRRULE:FREQ=WEEKLY;UNTIL=20261224T190000Z");
        Assert.Equal("24.12 20:00-21:00", Times(Events(weekly, Now, Berlin)));
    }

    [Fact]
    public void Floating_time_is_local_everywhere()
    {
        foreach (string local in (string[])[Moscow, Berlin, NewYork])
            Assert.Equal("24.12 09:00-10:00", Times(Events(Event("DTSTART:20261224T090000\nDTEND:20261224T100000"), Now, local)));
    }

    [Theory]
    [InlineData("Europe/Nowhere")]
    [InlineData("/freeassociation.sourceforge.net/Europe/Berlin")]
    [InlineData("\"(UTC+03:00) Moscow, St. Petersburg\"")]
    public void Unknown_zone_is_local(string zone) =>
        Assert.Equal("24.12 09:00-10:00, 26.12 09:00-10:00", Times(Events(Event($"""
            DTSTART;TZID={zone}:20261224T090000
            DTEND;TZID={zone}:20261224T100000
            RRULE:FREQ=DAILY;UNTIL=20261226T060000Z
            EXDATE;TZID={zone}:20261225T090000
            """))));

    [Theory]
    [InlineData("TZID:(UTC-01:00) Там\\, где лето")] // запятые в имени экранированы, а в ссылке на него — нет
    [InlineData("tzid;X-A=1:(utc-01:00) там\\, где лето")]
    public void Zone_name_may_be_any_text(string name)
    {
        string zone = $"BEGIN:VTIMEZONE\n{name}\nBEGIN:STANDARD\nDTSTART;VALUE=DATE:20170101\nTZOFFSETFROM:-0100\nTZOFFSETTO:-0100\nEND:STANDARD\nEND:VTIMEZONE";
        string item = Event("DTSTART;TZID=\"(UTC-01:00) Там, где лето\":20261224T090000");
        Assert.Equal("24.12 13:00-13:00", Times(Events($"{zone}\n{item}")));
        Assert.Equal("24.12 13:00-13:00", Times(Events($"{item}\n{zone}"))); // пояс описан после события
    }

    [Theory]
    [InlineData("+0530", "24.12 06:30-06:30")]
    [InlineData("-0930", "24.12 21:30-21:30")]
    [InlineData("+053000", "24.12 06:30-06:30")]
    [InlineData("0100", "24.12 11:00-11:00")]
    [InlineData("+9900", "24.12 09:00-09:00")] // такого пояса нет, время считается местным
    [InlineData("завтра", "24.12 09:00-09:00")]
    [InlineData("", "24.12 09:00-09:00")]
    public void Reads_offsets(string offset, string expected)
    {
        string zone = $"BEGIN:VTIMEZONE\nTZID:Где-то\nBEGIN:STANDARD\nDTSTART:19700101T000000\nTZOFFSETFROM:{offset}\nTZOFFSETTO:{offset}\nEND:STANDARD\nEND:VTIMEZONE";
        Assert.Equal(expected, Times(Events($"{zone}\n{Event("DTSTART;TZID=Где-то:20261224T090000")}")));
    }
}
