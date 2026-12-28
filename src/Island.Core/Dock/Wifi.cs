using System.Security;
using System.Text;

namespace Island.Core.Dock;

/// <summary>Что нужно, чтобы войти в сеть.</summary>
public enum WifiLock
{
    /// <summary>Ничего: она открыта всем.</summary>
    Open,
    Password,
    /// <summary>То, с чем справляется только сама Windows: учётная запись организации с именем и сертификатом или защита, какой давно не пользуются.</summary>
    Windows,
}

/// <summary>Сеть Wi-Fi: слышна сейчас, запомнена раньше или и то и другое.</summary>
/// <param name="Id">Одно и то же, пока сеть остаётся собой, см. <see cref="WifiList"/>.</param>
/// <param name="Bars">Уровень сигнала, 1..4; 0 — сейчас её не слышно или Windows о нём не говорит.</param>
/// <param name="IsKnown">К ней уже подключались, и пароль Windows помнит.</param>
public sealed record WifiNetwork(string Id, string Name, int Bars, WifiLock Lock, bool IsKnown, bool IsConnected);

/// <summary>Чем кончилась попытка подключиться.</summary>
public enum WifiTrouble
{
    /// <summary>Пароль не подошёл.</summary>
    Password,
    /// <summary>Сеть не ответила: далеко или выключена.</summary>
    Silence,
    Other,
}

/// <param name="Id">К какой сети подключаются.</param>
/// <param name="Trouble">null, пока подключаются.</param>
public readonly record struct WifiAttempt(string Id, WifiTrouble? Trouble);

/// <summary>Сети Wi-Fi: какие есть, к какой подключиться.</summary>
public interface IWifiService
{
    /// <summary>Сначала та, к которой подключены, потом знакомые, потом остальные, по силе сигнала. Пусто, пока за сетями не следят.</summary>
    IReadOnlyList<WifiNetwork> Items { get; }
    /// <summary>Windows уже ответила, и если сетей нет, то их нет действительно.</summary>
    bool IsReady { get; }
    /// <summary>
    /// Называет ли Windows сети вокруг. По ним можно узнать, где стоит компьютер, поэтому говорит она о них только тем, кому разрешено знать местоположение.
    /// Без разрешения в списке остаются знакомые сети.
    /// </summary>
    bool CanLook { get; }
    /// <summary>null, если никуда сейчас не подключаются.</summary>
    WifiAttempt? Attempt { get; }
    event Action? Changed;

    /// <summary>Карточку открыли или закрыли. Пока она открыта, список готов: до страницы один щелчок.</summary>
    void Watch(bool isOn);
    /// <summary>Открыта сама страница, и сети пора искать.</summary>
    void Search(bool isOn);
    /// <param name="password">null, если его Windows помнит или он не нужен.</param>
    void Connect(WifiNetwork network, string? password);
    /// <summary>О прошлой неудаче больше не напоминает.</summary>
    void Forgive();
    void Disconnect();
    /// <summary>Забывает сеть вместе с паролем.</summary>
    void Forget(WifiNetwork network);
    /// <summary>Просит разрешения узнать, какие сети вокруг.</summary>
    void AskToLook();
}

/// <summary>Строка из ответа Windows. Одну и ту же сеть она называет и дважды: саму по себе и вместе с тем, что о ней помнит.</summary>
/// <param name="Ssid">Имя, как его передаёт точка доступа: байты в шестнадцатеричной записи.</param>
/// <param name="Quality">Сила сигнала, 0..100.</param>
/// <param name="Auth">Чем сеть защищена: DOT11_AUTH_ALGORITHM.</param>
/// <param name="Cipher">Чем шифрует: DOT11_CIPHER_ALGORITHM.</param>
/// <param name="Profile">Под каким именем Windows её помнит; пусто, если не помнит.</param>
public readonly record struct SeenNetwork(string Ssid, int Quality, int Auth, int Cipher, string Profile, bool IsConnected);

/// <summary>Как из ответов Windows получается список.</summary>
public static class WifiList
{
    /// <summary>Знакомую сеть, которой сейчас не слышно, узнают по имени, под которым её помнит Windows.</summary>
    const string Known = "?";

