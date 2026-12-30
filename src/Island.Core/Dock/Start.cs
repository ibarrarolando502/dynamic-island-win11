namespace Island.Core.Dock;

/// <summary>Кто за компьютером.</summary>
/// <param name="Mail">Почта записи Майкрософт или имя рабочей; пусто, если запись местная, а null — ещё не узнали.</param>
public sealed record StartUser(string Name, string? Mail);

/// <summary>Что делают с самим компьютером внизу «Пуска».</summary>
public enum PowerAction { Lock, SignOut, Sleep, Hibernate, Restart, ShutDown, UpdateAndRestart, UpdateAndShutDown }

/// <summary>Программы под одной буквой.</summary>
public sealed record StartLetter(char Letter, IReadOnlyList<Found> Items);

/// <summary>Папка в «Пуске».</summary>
/// <param name="Id">Номер, а у двух, которые есть всегда, имя их категории.</param>
/// <param name="Name">Как её назвал человек. У тех двух пусто: их имя зависит от языка острова.</param>
public readonly record struct StartFolder(string Id, string Name = "")
{
    /// <summary>Завёл её человек: такую можно переименовать и удалить.</summary>
    public bool IsOwn => Name.Length > 0;
}

/// <summary>Всё, что лежит в одной папке, по буквам.</summary>
public sealed record StartGroup(StartFolder Folder, IReadOnlyList<StartLetter> Letters);

/// <summary>Все программы по алфавиту: сначала те, что начинаются с цифры или знака, потом латиница, потом кириллица, как и у самой Windows.</summary>
public static class StartList
{
    const char Other = '#';

    /// <summary>Буква, под которой программа стоит.</summary>
    public static char LetterOf(string name)
    {
        char letter = name.Length > 0 ? Fold(name[0]) : ' ';
        return char.IsLetter(letter) ? char.ToUpperInvariant(letter) : Other;
    }

    static char Fold(char letter) => char.ToLowerInvariant(letter) is var its && its == 'ё' ? 'е' : its;

    public static IReadOnlyList<StartLetter> Group(IEnumerable<Found> programs) =>
        [.. programs.DistinctBy(its => its.Launch, StringComparer.OrdinalIgnoreCase).GroupBy(its => LetterOf(its.Name)).OrderBy(all => all.Key == Other ? '\0' : all.Key)
            .Select(all => new StartLetter(all.Key, [.. all.OrderBy(its => string.Concat(its.Name.Select(Fold)), StringComparer.Ordinal)]))];
}

/// <summary>То, чем программу запускают. У иных прямо в пути стоит номер версии: «…\Hotspot Shield\12.18.0\bin\hsscp.exe», и после обновления это уже другая строка.</summary>
public static class Launches
{
    /// <summary>Кем стала программа, которой в меню «Пуск» под прежним именем больше нет.</summary>
    /// <param name="programs">Среди кого искать.</param>
    /// <param name="before">Чем запускали всё, что было в прошлый раз. Кто уже тогда стоял рядом, тот не преемник: пока программа обновляется, её на минуту нет, и место досталось бы соседней версии. Но если её не было и тогда, ждать больше некого.</param>
    /// <returns>null, если её просто удалили или похожих несколько: гадать нельзя.</returns>
    public static Found? Heir(string launch, IEnumerable<Found> programs, IReadOnlySet<string> before)
    {
        string bare = Bare(launch);
        if (bare == launch) return null; // номера в ней нет
        bool isLongGone = !before.Contains(launch);
        Found[] all = [.. programs.Where(its => (isLongGone || !before.Contains(its.Launch)) && IsAlike(its.Launch, bare)).Take(2)];
        return all is [var only] ? only : null;
    }

    /// <summary>Отличаются ли эти строки только номером версии.</summary>
    public static bool AreAlike(string one, string other) => IsAlike(one, Bare(other));
    static bool IsAlike(string launch, string bare) => Bare(launch).Equals(bare, StringComparison.OrdinalIgnoreCase);
    /// <summary>Чем запускают эти программы: регистр букв значения не имеет.</summary>
    public static HashSet<string> Of(IEnumerable<Found> programs) => programs.Select(its => its.Launch).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Та же строка, где на месте номера версии стоит решётка. Номер — это числа через точку или черту: одиночное, как в «x64», бывает и частью имени.</summary>
    static string Bare(string launch)
    {
        var bare = new System.Text.StringBuilder(launch.Length);
        for (int i = 0, end; i < launch.Length; i = end)
        {
            for (end = i; end < launch.Length && (char.IsAsciiDigit(launch[end]) || end > i && launch[end] is '.' or '_' && end + 1 < launch.Length && char.IsAsciiDigit(launch[end + 1])); end++) { }
            if (end == i) bare.Append(launch[end++]);
            else if (launch.AsSpan(i, end - i).IndexOfAny('.', '_') >= 0) bare.Append('#');
            else bare.Append(launch, i, end - i);
        }
        return bare.ToString();
    }
}

