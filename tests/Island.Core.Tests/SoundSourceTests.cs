namespace Island.Core.Tests;

public class SoundSourceTests
{
    /// <summary>Микшер настоящего компьютера: музыка в Edge, остальные молчат.</summary>
    static readonly SoundSource[] s_mixer = [Silent("LEDKeeper2.exe"), Silent("steam.exe"), Silent("Discord.exe"), Sounding("msedge.exe"), Silent("LEDKeeper2.exe")];

    static SoundSource Sounding(string file, string package = "", bool isOnMain = true) => new(file, package, true, isOnMain);
    static SoundSource Silent(string file, string package = "", bool isOnMain = true) => new(file, package, false, isOnMain);

    [Theory]
    [InlineData("MSEdge", "msedge.exe", true, new[] { 3 })]
    [InlineData("MSEdge", "MSEDGE.EXE", false, new[] { 3 })]
    [InlineData("Discord.exe", "Discord.exe", true, new[] { 2 })] // молчит, но плеер всё равно он
    [InlineData("com.squirrel.Discord.Discord", null, true, new[] { 2 })]
    public void Finds_the_player_in_the_mixer(string app, string? file, bool isPlaying, int[] expected) => Assert.Equal(expected, SoundSource.Find(s_mixer, app, file, isPlaying));

    [Fact]
    public void Program_from_the_store_is_known_by_its_package()
    {
        const string spotify = "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify";
        Assert.Equal([1], SoundSource.Find([Sounding("game.exe"), Sounding("Spotify.exe", spotify)], spotify, null, true));
        Assert.Equal([1], SoundSource.Find([Sounding("game.exe"), Sounding("helper.exe", "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Background")], spotify, null, true)); // звук у другой части того же пакета
        // Сайт, установленный из Edge как программа, назван пакетом, а звучит сам браузер.
        Assert.Equal([1], SoundSource.Find([Sounding("game.exe"), Sounding("msedge.exe")], "music.youtube.com-5929F9A9_y3zzs0m2ryz5j!App", "msedge.exe", true));
    }

    [Theory]
    [InlineData("com.squirrel.TIDAL.TIDAL", "TIDAL.exe")]
    [InlineData("Telegram.TelegramDesktop", "Telegram.exe")]
    [InlineData("Spotify", "Spotify.exe")]
    [InlineData("foobar2000", "foobar2000.exe")]
    public void Name_gives_the_file_away(string app, string file) => Assert.Equal([1], SoundSource.Find([Sounding("game.exe"), Sounding(file)], app, null, true));

    [Fact]
    public void Unknown_player_is_the_only_one_that_sounds()
    {
        Assert.Equal([3], SoundSource.Find(s_mixer, "Неизвестный плеер", null, isPlaying: true));
        Assert.Equal([0, 1], SoundSource.Find([Sounding("player.exe"), Sounding("player.exe"), Silent("game.exe")], "Неизвестный плеер", null, isPlaying: true)); // две строки одной программы
    }

    [Fact]
    public void Does_not_guess_when_it_could_be_someone_else()
    {
        Assert.Empty(SoundSource.Find([.. s_mixer, Sounding("game.exe")], "Неизвестный плеер", null, isPlaying: true));
        Assert.Empty(SoundSource.Find(s_mixer, "Неизвестный плеер", null, isPlaying: false)); // на паузе звучит кто угодно, но не он
        Assert.Empty(SoundSource.Find([Sounding("")], "Неизвестный плеер", null, isPlaying: true)); // чей это звук, Windows не говорит
        Assert.Empty(SoundSource.Find(s_mixer, "Неизвестный плеер", "player.exe", isPlaying: false));
        Assert.Empty(SoundSource.Find([], "MSEdge", "msedge.exe", isPlaying: true));
        // Плеер известен, но здесь его не слышно: играет он на телефоне или колонке, а звучит игра.
        Assert.Empty(SoundSource.Find([Sounding("game.exe")], "Spotify.exe", "Spotify.exe", isPlaying: true));
        Assert.Empty(SoundSource.Find([Sounding("game.exe")], "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", null, isPlaying: true));
        Assert.Empty(SoundSource.Find([Sounding("App.exe")], "music.youtube.com-5929F9A9_y3zzs0m2ryz5j!App", "msedge.exe", isPlaying: false)); // «App» — не имя
    }

    [Fact]
    public void Of_several_devices_takes_the_one_that_is_heard()
    {
        Assert.Equal([1], SoundSource.Find([Silent("msedge.exe"), Sounding("msedge.exe", isOnMain: false)], "MSEdge", "msedge.exe", true)); // музыку увели на другое устройство
        Assert.Equal([1], SoundSource.Find([Silent("msedge.exe", isOnMain: false), Silent("msedge.exe")], "MSEdge", "msedge.exe", false)); // на паузе — основное
        Assert.Equal([0, 2], SoundSource.Find([Sounding("msedge.exe"), Silent("msedge.exe"), Sounding("msedge.exe")], "MSEdge", "msedge.exe", true));
    }
}