    /// <param name="seen">Что слышно вокруг; null, если Windows об этом не говорит.</param>
    /// <param name="profiles">Имена всех сетей, которые она помнит.</param>
    /// <param name="current">Имя, под которым помнит ту, к которой подключены; пусто, если ни к какой.</param>
    /// <param name="order">Как строки стояли в прошлый раз: под курсором они не прыгают, а новые встают в конец.</param>
    public static IReadOnlyList<WifiNetwork> Arrange(IEnumerable<SeenNetwork>? seen, IReadOnlyCollection<string> profiles, string current, IReadOnlyList<string> order)
    {
        List<WifiNetwork> all = [];
        if (seen is null)
            all.AddRange(profiles.Select(name => new WifiNetwork(Known + name, name, 0, WifiLock.Password, IsKnown: true, name == current)));
        else
            foreach (var its in seen.Where(its => its.Ssid.Length > 0).GroupBy(IdOf)) // без имени — спрятанная: подключаться к ней не к чему
            {
                var best = its.MaxBy(one => one.Quality);
                string name = NameOf(best.Ssid);
                if (name.Length == 0) continue;
                all.Add(new(its.Key, name, BarsOf(best.Quality), LockOf(best), its.Any(one => one.Profile.Length > 0), its.Any(one => one.IsConnected)));
            }
        // Одно имя бывает у разных сетей, и порядок у них свой: по защите.
        var sorted = all.OrderByDescending(its => its.IsConnected).ThenByDescending(its => its.IsKnown).ThenByDescending(its => its.Bars).ThenBy(its => its.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(its => its.Lock).ToList();
        if (order.Count == 0) return sorted;
        var places = order.Select((id, i) => (id, i)).ToDictionary(its => its.id, its => its.i);
        return [.. sorted.OrderByDescending(its => its.IsConnected).ThenBy(its => places.GetValueOrDefault(its.Id, int.MaxValue))];
    }

    /// <summary>Под одним именем и с одной защитой сеть одна, сколько бы точек доступа её ни раздавало.</summary>
    public static string IdOf(SeenNetwork its) => $"{its.Ssid} {LockOf(its)}";

    /// <summary>Под каким именем запомнить новую сеть. Имена у Windows не повторяются, а сети с одинаковым бывают: чужую, которую уже помнят, трогать нельзя.</summary>
    /// <param name="profiles">Что уже занято.</param>
    public static string FreeName(string name, IReadOnlyCollection<string> profiles)
    {
        if (!profiles.Contains(name)) return name;
        for (int i = 2; ; i++) if (!profiles.Contains($"{name} {i}")) return $"{name} {i}";
    }

    /// <summary>Обычно имя записано в UTF-8. У старых точек доступа встречаются и другие кодировки: такое имя видно хотя бы частью.</summary>
    public static string NameOf(string ssid) => Encoding.UTF8.GetString(Convert.FromHexString(ssid)).Trim('\0', ' ');

    public static int BarsOf(int quality) => quality >= 75 ? 4 : quality >= 50 ? 3 : quality >= 25 ? 2 : 1;

    const int OpenAuth = 1, WpaPsk = 4, Wpa2Psk = 7, Wpa3Sae = 9, Owe = 10;
    const int NoCipher = 0;

    public static WifiLock LockOf(SeenNetwork its) => its.Auth switch
    {
        OpenAuth when its.Cipher == NoCipher => WifiLock.Open,
        Owe => WifiLock.Open,
        WpaPsk or Wpa2Psk or Wpa3Sae => WifiLock.Password,
        _ => WifiLock.Windows,
    };

    /// <summary>Что не похоже на пароль, до Windows и не доходит.</summary>
    /// <returns>Можно ли с ним пробовать.</returns>
    public static bool IsPassword(string text) => text.Length is >= 8 and <= 63 && text.All(letter => letter is >= ' ' and <= '~') || IsKey(text);

    /// <summary>Вместо пароля дают и сам ключ: 64 шестнадцатеричных знака.</summary>
    static bool IsKey(string text) => text.Length == 64 && text.All(char.IsAsciiHexDigit);

    /// <summary>То, что Windows запомнит о новой сети. Сама она потом подключается только к той, у которой есть пароль: под именем открытой может прятаться чужая.</summary>
    /// <param name="password">null у открытой.</param>
    /// <param name="title">Под каким именем её запомнить.</param>
    /// <returns>null, если такие сети она подключает сама.</returns>
    public static string? ProfileOf(SeenNetwork its, string? password, string title)
    {
        var (auth, cipher) = its.Auth switch
        {
            OpenAuth when its.Cipher == NoCipher => ("open", "none"),
            Owe => ("OWE", "AES"),
            WpaPsk => ("WPAPSK", its.Cipher == 2 ? "TKIP" : "AES"),
            Wpa2Psk => ("WPA2PSK", its.Cipher == 2 ? "TKIP" : "AES"),
            Wpa3Sae => ("WPA3SAE", "AES"),
            _ => ("", ""),
        };
        bool isOpen = LockOf(its) == WifiLock.Open;
        if (auth.Length == 0 || !isOpen && password is null) return null;
        string name = SecurityElement.Escape(NameOf(its.Ssid));
        string key = isOpen ? "" : $"<sharedKey><keyType>{(IsKey(password!) ? "networkKey" : "passPhrase")}</keyType><protected>false</protected><keyMaterial>{SecurityElement.Escape(password)}</keyMaterial></sharedKey>";
        // Точка доступа, которая понимает и прежнюю защиту, и новую, называет себя новой, а пускает по любой.
        string both = its.Auth == Wpa3Sae ? """<transitionMode xmlns="http://www.microsoft.com/networking/WLAN/profile/v4">true</transitionMode>""" : "";
        return $"""<?xml version="1.0"?><WLANProfile xmlns="http://www.microsoft.com/networking/WLAN/profile/v1"><name>{SecurityElement.Escape(title)}</name><SSIDConfig><SSID><hex>{its.Ssid}</hex><name>{name}</name></SSID></SSIDConfig><connectionType>ESS</connectionType><connectionMode>{(isOpen ? "manual" : "auto")}</connectionMode><MSM><security><authEncryption><authentication>{auth}</authentication><encryption>{cipher}</encryption><useOneX>false</useOneX>{both}</authEncryption>{key}</security></MSM></WLANProfile>""";
    }
}
