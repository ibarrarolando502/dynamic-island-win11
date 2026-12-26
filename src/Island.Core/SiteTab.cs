namespace Island.Core;

/// <summary>
/// Вкладка сайта среди других вкладок. Адрес браузер показывает только у открытой, а у остальных видно одно название,
/// поэтому сначала вкладку узнают по названию, а потом, открыв, проверяют по адресу.
/// </summary>
public static class SiteTab
{
    /// <summary>Так Telegram Web отмечает в адресе вторую и следующие учётные записи.</summary>
    public const string Account = "account";

    /// <summary>Насколько уверенно название говорит о сайте: названа ровно так, стоит его счётчик непрочитанных, начинается с имени сайта, просто упоминает его, едва похожа.</summary>
    public const int Exact = 5, Count = 4, First = 3, Inside = 2, Vague = 1;

    /// <summary>Сайты, которые в названии вкладки зовутся не так, как в адресе.</summary>
    static readonly (string Site, string[] Names)[] s_names =
    [
        ("telegram.org", ["Telegram Web"]),
        ("vk.com", ["ВКонтакте", "VK", "Мессенджер"]), ("vk.ru", ["ВКонтакте", "VK", "Мессенджер"]), ("vk.me", ["ВКонтакте", "VK", "Мессенджер"]),
        ("ok.ru", ["Одноклассники"]),
        ("mail.google.com", ["Gmail"]), ("messages.google.com", ["Сообщения", "Messages"]),
        ("mail.yandex.ru", ["Почта"]), ("mail.yandex.com", ["Почта", "Mail"]), ("mail.ru", ["Почта", "Mail"]),
    ];
    /// <summary>Части адреса, которые о самом сайте ничего не говорят.</summary>
    static readonly string[] s_common = ["www", "web", "app", "my", "m", "e"];

    /// <summary>Насколько вкладка с таким названием похожа на сайт. Верить этому нельзя, можно только выбрать, с какой начать.</summary>
    /// <param name="talks">С кем там переписываются: Telegram версии A называет вкладку именем открытого чата.</param>
    /// <returns>Ноль, если не похожа.</returns>
    public static int Likeness(string title, string site, string[] talks)
    {
        if (!Uri.TryCreate(site, UriKind.Absolute, out var link)) return 0;
        string host = link.Host;
        bool isTelegram = host.EndsWith(".telegram.org");
        if (isTelegram && title.Contains("Telegram: ")) return 0; // «Telegram: Contact @durov» — страница t.me
        var pieces = Split(title);
        int best = pieces.Exists(piece => talks.Contains(piece.Text)) || host == "mail.google.com" && pieces.Exists(piece => IsMail(piece.Text)) ? Inside : 0;
        string[]? names = Array.Find(s_names, known => host == known.Site || host.EndsWith("." + known.Site)).Names;
        if (names is not null)
        {
            // Что бы ни дописал браузер, начинается оно так только у самого сайта.
            int its = names.Max(name => Likeness(pieces, name));
            best = Math.Max(best, its == First ? Exact : its);
        }
        string[] parts = [.. host.Split('.')[..^1].Except(s_common)];
        if (parts.Length > 0)
        {
            // А просто «Telegram» зовётся и статья о нём.
            best = Math.Max(best, Math.Min(Likeness(pieces, parts[^1]), names is null ? Exact : First));
            if (parts[..^1].Any(part => Likeness(pieces, part) > 0)) best = Math.Max(best, Vague);
        }
        return isTelegram ? Math.Max(best, pieces.Select(Unread).DefaultIfEmpty().Max()) : best;
    }

    static int Likeness(List<Piece> pieces, string name)
    {
        int best = 0;
        foreach (var (text, isOwn) in pieces)
            for (int at = -1; (at = text.IndexOf(name, at + 1, StringComparison.OrdinalIgnoreCase)) >= 0;)
            {
                int end = at + name.Length;
                // Целым словом: «Max» — не «Maximum».
                if (at > 0 && char.IsLetterOrDigit(text[at - 1]) || end < text.Length && char.IsLetterOrDigit(text[end])) continue;
                best = Math.Max(best, at > 0 || !isOwn ? Inside : end == text.Length ? Exact : First);
            }
        return best;
    }

