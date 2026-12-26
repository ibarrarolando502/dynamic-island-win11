using Island.Core.Files;
using Island.Core.Holidays;
using Island.Core.Keys;
using Island.Core.Phrases;

namespace Island.Core.Tests;

/// <summary>Язык один на всю программу, поэтому эти тесты идут, когда остальные уже кончились.</summary>
[CollectionDefinition(nameof(TongueTests), DisableParallelization = true)]
public class InEnglish;

[Collection(nameof(TongueTests))]
public sealed class TongueTests : IDisposable
{
    public TongueTests() => IsEnglish = true;
    public void Dispose() => IsEnglish = EventPhrase.IsTwelveHour = EventPhrase.IsMonthFirst = false;

    static readonly DateTime s_now = new(2026, 12, 28, 9, 15, 0);

    [Theory]
    [InlineData("FREQ=DAILY", "Every day")]
    [InlineData("FREQ=DAILY;INTERVAL=2", "Every 2 days")]
    [InlineData("FREQ=DAILY;COUNT=5", "5 days in a row")]
    [InlineData("FREQ=WEEKLY", "Every week")]
    [InlineData("FREQ=WEEKLY;BYDAY=MO", "Every Monday")]
    [InlineData("FREQ=WEEKLY;BYDAY=MO,TU,WE,TH,FR", "On weekdays")]
    [InlineData("FREQ=WEEKLY;BYDAY=SA,SU", "On weekends")]
    [InlineData("FREQ=WEEKLY;BYDAY=MO,WE,FR", "On Mondays, Wednesdays and Fridays")]
    [InlineData("FREQ=WEEKLY;INTERVAL=2;BYDAY=FR", "Every 2 weeks on Fridays")]
    [InlineData("FREQ=MONTHLY;BYMONTHDAY=1,15", "Every month on the 1st and 15th")]
    [InlineData("FREQ=MONTHLY;BYMONTHDAY=12,22,23", "Every month on the 12th, 22nd and 23rd")]
    [InlineData("FREQ=MONTHLY;BYMONTHDAY=-1", "On the last day of every month")]
    [InlineData("FREQ=MONTHLY;BYDAY=1MO", "On the first Monday of every month")]
    [InlineData("FREQ=MONTHLY;BYDAY=-1FR", "On the last Friday of every month")]
    [InlineData("FREQ=YEARLY", "Every year")]
    [InlineData("FREQ=DAILY;UNTIL=20270110T235959", "Every day until January 10")]
    public void Says_how_often(string rule, string expected) => Assert.Equal(expected, EventText.Repeat(rule));

    [Fact]
    public void Says_when_it_reminds()
    {
        Assert.Equal("Reminder 10 minutes before and at the start", EventText.Reminder([10, 0], isAllDay: false, hasLength: true, "9:00"));
        Assert.Equal("Reminder 1 day before, 3 hours before and at that time", EventText.Reminder([1440, 180, 0], isAllDay: false, hasLength: false, "9:00"));
        Assert.Equal("Reminder in the morning, at 9:00", EventText.Reminder([-540], isAllDay: true, hasLength: true, "9:00"));
        Assert.Equal("No reminder", EventText.Reminder([], isAllDay: false, hasLength: true, "9:00"));
        Assert.Equal("In 1 hour 30 minutes", EventText.When(new("Dentist", "", s_now.AddMinutes(90), s_now.AddMinutes(150), false), s_now));
        Assert.Equal("Starting now", EventText.When(new("Dentist", "", s_now, s_now.AddHours(1), false), s_now));
    }

    [Theory]
    [InlineData(0, "Today")]
    [InlineData(1, "Tomorrow")]
    [InlineData(-1, "Yesterday")]
    [InlineData(5, "In 5 days")]
    [InlineData(-2, "2 days ago")]
    public void Says_how_far(int days, string expected) => Assert.Equal(expected, DayText.Distance(s_now.AddDays(days), s_now));

    [Fact]
    public void Phrase_without_words_gets_an_english_name() => Assert.Equal("Event", EventPhrase.Parse("10:30", s_now, null, time => time)?.Title);

