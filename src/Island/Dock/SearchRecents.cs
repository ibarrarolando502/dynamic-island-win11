using System.Globalization;
using Island.Core.Dock;
using Microsoft.Win32;

namespace Island.Dock;

/// <summary>
/// Чем пользовались до того, как этот поиск появился: с пустого места его список недавнего начинаться не должен. Счёт запусков Windows ведёт не у всех, зато помнит, когда у программы менялся список переходов и когда запускали то, за чем присматривает служба совместимости.
/// Звать только из помощника, и нужно это один раз: дальше список ведёт сам остров, см. <see cref="UsedPrograms"/>.
/// </summary>
static class SearchRecents
{
    const string JumpLists = @"Software\Microsoft\Windows\CurrentVersion\Search\JumplistData", Launches = @"%windir%\appcompat\pca\PcaAppLaunchDic.txt";
    const string Autostart = @"Software\Microsoft\Windows\CurrentVersion\Run", OldAutostart = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";
    const int Most = 12;

    /// <param name="programs">Программы меню «Пуск»: остального в списке быть не должно.</param>
    public static List<Found> Of(IEnumerable<SearchEntry> programs)
    {
        var launches = ReadLaunches();
        var commands = ReadAutostart();
        using var lists = Registry.CurrentUser.OpenSubKey(JumpLists);
        List<Found> found = [];
        foreach (var (item, _, _, _, _) in programs)
        {
            if (item.Kind != FoundKind.App || item.Path.Length > 0 && commands.Exists(its => its.Contains(PlaceOf(item.Path), StringComparison.OrdinalIgnoreCase))) continue;
            DateTime? at = item.Launch.StartsWith(SearchPrograms.Start, StringComparison.OrdinalIgnoreCase) && lists?.GetValue(item.Launch[SearchPrograms.Start.Length..]) is long time and > 0 && time < SearchFiles.Never ? DateTime.FromFileTime(time) : null;
            if (launches.TryGetValue(item.Path, out var launched) && !(at > launched)) at = launched;
            if (at <= DateTime.Now) found.Add(item with { At = at });
        }
        return [.. found.OrderByDescending(its => its.At).Take(Most)];
    }

    /// <summary>Запускается часто не сама программа, а её сосед по папке. В папке Windows соседи друг другу чужие.</summary>
    static string PlaceOf(string path) => path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + '\\', StringComparison.OrdinalIgnoreCase) ? path : Path.GetDirectoryName(path) + '\\';

    /// <summary>Что запускается вместе с Windows: этого человек не открывал.</summary>
    static List<string> ReadAutostart()
    {
        List<string> commands = [];
        foreach (var root in (ReadOnlySpan<RegistryKey>)[Registry.CurrentUser, Registry.LocalMachine])
            foreach (string path in (ReadOnlySpan<string>)[Autostart, OldAutostart])
            {
                using var key = root.OpenSubKey(path);
                foreach (string name in key?.GetValueNames() ?? []) if (key!.GetValue(name) is string command) commands.Add(command);
            }
        return commands;
    }

    /// <summary>По строке на программу: путь, черта и время по Гринвичу.</summary>
    static Dictionary<string, DateTime> ReadLaunches()
    {
        Dictionary<string, DateTime> all = new(StringComparer.OrdinalIgnoreCase);
        string file = Environment.ExpandEnvironmentVariables(Launches);
        if (!File.Exists(file)) return all;
        string[] lines;
        try { lines = File.ReadAllLines(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return all; } // служба как раз пишет в него: хватит и списков переходов
        foreach (string line in lines)
            if (line.LastIndexOf('|') is > 0 and var at && DateTime.TryParse(line.AsSpan(at + 1), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time)) all[line[..at]] = time;
        return all;
    }
}
