namespace Island.Core.Tests;

public class ToastClickTests
{
    const string Edge = "Microsoft.MicrosoftEdge.Stable_8wekyb3d8bbwe!https://web.telegram.org/", Telegram = "https://web.telegram.org/", K = Telegram + "k/";

    /// <summary>Строки сняты с настоящих уведомлений 26.12.2026, номера заменены. Edge ставит впереди параметр, с которым его запускают, остальные его не пишут.</summary>
    [Fact]
    public void Reads_what_the_browser_wrote()
    {
        Assert.Equal(new("MSEdge", "Default", Telegram, true, "n#https://web.telegram.org#1_u123456_-789", "1_u123456_-789"),
            BrowserToast.Read("--notification-launch-id=0|1|Default|MSEdge|0|https://web.telegram.org/|n#https://web.telegram.org#1_u123456_-789"));
        Assert.Equal(new("Chrome", "Profile 1", "https://web.whatsapp.com/", false, "p#https://web.whatsapp.com/#1a|b#c", "a|b#c"),
            BrowserToast.Read("0|0|Profile 1|Chrome|0|https://web.whatsapp.com/|p#https://web.whatsapp.com/#1a|b#c")); // в метке бывает что угодно
        Assert.Equal("", BrowserToast.Read("0|0|Default|Chrome|0|https://mail.google.com/|p#https://mail.google.com/#07")!.Tag); // это не метка, а порядковый номер
    }

    [Theory]
    [InlineData("")]
    [InlineData("action=open&pid=1&session=2&peer=3&msg=4")]
    [InlineData("1|0|1|Default|Chrome|0|https://a.example/|n#https://a.example#x")] // кнопка
    [InlineData("2|1|Default|Chrome|0|https://a.example/|n#https://a.example#x")] // «Настройки»
    [InlineData("0|1|Default|Chrome|0|https://a.example/")]
    [InlineData("0|1|Default|Chrome|0|file:///C:/a.exe|n#file:///C:/a.exe#x")]
    [InlineData("0|1|Default|Chrome|0|https://a.example/|n")]
    public void Not_a_click_on_a_browser_toast(string launch) => Assert.Null(BrowserToast.Read(launch));

    [Fact]
    public void Profile_is_only_a_folder_name() => Assert.Equal("", BrowserToast.Read("0|1|..\\x --load-extension=y|Chrome|0|https://a.example/|n#https://a.example#x")!.Profile);

    [Theory]
    [InlineData("MSEdge", "Default", true)]
    [InlineData("MSEdge.UserData.Profile1", "Default", false)] // рабочий профиль: там в Telegram вошёл другой человек
    [InlineData("MSEdge.UserData.Profile1", "Profile 1", true)]
    [InlineData("MSEdge.UserData.Profile11", "Profile 1", false)]
    [InlineData("MSEdge", "Profile 1", false)]
    [InlineData("Chrome.portable.Default", "Default", true)] // папка профилей не обычная
    [InlineData("Chrome.portable.Profile1", "Profile 1", true)]
    [InlineData("Chrome.portable.Profile1", "Default", false)]
    [InlineData("Chrome._crx_abc.UserData.Profile2", "Profile 2", true)]
    [InlineData("OperaSoftware.OperaWebBrowser.123", "Default", true)]
    [InlineData("", "Profile 1", true)] // окно имени не называет
    [InlineData("MSEdge.UserData.Profile1", "", true)] // профиль неизвестен
    public void Tells_the_windows_of_profiles_apart(string window, string profile, bool isOf) => Assert.Equal(isOf, BrowserToast.IsOf(window, profile));

    [Theory]
    [InlineData("n", "1_u123456_-789", K + "#123456")]
    [InlineData("n", "2_u123456_789", K + "?account=2#123456")]
    [InlineData("n", "1_s1234567_55", K + "#-1234567")]
    [InlineData("n", "1_c1234567_0", K + "#-1234567")]
    [InlineData("n", "1_g1234", K + "#-1234")]
    [InlineData("n", "u123456_-789", K + "#123456")] // без номера учётной записи
    [InlineData("p", "11_-222", K + "#-222")] // служебный поток: единица впереди значит, что метка есть
    [InlineData("p", "13_222", K + "?account=3#222")]
    public void Knows_the_chat_in_Telegram(string kind, string tag, string chat) => Assert.Equal(chat, Chat(Telegram, kind, tag));

