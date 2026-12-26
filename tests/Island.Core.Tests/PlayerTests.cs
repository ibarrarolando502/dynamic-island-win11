namespace Island.Core.Tests;

public class SoundDeviceTests
{
    /// <summary>Первые четыре имени — с настоящего компьютера: три из них Windows зовёт одинаково.</summary>
    [Theory]
    [InlineData("Динамики (Steam Streaming Speakers)", "Динамики", "Steam Streaming Speakers")]
    [InlineData("Динамики (Realtek(R) Audio)", "Динамики", "Realtek(R) Audio")]
    [InlineData("Realtek Digital Output (Realtek(R) Audio)", "Realtek Digital Output", "Realtek(R) Audio")]
    [InlineData("Динамики (Steam Streaming Microphone)", "Динамики", "Steam Streaming Microphone")]
    [InlineData("Наушники (WH-1000XM5)", "Наушники", "WH-1000XM5")]
    [InlineData("LG ULTRAGEAR (2) (NVIDIA High Definition Audio)", "LG ULTRAGEAR (2)", "NVIDIA High Definition Audio")]
    [InlineData("Колонки", "Колонки", "")]
    [InlineData("(Realtek)", "(Realtek)", "")] // без имени остались бы одни скобки
    [InlineData("Колонки)", "Колонки)", "")]
    [InlineData("", "", "")]
    public void Tells_what_it_is_from_whose_it_is(string name, string what, string whose) => Assert.Equal((what, whose), new SoundDevice("1", name, SoundDeviceKind.Speakers).Parts);
}

public class TrackLoopTests
{
    static readonly TimeSpan s_track = TimeSpan.FromSeconds(200);
    readonly TrackLoop _loop = new();

    double JumpAt(double position, double time, double rate = 1, double duration = 200) => _loop.JumpAt(TimeSpan.FromSeconds(duration), TimeSpan.FromSeconds(position), time, rate);

    [Fact]
    public void Turns_back_just_before_the_end()
    {
        Assert.Equal(double.PositiveInfinity, JumpAt(50, 1000)); // повтор не включали
        _loop.Start(s_track);
        Assert.Equal(1000 + 150 - TrackLoop.Lead, JumpAt(50, 1000), 6);
        Assert.Equal(1000 + 75 - TrackLoop.Lead / 2, JumpAt(50, 1000, rate: 2), 6); // слушают вдвое быстрее
        _loop.Stop();
        Assert.Equal(double.PositiveInfinity, JumpAt(50, 1000));
    }

    [Fact]
    public void Does_not_push_a_player_that_does_not_obey()
    {
        _loop.Start(s_track);
        Assert.True(JumpAt(199.9, 1000) < 1000); // до конца перетащили ползунок: пора сразу
        _loop.Jumped(1000);
        Assert.Equal(1000 + TrackLoop.Pause, JumpAt(199.9, 1000)); // а он остался где был
        _loop.Start(s_track); // включили заново
        Assert.True(JumpAt(199.9, 1000) < 1000);
    }

    [Fact]
    public void Does_not_repeat_an_advertisement_in_the_middle()
    {
        _loop.Start(s_track);
        Assert.False(_loop.IsFor(TimeSpan.FromSeconds(15)));
        Assert.Equal(double.PositiveInfinity, JumpAt(10, 1000, duration: 15));
        Assert.True(_loop.IsFor(TimeSpan.FromSeconds(200.4))); // длительность плееры уточняют на ходу
    }

    [Fact]
    public void Follows_the_video_when_the_advertisement_is_over()
    {
        _loop.Follow(s_track); // повтор не включали, и следить не за чем
        Assert.False(_loop.IsFor(s_track));
        _loop.Start(TimeSpan.FromSeconds(90)); // нажали, пока шла длинная реклама, а потом её пропустили
        _loop.Follow(s_track);
        Assert.True(_loop.IsFor(s_track));
        _loop.Follow(TimeSpan.FromSeconds(15)); // реклама посреди ролика
        Assert.True(_loop.IsFor(s_track));
        Assert.False(_loop.IsFor(TimeSpan.FromSeconds(15)));
        Assert.True(_loop.IsOn); // ролик ещё продолжится
        _loop.Stop();
        Assert.False(_loop.IsOn);
    }

    /// <summary>Где страница роликов не называет, все они зовутся её именем: повторяли трейлер, а потом включили фильм.</summary>
    [Fact]
    public void Does_not_pass_on_to_another_video()
    {
        _loop.Start(TimeSpan.FromSeconds(120));
        _loop.Jumped(1000);
        _loop.Follow(TimeSpan.FromSeconds(120.4)); // это ещё он: плеер уточнил длительность
        Assert.True(_loop.IsFor(TimeSpan.FromSeconds(120.4)));
        _loop.Follow(TimeSpan.FromHours(2));
        Assert.False(_loop.IsFor(TimeSpan.FromHours(2)));
        Assert.Equal(double.PositiveInfinity, JumpAt(7199, 9000, duration: 7200));
        _loop.Start(TimeSpan.FromHours(2)); // а если попросят, можно и его
        Assert.True(_loop.IsFor(TimeSpan.FromHours(2)));
    }

    [Fact]
    public void Advertisements_and_endless_things_do_not_repeat()
    {
        Assert.False(TrackLoop.Fits(TimeSpan.Zero)); // прямой эфир
        Assert.False(TrackLoop.Fits(TimeSpan.FromSeconds(15)));
        Assert.False(TrackLoop.Fits(TimeSpan.FromSeconds(60.5))); // минутная реклама, как её отдаёт браузер
        Assert.True(TrackLoop.Fits(TimeSpan.FromSeconds(65)));
        _loop.Start(TimeSpan.Zero);
        Assert.False(_loop.IsFor(TimeSpan.Zero));
    }
}