/// <summary>
/// Папки «Пуска». Две есть всегда, и по ним программы разложены сами, см. <see cref="AppCategories"/>; остальные заводит человек. Программа лежит ровно в одной, и помнится только то, что он переложил: правило для остальных может стать и умнее.
/// </summary>
public sealed class StartFolders
{
    /// <summary>Столько папок можно завести: имена должны поместиться и над списком, и в меню программы.</summary>
    public const int Most = 12;
    const int MaxName = 40, MostMoved = 1000;
    const char Gap = '\t';

    static readonly StartFolder[] s_given = [.. Enum.GetValues<AppCategory>().Select(its => new StartFolder($"{its}"))];

    readonly List<StartFolder> _own = [];
    readonly Dictionary<string, string> _moved = new(StringComparer.OrdinalIgnoreCase); // чем запускают программу и в какую папку её положили

    /// <param name="lines">То, что вернул в прошлый раз <see cref="Lines"/>.</param>
    public StartFolders(IEnumerable<string> lines)
    {
        foreach (string line in lines)
        {
            if (line.Split(Gap) is not [var id, var name, .. var programs]) continue;
            if (!s_given.Contains(new(id)))
            {
                if (!IsNumber(id) || Has(id) || !CanAdd || Clean(name) is not { Length: > 0 } its) continue;
                _own.Add(new(id, its));
            }
            foreach (string program in programs.Where(its => its.Length > 0).Take(MostMoved - _moved.Count)) _moved.TryAdd(program, id);
        }
    }

    /// <summary>Строка на папку: номер, имя и чем запускают то, что в неё положили.</summary>
    public string[] Lines => [.. All.Select(folder => (Folder: folder, Programs: _moved.Where(its => its.Value == folder.Id).Select(its => its.Key).ToArray())).Where(its => its.Folder.IsOwn || its.Programs.Length > 0)
        .Select(its => string.Join(Gap, [its.Folder.Id, its.Folder.Name, .. its.Programs]))];

    /// <summary>Сначала те две, потом свои, в том порядке, в котором их заводили.</summary>
    public IReadOnlyList<StartFolder> All => [.. s_given, .. _own];
    public bool CanAdd => _own.Count < Most;
    bool Has(string id) => All.Any(its => its.Id == id);

    /// <summary>В какой папке программа лежит.</summary>
    public string Of(Found item) => _moved.GetValueOrDefault(item.Launch) ?? $"{item.Category}";

    /// <returns>null, если имени нет или папок уже слишком много.</returns>
    public StartFolder? Add(string name)
    {
        name = Clean(name);
        if (name.Length == 0 || !CanAdd) return null;
        var folder = new StartFolder($"{Enumerable.Range(1, Most).First(number => !Has($"{number}"))}", name);
        _own.Add(folder);
        return folder;
    }

    public bool Rename(string id, string name)
    {
        int at = _own.FindIndex(its => its.Id == id);
        name = Clean(name);
        if (at < 0 || name.Length == 0 || name == _own[at].Name) return false;
        _own[at] = new(id, name);
        return true;
    }

    /// <summary>Убирает папку. Программы из неё возвращаются туда, где лежали бы сами.</summary>
    public bool Remove(string id)
    {
        if (_own.RemoveAll(its => its.Id == id) == 0) return false;
        foreach (string program in _moved.Where(its => its.Value == id).Select(its => its.Key).ToArray()) _moved.Remove(program);
        return true;
    }

    /// <returns>false, если она уже там или такой папки нет.</returns>
    public bool Put(Found item, string id)
    {
        if (!Has(id) || Of(item) == id || _moved.Count >= MostMoved && !_moved.ContainsKey(item.Launch)) return false;
        if (id == $"{item.Category}") _moved.Remove(item.Launch);
        else _moved[item.Launch] = id;
        return true;
    }

