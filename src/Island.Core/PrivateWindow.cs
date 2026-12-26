namespace Island.Core;

public enum Privacy
{
    Open,
    /// <summary>Приписка у окна есть, но что она значит, на языке этого браузера остров не знает. Показать такое окно можно, а менять в нём ничего нельзя.</summary>
    Unknown,
    Private,
}

/// <summary>
/// Приватные окна браузеров. Уведомлений в них не бывает, а на сайт там вошли, может быть, под другим именем, поэтому остров их обходит.
/// Узнать такое окно можно только по имени для специальных возможностей: «Telegram Web - Google Chrome (инкогнито)». Но в таких же скобках Chrome пишет и имя профиля, если их несколько.
/// </summary>
public static class PrivateWindow
{
    /// <summary>Слова из всех переводов Chrome. Edge на любом языке пишет одно и то же.</summary>
    const string Words = "InPrivate|Incognito|ማንነትን የማያሳውቅ|التصفح المتخفي|Инкогнито|ছদ্মবেশী|Incògnit|Anonymní režim|Inkognito|anonym|Ανώνυμη περιήγηση|Incógnito|ناشناس|Navigation privée|"
        + "છૂપી|גלישה בסתר|गुप्त|Anonimno|Inkognitó mód|Samaran|In incognito|シークレット モード|ಅದೃಶ್ಯ|시크릿 모드|Inkognito režīms|ആള്\u200Dമാറാട്ടം|Modo anônimo|Navegação anónima|anonimni način|без архивирања|Hali fiche|"
        + "மறைநிலை|అజ్ఞాతంగా|โหมดไม่ระบุตัวตน|Gizli mod|Анонімний перегляд|پوشیدگی|Ẩn danh|无痕|無痕模式";

    /// <summary>Так пишут остальные: Brave, Opera, Яндекс Браузер. Их переводов у острова нет, поэтому довольно и части слова.</summary>
    static readonly string[] s_stems = ["private", "приват", "incognito", "инкогнито"];

    /// <param name="name">Имя окна для специальных возможностей.</param>
    /// <param name="title">Его заголовок. Скобки, которые стоят и в нём, поставил сам сайт.</param>
    /// <param name="program">Файл браузера: у Chrome и Edge незнакомая приписка — это точно имя профиля, и зваться он может даже «Private».</param>
    public static Privacy Of(string name, string title, string program)
    {
        if (name.Length == 0) return Privacy.Unknown;
        string mark = MarkOf(name);
        if (mark.Length == 0 || mark == MarkOf(title)) return Privacy.Open;
        if (Words.Split('|').Contains(mark, StringComparer.OrdinalIgnoreCase)) return Privacy.Private;
        if (program.Equals("chrome.exe", StringComparison.OrdinalIgnoreCase) || program.Equals("msedge.exe", StringComparison.OrdinalIgnoreCase)) return Privacy.Open;
        return Array.Exists(s_stems, stem => mark.Contains(stem, StringComparison.OrdinalIgnoreCase)) ? Privacy.Private : Privacy.Unknown;
    }

    /// <summary>По-русски ли говорит браузер или по-английски. Тогда приватное окно узналось бы, а незнакомая приписка — имя профиля.</summary>
    /// <param name="addressBar">Как он зовёт адресную строку.</param>
    public static bool IsReadable(string addressBar) => addressBar.Contains("адрес", StringComparison.OrdinalIgnoreCase) || addressBar.Contains("address", StringComparison.OrdinalIgnoreCase);

    /// <summary>То, что стоит в скобках в самом конце; скобки бывают и широкие, японские.</summary>
    static string MarkOf(string name)
    {
        name = name.Trim(' ', '\u200E', '\u200F'); // знаки направления письма
        if (name is not [.., ')' or '）']) return "";
        int at = name.LastIndexOfAny(['(', '（']);
        return at < 0 ? "" : name[(at + 1)..^1].Trim(' ', '\u200E', '\u200F');
    }
}
