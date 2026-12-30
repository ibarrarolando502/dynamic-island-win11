namespace Island.Core.Dock;

/// <summary>
/// Закреплённое на своей панели и в своём «Пуске» живёт отдельно от списков самой Windows: менять их другим программам она не даёт, хотя и отвечает «готово».
/// Начинаются свои списки с её, а дальше из Windows приходит только разница с прошлым разом: что закрепили в ней, закрепится и здесь, что открепили — открепится.
/// </summary>
public static class PinnedDiff
{
    /// <param name="seen">Что было закреплено в Windows в прошлый раз; null — ещё не смотрели, и новое всё.</param>
    /// <param name="now">Что закреплено сейчас. Пустой список — это, скорее, неудача, и открепить из-за него всё было бы жестоко.</param>
    public static (string[] Added, string[] Removed) Between(IEnumerable<string>? seen, IReadOnlyCollection<string> now)
    {
        if (now.Count == 0) return ([], []);
        HashSet<string> before = new(seen ?? [], StringComparer.OrdinalIgnoreCase), after = new(now, StringComparer.OrdinalIgnoreCase);
        return ([.. now.Where(its => !before.Contains(its))], [.. before.Where(its => !after.Contains(its))]);
    }
}

/// <summary>Программа, закреплённая на панели.</summary>
/// <param name="Id">Имя, под которым её знают «Пуск» и панель самой Windows.</param>
/// <param name="Launch">Чем её запускают.</param>
/// <param name="File">Её файл, если ярлык запускает его без параметров; иначе пусто.</param>
/// <param name="Alias">Как её зовут собственные окна, если не так, как ярлык: у Steam, например.</param>
public sealed record TaskbarPin(string Id, string Name, string Launch, string File = "", string Alias = "")
{
    /// <summary>Имя, под которым её окна собираются на панели, см. <see cref="AppInfo"/>.</summary>
    public string Shown => Alias.Length > 0 ? Alias : Id;

    public bool IsCalled(string id) => Id.Equals(id, StringComparison.OrdinalIgnoreCase) || Alias.Equals(id, StringComparison.OrdinalIgnoreCase);

    /// <summary>Та же ли это программа. Файл о чём-то говорит, только если одно из имён — всего лишь путь к нему: разные программы с общим файлом называют себя сами.</summary>
    public bool IsSame(TaskbarPin other) => IsCalled(other.Id) || File.Length > 0 && File.Equals(other.File, StringComparison.OrdinalIgnoreCase) && (TaskbarPins.IsByPath(Id) || TaskbarPins.IsByPath(other.Id));
}

/// <summary>Закреплённые программы слева направо.</summary>
public sealed class TaskbarPins
{
    /// <summary>Больше никто не закрепляет, а испорченная запись не должна занять всю память.</summary>
    const int Most = 100;
    const char Gap = '\t';

    readonly List<TaskbarPin> _items;

    /// <param name="lines">То, что вернул в прошлый раз <see cref="Lines"/>.</param>
    /// <param name="seen">То, что вернул <see cref="Seen"/>; null — со списком Windows ещё не сверялись.</param>
    public TaskbarPins(IEnumerable<string> lines, string[]? seen)
    {
        _items = [.. lines.Select(line => line.Split(Gap)).Where(parts => parts is [{ Length: > 0 }, _, { Length: > 0 }, ..]).Select(parts => new TaskbarPin(parts[0], parts[1], parts[2], parts.ElementAtOrDefault(3) ?? "", parts.ElementAtOrDefault(4) ?? "")).DistinctBy(pin => pin.Id, StringComparer.OrdinalIgnoreCase).Take(Most)];
        Seen = seen;
    }

    public IReadOnlyList<TaskbarPin> Items => _items;
    public string[] Lines => [.. _items.Select(pin => string.Join(Gap, pin.Id, pin.Name.Replace(Gap, ' '), pin.Launch, pin.File, pin.Alias))];
    /// <summary>Что было закреплено в самой Windows, когда с ней сверялись.</summary>
    public string[]? Seen { get; private set; }

    int IndexOf(string id) => _items.FindIndex(pin => pin.IsCalled(id));

