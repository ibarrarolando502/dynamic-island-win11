namespace Island.Core;

/// <summary>
/// Строка, которую браузер кладёт в уведомление и получает обратно, когда по нему щёлкнут. У всех, кто сделан из Chromium, она устроена одинаково:
/// «0|1|Default|Chrome|0|https://web.telegram.org/|n#https://web.telegram.org#1_u123_456».
/// </summary>
/// <param name="App">Имя, под которым браузер известен Windows.</param>
/// <param name="Profile">Профиль браузера, «Default» или «Profile 1»: у каждого свои входы на сайты.</param>
/// <param name="Site">Сайт, от имени которого пришло уведомление.</param>
/// <param name="IsPage">
/// Уведомление показала сама страница, и щелчок достанется ей. Если она его уже отозвала или её закрыли, браузер откроет сайт в новой вкладке.
/// Иначе его прислал служебный поток сайта, а он отвечает и без страницы.
/// </param>
/// <param name="Id">Имя самого уведомления: сайт и метка. Новое с тем же именем занимает место прежнего.</param>
/// <param name="Tag">Метка, которую уведомлению дал сайт.</param>
public sealed record BrowserToast(string App, string Profile, string Site, bool IsPage, string Id, string Tag)
{
    /// <summary>С этим параметром браузер запускают, чтобы передать ему щелчок. Edge пишет его прямо в уведомление.</summary>
    public const string Argument = "--notification-launch-id=";

    /// <returns>null, если это писал не браузер или щелчок не по самому уведомлению, а по кнопке в нём.</returns>
    public static BrowserToast? Read(string launch)
    {
        if (LineOf(launch).Split('|', 7) is not ["0", _, var profile, var app, _, var origin, var id] || ToastContent.AsSite(origin) is not { } site) return null;
        if (id.Split('#', 3) is not [var kind, _, var tag]) return null;
        // У служебного потока перед меткой стоит единица, а если метки нет — ноль и порядковый номер.
        return new(app, IsName(profile) ? profile : "", site, IsPage: kind == "n", id, kind == "n" ? tag : tag.StartsWith('1') ? tag[1..] : "");
    }

    /// <summary>Профиль попадёт в командную строку, и быть он может только именем папки.</summary>
    static bool IsName(string text) => text.Length <= 50 && text.All(letter => char.IsAsciiLetterOrDigit(letter) || letter is ' ' or '-' or '_');

    /// <summary>То ли это окно браузера: в чужом профиле человек вошёл на сайт под другим именем.</summary>
    /// <param name="window">Имя, под которым окно известно Windows: у обычного профиля «Chrome», у остальных «Chrome.UserData.Profile1», у гостя «Chrome.UserData.GuestProfile».</param>
    /// <param name="profile">Пусто, если профиль неизвестен.</param>
    /// <param name="sender">Кого назвал отправителем слушатель: у сайта, установленного как программа, имя окна то же.</param>
    public static bool IsOf(string window, string profile, string sender = "")
    {
        const string other = "Profile";
        string last = window[(window.LastIndexOf('.') + 1)..];
        if (last is "GuestProfile" or "SystemProfile") return false; // гостю уведомлений не шлют, а второе — окно выбора профиля
        if (window.Length == 0 || profile.Length == 0) return true;
        // Сайт, установленный как программа, зовётся именем своего пакета, «web.whatsapp.com-…!App», и профиля в нём нет. Скорее всего, ставили его из обычного.
        if (window.Contains('!')) return profile == "Default" || window == sender;
        return profile == "Default" ? !(last.StartsWith(other) && last[other.Length..].All(char.IsAsciiDigit)) : last == string.Concat(profile.Where(char.IsAsciiLetterOrDigit));
    }

    /// <summary>Другой ли это браузер, хотя файл у него зовётся так же: Chrome Canary, Edge Dev и Opera GX ставят рядом с обычными, и на сайты там вошли отдельно.</summary>
    /// <param name="window">Имя, под которым окно известно Windows.</param>
    /// <param name="app">Имя, под которым пришло уведомление.</param>
    public static bool IsOther(string window, string app)
    {
        const int kinship = 5; // «Chrome» и «Chromium», «Opera…» и «OperaGX…»; а совсем разные имена не говорят ни о чём
        string its = Edition(window), wanted = Edition(app);
        return its != wanted && its.Length >= kinship && wanted.Length >= kinship && its[..kinship] == wanted[..kinship];

        static string Edition(string name) => name.Contains('!') ? name.StartsWith(ToastContent.Edge + "Stable") ? "MSEdge" : "" : name.Split('.') is ["OperaSoftware", var opera, ..] ? opera : name.Split('.')[0];
    }