    /// <summary>Где пишут 6:30 PM, просто 6:30 может быть и утром, и вечером, как и просто 6. А 1/5 — это пятое января.</summary>
    [Theory]
    [InlineData("call mom at 6:30", "2026-12-28 18:30")]
    [InlineData("call mom tomorrow 6:30", "2026-12-29 18:30")]
    [InlineData("call mom at 8:30", "2026-12-28 20:30")]
    [InlineData("dentist at 8:30 tomorrow", "2026-12-29 08:30")]
    [InlineData("wake up at 5:30", "2026-12-29 05:30")]
    [InlineData("breakfast at 7:30 tomorrow", "2026-12-29 07:30")]
    [InlineData("family dinner Friday 7:30", "2027-01-01 19:30")]
    [InlineData("party from 8:30 to 11 on Friday", "2027-01-01 20:30")]
    [InlineData("meeting 9:30-11 tomorrow", "2026-12-29 09:30")]
    [InlineData("06:30 workout tomorrow", "2026-12-29 06:30")]
    [InlineData("flight at 5am tomorrow", "2026-12-29 05:00")]
    [InlineData("appointment 3/14 at 2:15", "2027-03-14 14:15")]
    [InlineData("report due 1/5", "2027-01-05 00:00")]
    [InlineData("be at school by 7:45 tomorrow", "2026-12-29 07:45")]
    [InlineData("work 7:00-3:00 tomorrow", "2026-12-29 07:00")]
    [InlineData("tennis match on Saturday at 2:30", "2027-01-02 14:30")]
    [InlineData("train to Boston tomorrow at 4:30", "2026-12-29 16:30")]
    public void Follows_the_american_habits(string text, string expected)
    {
        EventPhrase.IsTwelveHour = EventPhrase.IsMonthFirst = true;
        Assert.Equal(expected, $"{EventPhrase.Parse(text, s_now, null, time => time)?.Start:yyyy-MM-dd HH:mm}");
    }

    [Fact]
    public void Everything_else_speaks_english_too()
    {
        Assert.Equal(("12.4 GB", "1.2 MB/s", "840 KB/s"), (UnitText.Gigabytes(13_314_398_618), UnitText.Speed(1_258_291), UnitText.Speed(860_160)));
        Assert.Equal(("1 file", "2 files", "21 files"), (Files(1), Files(2), Files(21)));
        Assert.Equal(["45", "1 h", "12 h"], new[] { 45, 60, 720 }.Select(TimerScale.NameOf));
        Assert.Equal("The player is better", Update.InTongue("Плеер стал лучше\nen: The player is better"));
        Assert.Equal("Плеер стал лучше", Update.InTongue("Плеер стал лучше")); // у прежних выпусков перевода нет
        Assert.Equal("Zipping", new FileJobReport(FileJobKind.Zip, 1).Start(isChoosing: false).Title);
        Assert.Equal("Headphones (USB Audio)", new SoundTraits("Speakers (USB Audio)", 1).NameAs(SoundDeviceKind.Headphones));
        Assert.Equal(["Ctrl", "Alt", "Space"], new KeyCombo(KeyModifiers.Control | KeyModifiers.Alt, 0x20).Labels);
        Assert.Equal("Ctrl+Alt+Space", new KeyCombo(KeyModifiers.Control | KeyModifiers.Alt, 0x20).ToString()); // а в реестре запись одна на все языки
        Assert.StartsWith("https://calendar.google.com/calendar/ical/en.italian", HolidayCountries.LinkFor("IT").AbsoluteUri);

        static string Files(int count) => DayText.Count(count, "файл", "файла", "файлов", "file", "files");
    }

    [Fact]
    public void No_word_is_left_in_russian()
    {
        foreach (var info in ActionInfo.All) Assert.DoesNotContain(info.Name, letter => letter is >= 'Ѐ' and <= 'ӿ');
        foreach (var group in Enum.GetValues<ActionGroup>()) Assert.DoesNotContain(ActionInfo.NameOf(group), letter => letter is >= 'Ѐ' and <= 'ӿ');
        foreach (var format in Enum.GetValues<FileFormat>()) Assert.DoesNotContain(FileFormats.NameOf(format), letter => letter is >= 'Ѐ' and <= 'ӿ');
        for (int key = 1; key < 0xFF; key++) foreach (string label in new KeyCombo(KeyModifiers.Alt, key).Labels) Assert.DoesNotContain(label, letter => letter is >= 'Ѐ' and <= 'ӿ');
    }

    /// <summary>По-английски «Summer Bank Holiday» так и называется, а пометки календаря в название не входят.</summary>
    [Theory]
    [InlineData("Summer Bank Holiday (regional holiday)", "Summer Bank Holiday")]
    [InlineData("Christmas Day (substitute)", "Christmas Day (observed)")]
    [InlineData("Day off for New Year's Day", "New Year's Day (observed)")]
    [InlineData("Eid al-Fitr (tentative)", "Eid al-Fitr")]
    public void Holidays_keep_their_names(string name, string expected)
    {
        byte[] file = System.Text.Encoding.UTF8.GetBytes($"BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nDTSTART;VALUE=DATE:20270101\r\nDTEND;VALUE=DATE:20270102\r\nSUMMARY:{name}\r\nEND:VEVENT\r\nEND:VCALENDAR\r\n");
        int at = 0;
        var book = HolidayBook.Parse(buffer => { int count = Math.Min(buffer.Length, file.Length - at); Array.Copy(file, at, buffer, 0, count); at += count; return count; }, "GB", s_now)!;
        Assert.Equal(expected, Assert.Single(book.Items).Name);
    }
}
