namespace Island.Core.Dock;

/// <summary>Программы, с которыми недавно работали. Сюда попадает та, у которой закрыли последнее окно: открытые и так видны на панели.</summary>
/// <param name="lines">То, что вернул в прошлый раз <see cref="Lines"/>.</param>
public sealed class UsedPrograms(IEnumerable<string> lines)
{
    readonly SearchHistory _list = new(lines);
    DockApp[] _running = [];

    public string[] Lines => _list.Lines;
    public bool IsEmpty => _list.IsEmpty;
    public IEnumerable<Found> Closed => _list.Items.Where(its => !_running.Any(app => app.Info.Name.Equals(its.Name, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Список программ на панели изменился.</summary>
    /// <param name="isOpen">Есть ли ещё такое окно, пусть его и не видно: окна другого рабочего стола с панели пропадают, но их не закрывали.</param>
    /// <returns>true, если кого-то закрыли.</returns>
    public bool Look(IReadOnlyList<DockApp> apps, DateTime now, Func<nint, bool> isOpen)
    {
        DockApp[] running = [.. apps.Where(app => app.IsRunning)];
        var shown = running.SelectMany(app => app.Windows).Select(window => window.Handle).ToHashSet();
        List<DockApp> away = [], closed = [];
        foreach (var was in _running)
        {
            if (running.Any(app => app.Id == was.Id) || was.Windows.Any(window => shown.Contains(window.Handle))) continue; // на месте или только что узнали, как её зовут на самом деле
            (was.Windows.Any(window => isOpen(window.Handle)) ? away : closed).Add(was);
        }
        _running = [.. running, .. away];
        return Add(closed, now);
    }

    /// <summary>Остров закрывается: с чем работали, с тем и запомнится.</summary>
    public bool Leave(DateTime now) => Add(_running, now);

    bool Add(IEnumerable<DockApp> apps, DateTime now)
    {
        bool isAdded = false;
        // Установщик живёт во временной папке и второй раз не понадобится.
        foreach (var app in apps.Where(app => app.Info.Launch.Length > 0 && !app.Info.Launch.Contains(@"\Temp\", StringComparison.OrdinalIgnoreCase)))
        {
            _list.Add(new(FoundKind.App, app.Info.Name, app.Info.Launch), now);
            isAdded = true;
        }
        return isAdded;
    }

    /// <summary>То, что о прежних днях знает Windows. Своему оно уступает.</summary>
    public void Fill(IEnumerable<Found> older)
    {
        foreach (var its in older.Where(its => its.At is not null && !_list.Has(its)).OrderBy(its => its.At).ToArray()) _list.Add(its, its.At!.Value);
    }

    public void Remove(Found item) => _list.Remove(item);
    public void Clear() => _list.Clear();
}