    /// <summary>Программа обновилась, и запускают её теперь иначе, см. <see cref="Launches"/>. В своей папке она остаётся.</summary>
    /// <param name="programs">Всё, что есть в меню «Пуск» сейчас.</param>
    /// <param name="before">И то, что было в нём в прошлый раз.</param>
    /// <returns>true, если это пора записать.</returns>
    public bool Renew(IReadOnlyCollection<Found> programs, IReadOnlySet<string> before)
    {
        var known = Launches.Of(programs);
        bool isChanged = false;
        foreach (var (launch, id) in _moved.Where(its => !known.Contains(its.Key)).ToArray())
        {
            if (Launches.Heir(launch, programs.Where(its => !_moved.ContainsKey(its.Launch)), before) is not { } heir) continue; // её удалили, или она как раз обновляется и скоро вернётся
            _moved.Remove(launch);
            if (id != $"{heir.Category}") _moved[heir.Launch] = id;
            isChanged = true;
        }
        return isChanged;
    }

    /// <summary>Раскладывает программы по папкам, а в них по буквам. Пустой бывает только своя: в неё ещё положат.</summary>
    public IReadOnlyList<StartGroup> Sort(IReadOnlyCollection<Found> programs)
    {
        if (programs.Count == 0) return []; // их ещё не прочитали
        var parts = programs.ToLookup(Of);
        return [.. All.Where(folder => folder.IsOwn || parts.Contains(folder.Id)).Select(folder => new StartGroup(folder, StartList.Group(parts[folder.Id])))];
    }

    static bool IsNumber(string id) => int.TryParse(id, out int number) && number > 0 && $"{number}" == id;

    static string Clean(string name)
    {
        name = string.Join(' ', string.Concat(name.Select(its => char.IsControl(its) ? ' ' : its)).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return name.Length <= MaxName ? name : name[..(char.IsHighSurrogate(name[MaxName - 1]) ? MaxName - 1 : MaxName)].TrimEnd();
    }
}

/// <summary>Закреплённые в «Пуске», в том порядке, в котором их расставили.</summary>
/// <param name="lines">То, что вернул в прошлый раз <see cref="Lines"/>.</param>
public sealed class StartPins(IEnumerable<string> lines)
{
    /// <summary>Больше никто не закрепляет, а испорченная запись не должна занять всю память.</summary>
    const int Most = 200;

    readonly List<Found> _items = [.. lines.Select(FoundLine.Read).OfType<Found>().Take(Most)];

    public string[] Lines => [.. _items.Select(FoundLine.Write)];
    public IReadOnlyList<Found> Items => _items;

    public int IndexOf(Found item) => _items.FindIndex(its => its.Launch.Equals(item.Launch, StringComparison.OrdinalIgnoreCase));
    public bool Has(Found item) => IndexOf(item) >= 0;

    /// <returns>false, если это уже закреплено.</returns>
    public bool Add(Found item)
    {
        if (Has(item) || _items.Count >= Most) return false;
        _items.Add(item with { At = null, Size = 0 });
        return true;
    }

    public bool Remove(Found item) => _items.RemoveAll(its => its.Launch.Equals(item.Launch, StringComparison.OrdinalIgnoreCase)) > 0;

    /// <summary>Переставляет на это место, остальные сдвигаются.</summary>
    public bool Move(Found item, int place)
    {
        int from = IndexOf(item);
        place = Math.Clamp(place, 0, _items.Count - 1);
        if (from < 0 || from == place) return false;
        var its = _items[from];
        _items.RemoveAt(from);
        _items.Insert(place, its);
        return true;
    }

    /// <summary>Программу поставили заново, переименовали или обновили, см. <see cref="Launches"/>: имя и всё прочее берётся из нынешнего списка, а место остаётся.</summary>
    /// <param name="before">Чем запускали всё, что было в списке в прошлый раз.</param>
    public bool Renew(IReadOnlyCollection<Found> programs, IReadOnlySet<string> before)
    {
        bool isChanged = false;
        var known = Launches.Of(programs);
        for (int i = 0; i < _items.Count; i++)
        {
            if (known.Contains(_items[i].Launch) || Launches.Heir(_items[i].Launch, programs.Where(its => !Has(its)), before) is not { } heir) continue;
            _items[i] = heir;
            isChanged = true;
        }
        foreach (var its in programs)
        {
            int at = IndexOf(its);
            if (at < 0 || _items[at] == its) continue;
            _items[at] = its;
            isChanged = true;
        }
        return isChanged;
    }
}
