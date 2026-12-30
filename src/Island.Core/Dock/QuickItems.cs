namespace Island.Core.Dock;

/// <summary>Из чего собирают карточку звука и сети: плитки, которые нажимают, а под ними полосы. В этом порядке всё и предлагается.</summary>
public enum QuickItem
{
    Wifi, Bluetooth, Airplane, Quiet, NightLight, Hotspot, Microphone, Cast, Project, Captions, Screenshot,
    Brightness, Volume, Battery,
}

/// <summary>
/// Что человек оставил на карточке и в каком порядке. Переставляют плитки; полосы под ними стоят всегда одинаково: до ползунков от панели должно быть близко.
/// Помнится и то, что он убрал. Поэтому о том, чего в записи нет совсем, известно, что оно новое, и придёт оно таким, каким задумано, а не спрятанным или показанным за компанию с остальным.
/// </summary>
public sealed class QuickChoice
{
    const char Hidden = '-';

    static readonly QuickItem[] s_all = Enum.GetValues<QuickItem>();
    /// <summary>То, что было уже в выпуске 1.0.11: он помнит только, показано ли оно.</summary>
    static readonly QuickItem[] s_older = [QuickItem.Wifi, QuickItem.Bluetooth, QuickItem.Quiet, QuickItem.Microphone, QuickItem.Brightness, QuickItem.Volume, QuickItem.Battery];

    readonly List<QuickItem> _tiles = [], _strips = [];

    /// <param name="lines">То, что вернул в прошлый раз <see cref="Lines"/>. Незнакомое, повторы и мусор пропускаются.</param>
    /// <param name="older">Запись прежних выпусков, см. <see cref="OlderLines"/>: по ней карточка собирается, пока своей ещё нет. Меняются обе вместе, и если они разошлись, значит, человек возвращался к прежнему выпуску и правил карточку там: последнее слово за ним.</param>
    public QuickChoice(IEnumerable<string> lines, IEnumerable<string>? older = null)
    {
        var known = new Dictionary<QuickItem, bool>();
        foreach (string line in lines)
            if (Parse(line.TrimStart(Hidden)) is { } item && known.TryAdd(item, !line.StartsWith(Hidden)) && known[item]) ListOf(item).Add(item);
        var was = new Dictionary<QuickItem, bool>();
        foreach (string line in older ?? [])
            if (line.Split('=') is [var name, "0" or "1"] parts && Parse(name) is { } item) was[item] = parts[1] == "1";
        bool isOwn = known.Count > 0;
        if (!isOwn) known = was;
        foreach (var item in s_all)
            if (!ListOf(item).Contains(item) && (known.TryGetValue(item, out bool isShown) ? isShown : IsUsual(item))) ListOf(item).Add(item);
        _strips.Sort();
        if (isOwn && older is not null) foreach (var item in s_older) this[item] = was.TryGetValue(item, out bool isLeft) ? isLeft : IsUsual(item);
    }

    static QuickItem? Parse(string name) => Enum.TryParse(name, out QuickItem item) && Enum.IsDefined(item) && $"{item}" == name ? item : null;

    /// <summary>Плитка это или полоса.</summary>
    public static bool IsTile(QuickItem item) => item < QuickItem.Brightness;
    List<QuickItem> ListOf(QuickItem item) => IsTile(item) ? _tiles : _strips;

    /// <summary>Сначала на карточке то, что было и в быстрых настройках Windows. Остальное ждёт, пока его попросят.</summary>
    static bool IsUsual(QuickItem item) => item is QuickItem.Wifi or QuickItem.Bluetooth || !IsTile(item);

    /// <summary>Плитки, которые оставлены, в своём порядке.</summary>
    public IReadOnlyList<QuickItem> Tiles => _tiles;

    /// <summary>Оставлено ли это на карточке. Плитка, которую добавляют, встаёт последней.</summary>
    public bool this[QuickItem item]
    {
        get => ListOf(item).Contains(item);
        set
        {
            var list = ListOf(item);
            if (value == list.Contains(item)) return;
            if (value) list.Add(item);
            else list.Remove(item);
            _strips.Sort();
        }
    }

    /// <summary>Переставляет плитку на место другой, остальные сдвигаются.</summary>
    /// <returns>false, если обе не на карточке или это она же.</returns>
    public bool Move(QuickItem tile, QuickItem place)
    {
        int from = _tiles.IndexOf(tile), to = _tiles.IndexOf(place);
        if (from < 0 || to < 0 || from == to) return false;
        _tiles.RemoveAt(from);
        _tiles.Insert(to, tile);
        return true;
    }

    public bool IsChanged => !_tiles.Concat(_strips).SequenceEqual(s_all.Where(IsUsual));

    public void Reset()
    {
        _tiles.Clear();
        _strips.Clear();
        foreach (var item in s_all.Where(IsUsual)) ListOf(item).Add(item);
    }

    /// <summary>«Bluetooth», «Wifi», «Volume», «-Quiet»: сначала то, что показано, по порядку, а с чертой впереди — то, что убрано.</summary>
    public string[] Lines => IsChanged ? [.. _tiles.Concat(_strips).Select(item => $"{item}"), .. s_all.Where(item => !this[item]).Select(item => $"{Hidden}{item}")] : [];

    /// <summary>То же для прежних выпусков: «Microphone=1», «Battery=0». Человек, который пробовал новый, вернётся к прежнему и найдёт там свою карточку.</summary>
    public string[] OlderLines => [.. s_older.Where(item => this[item] != IsUsual(item)).Select(item => $"{item}={(this[item] ? 1 : 0)}")];
}
