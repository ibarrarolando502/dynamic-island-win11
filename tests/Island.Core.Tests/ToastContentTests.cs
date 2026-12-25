namespace Island.Core.Tests;

public class ToastContentTests
{
    const string Edge = "Microsoft.MicrosoftEdge.Stable_8wekyb3d8bbwe", Data = @"C:\Users\я\AppData\Local";

    /// <summary>Так уведомления выглядели на самом деле, 25.12.2026; имена и тексты заменены.</summary>
    [Fact]
    public void Finds_the_face_where_messengers_put_it()
    {
        // Telegram Web в Edge: фотография 160×160, обрезать не просит, файл живёт двенадцать секунд.
        Assert.Equal(new(@"C:\Users\я\AppData\Local\Microsoft\Edge\User Data\Notification Resources\56dc7794.tmp", false, "", false), ToastContent.Read("""
            <toast launch="0|1|p" displayTimestamp="2026-12-25T22:05:32Z"><visual><binding template="ToastGeneric"><text>бро</text><text>231</text><image placement="appLogoOverride" src="C:\Users\я\AppData\Local\Microsoft\Edge\User Data\Notification Resources\56dc7794.tmp" hint-crop="none"/></binding></visual><actions><action content="Настройки" placement="contextMenu" activationType="foreground" arguments="2|1|p"/></actions></toast>
            """));
        // Discord: своя папка, 128×128 с уже прозрачными углами.
        Assert.Equal(new(@"C:\Users\я\AppData\Local\Discord\phoenix\notification-icons\9942a354.png", true, "", false), ToastContent.Read("""
            <toast launch="a"><header id="channel:1" title="общий" arguments="b"/><visual><binding template="ToastGeneric"><text>бро</text><text>231</text><image placement="appLogoOverride" hint-crop="circle" src="C:\Users\я\AppData\Local\Discord\phoenix\notification-icons\9942a354.png"/></binding></visual><actions><input id="reply" type="text" placeHolderContent="Ответить"/></actions></toast>
            """));
        // Telegram Desktop и WhatsApp: по их исходникам и описаниям.
        Assert.Equal(new(@"file:///C:\Telegram\tdata\temp\5f2.png", true, "", false), ToastContent.Read("""<toast><visual><binding template="ToastGeneric"><image placement="appLogoOverride" hint-crop="circle" src="file:///C:\Telegram\tdata\temp\5f2.png"/><text>бро</text></binding></visual></toast>"""));
        Assert.Equal("https://media.whatsapp.net/v/1.jpg?a=1&b=2", ToastContent.Read("""<toast><visual><binding template="ToastGeneric"><text>бро</text><image placement="AppLogoOverride" hint-crop="Circle" src="https://media.whatsapp.net/v/1.jpg?a=1&amp;b=2"/></binding></visual></toast>""").Face);
    }

    [Fact]
    public void Photo_from_the_message_is_not_a_face()
    {
        Assert.Equal(new("", false, "web.telegram.org", false), ToastContent.Read("""<toast><visual><binding template="ToastGeneric"><text>бро</text><text placement="attribution"> web.telegram.org </text><image src="C:\photo.png"/><image placement="hero" src="C:\hero.png" hint-crop="circle"/></binding></visual></toast>"""));
        // А у звонка своего места для фотографии нет: она круглая и стоит посередине.
        Assert.Equal(new("ms-appdata:///local/caller.png", true, "", true), ToastContent.Read("""<toast scenario="incomingCall"><visual><binding template="ToastGeneric"><text>бро</text><image src="C:\photo.png"/><image hint-crop="circle" src="ms-appdata:///local/caller.png"/></binding></visual></toast>"""));
        // В разметке времён Windows 8 картинка одна.
        Assert.Equal("file:///C:/old.png", ToastContent.Read("""<toast><visual><binding template="ToastImageAndText02"><image id="1" src="file:///C:/old.png"/><text id="1">Раз</text></binding></visual></toast>""").Face);
    }

