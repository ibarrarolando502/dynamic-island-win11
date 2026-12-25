using System.Xml;

namespace Island.Core;

/// <summary>То из разметки уведомления, чего не отдаёт слушатель Windows: он называет только программу и строки текста.</summary>
/// <param name="Face">Картинка отправителя: адрес, каким его записала программа; пусто, если картинки нет. Для неё в разметке есть своё место, «appLogoOverride»: оттуда аватарку берёт и окошко самой Windows.</param>
/// <param name="IsRound">Картинку просят обрезать по кругу.</param>
/// <param name="Source">Приписка под текстом: туда ставят адрес сайта все браузеры, кроме Edge.</param>
/// <param name="IsWaiting">Уведомление висит, пока на него не ответят: звонок, будильник, напоминание.</param>
public sealed record ToastContent(string Face, bool IsRound, string Source, bool IsWaiting)
{
    /// <summary>Под этим именем пишет Edge, за какой бы сайт он ни писал.</summary>
    public const string Edge = "Microsoft.MicrosoftEdge.";

    static readonly string[] s_browsers = [Edge, "MSEdge", "Chrome", "Chromium", "Brave", "Vivaldi", "Opera", "Yandex"];

    public static bool IsBrowser(string app) => s_browsers.Any(browser => app.StartsWith(browser, StringComparison.OrdinalIgnoreCase));

    public static ToastContent Read(string xml)
    {
        string face = "", caller = "", source = "";
        bool isRound = false, isWaiting = false, isOld = false, isSource = false;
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
                    case "toast" when reader.Depth == 0: isWaiting = Has("scenario", "incomingCall") || Has("scenario", "alarm") || Has("scenario", "reminder"); break;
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
        return face.Length > 0 ? new(face, isRound, source, isWaiting) : new(caller, caller.Length > 0, source, isWaiting);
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
    /// <param name="source">Приписка под текстом.</param>
    /// <returns>Пусто, если это обычная программа или браузер пишет от себя.</returns>
    public static string LinkOf(string sender, string source)
    {
        string name = sender[(sender.IndexOf('!') + 1)..];
        if (AsSite(name[(name.LastIndexOf(' ') + 1)..]) is { } own) return own;
        return IsBrowser(sender) && source.Contains('.') && !source.Contains(' ') && AsSite("https://" + source) is { } site ? site : "";

        static string? AsSite(string text) => Uri.TryCreate(text, UriKind.Absolute, out var link) && (link.Scheme == Uri.UriSchemeHttps || link.Scheme == Uri.UriSchemeHttp) && link.UserInfo.Length == 0 ? link.AbsoluteUri : null;
    }
}