    /// <summary>
    /// Непрочитанные Telegram пишет вместо названия, и раз в секунду они меняются местами: «2 уведомления». Языков у него много, но число и слово стоят в любом.
    /// А за ними бывает и приписка браузера: «2 уведомления — закреплено», «2 уведомления входит в группу Чаты».
    /// </summary>
    static int Unread(Piece piece) =>
        piece.Text.Split(' ') is [var count, var word, .. var rest] && count.Length > 0 && count.All(char.IsAsciiDigit) && word.All(char.IsLetter)
            ? word.StartsWith("уведомлен", StringComparison.OrdinalIgnoreCase) || word.StartsWith("notification", StringComparison.OrdinalIgnoreCase) ? Count : rest is [] or ["—", ..] ? Vague : 0
            : 0;

    /// <summary>«Входящие (3) – a@company.ru – Почта Company»: у почты предприятий имя своё.</summary>
    static bool IsMail(string text) => !text.Contains(' ') && text.IndexOf('@') is > 0 and var at && text.IndexOf('.', at) > 0;

    /// <param name="IsOwn">Похоже на название, которое дал сам сайт: до него только слово браузера.</param>
    readonly record struct Piece(string Text, bool IsOwn);

    /// <summary>
    /// Название и то, что к нему добавили. Сайты ставят впереди число непрочитанных: «(3) WhatsApp», а браузеры дописывают, что с вкладкой: «Вкладка "WhatsApp" закреплена»,
    /// «"WhatsApp" – элемент группы "Чаты"», «WhatsApp: воспроизводится аудио», «WhatsApp – Использование памяти – 21,7 МБ», а то и всё сразу.
    /// </summary>
    static List<Piece> Split(string title)
    {
        var pieces = new List<Piece>();
        bool isOwn = true;
        // Длинное тире ставят уже сами сайты: «26 декабря — Календарь».
        foreach (string text in title.Replace('\u00A0', ' ').Split(["\"", " – ", " - ", ": "], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            int at = text.StartsWith('(') ? text.IndexOf(") ", StringComparison.Ordinal) : -1;
            string piece = text[(at < 0 ? 0 : at + 1)..].TrimStart('•', '*', '·', '●', ' ');
            pieces.Add(new(piece, isOwn));
            isOwn &= !piece.Contains(' ');
        }
        return pieces;
    }

    /// <summary>Адрес ли это: пока человек печатает, в строке может быть что угодно.</summary>
    public static bool IsAddress(string shown)
    {
        shown = shown.Trim();
        return shown.Length > 0 && !shown.Contains(' ') && (shown.Contains("://") || shown.StartsWith("about:") || Read(shown) is { } its && (its.Host.Contains('.') || its.IsLoopback));
    }

    /// <param name="shown">То, что стоит в адресной строке. «https://» и «www.» браузер прячет, а пока человек печатает, там может быть что угодно.</param>
    public static bool IsAt(string shown, string site) => Read(shown) is { } now && Read(site) is { } its && Host(now) == Host(its);

    /// <summary>Открыт ли сайт с самого начала, а не на какой-то своей странице.</summary>
    public static bool IsAtStart(string shown, string site) => IsAt(shown, site) && Read(shown) is { PathAndQuery: "/", Fragment: "" };

    /// <summary>Адрес, который откроет чат в этой самой вкладке. От прежнего он отличается только тем, что после «#»: иначе страница загрузилась бы заново, а в ней может идти звонок.</summary>
    /// <returns>null, если во вкладке другой сайт, другая его версия или другая учётная запись.</returns>
    public static string? Jump(string shown, string chat)
    {
        if (Read(shown) is not { } now || Read(chat) is not { Fragment.Length: > 1 } its) return null;
        return Host(now) == Host(its) && now.AbsolutePath == its.AbsolutePath && AccountOf(now) == AccountOf(its) ? now.GetLeftPart(UriPartial.Query) + its.Fragment : null;
    }

    /// <summary>Открыт ли уже именно этот чат.</summary>
    public static bool IsOpen(string shown, string chat) => Read(shown) is { } now && Read(chat) is { Fragment.Length: > 1 } its && Jump(shown, chat) is not null && now.Fragment == its.Fragment;

    static Uri? Read(string text)
    {
        text = text.Trim();
        return Uri.TryCreate(text.Contains("://") ? text : "https://" + text, UriKind.Absolute, out var link) && link.Scheme is "https" or "http" ? link : null;
    }

    static string Host(Uri link) => link.Authority.StartsWith("www.") ? link.Authority[4..] : link.Authority;

    static string AccountOf(Uri link) => link.Query.TrimStart('?').Split('&').FirstOrDefault(part => part.StartsWith(Account + "="))?[(Account.Length + 1)..] is { Length: > 0 } its ? its : "1";
}
