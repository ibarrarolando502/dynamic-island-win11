using Island.Core;
using Island.Interop;

namespace Island.Services;

/// <summary>
/// Громкость программы, из которой идёт музыка: та же, что у неё в микшере громкости Windows. Общей она не касается. У вкладок одного браузера громкость общая: отдельно Windows их не различает.
/// Между поворотами колеса служба ничего не держит: программа за это время могла закрыться, а звук уйти на другое устройство. Поиск идёт в фоне и занимает миллисекунды.
/// </summary>
sealed class PlayerVolume : IPlayerVolume, IDisposable
{
    (string App, bool IsPlaying) _player;
    float _by; // повернули, пока искали
    bool _isBusy, _isDisposed;
    (string App, string? File) _known; // трогает только фон

    public float? Level { get; private set; }
    public bool IsMuted { get; private set; }
    public event Action? Answered;

    // async void: ошибка в самом приложении должна быть видна, а не остаться в забытой задаче.
    public async void Step(MediaSnapshot media, float by)
    {
        if (media.App != _player.App) _by = 0;
        _player = (media.App, media.IsPlaying);
        _by += by;
        if (_isBusy) return;
        _isBusy = true;
        while (_by != 0)
        {
            var ((app, isPlaying), turned) = (_player, _by);
            _by = 0;
            var answer = await Task.Run(() => Change(app, isPlaying, turned));
            if (_isDisposed) return;
            (Level, IsMuted) = (answer?.Level, answer is { IsMuted: true });
            Answered?.Invoke();
        }
        _isBusy = false;
    }

    public void Dispose() => _isDisposed = true;

    // ---- Фон ----

    /// <returns>Что получилось; null, если звука этой программы не нашлось.</returns>
    (float Level, bool IsMuted)? Change(string app, bool isPlaying, float by)
    {
        var sessions = AudioSession.All();
        try
        {
            var sources = sessions.ConvertAll(its => new SoundSource(Path.GetFileName(WindowOwner.PathOf(its.Process) ?? ""), WindowOwner.PackageOf(its.Process) ?? "", its.IsSounding, its.IsOnMain));
            var found = SoundSource.Find(sources, app, FileOf(app), isPlaying);
            if (found.Count == 0)
            {
                Log.Write("громкость", $"звука у {app} не нашлось среди {sessions.Count}");
                _known = default; // окно или ярлык могли ещё и не появиться: в следующий раз их стоит поискать заново
                return null;
            }
            // Одна программа бывает в микшере и несколькими строками, и громкость у них разная. Каждая идёт от своей: равняясь на другую, музыка от поворота «тише» могла бы стать громче. А видно самую громкую из тех, что слышны.
            bool isMuted = found.TrueForAll(at => sessions[at].IsMuted);
            float loudest = 0;
            foreach (int at in found)
            {
                float factor = LoudnessScale.Step(sessions[at].Factor, by);
                sessions[at].Factor = factor;
                if (isMuted || !sessions[at].IsMuted) loudest = Math.Max(loudest, factor);
            }
            if (by < 0 || !isMuted) return (LoudnessScale.FromFactor(loudest), isMuted); // выключена одна из нескольких — значит, выключили её нарочно
            foreach (int at in found) sessions[at].IsMuted = false; // вторым: иначе на мгновение прозвучала бы прежняя громкость
            return (LoudnessScale.FromFactor(loudest), false);
        }
        finally { foreach (var session in sessions) session.Dispose(); }
    }

    /// <summary>Файл программы, которую Windows зовёт так.</summary>
    string? FileOf(string app)
    {
        if (app.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return Path.GetFileName(app); // своего имени у неё нет
        if (_known.App == app) return _known.File;
        string? file = null;
        // Сайт, установленный как программа, живёт в самом браузере: его имя знает только окно. А остальных выдаёт ярлык в меню «Пуск».
        try { file = ToastContent.BrowserOf(app) ?? BrowserWindow.ProgramOf(app) ?? Path.GetFileName(ToastReceiver.TargetOf(app)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // меню «Пуск» бывает и в сети
        _known = (app, file);
        return file;
    }
}