    /// <summary>Имя у программы — всего лишь путь к файлу: ярлык не сказал другого. Окна такой программы могут назвать её иначе, как Steam, а у остальных имя у ярлыка и окон общее.</summary>
    public static bool IsByPath(string id) => id.StartsWith('{') && id.Contains("}\\") || id.Length > 2 && id[1] == ':' && id[2] == '\\';

    /// <summary>Открыли окно, и зовёт оно свою программу не так, как ярлык. Пока она не открыта, этого имени не узнать, а без него у неё было бы два значка.</summary>
    /// <param name="file">Файл, которым окно само велит запускать свою программу.</param>
    /// <param name="open">Имена всех открытых программ: пока открыта та, что стоит под прежним именем, менять его не на что.</param>
    /// <returns>Имя, под которым она стояла на панели до сих пор; null, если нового ничего нет.</returns>
    public string? Learn(string id, string file, IEnumerable<string> open)
    {
        if (file.Length == 0 || IndexOf(id) >= 0) return null;
        int at = _items.FindIndex(pin => IsByPath(pin.Id) && pin.File.Equals(file, StringComparison.OrdinalIgnoreCase));
        if (at < 0 || _items[at].Alias.Length > 0 && open.Contains(_items[at].Alias, StringComparer.OrdinalIgnoreCase)) return null;
        string shown = _items[at].Shown;
        _items[at] = _items[at] with { Alias = id };
        return shown;
    }

    /// <summary>Имя, под которым стоит на панели закреплённая программа, как бы её ни назвали; null, если она не закреплена. Одни окна программы знают своё имя, а другие, например окошко запуска, — нет.</summary>
    public string? ShownOf(string id) => IndexOf(id) is >= 0 and var at ? _items[at].Shown : null;

    /// <returns>false, если это уже закреплено или запустить её нечем.</returns>
    public bool Add(TaskbarPin pin)
    {
        if (pin.Id.Length == 0 || pin.Launch.Length == 0) return false;
        int at = _items.FindIndex(its => its.IsSame(pin));
        if (at < 0)
        {
            if (_items.Count >= Most) return false;
            _items.Add(pin);
            return true;
        }
        if (_items[at] is var its && its.IsCalled(pin.Id)) return false;
        _items[at] = IsByPath(pin.Id) ? its with { Id = pin.Id, Alias = its.Shown } : its with { Alias = pin.Id }; // та же программа, только названа иначе
        return true;
    }

    /// <summary>Закреплённые встают так, как стоят на панели: их переставили мышью или закрепили ту, что уже стояла среди них.</summary>
    /// <param name="shown">Имена всех программ на ней слева направо. Кого среди них нет, тот остаётся в конце.</param>
    /// <returns>true, если порядок стал другим.</returns>
    public bool Arrange(IReadOnlyList<string> shown)
    {
        TaskbarPin[] sorted = [.. _items.OrderBy(pin => shown.TakeWhile(id => !pin.IsCalled(id)).Count())]; // равные остаются в прежнем порядке
        if (sorted.SequenceEqual(_items)) return false;
        _items.Clear();
        _items.AddRange(sorted);
        return true;
    }

    /// <summary>Программы обновились, и запускают их теперь иначе, см. <see cref="Launches"/>: прежний значок ничего бы не открыл, а рядом встал бы второй. Место за ними остаётся.</summary>
    /// <param name="programs">Всё, что есть в меню «Пуск» сейчас.</param>
    /// <param name="before">Чем запускали всё, что было в нём в прошлый раз.</param>
    /// <param name="isThere">На месте ли она под прежним именем: закрепить можно и ту, которой в «Пуске» нет вовсе.</param>
    /// <returns>true, если это пора записать, см. <see cref="Renewed"/>.</returns>
    public bool Renew(IReadOnlyCollection<Found> programs, IReadOnlySet<string> before, Predicate<TaskbarPin> isThere)
    {
        var known = Launches.Of(programs);
        var renewed = new List<(string, string)>();
        for (int i = 0; i < _items.Count; i++)
        {
            var pin = _items[i];
            if (isThere(pin)) continue;
            string launch = AppCategories.Start + pin.Id; // под этим именем её знает меню «Пуск»
            if (known.Contains(launch) || Launches.Heir(launch, programs.Where(its => IndexOf(AppCategories.NameOf(its.Launch)) < 0), before) is not { } heir) continue;
            _items[i] = pin with
            {
                Id = AppCategories.NameOf(heir.Launch),
                Launch = pin.File.Length == 0 && pin.Launch.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? pin.Launch : heir.Launch, // у ярлыка с параметрами они свои, а обычный мог остаться от прежней версии
                File = pin.File.Length > 0 && Launches.AreAlike(heir.Path, pin.File) ? heir.Path : pin.File,
            };
            renewed.Add((pin.Shown, _items[i].Shown));
        }
        Renewed = renewed;
        return renewed.Count > 0;
    }

