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
/// Порядок на панели тот же, что у Windows: сначала закреплённые, за ними остальные работающие, в каком порядке их запустили. Место программы не меняется, пока открыто хоть одно её окно.
/// </summary>
public sealed class DockRow
{
    readonly List<string> _running = []; // незакреплённые, слева направо

    /// <param name="windows">Окна: чем раньше, тем позже с ним работали.</param>
    /// <param name="active">Окно, с которым работают сейчас.</param>
    /// <param name="calling">Окна, которые просят внимания.</param>
    public IReadOnlyList<DockApp> Arrange(IReadOnlyList<AppInfo> pins, IReadOnlyList<(AppInfo App, AppWindow Window)> windows, nint active, IReadOnlySet<nint> calling)
    {
        var groups = new Dictionary<string, List<AppWindow>>(StringComparer.OrdinalIgnoreCase);
        var infos = new Dictionary<string, AppInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var (app, window) in windows)
        {
            if (!groups.TryGetValue(app.Id, out var its)) (groups[app.Id], infos[app.Id]) = (its = [], app);
            its.Add(window);
        }

        var row = new List<DockApp>(pins.Count + groups.Count);
        foreach (var pin in pins)
            if (row.TrueForAll(app => !IsSame(app.Id, pin.Id))) row.Add(Describe(pin, isPinned: true));

        _running.RemoveAll(id => !groups.ContainsKey(id) || row.Exists(app => IsSame(app.Id, id)));
        // Новые приходят и пачкой: при запуске панели открыто уже всё. Нижнее окно, скорее всего, открыли раньше.
        for (int i = windows.Count - 1; i >= 0; i--)
        {
            string id = windows[i].App.Id;
            if (!row.Exists(app => IsSame(app.Id, id)) && !_running.Exists(known => IsSame(known, id))) _running.Add(id);
        }
        foreach (string id in _running) row.Add(Describe(infos[id], isPinned: false));
        return row;

        DockApp Describe(AppInfo app, bool isPinned)
        {
            IReadOnlyList<AppWindow> its = groups.GetValueOrDefault(app.Id) ?? [];
            return new(app, isPinned, its, its.Any(window => window.Handle == active), its.Any(window => calling.Contains(window.Handle)));
        }

        static bool IsSame(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);
    }
}