    [Theory]
    [InlineData("n", "4711")] // версия A: номер сообщения, а не чата
    [InlineData("n", "1_4711")]
    [InlineData("n", "1_ux")]
    [InlineData("n", "1_u")]
    [InlineData("n", "unknown_peer")]
    [InlineData("p", "1unknown_peer")]
    [InlineData("p", "11_--5")]
    [InlineData("p", "1qX5dAAAAbase64url")]
    [InlineData("n", "")]
    public void Unknown_chat_keeps_its_name(string kind, string tag) => Assert.Equal($"{kind}#{Origin(Telegram, kind)}#{tag}", Chat(Telegram, kind, tag));

    [Fact]
    public void Other_sites_have_only_the_name_of_the_talk()
    {
        Assert.Equal("n#https://web.whatsapp.com#u123", Chat("https://web.whatsapp.com/", "n", "u123"));
        Assert.False(ToastChat.IsAddress(Chat("https://web.whatsapp.com/", "n", "u123")));
        Assert.True(ToastChat.IsAddress(Chat(Telegram, "n", "1_u5")));
        Assert.Equal("", Chat("https://a.example/", "n", new('x', 500)));
    }

    [Theory]
    [InlineData("channel:1.1.580e:135||discord://-/channels/@me/135/136", "discord://-/channels/@me/135/136")]
    [InlineData("channel:1.1.580e:135||discord://-/channels/77/135/136", "discord://-/channels/77/135/136")]
    [InlineData("discord://-/channels/@me/135", "discord://-/channels/@me/135")]
    [InlineData("channel:1.1.580e:135", "")]
    [InlineData("a||discord://-/channels/@me/135/136/../../x", "")]
    [InlineData("a||discord://-/channels/@me/135/136 --url", "")]
    [InlineData("a||discord://-/settings/", "")]
    public void Knows_the_message_in_Discord(string launch, string chat) => Assert.Equal(chat, ToastChat.Of("com.squirrel.Discord.Discord", launch));

    [Fact]
    public void Only_Discord_may_lead_to_Discord() => Assert.Equal("", ToastChat.Of("Some.App", "discord://-/channels/@me/135/136"));

    [Fact]
    public void Markup_gives_the_line_for_the_click()
    {
        var its = ToastContent.Read("""<toast launch="0|1|Default|Chrome|0|https://web.telegram.org/|n#https://web.telegram.org#1_u5"><visual><binding template="ToastGeneric"><text>бро</text></binding></visual><actions><action arguments="x" activationType="protocol"/></actions></toast>""");
        Assert.Equal((Telegram, false), (its.LinkOf("Chrome"), its.IsLink)); // сайт виден и без приписки
        its = ToastContent.Read("""<toast activationType="protocol" launch="sgnl://show-window?a=1&amp;b=2"/>""");
        Assert.Equal(("sgnl://show-window?a=1&b=2", true), (its.Launch, its.IsLink));
    }

    static string Origin(string site, string kind) => kind == "n" ? site.TrimEnd('/') : site;
    static string Chat(string site, string kind, string tag) => ToastChat.Of(Edge, $"0|1|Default|MSEdge|0|{site}|{kind}#{Origin(site, kind)}#{tag}");
}

public class SiteTabTests
{
    const string Telegram = "https://web.telegram.org/", K = Telegram + "k/";

