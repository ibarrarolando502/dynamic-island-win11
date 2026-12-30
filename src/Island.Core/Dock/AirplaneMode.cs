namespace Island.Core.Dock;

/// <summary>Передатчик компьютера: Wi-Fi, Bluetooth или сотовый модем.</summary>
public interface ITransmitter
{
    /// <summary>По нему его узнают в следующий раз: Wi-Fi у компьютера бывает и два.</summary>
    string Name { get; }
    bool IsOn { get; }
    /// <returns>false, если Windows отказала.</returns>
    bool Turn(bool isOn);
}

/// <summary>
/// Режим полёта. Своего переключателя для программ у Windows нет, зато выключить можно каждый передатчик по отдельности: это он и делает, а какие были включены, помнит, чтобы вернуть потом только их.
/// Стоит включить что-то без него, и режим на этом закончен. А того, кого к концу полёта на месте не оказалось, потому что адаптер вынули, он дождётся.
/// </summary>
/// <param name="read">Все передатчики, какие есть сейчас.</param>
/// <param name="recall">То, что в прошлый раз записал <paramref name="remember"/>: полёт переживает и перезапуск острова. null — режима нет, и ждать некого.</param>
/// <param name="pause">Ждёт столько миллисекунд.</param>
public sealed class AirplaneMode(Func<IReadOnlyList<ITransmitter>> read, Func<string[]?> recall, Action<string[]?> remember, Action<int> pause)
{
    /// <summary>Выключается передатчик не мгновенно, а тот, который как раз включали, просыпается уже после просьбы. Режим наступил, когда столько взглядов подряд все молчат; между взглядами столько миллисекунд.</summary>
    const int Calm = 5, Looks = 20, Step = 150;
    /// <summary>Первым в записи стоит он, пока полёт идёт: без него список одних ожидаемых значил бы, что полёт кончился.</summary>
    const string Flight = "!";
    /// <summary>Полёт кончился, а этого передатчика ещё ждут.</summary>
    const char Awaited = '?';

    /// <returns>null, если передатчиков на этом компьютере нет.</returns>
    public bool? Read()
    {
        var all = read();
        if (all.Count == 0) return null;
        if (recall() is not { } names) return false;
        bool isFlying = names.Length == 0 || !names.All(IsAwaited);
        if (isFlying && !all.Any(its => its.IsOn)) return true;
        // Что-то включили без него. Остальных, кто на месте, человек видит и включит сам, а того, кого нет, ждут и дальше.
        string[] left = [.. names.Where(name => Find(all, name) is not { } its || !isFlying && !its.IsOn && !its.Turn(true))];
        if (isFlying || left.Length < names.Length) Await(left);
        return false;
    }

    public void Write(bool isOn)
    {
        if (isOn) Start();
        else End();
    }

    void Start()
    {
        string[] awaited = [.. (recall() ?? []).Where(IsAwaited)];
        Dictionary<string, ITransmitter> silenced = [];
        int calm = 0;
        try
        {
            HashSet<string> asked = []; // просят по одному разу: медленному вторая просьба только мешала бы
            for (int look = 0; look < Looks && calm < Calm; look++)
            {
                if (look > 0) pause(Step);
                ITransmitter[] on = [.. read().Where(its => its.IsOn)];
                calm = on.Length == 0 ? calm + 1 : 0;
                bool isNew = false;
                foreach (var its in on) isNew |= silenced.TryAdd(its.Name, its);
                if (look == 0 || isNew) remember([Flight, .. silenced.Keys, .. awaited.Where(name => !silenced.ContainsKey(Bare(name)))]); // раньше самого дела: остров могут и закрыть
                asked.IntersectWith(on.Select(its => its.Name)); // а кто замолчал и проснулся снова, того просят заново
                if (!Array.TrueForAll(on, its => !asked.Add(its.Name) || its.Turn(false))) break;
            }
        }
        finally
        {
            // Какой-то не послушался или Windows перестала отвечать, и полёта не будет. Погашенные возвращаются, а кто не вернулся сразу, того ждут.
            if (calm < Calm) Await(awaited.Where(name => !silenced.ContainsKey(Bare(name))).Concat(silenced.Where(its => !its.Value.Turn(true) && !its.Value.IsOn).Select(its => its.Key)));
        }
    }

    void End()
    {
        string[] names = [.. (recall() ?? []).Where(name => name != Flight)];
        var all = read();
        string[] absent = [.. names.Where(name => Find(all, name) is null)], refused = [.. names.Except(absent).Where(name => Find(all, name) is { IsOn: false } its && !its.Turn(true))];
        if (refused.Length > 0 && refused.Length + absent.Length == names.Length) return; // не включился ни один: режим остался, и просьбу можно повторить
        Await(absent.Concat(refused));
    }

    /// <summary>Полёта больше нет, а этих ещё ждут.</summary>
    void Await(IEnumerable<string> names)
    {
        string[] left = [.. names.Where(name => name != Flight).Select(name => Awaited + Bare(name)).Distinct()];
        remember(left.Length > 0 ? left : null);
    }

    static bool IsAwaited(string name) => name.StartsWith(Awaited);
    static string Bare(string name) => name.TrimStart(Awaited);
    static ITransmitter? Find(IReadOnlyList<ITransmitter> all, string name) => all.FirstOrDefault(its => its.Name == Bare(name));
}
