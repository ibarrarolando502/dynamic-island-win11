namespace Island.Core.Files;

/// <summary>Выделенные файлы: щелчки с Ctrl и Shift значат то же, что в проводнике.</summary>
public sealed class Selection
{
    readonly HashSet<string> _chosen = new(StringComparer.OrdinalIgnoreCase);
    string? _anchor; // отсюда Shift тянет выделение

    public int Count => _chosen.Count;
    public bool Contains(string item) => _chosen.Contains(item);

    /// <summary>Добавляет к выделенному или убирает из него.</summary>
    public void Toggle(string item)
    {
        if (!_chosen.Remove(item)) _chosen.Add(item);
        _anchor = item;
    }

    /// <summary>Выделяет всё от прошлого щелчка до этого.</summary>
    /// <param name="keepsOthers">Прежнее выделение остаётся (Ctrl+Shift).</param>
    public void Extend(string item, IReadOnlyList<string> all, bool keepsOthers)
    {
        int to = IndexOf(all, item), from = _anchor is { } anchor && IndexOf(all, anchor) is >= 0 and var known ? known : 0;
        if (to < 0) return;
        if (!keepsOthers) _chosen.Clear();
        for (int i = Math.Min(from, to); i <= Math.Max(from, to); i++) _chosen.Add(all[i]);
        _anchor ??= all[from]; // следующий Shift тянет оттуда же
    }

    public void SelectAll(IReadOnlyList<string> all)
    {
        foreach (string item in all) _chosen.Add(item);
        _anchor = null;
    }

    public void Clear()
    {
        _chosen.Clear();
        _anchor = null;
    }

    /// <summary>Забывает то, чего больше нет.</summary>
    public void Keep(IReadOnlyList<string> all)
    {
        if (_chosen.Count > 0) _chosen.RemoveWhere(item => IndexOf(all, item) < 0);
        if (_anchor is { } anchor && IndexOf(all, anchor) < 0) _anchor = null;
    }

    static int IndexOf(IReadOnlyList<string> all, string item)
    {
        for (int i = 0; i < all.Count; i++)
            if (all[i].Equals(item, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }
}