    [Theory]
    [InlineData("")]
    [InlineData("не разметка")]
    [InlineData("<toast><visual><binding template=\"ToastGeneric\"><text>бро</text>")]
    [InlineData("<toast><visual><binding template=\"ToastGeneric\"><text placement=\"attribution\"/><text>не приписка</text></binding></visual></toast>")]
    [InlineData("<!DOCTYPE toast [<!ENTITY a \"b\">]><toast/>")]
    public void Nothing_to_find(string xml) => Assert.Equal(new("", false, "", false), ToastContent.Read(xml));

    [Theory]
    [InlineData("""<toast scenario="incomingCall" launch="a"><visual/></toast>""", true)]
    [InlineData("""<?xml version="1.0"?><!-- звонок --><toast scenario="Alarm"/>""", true)]
    [InlineData("""<toast scenario="reminder"><visual/></toast>""", true)]
    [InlineData("""<toast scenario="urgent"><visual/></toast>""", false)] // важное, но уходит само
    [InlineData("""<toast duration="long"><visual><toast scenario="alarm"/></visual></toast>""", false)]
    public void Knows_what_waits_for_an_answer(string xml, bool isWaiting) => Assert.Equal(isWaiting, ToastContent.Read(xml).IsWaiting);

    [Theory]
    [InlineData(@"C:\Temp\a.png", @"C:\Temp\a.png")]
    [InlineData("C:/Temp/a.png", @"C:\Temp\a.png")]
    [InlineData("file:///C:/Users/%D1%8F/a%20b.png", @"C:\Users\я\a b.png")]
    [InlineData(@"file:///C:\Telegram\tdata\temp\5f2.png", @"C:\Telegram\tdata\temp\5f2.png")]
    [InlineData("ms-appdata:///local/ToastCollectionIcons/5d84.png", Data + @"\Packages\" + Edge + @"\LocalState\ToastCollectionIcons\5d84.png")]
    [InlineData("ms-appdata:///Temp/x.png", Data + @"\Packages\" + Edge + @"\TempState\x.png")]
    [InlineData("https://example.com/a.png", null)] // отправитель узнал бы, что сообщение увидели
    [InlineData(@"\\server\share\a.png", null)]
    [InlineData("file://server/share/a.png", null)]
    [InlineData("ms-appx:///Assets/Logo.png", null)]
    [InlineData("ms-appdata:///local", null)]
    [InlineData("ms-appdata:///local/", null)]
    [InlineData("ms-appdata:///local///evil.example/share/a.png", Data + @"\Packages\" + Edge + @"\LocalState\evil.example\share\a.png")] // не чужой сервер
    [InlineData("ms-appdata:///local/%5C%5Cevil.example%5Cshare%5Ca.png", Data + @"\Packages\" + Edge + @"\LocalState\evil.example\share\a.png")]
    [InlineData("ms-appdata:///local/../../../../Documents/a.png", null)]
    [InlineData("ms-appdata:///local/%00", null)]
    [InlineData("a.png", null)]
    [InlineData("", null)]
    public void Picture_is_taken_only_from_this_computer(string address, string? path) => Assert.Equal(path, ToastContent.PathOf(address, Edge + "!https://web.telegram.org/", Data));

    [Theory]
    [InlineData(@"\\evil.example\share")]
    [InlineData("C:")]
    [InlineData("..\\..")]
    public void Sender_cannot_lead_out_of_the_packages(string sender) => Assert.Null(ToastContent.PathOf("ms-appdata:///local/a.png", sender, Data));

    [Theory]
    [InlineData(Edge + "!https://web.telegram.org/", "", "https://web.telegram.org/")]
    [InlineData(Edge + "!CgdEZWZhdWx0EAAYkv6Imgc https://web.telegram.org/", "", "https://web.telegram.org/")]
    [InlineData(Edge + "!App", "", "")]
    [InlineData("Chrome", "web.telegram.org", "https://web.telegram.org/")]
    [InlineData("Chrome", "localhost:8080", "")]
    [InlineData("Chrome", "Файл загружен", "")]
    [InlineData("Chrome", "evil.com@host.ru", "")]
    [InlineData("Новости", "bbc.com", "")] // это не браузер, и открывать нужно его самого
    [InlineData("Telegram.TelegramDesktop", "", "")]
    [InlineData("a!javascript:alert(1)", "", "")]
    public void Knows_the_site(string sender, string source, string link) => Assert.Equal(link, ToastContent.LinkOf(sender, source));
}
