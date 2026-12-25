namespace Island.Core.Files;

public enum FileJobKind { Zip, Move, Convert }

public enum FileJobState
{
    /// <summary>Открыто окно выбора папки.</summary>
    Choosing,
    Running,
    Done,
    /// <summary>Не вышло ничего.</summary>
    Failed,
}

/// <summary>Что остров сейчас делает с файлами или чем это кончилось.</summary>
/// <param name="Title">«Собираю архив», а в конце «Архив готов».</param>
/// <param name="Text">Файл, до которого дошло дело, а в конце имя результата или причина неудачи.</param>
/// <param name="Progress">0..1; null, пока неизвестно.</param>
/// <param name="Result">Что показать в папке: созданный файл или папка, куда всё переместилось.</param>
public sealed record FileJob(FileJobKind Kind, FileJobState State, string Title, string Text, double? Progress = null, string? Result = null)
{
    public bool IsBusy => State is FileJobState.Choosing or FileJobState.Running;
}

/// <summary>Собирает итог работы из строк помощника: он пишет их по мере дела, а упасть может на любой.</summary>
public sealed class FileJobReport(FileJobKind kind, int count)
{
    readonly List<string> _made = [], _moved = [], _temporary = [];
    readonly List<(string Name, string Reason)> _failed = [];
    bool _isFinished, _isCanceled;
    string? _folder;

    /// <summary>Готовые файлы и папки: они встают на полку.</summary>
    public IReadOnlyList<string> Made => _made;
    /// <summary>Чего на прежнем месте больше нет.</summary>
    public IReadOnlyList<string> Moved => _moved;
    /// <summary>Недописанное: если помощник упал, убрать его некому, кроме острова.</summary>
    public IReadOnlyList<string> Temporary => _isFinished ? [] : _temporary;
    /// <summary>Куда перемещали.</summary>
    public string? Folder => _folder;
    static string Doing(FileJobKind kind) => kind switch { FileJobKind.Zip => "Собираю архив", FileJobKind.Move => "Перемещаю", _ => "Преобразую" };

    public FileJob Start(bool isChoosing) => new(kind, isChoosing ? FileJobState.Choosing : FileJobState.Running, isChoosing ? "Выберите папку" : Doing(kind), "");

    /// <summary>Если строка о том, что файл переехал, — откуда и куда; второе пустое, если новое место помощник не нашёл.</summary>
    public static (string From, string To)? Move(string line) => line.Split('\t') is ["moved", var from, .. var rest] ? (from, rest is [var to, ..] ? to : "") : null;

    /// <returns>Что показать теперь; null, если на вид ничего не изменилось.</returns>
    public FileJob? Take(string line)
    {
        string[] parts = line.Split('\t');
        string Part(int index) => index < parts.Length ? parts[index] : "";
        switch (parts[0])
        {
            case "progress" when int.TryParse(Part(1), out int thousandths): return new(kind, FileJobState.Running, Doing(kind), Part(2), Math.Clamp(thousandths / 1000.0, 0, 1));
            case "folder": _folder = Part(1); return Start(isChoosing: false);
            case "temporary": _temporary.Add(Part(1)); break;
            case "made": _made.Add(Part(1)); break;
            case "moved": _moved.Add(Part(1)); break;
            case "failed": _failed.Add((Part(1), Part(2))); break;
            case "canceled": _isCanceled = true; break;
            case "end": _isFinished = true; break;
        }
        return null;
    }

    /// <summary>Помощник закрылся: сам или упав.</summary>
    /// <param name="isStopped">Остановил его пользователь. Сам помощник об этом сказать мог и не успеть: он ждал ответа в окне Windows.</param>
    /// <returns>null, если сказать нечего: пользователь передумал раньше, чем что-нибудь было готово.</returns>
    public FileJob? Finish(bool isStopped = false)
    {
        _isCanceled |= isStopped;
        if (_isCanceled && _made.Count + _moved.Count == 0) return null;
        if (!_isFinished && !_isCanceled) _failed.Add(("", "что-то пошло не так, помощник закрылся посреди дела"));
        string why = _failed.Count == 0 ? "" : _failed[0] is { Name.Length: > 0 } one ? $"{FileNames.Short(one.Name, 30)}: {one.Reason}" : Capital(_failed[0].Reason);
        if (kind == FileJobKind.Move)
        {
            string folder = FileNames.Short(FileNames.NameOf(_folder ?? ""), 24);
            return _moved.Count == 0
                ? _failed.Count == 0 ? null : new(kind, FileJobState.Failed, "Не переместилось", why, Result: null) // в окне проводника на всё ответили «Пропустить»
                : new(kind, FileJobState.Done, _moved.Count == count ? $"Перемещено в «{folder}»" : $"Перемещено {_moved.Count} из {count} в «{folder}»", why.Length > 0 ? why : Count(_moved.Count), Result: _folder);
        }
        if (_made.Count == 0) return new(kind, FileJobState.Failed, kind == FileJobKind.Zip ? "Архив не собрался" : "Не получилось", why);
        string made = _made.Count == 1 ? FileNames.NameOf(_made[0]) : Count(_made.Count);
        return new(kind, FileJobState.Done, _isCanceled ? "Остановлено, но кое-что готово" : kind == FileJobKind.Zip ? "Архив готов" : _failed.Count > 0 ? $"Готово, кроме {_failed.Count}" : "Готово", why.Length > 0 ? why : made, Result: _made[0]);
    }

    static string Count(int count) => DayText.Count(count, "файл", "файла", "файлов");

    static string Capital(string text) => text.Length > 0 ? char.ToUpperInvariant(text[0]) + text[1..] : text;
}
