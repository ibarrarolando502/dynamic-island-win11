namespace Island.Core.Dock;

/// <summary>Из чего состоит карточка звука и сети, в том порядке, в каком оно на ней стоит.</summary>
public enum QuickItem { Wifi, Bluetooth, Quiet, Microphone, Brightness, Volume, Battery }

/// <summary>
/// Что из этого человек оставил. Помнится только то, что он поменял: новое придёт к нему таким, каким задумано, а не спрятанным или показанным за компанию с остальным.
/// </summary>
/// <param name="lines">То, что вернул в прошлый раз <see cref="Lines"/>.</param>
public sealed class QuickChoice(IEnumerable<string> lines)
{
    readonly Dictionary<QuickItem, bool> _changed = Read(lines);

    public bool this[QuickItem item]
    {
        get => _changed.GetValueOrDefault(item, IsUsual(item));
        set
        {
            if (value == IsUsual(item)) _changed.Remove(item);
            else _changed[item] = value;
        }
    }

    /// <summary>Сначала на карточке то, что было и в быстрых настройках Windows. Остальное ждёт, пока его попросят.</summary>
    static bool IsUsual(QuickItem item) => item is not (QuickItem.Quiet or QuickItem.Microphone);

    public bool IsChanged => _changed.Count > 0;
    public void Reset() => _changed.Clear();

    /// <summary>«Microphone=1», «Battery=0».</summary>
    public string[] Lines => [.. _changed.OrderBy(its => its.Key).Select(its => $"{its.Key}={(its.Value ? 1 : 0)}")];

    static Dictionary<QuickItem, bool> Read(IEnumerable<string> lines)
    {
        var changed = new Dictionary<QuickItem, bool>();
        foreach (string line in lines)
            if (line.Split('=') is [var name, "0" or "1"] parts && Enum.TryParse(name, out QuickItem item) && $"{item}" == name && (parts[1] == "1") != IsUsual(item)) changed[item] = parts[1] == "1";
        return changed;
    }
}
