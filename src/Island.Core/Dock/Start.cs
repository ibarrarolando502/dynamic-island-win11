namespace Island.Core.Dock;

/// <summary>Кто за компьютером.</summary>
/// <param name="Mail">Почта записи Майкрософт или имя рабочей; пусто, если запись местная, а null — ещё не узнали.</param>
public sealed record StartUser(string Name, string? Mail);

/// <summary>Что делают с самим компьютером внизу «Пуска».</summary>
public enum PowerAction { Lock, SignOut, Sleep, Hibernate, Restart, ShutDown, UpdateAndRestart, UpdateAndShutDown }

/// <summary>Программы под одной буквой.</summary>
public sealed record StartLetter(char Letter, IReadOnlyList<Found> Items);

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

    /// <summary>Программу поставили заново или переименовали: имя и всё прочее берётся из нынешнего списка, а место остаётся.</summary>
    public bool Renew(IEnumerable<Found> programs)
    {
        bool isChanged = false;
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
