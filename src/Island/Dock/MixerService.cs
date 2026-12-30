using Island.Core;
using Island.Core.Dock;
using Island.Interop;
using Island.Shell;

namespace Island.Dock;

/// <summary>
/// Громкость каждой программы, как в микшере Windows. Пока открыта страница звука, строки сверяются дважды в секунду: программа могла замолчать, а громкость мог поменять и кто-то другой.
/// Сами строки служба не держит и каждый раз находит заново, в фоне это занимает миллисекунды. Имена и значки спрашивает у помощника, по одному разу на программу.
/// </summary>
sealed class MixerService : IMixerService, IDisposable
{
    const double Never = double.PositiveInfinity, Step = 0.5;

    readonly record struct Found(string Id, float Level, bool IsMuted, bool IsSounding);

    readonly MessageLoop _loop;
    readonly MessageLoop.Alarm _look;
    readonly int _iconSize;
    // Один и тот же путь Windows пишет то с большой буквы, то с маленькой, поэтому регистр нигде не важен.
    readonly Dictionary<string, AppInfo?> _looks = new(StringComparer.OrdinalIgnoreCase); // null — о программе уже спросили
    readonly Dictionary<string, float> _wanted = new(StringComparer.OrdinalIgnoreCase); // громкость, которую просили и ещё не поставили
    readonly List<string> _order = []; // пока страница открыта, строки не меняются местами
    Found[] _found = [];
    int _changes, _writing; // сколько раз меняли громкость и сколько перемен ещё в пути: прочитанное тем временем уже неверно
    bool _isWatching, _isLooking, _isSending, _isDisposed;

    /// <param name="iconSize">Сторона значка в точках.</param>
    public MixerService(MessageLoop loop, int iconSize)
    {
        (_loop, _iconSize) = (loop, iconSize);
        _look = loop.CreateAlarm(_ => Look());
    }

    public IReadOnlyList<MixerItem> Items { get; private set; } = [];
    public bool IsReady { get; private set; }
    public event Action? Changed;