    /// <summary>То, что нужно передать браузеру.</summary>
    public static string LineOf(string launch) => launch.StartsWith(Argument) ? launch[Argument.Length..] : launch;
}

/// <summary>Разговор, о котором говорит уведомление. Мессенджеры пишут его в ту же строку, каждый по-своему.</summary>
public static class ToastChat
{
    /// <summary>Длиннее бывают только служебные записи, и хранить их незачем.</summary>
    const int MaxLength = 200;

    /// <param name="sender">Имя отправителя.</param>
    /// <param name="launch">Строка, которую получит программа, если по уведомлению щёлкнуть.</param>
    /// <returns>Адрес чата; если он из уведомления не виден, имя, по которому узнаётся другое уведомление о том же; пусто, если нет ни того ни другого.</returns>
    public static string Of(string sender, string launch)
    {
        string chat = BrowserToast.Read(launch) is { } click ? Telegram(click) ?? click.Id : sender.Contains("Discord", StringComparison.OrdinalIgnoreCase) ? Discord(launch) : "";
        return chat.Length <= MaxLength ? chat : "";
    }

    /// <summary>Можно ли по этому адресу перейти.</summary>
    public static bool IsAddress(string chat) => chat.StartsWith("https://") || chat.StartsWith("discord://");

    /// <summary>
    /// Называет ли это имя сам разговор. Сайты ставят в метку и другое: одно слово на все уведомления сразу, а если метки нет, браузер придумывает её сам, каждый раз новую.
    /// Версия A Telegram пишет номер сообщения.
    /// </summary>
    public static bool IsNamed(string chat)
    {
        if (IsAddress(chat)) return true;
        if (chat.Split('#', 3) is not [var kind, var site, var tag] || site.EndsWith(".telegram.org") || site.EndsWith(".telegram.org/")) return false;
        if (kind == "p") tag = tag.StartsWith('1') ? tag[1..] : ""; // см. BrowserToast.Read
        return tag.Any(char.IsAsciiDigit) && !Guid.TryParse(tag, out _);
    }

    /// <summary>Могут ли два уведомления под одним заголовком быть об одном разговоре. Тёзок различают имена разговоров, если они есть у обоих.</summary>
    public static bool MayBeSame(string a, string b) => a == b || !IsNamed(a) || !IsNamed(b);

    /// <summary>
    /// Telegram Web версии K метит уведомления так: «1_u123_456» — учётная запись, человек (u) или группа и канал (g, s, c), а за ними ключ доступа, который острову ни к чему.
    /// Из служебного потока приходит уже готовый номер чата: «1_-222». Версия A пишет только номер сообщения, и чата по нему не найти.
    /// </summary>
    static string? Telegram(BrowserToast click)
    {
        string? home = click.Site switch
        {
            "https://web.telegram.org/" => "https://web.telegram.org/k/",
            "https://webk.telegram.org/" => "https://webk.telegram.org/",
            _ => null,
        };
        if (home is null) return null;
        string[] parts = click.Tag.Split('_');
        bool hasAccount = parts.Length > 1 && parts[0] is [>= '1' and <= '9'];
        string peer = parts[hasAccount ? 1 : 0], number = peer.TrimStart('-');
        if (peer is ['u' or 'g' or 's' or 'c', .. var id] && IsNumber(id)) peer = peer[0] == 'u' ? id : "-" + id;
        else if (click.IsPage || !hasAccount || !IsNumber(number) || peer.Length - number.Length > 1) return null;
        return $"{home}{(hasAccount && parts[0] != "1" ? $"?{SiteTab.Account}={parts[0]}" : "")}#{peer}";
    }

    /// <summary>Свой адрес сообщения Discord пишет в уведомлении последним: «channel:…||discord://-/channels/@me/123/456».</summary>
    static string Discord(string launch)
    {
        const string start = "discord://-/channels/";
        int at = launch.IndexOf(start, StringComparison.Ordinal);
        if (at < 0) return "";
        string[] parts = launch[(at + start.Length)..].Split('/');
        // Адрес откроет сама Windows, поэтому ничего, кроме номеров, в нём быть не должно.
        return parts.Length is 2 or 3 && (parts[0] == "@me" || IsNumber(parts[0])) && parts[1..].All(IsNumber) ? launch[at..] : "";
    }

    static bool IsNumber(string text) => text.Length > 0 && text.All(char.IsAsciiDigit);
}