    [Theory]
    [InlineData("Telegram Web", Telegram, 5)]
    [InlineData("(3) Telegram Web – Использование памяти – 21,7 МБ", Telegram, 5)]
    [InlineData("Telegram Web\u00A0– Использование памяти\u00A0– 18,0 МБ", Telegram, 5)]
    [InlineData("Telegram Web - Memory usage - 21.7 MB", Telegram, 5)]
    [InlineData("Telegram Web – Спящая", Telegram, 5)]
    // Так вкладки зовёт русский Edge, строки из его перевода.
    [InlineData("Telegram Web — закреплено", Telegram, 5)]
    [InlineData("Telegram Web входит в группу Мессенджеры", Telegram, 5)]
    [InlineData("2 уведомления — закреплено", Telegram, 4)]
    [InlineData("2 уведомления входит в группу Мессенджеры", Telegram, 4)]
    [InlineData("2 уведомления — вид справа", Telegram, 4)]
    // А так русский Chrome.
    [InlineData("Вкладка \"Telegram Web\" использует 20,4 МБ памяти", Telegram, 5)]
    [InlineData("Вкладка \"Telegram Web\" закреплена", Telegram, 5)]
    [InlineData("Вкладка \"Telegram Web\" неактивна", Telegram, 5)]
    [InlineData("Вкладка \"Вкладка \"Telegram Web\" закреплена\" использует 20,4 МБ памяти", Telegram, 5)]
    [InlineData("\"Telegram Web\" – элемент группы \"Мессенджеры\"", Telegram, 5)]
    [InlineData("\"Почта\" – элемент группы \"Telegram Web\"", Telegram, 2)] // группу назвали так же
    [InlineData("Telegram Web: воспроизводится аудио", Telegram, 5)]
    [InlineData("Вкладка \"12 уведомлений\" использует 20,4 МБ памяти", Telegram, 4)]
    [InlineData("Вкладка \"2 уведомления\" закреплена", Telegram, 4)]
    [InlineData("\"2 уведомления\" – элемент группы без названия", Telegram, 4)]
    [InlineData("2 уведомления: звук отключен", Telegram, 4)]
    [InlineData("2 уведомления", Telegram, 4)]
    [InlineData("1 notification - Pinned", Telegram, 4)]
    [InlineData("1 notification – Sleeping", Telegram, 4)]
    [InlineData("2 повідомлення", Telegram, 1)] // остальное проверят по адресу, но позже настоящей
    [InlineData("2 повідомлення — закріплено", Telegram, 1)]
    [InlineData("Вкладка \"3 notificaciones\" использует 20,4 МБ памяти", Telegram, 1)]
    [InlineData("3 Benachrichtigungen – Angepinnt", Telegram, 1)]
    [InlineData("Telegram Messenger", Telegram, 3)]
    [InlineData("Telegram — Википедия", Telegram, 3)]
    [InlineData("Как завести бота в Telegram — Хабр", Telegram, 2)]
    [InlineData("Он сказал: \"Telegram Web\" и ушёл", Telegram, 2)]
    [InlineData("бро", Telegram, 2)] // версия A зовёт вкладку именем открытого чата
    [InlineData("Вкладка \"бро\" закреплена", Telegram, 2)]
    [InlineData("бро, ты где", Telegram, 0)]
    [InlineData("Telegram: Contact @durov", Telegram, 0)] // страница t.me
    [InlineData("10 лучших фильмов", Telegram, 0)]
    [InlineData("Почта", Telegram, 0)]
    [InlineData("2 уведомления", "https://web.whatsapp.com/", 0)]
    [InlineData("(1) WhatsApp", "https://web.whatsapp.com/", 5)]
    [InlineData("Вкладка \"(1) WhatsApp\" закреплена", "https://web.whatsapp.com/", 5)]
    [InlineData("(1) WhatsApp — закреплено", "https://web.whatsapp.com/", 3)]
    [InlineData("WhatsApp Web скачать", "https://web.whatsapp.com/", 3)]
    [InlineData("• Discord | @бро", "https://discord.com/", 3)]
    [InlineData("(2) Discord | #общий", "https://discord.com/", 3)]
    [InlineData("Входящие (3) - a@gmail.com - Gmail", "https://mail.google.com/", 2)]
    [InlineData("Входящие (3) – a@company.ru – Почта Company", "https://mail.google.com/", 2)]
    [InlineData("MAX", "https://web.max.ru/", 5)]
    [InlineData("Maximum — сборник", "https://web.max.ru/", 0)]
    [InlineData("Мессенджер", "https://vk.com/", 5)]
    [InlineData("Мессенджер", "https://web.vk.me/", 5)]
    [InlineData("общий (Канал) - Работа - Slack", "https://app.slack.com/", 2)]
    [InlineData("Чат | Microsoft Teams", "https://teams.live.com/", 1)]
    [InlineData("Telegram", "не адрес", 0)]
    [InlineData("\"", Telegram, 0)]
    [InlineData("(", Telegram, 0)]
    [InlineData("", Telegram, 0)]
    [InlineData("localhost", "http://localhost/", 0)]
    public void Recognizes_the_tab_by_its_title(string title, string site, int likeness) => Assert.Equal(likeness, SiteTab.Likeness(title, site, ["мама", "бро"]));

