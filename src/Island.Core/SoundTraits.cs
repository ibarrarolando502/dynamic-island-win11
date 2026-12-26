namespace Island.Core;

/// <summary>
/// Что Windows знает об устройстве вывода. Сама она наушники от колонок отличает не всегда: воткнутые в гнездо на задней стенке для неё «Динамики», что бы это ни было.
/// </summary>
/// <param name="Name">Полное имя: «Динамики (Realtek(R) Audio)».</param>
/// <param name="Form">Вид по словам драйвера, EndpointFormFactor.</param>
/// <param name="Icon">Значок, с которым его показывает Windows: «%windir%\system32\mmres.dll,-3010». В её параметрах звука его можно сменить.</param>
/// <param name="IsInFront">Воткнуто в гнездо спереди: колонок туда не втыкают.</param>
/// <param name="HasMicrophone">В соседнее гнездо той же карты воткнут и микрофон. Скорее всего, это два провода одной гарнитуры.</param>
public sealed record SoundTraits(string Name, uint Form, string Icon = "", bool IsInFront = false, bool HasMicrophone = false)
{
    const uint Speakers = 1, Line = 2, Headphones = 3, Headset = 5, Display = 9;

    /// <summary>Наушники и гарнитура среди значков звука Windows.</summary>
    static readonly string[] s_icons = [",-3011", ",-3015"];
    static readonly string[] s_words = ["наушник", "гарнитур", "headphone", "headset", "earphone", "earbud", "airpods", "buds"];
    /// <summary>Так Windows зовёт всё, в чём не разобралась.</summary>
    static readonly string[] s_speakers = ["Динамики", "Speakers", "Speaker"], s_headphones = ["Наушники", "Headphones"];

    public bool LooksLikeHeadphones =>
        Form is Headphones or Headset || Array.Exists(s_icons, Icon.EndsWith) || Array.Exists(s_words, word => Name.Contains(word, StringComparison.OrdinalIgnoreCase))
        || Form is Speakers or Line && (IsInFront || HasMicrophone);

    /// <param name="hasBattery">Это ноутбук: динамики в нём свои.</param>
    /// <param name="isHeadphones">Что о нём сказал человек; null — ничего, и остров решает сам.</param>
    public SoundDeviceKind Kind(bool hasBattery, bool? isHeadphones = null) =>
        (isHeadphones ?? LooksLikeHeadphones) ? SoundDeviceKind.Headphones
        : Form == Display ? SoundDeviceKind.Monitor
        : Form == Speakers && hasBattery ? SoundDeviceKind.Laptop
        : SoundDeviceKind.Speakers;

    /// <summary>Имя, под которым его показать. «Динамики», которые оказались наушниками, так и называются, а своё имя, данное в Windows, остаётся.</summary>
    public string NameAs(SoundDeviceKind kind)
    {
        string what = new SoundDevice("", Name, kind).Parts.What;
        string? better = kind == SoundDeviceKind.Headphones ? s_speakers.Contains(what) ? L(s_headphones[0], s_headphones[1]) : null : s_headphones.Contains(what) ? L(s_speakers[0], s_speakers[1]) : null;
        return better is null ? Name : better + Name[(Name.IndexOf(what, StringComparison.Ordinal) + what.Length)..];
    }

    /// <summary>Служебный выход, звука из которого не услышать: через такие Steam передаёт игру на другое устройство и включает их сам.</summary>
    public bool IsTechnical => Name.Contains("Steam Streaming", StringComparison.OrdinalIgnoreCase);
}
