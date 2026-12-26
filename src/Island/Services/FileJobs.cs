using System.Text;
using Island.Core;
using Island.Core.Files;
using Island.Settings;
using Island.Workshop;
using Windows.Win32;

namespace Island.Services;

/// <summary>Поручает работу с файлами помощнику и рассказывает, как она идёт. Одновременно делается одно дело. Живёт в потоке интерфейса.</summary>
internal sealed class FileJobs(AppSettings settings, IShelfService shelf) : IFileJobs, IDisposable
{
    const int MaxFolders = 3;

    Stream? _order; // пока этот канал открыт, помощник работает
    bool _isCanceled, _disposed;

    public FileJob? Current { get; private set; }
    public event Action? Changed;

    public IReadOnlyList<string> Folders => settings.MoveFolders;

    public void Zip(IReadOnlyList<string> paths) => Start(FileJobKind.Zip, "zip", "", paths);
    public void Convert(IReadOnlyList<string> paths, FileFormat format) => Start(FileJobKind.Convert, "convert", format.ToString(), paths);
    public void Move(IReadOnlyList<string> paths, string? folder) => Start(FileJobKind.Move, "move", folder ?? "", paths);

    // async void: ошибка в самом приложении должна быть видна, а не остаться в забытой задаче.
    async void Start(FileJobKind kind, string order, string argument, IReadOnlyList<string> paths)
    {
        if (Current is { IsBusy: true } || paths.Count == 0) return;
        _isCanceled = false;
        var report = new FileJobReport(kind, paths.Count);
        Show(report.Start(isChoosing: kind == FileJobKind.Move && argument.Length == 0));
        string text = string.Join('\n', [order, argument, .. paths, "", ""]);
        if (kind == FileJobKind.Move) shelf.Expect(paths);
        using var helper = await Task.Run(() =>
        {
            var its = Helper.Start(Job.Argument, hasInput: true);
            if (its is null) return null;
            PInvoke.AllowSetForegroundWindow(its.Id); // окна с вопросами откроет он, а щёлкнули по острову
            try { its.Input!.Write(Encoding.UTF8.GetBytes(text)); }
            catch (IOException) { } // помощник уже умер, и дальше это станет видно по его молчанию
            return its;
        });
        if (helper is not null)
        {
            _order = helper.Input;
            if (_isCanceled || _disposed) Cancel(); // передумали, пока он запускался
            using var reader = new StreamReader(helper.Output, new UTF8Encoding(false));
            while (await Task.Run(reader.ReadLine) is { } line)
            {
                var now = report.Take(line);
                if (_disposed) continue;
                if (FileJobReport.Move(line) is var (from, to)) shelf.Follow(from, to); // сразу: дослушать помощника остров может и не успеть
                if (now is not null) Show(now);
            }
            _order = null;
        }
        if (report.Temporary.Count > 0) await Task.Run(() => Clean(report.Temporary)); // помощник упал и за собой не прибрал
        if (_disposed) return;

        var result = report.Finish(_isCanceled);
        if (kind == FileJobKind.Move) shelf.Expect([]);
        if (report.Moved.Count > 0) Remember(report.Folder ?? argument);
        if (report.Made.Count > 0 && !shelf.Add(report.Made) && result is not null) result = result with { Text = result.Text + L(", на острове нет места", ", no room on the island") };
        Show(result);
    }

    void Show(FileJob? job)
    {
        if (job == Current) return;
        Current = job;
        Changed?.Invoke();
    }

    /// <summary>Недавняя папка встаёт в списке первой.</summary>
    void Remember(string folder)
    {
        string its = Path.TrimEndingDirectorySeparator(folder);
        settings.MoveFolders = [its, .. settings.MoveFolders.Where(other => !other.Equals(its, StringComparison.OrdinalIgnoreCase)).Take(MaxFolders - 1)];
    }

    static void Clean(IReadOnlyList<string> paths)
    {
        foreach (string path in paths)
        {
            try
            {
                if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
                else File.Delete(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Помощник заметит, что его больше не слушают, приберёт за собой и закроется.</summary>
    public void Cancel()
    {
        _isCanceled = true;
        _order?.Dispose();
    }

    public void Dismiss()
    {
        if (Current is { IsBusy: false }) Show(null);
    }

    public void Reveal()
    {
        if (Current?.Result is not { } path) return;
        if (Current.Kind == FileJobKind.Move) Explorer.Open(path);
        else Explorer.Reveal(path);
    }

    public void Dispose()
    {
        _disposed = true;
        Cancel();
    }
}