    static bool IsSame(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    public void Watch(bool isOn)
    {
        if (_isWatching == isOn) return;
        _isWatching = isOn;
        _look.Due = isOn ? Clock.Now : Never;
        if (isOn) return;
        (Items, _found, IsReady) = ([], [], false);
        _order.Clear();
        foreach (string id in _looks.Where(its => its.Value is null).Select(its => its.Key).ToArray()) _looks.Remove(id); // помощник мог и не справиться: в следующий раз их спросят снова
    }

    async void Look()
    {
        if (_isLooking || !_isWatching || _writing > 0) return; // после перемены посмотрят снова, см. ChangeAsync
        _isLooking = true;
        int changes = _changes;
        var found = await Task.Run(Read);
        _isLooking = false;
        if (_isDisposed || !_isWatching) return;
        _look.Due = changes == _changes ? Clock.Now + Step : Clock.Now;
        if (changes != _changes || _writing > 0) return;
        _found = found;
        bool isFirst = !IsReady;
        IsReady = true;
        if (!Publish() && isFirst) Changed?.Invoke();
        if (found.Any(its => its.Id.Length > 0 && !_looks.ContainsKey(its.Id))) Ask([.. found.Select(its => its.Id).Where(id => id.Length > 0 && !_looks.ContainsKey(id))]);
    }

    async void Ask(string[] ids)
    {
        foreach (string id in ids) _looks[id] = null;
        double rest = Setup.SignIn.CalmIn;
        var answers = await AppHelper.ProgramsAsync(ids, _iconSize);
        if (_isDisposed) return;
        if (answers is not null)
        {
            for (int i = 0; i < ids.Length; i++) _looks[ids[i]] = answers.ElementAtOrDefault(i);
            Publish();
        }
        if (rest == 0) return;
        // Сразу после входа Windows знает ещё не все программы. О тех, кого она не нарисовала, спросят снова, когда она соберётся.
        await Task.Delay(TimeSpan.FromSeconds(rest));
        foreach (string id in ids) if (_looks.GetValueOrDefault(id)?.Icon is null) _looks.Remove(id);
    }

    /// <returns>Изменилось ли что-нибудь.</returns>
    bool Publish()
    {
        _order.RemoveAll(id => !Array.Exists(_found, its => IsSame(its.Id, id)));
        // Сначала то, что слышно, дальше по имени файла, системные звуки последними. Кто появился позже, встаёт в конец: иначе строки прыгали бы под рукой.
        _order.AddRange(_found.Where(its => !_order.Contains(its.Id, StringComparer.OrdinalIgnoreCase)).OrderBy(its => its.Id.Length == 0).ThenByDescending(its => its.IsSounding).ThenBy(its => NameOf(its.Id), StringComparer.CurrentCultureIgnoreCase).Select(its => its.Id));
        MixerItem[] items = [.. _order.Select(id => Array.Find(_found, its => IsSame(its.Id, id))).Select(its => new MixerItem(its.Id, NameOf(its.Id), _looks.GetValueOrDefault(its.Id)?.Icon, its.Level, its.IsMuted))];
        if (items.SequenceEqual(Items)) return false;
        Items = items;
        Changed?.Invoke();
        return true;
    }

    /// <summary>Пока помощник не ответил, программа называется по своему файлу, а из магазина — по пакету: «SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify».</summary>
    string NameOf(string id) => id.Length == 0 ? L("Системные звуки", "System sounds") : _looks.GetValueOrDefault(id)?.Name ?? (id.Contains('!') ? id.Split('!')[0].Split('_')[0].Split('.')[^1] : Path.GetFileNameWithoutExtension(id));

    public void SetLevel(string id, float level)
    {
        level = Math.Clamp(level, 0, 1);
        Assume(id, its => its with { Level = level, IsMuted = false });
        _wanted[id] = level;
        if (!_isSending) Send();
    }

    /// <summary>Пока Windows ставит одну громкость, приходит много новых; дальше уходит только последняя.</summary>
    async void Send()
    {
        _isSending = true;
        while (_wanted.Count > 0 && !_isDisposed)
        {
            var wanted = new Dictionary<string, float>(_wanted, StringComparer.OrdinalIgnoreCase);
            _wanted.Clear();
            await ChangeAsync(wanted.ContainsKey, (session, id) =>
            {
                session.Factor = LoudnessScale.ToFactor(wanted[id]);
                session.IsMuted = false; // вторым: иначе на мгновение прозвучала бы прежняя громкость
            });
        }
        _isSending = false;
    }

    public async void ToggleMute(string id)
    {
        bool isMuted = !Array.Find(_found, its => IsSame(its.Id, id)).IsMuted;
        Assume(id, its => its with { IsMuted = isMuted });
        await ChangeAsync(its => IsSame(its, id), (session, _) => session.IsMuted = isMuted);
    }

    public async void Reset()
    {
        foreach (string id in _order.ToArray()) Assume(id, its => its with { Level = 1, IsMuted = false });
        await ChangeAsync(_ => true, (session, _) => (session.Factor, session.IsMuted) = (1, false));
    }

    async Task ChangeAsync(Predicate<string> isWanted, Action<AudioSession, string> change)
    {
        _writing++;
        await Task.Run(() => Change(isWanted, change));
        _writing--;
        _changes++;
        if (_isWatching && _writing == 0) _look.Due = Clock.Now + Step; // своё на странице уже видно, спешить некуда
    }

    /// <summary>На странице новое видно сразу, не дожидаясь ответа.</summary>
    void Assume(string id, Func<Found, Found> change)
    {
        _changes++;
        int at = Array.FindIndex(_found, its => IsSame(its.Id, id));
        if (at < 0) return;
        _found = [.. _found];
        _found[at] = change(_found[at]);
        Publish();
    }

    public void Dispose()
    {
        _isDisposed = true;
        _loop.Remove(_look);
    }

    // ---- Фон ----

    static string? IdOf(AudioSession session) => session.IsSystem ? "" : WindowOwner.PackageOf(session.Process) ?? WindowOwner.PathOf(session.Process);

    static void Change(Predicate<string> isWanted, Action<AudioSession, string> change)
    {
        foreach (var session in AudioSession.All(withSystem: true))
        {
            using (session)
                if (IdOf(session) is { } id && isWanted(id)) change(session, id);
        }
    }

    /// <summary>
    /// У программы бывает и несколько строк: по одной на устройство, на вкладку, на свой процесс. Громкость показана самой громкой из тех, что слышны.
    /// Программы, у которых на нынешнем устройстве ничего нет, видны, только пока звучат на другом.
    /// </summary>
    static Found[] Read()
    {
        var sessions = AudioSession.All(withSystem: true);
        try
        {
            // Каждую строку спрашивают один раз и дальше считают по записанному: пока считают, громкость может смениться.
            var lines = sessions.ConvertAll(its => (Id: IdOf(its), its.Factor, its.IsMuted, its.IsSounding, IsSeen: its.IsOnMain || its.IsSounding));
            return [.. lines.Where(its => its.Id is not null).GroupBy(its => its.Id!, StringComparer.OrdinalIgnoreCase).Where(all => all.Any(its => its.IsSeen)).Select(all =>
            {
                bool isMuted = all.All(its => its.IsMuted);
                return new Found(all.Key, LoudnessScale.FromFactor(all.Where(its => isMuted || !its.IsMuted).Max(its => its.Factor)), isMuted, all.Any(its => its.IsSounding));
            })];
        }
        finally { foreach (var session in sessions) session.Dispose(); }
    }
}