    /// <summary>Кого узнали под новым именем в последний раз: под каким каждая стояла на панели и под каким стоит теперь.</summary>
    public IReadOnlyList<(string Before, string Now)> Renewed { get; private set; } = [];

    public bool Remove(string id)
    {
        int at = IndexOf(id);
        if (at >= 0) _items.RemoveAt(at);
        return at >= 0;
    }

    /// <summary>Сверяется со списком самой Windows.</summary>
    /// <returns>true, если с прошлого раза он изменился: тогда всё это пора записать.</returns>
    public bool Meet(IReadOnlyList<TaskbarPin> windows)
    {
        bool isChanged = Trace(windows);
        var (added, removed) = PinnedDiff.Between(Seen, [.. windows.Select(pin => pin.Id)]);
        isChanged |= added.Length > 0 || removed.Length > 0;
        foreach (string id in removed)
            if (IndexOf(id) is >= 0 and var at && !windows.Any(_items[at].IsSame)) _items.RemoveAt(at); // иначе её не открепили, а только назвали иначе
        foreach (string id in added) Add(windows.First(pin => pin.Id == id));
        foreach (var pin in windows) isChanged |= _items.Exists(its => its.IsSame(pin)) && Add(pin); // закреплённую здесь по окну Windows может знать под другим именем: по нему её потом и открепят
        if (isChanged) Seen = [.. windows.Select(pin => pin.Id)];
        return isChanged;
    }

    /// <summary>В Windows закреплённая программа обновилась и зовётся теперь иначе. Её не открепили и не закрепили заново: здесь она остаётся там же, а если здесь её открепили, то откреплена и дальше.</summary>
    /// <returns>true, если такие нашлись, см. <see cref="Renewed"/>.</returns>
    bool Trace(IReadOnlyList<TaskbarPin> windows)
    {
        var renewed = new List<(string, string)>();
        Renewed = renewed;
        if (Seen is null || windows.Count == 0) return false;
        string[] gone = [.. Seen.Where(id => !windows.Any(pin => pin.Id.Equals(id, StringComparison.OrdinalIgnoreCase)))];
        TaskbarPin[] fresh = [.. windows.Where(pin => !Seen.Contains(pin.Id, StringComparer.OrdinalIgnoreCase))];
        bool isFound = false;
        foreach (string id in gone)
        {
            if (fresh.Where(pin => Launches.AreAlike(pin.Id, id)).ToArray() is not [var now] || gone.Count(other => Launches.AreAlike(other, id)) > 1) continue; // которая из них чья, не угадать
            Seen = [.. Seen.Select(its => its == id ? now.Id : its)];
            isFound = true;
            if (IndexOf(id) is not (>= 0 and var at)) continue;
            string shown = _items[at].Shown;
            int other = IndexOf(now.Id);
            if (other >= 0 && other != at) // новую здесь успели закрепить и отдельно: прежняя уже ничего не откроет
            {
                renewed.Add((shown, _items[other].Shown));
                _items[at] = _items[other];
                _items.RemoveAt(other);
                continue;
            }
            _items[at] = _items[at] with { Id = now.Id, Launch = now.Launch, File = now.File };
            renewed.Add((shown, _items[at].Shown));
        }
        return isFound;
    }
}