    [Theory]
    [InlineData("web.telegram.org/k/#@durov", Telegram, true)]
    [InlineData("https://web.telegram.org/a/", Telegram, true)]
    [InlineData("instagram.com/direct/", "https://www.instagram.com/", true)]
    [InlineData("web.telegram.org.evil.example/k/", Telegram, false)]
    [InlineData("127.0.0.1:8770/k/", "http://127.0.0.1:8771/", false)]
    [InlineData("как сварить кашу", Telegram, false)]
    [InlineData("edge://settings", Telegram, false)]
    [InlineData("", Telegram, false)]
    public void Checks_the_site_by_the_address(string shown, string site, bool isAt) => Assert.Equal(isAt, SiteTab.IsAt(shown, site));

    [Theory]
    [InlineData("web.telegram.org/k/", true)]
    [InlineData("edge://settings", true)]
    [InlineData("about:blank", true)]
    [InlineData("127.0.0.1:8770/k/", true)]
    [InlineData("", false)]
    [InlineData("телеграм", false)]
    [InlineData("web.telegram.org как войти", false)]
    public void Tells_an_address_from_what_is_being_typed(string shown, bool isAddress) => Assert.Equal(isAddress, SiteTab.IsAddress(shown));

    [Theory]
    [InlineData("web.whatsapp.com", true)]
    [InlineData("https://web.whatsapp.com/", true)]
    [InlineData("web.whatsapp.com/send?phone=1", false)] // эту вкладку сайт открыл нарочно
    [InlineData("web.whatsapp.com/#5", false)]
    [InlineData("web.telegram.org", false)]
    public void Knows_the_first_page(string shown, bool isAtStart) => Assert.Equal(isAtStart, SiteTab.IsAtStart(shown, "https://web.whatsapp.com/"));

    [Theory]
    [InlineData("web.telegram.org/k/", K + "#111", K + "#111")]
    [InlineData("web.telegram.org/k/#@durov", K + "#-222", K + "#-222")]
    [InlineData("https://web.telegram.org/k/?account=2#5", K + "?account=2#111", K + "?account=2#111")]
    [InlineData("web.telegram.org/k/?test=1", K + "#111", K + "?test=1#111")] // своё в адресе остаётся: без него страница загрузилась бы заново
    [InlineData("web.telegram.org/k/?account=2", K + "#111", null)] // чужая учётная запись
    [InlineData("web.telegram.org/k/", K + "?account=2#111", null)]
    [InlineData("web.telegram.org/a/#5", K + "#111", null)] // другая версия понимает адреса иначе
    [InlineData("web.whatsapp.com/", K + "#111", null)]
    [InlineData("web.telegram.org/k/", Telegram, null)]
    [InlineData("web.telegram.org/k/", "n#https://web.telegram.org#1_u", null)]
    [InlineData("привет", K + "#111", null)]
    public void Jumps_only_inside_the_same_page(string shown, string chat, string? address) => Assert.Equal(address, SiteTab.Jump(shown, chat));

    [Fact]
    public void Knows_that_the_chat_is_already_open()
    {
        Assert.True(SiteTab.IsOpen("web.telegram.org/k/#111", K + "#111"));
        Assert.False(SiteTab.IsOpen("web.telegram.org/k/#1112", K + "#111"));
        Assert.False(SiteTab.IsOpen("web.telegram.org/a/#111", K + "#111"));
    }
}
