using System.Xml;

namespace Island.Core;

/// <summary>То из разметки уведомления, чего не отдаёт слушатель Windows: он называет только программу и строки текста.</summary>
/// <param name="Face">Картинка отправителя: адрес, каким его записала программа; пусто, если картинки нет. Для неё в разметке есть своё место, «appLogoOverride»: оттуда аватарку берёт и окошко самой Windows.</param>
/// <param name="IsRound">Картинку просят обрезать по кругу.</param>
/// <param name="Source">Приписка под текстом: туда ставят адрес сайта все браузеры, кроме Edge.</param>
/// <param name="IsWaiting">Уведомление висит, пока на него не ответят: звонок, будильник, напоминание.</param>
/// <param name="Launch">Строка, которую Windows отдаст программе, если по уведомлению щёлкнуть.</param>
/// <param name="IsLink">Эта строка — адрес, и открывает его сама Windows.</param>
public sealed record ToastContent(string Face, bool IsRound, string Source, bool IsWaiting, string Launch = "", bool IsLink = false)
{
    /// <summary>Под этим именем пишет Edge, за какой бы сайт он ни писал.</summary>
    public const string Edge = "Microsoft.MicrosoftEdge.";

    /// <summary>Как браузеры называются для Windows и каким файлом запускаются. У Chromium файл зовётся как у Chrome, и по одному имени запустился бы Chrome.</summary>
    static readonly (string App, string File)[] s_browsers = [(Edge, "msedge.exe"), ("MSEdge", "msedge.exe"), ("Chrome", "chrome.exe"), ("Chromium", ""), ("Brave", "brave.exe"), ("Vivaldi", "vivaldi.exe"), ("Opera", "opera.exe"), ("Yandex", "browser.exe")];

    public static bool IsBrowser(string app) => Find(app) is not null;

    /// <returns>Имя файла; null, если остров его не знает.</returns>
    public static string? BrowserOf(string app) => Find(app) is { Length: > 0 } file ? file : null;

    static string? Find(string app) => Array.Find(s_browsers, browser => app.StartsWith(browser.App, StringComparison.OrdinalIgnoreCase)).File;

    public static ToastContent Read(string xml)
    {
        string face = "", caller = "", source = "", launch = "";
        bool isRound = false, isWaiting = false, isOld = false, isSource = false, isLink = false;
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Text && isSource) source = reader.Value.Trim();
                if (reader.NodeType == XmlNodeType.EndElement) isSource = false;
                if (reader.NodeType != XmlNodeType.Element) continue;
                switch (reader.LocalName)
                {
                    case "toast" when reader.Depth == 0:
                        isWaiting = Has("scenario", "incomingCall") || Has("scenario", "alarm") || Has("scenario", "reminder");
                        (launch, isLink) = (reader.GetAttribute("launch") ?? "", Has("activationType", "protocol"));
                        break;
                    // В разметке времён Windows 8 места у картинки нет: она одна и стоит слева, как значок.
                    case "binding": isOld = reader.GetAttribute("template")?.StartsWith("ToastImageAndText", StringComparison.OrdinalIgnoreCase) == true; break;
                    case "text": isSource = !reader.IsEmptyElement && Has("placement", "attribution"); break;
                    case "image" when face.Length == 0 && (isOld || Has("placement", "appLogoOverride")):
                        (face, isRound) = (reader.GetAttribute("src") ?? "", Has("hint-crop", "circle"));
                        break;
                    // Того, кто звонит, Windows показывает крупно посередине: места у такой картинки нет, но она круглая.
                    case "image" when caller.Length == 0 && reader.GetAttribute("placement") is null && Has("hint-crop", "circle"): caller = reader.GetAttribute("src") ?? ""; break;
                }

                bool Has(string name, string value) => string.Equals(reader.GetAttribute(name), value, StringComparison.OrdinalIgnoreCase);
            }
        }
        catch (XmlException) { } // разметку сочиняет чужая программа: что успели узнать, то и пригодится
        return face.Length > 0 ? new(face, isRound, source, isWaiting, launch, isLink) : new(caller, caller.Length > 0, source, isWaiting, launch, isLink);
    }

    /// <summary>Файл, на который указывает адрес картинки.</summary>
    /// <param name="sender">Имя программы для Windows: у программ из магазина «ms-appdata» — это папка их пакета.</param>
    /// <returns>null, если картинка не на этом компьютере. Из сети остров её не берёт: отправитель узнал бы, что сообщение увидели.</returns>
    public static string? PathOf(string address, string sender, string localAppData)
    {
        const string data = "ms-appdata:///";
        if (address.StartsWith(data, StringComparison.OrdinalIgnoreCase))
        {
            if (Uri.UnescapeDataString(address[data.Length..]).Split('/', 2) is not [var root, { Length: > 0 } rest]) return null;
            string? folder = root.ToLowerInvariant() switch { "local" => "LocalState", "roaming" => "RoamingState", "temp" => "TempState", _ => null };
            string package = sender.Split('!')[0];
            if (folder is null || rest.Contains('\0') || package.AsSpan().ContainsAny("\\/:\0") || package.Contains("..")) return null;
            // Адрес сочиняет чужая программа: ни в другую папку, ни на чужой сервер вести он не должен.
            string home = Path.Combine(localAppData, "Packages", package, folder) + '\\', path = Path.GetFullPath(home + rest);
            return path.StartsWith(home, StringComparison.OrdinalIgnoreCase) ? path : null;
        }
        if (address.StartsWith("file:", StringComparison.OrdinalIgnoreCase)) address = Uri.TryCreate(address, UriKind.Absolute, out var link) ? link.LocalPath : "";
        return address is [var letter, ':', '\\' or '/', ..] && char.IsAsciiLetter(letter) && !address.Contains('\0') ? address.Replace('/', '\\') : null;
    }

    /// <summary>Сайт, от имени которого пишет браузер.</summary>
    /// <param name="sender">Имя отправителя в базе. Edge заводит каждому сайту свой ящик, и адрес стоит прямо в его имени: «Microsoft.MicrosoftEdge.Stable_8wekyb3d8bbwe!https://web.telegram.org/».</param>
    /// <returns>Пусто, если это обычная программа или браузер пишет от себя.</returns>
    public string LinkOf(string sender)
    {
        string name = sender[(sender.IndexOf('!') + 1)..];
        if (AsSite(name[(name.LastIndexOf(' ') + 1)..]) is { } own) return own;
        if (BrowserToast.Read(Launch) is { } click) return click.Site;
        return IsBrowser(sender) && Source.Contains('.') && !Source.Contains(' ') && AsSite("https://" + Source) is { } site ? site : "";
    }

    /// <returns>Адрес в обычной записи; null, если это не сайт.</returns>
    internal static string? AsSite(string text) => Uri.TryCreate(text, UriKind.Absolute, out var link) && (link.Scheme == Uri.UriSchemeHttps || link.Scheme == Uri.UriSchemeHttp) && link.UserInfo.Length == 0 ? link.AbsoluteUri : null;
}
