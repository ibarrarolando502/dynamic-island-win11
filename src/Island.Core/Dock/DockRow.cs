namespace Island.Core.Dock;

/// <param name="Number">Которым по счёту его открыли: в списке окна стоят в этом порядке и местами не меняются.</param>
public readonly record struct AppWindow(nint Handle, string Title, int Number = 0);

/// <summary>Место на панели: программа закреплена, работает или и то и другое.</summary>
/// <param name="Windows">Её окна; первое то, с которым работали последним.</param>
/// <param name="IsActive">С её окном сейчас работают.</param>
/// <param name="IsCalling">Она просит внимания.</param>
public sealed record DockApp(AppInfo Info, bool IsPinned, IReadOnlyList<AppWindow> Windows, bool IsActive = false, bool IsCalling = false)
{
    public string Id => Info.Id;
    public bool IsRunning => Windows.Count > 0;
}

/// <summary>
/// Собирает окна в программы и помнит, где какая стоит. Одна программа — одно место, сколько бы окон у неё ни было: узнаются они по её имени (AppUserModelID), а не по самим окнам.
/// Сначала порядок тот же, что у Windows: закреплённые, за ними остальные работающие, в каком порядке их запустили. Дальше его меняют мышью, и место программы за ней остаётся, пока она закреплена или открыто хоть одно её окно.
/// Порядок закреплённых между собой хранит <see cref="TaskbarPins"/>, здесь он только соблюдается; на каком месте среди них стоит программа, которую не закрепляли, помнится, пока работает остров.
/// </summary>
public sealed class DockRow
{
    static readonly StringComparer s_same = StringComparer.OrdinalIgnoreCase;

    readonly List<string> _order = []; // все, кто сейчас на панели, слева направо
    bool _knowsPins;

    /// <summary>Имена всех программ на панели слева направо.</summary>
    public IReadOnlyList<string> Order => _order;
    /// <summary>Закреплённые в этом ряду уже стоят. Пока их ещё читают, об их порядке он ничего не говорит.</summary>
    public bool KnowsPins => _knowsPins;

    /// <param name="pins">Закреплённые в своём порядке; null — их ещё не прочитали. Тогда всё стоит на местах лишь временно, и закреплённые встанут впереди.</param>
    /// <param name="windows">Окна: чем раньше, тем позже с ним работали.</param>
    /// <param name="active">Окно, с которым работают сейчас.</param>
    /// <param name="calling">Окна, которые просят внимания.</param>
    public IReadOnlyList<DockApp> Arrange(IReadOnlyList<AppInfo>? pins, IReadOnlyList<(AppInfo App, AppWindow Window)> windows, nint active, IReadOnlySet<nint> calling)
    {
        var groups = new Dictionary<string, List<AppWindow>>(s_same);
        var infos = new Dictionary<string, AppInfo>(s_same);
        foreach (var (app, window) in windows)
        {
            if (!groups.TryGetValue(app.Id, out var its)) (groups[app.Id], infos[app.Id]) = (its = [], app);
            its.Add(window);
        }
        AppInfo[] pinned = [.. (pins ?? []).DistinctBy(pin => pin.Id, s_same)];
        var known = pinned.ToDictionary(pin => pin.Id, s_same);

        // Новые приходят и пачкой: при запуске панели открыто уже всё. Нижнее окно, скорее всего, открыли раньше.
        Settle([.. pinned.Select(pin => pin.Id)], windows.Reverse().Select(its => its.App.Id), isRunning: groups.ContainsKey);
        if (pins is not null && !_knowsPins)
        {
            _knowsPins = true;
            string[] others = [.. _order.Where(id => !known.ContainsKey(id))];
            _order.Clear();
            _order.AddRange([.. pinned.Select(pin => pin.Id), .. others]);
        }
        return [.. _order.Select(id => known.TryGetValue(id, out var pin) ? Describe(pin, isPinned: true) : Describe(infos[id], isPinned: false))];

        DockApp Describe(AppInfo app, bool isPinned)
        {
            IReadOnlyList<AppWindow> its = groups.GetValueOrDefault(app.Id) ?? [];
            return new(app, isPinned, its, its.Any(window => window.Handle == active), its.Any(window => calling.Contains(window.Handle)));
        }
    }

    /// <summary>Кто остался, остаётся на своём месте: и тот, кого открепили, а он ещё открыт, и открытый, которого закрепили.</summary>
    void Settle(string[] pins, IEnumerable<string> running, Predicate<string> isRunning)
    {
        _order.RemoveAll(id => !isRunning(id) && !pins.Contains(id, s_same));
        for (int i = 0; i < pins.Length; i++)
            if (IndexOf(pins[i]) < 0) _order.Insert(i == 0 ? 0 : IndexOf(pins[i - 1]) + 1, pins[i]); // новая встаёт за той, что закреплена перед ней
        // Места остаются за закреплёнными, а кто из них на каком, решает их собственный порядок.
        int next = 0;
        for (int i = 0; i < _order.Count; i++) if (pins.Contains(_order[i], s_same)) _order[i] = pins[next++];
        foreach (string id in running) if (IndexOf(id) < 0) _order.Add(id);
    }

    int IndexOf(string id) => _order.FindIndex(its => s_same.Equals(its, id));

    /// <summary>Программу стали звать иначе: закреплённую узнали по окну. Место за ней остаётся. А если под новым именем она уже успела встать и отдельно, второго места у неё больше нет.</summary>
    public void Rename(string before, string now)
    {
        int at = IndexOf(before), other = IndexOf(now);
        if (at < 0) return;
        _order[at] = now;
        if (other >= 0 && other != at) _order.RemoveAt(other);
    }

    /// <summary>Переставляет программу на это место, остальные сдвигаются.</summary>
    /// <param name="place">Каким по счёту слева ей теперь стоять.</param>
    /// <returns>false, если такой на панели нет или стоит она там же.</returns>
    public bool Move(string id, int place)
    {
        int from = IndexOf(id);
        place = Math.Clamp(place, 0, Math.Max(0, _order.Count - 1));
        if (from < 0 || from == place) return false;
        id = _order[from];
        _order.RemoveAt(from);
        _order.Insert(place, id);
        return true;
    }
}
