using System.Runtime.CompilerServices;
using System.Text;
using Island.Settings;

namespace Island.Interop;

/// <summary>
/// Подробный журнал. Его включают в настройках, когда что-то не работает, и присылают автору. Выключенный не стоит ничего: даже строки не складываются.
/// Тексты сообщений, имена людей и названия файлов в него не попадают, только программы, размеры, времена и ответы Windows.
/// </summary>
static class Log
{
    const long MaxSize = 2 << 20;

    static readonly Lock s_writing = new();
    static string s_who = "";

    public static string FilePath { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Program.Name, "log.txt");

    /// <summary>То, что в журнал уже не поместилось.</summary>
    static string OldPath => Path.ChangeExtension(FilePath, ".old.txt");

    public static bool IsOn { get; private set; }

    /// <param name="who">Кто пишет: процессов у острова несколько, а журнал один.</param>
    /// <returns>true, если журнал только что включили.</returns>
    public static bool Start(string who)
    {
        bool wasOn = IsOn;
        (s_who, IsOn) = (who, new AppSettings().KeepsLog);
        return IsOn && !wasOn;
    }

    /// <param name="area">О чём строка.</param>
    public static void Write(string area, ref Line text)
    {
        if (IsOn) Append(area, text.Finish());
    }

    static void Append(string area, string text)
    {
        byte[] line = Encoding.UTF8.GetBytes($"{DateTime.Now:dd.MM HH:mm:ss.fff}  {s_who} {Environment.ProcessId}  {area}: {Mask(text)}\r\n");
        lock (s_writing)
            for (int i = 0; i < 5; i++)
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                    if (new FileInfo(FilePath) is { Exists: true, Length: > MaxSize }) File.Move(FilePath, OldPath, overwrite: true);
                    using var file = new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.Read);
                    file.Write(line);
                    return;
                }
                catch (IOException) { Thread.Sleep(3); } // пишет другой процесс острова
                catch (UnauthorizedAccessException) { return; }
            }
    }

    public static void Delete()
    {
        try
        {
            File.Delete(FilePath);
            File.Delete(OldPath);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // папки нет или журнал открыт
    }

    /// <summary>
    /// Папка пользователя названа его именем, а путь к ней бывает где угодно: в пояснении к ошибке, в адресе картинки, даже в имени программы.
    /// Поэтому прячется она в уже готовой строке.
    /// </summary>
    static string Mask(string line)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (home.Length > 3) line = line.Replace(home, "~", StringComparison.OrdinalIgnoreCase).Replace(home.Replace('\\', '/'), "~", StringComparison.OrdinalIgnoreCase);
        // А ещё бывают короткое имя папки, чужая запись и адрес с процентами.
        const string users = "users";
        for (int at = 0; (at = line.IndexOf(users, at, StringComparison.OrdinalIgnoreCase)) >= 0; at += users.Length)
        {
            int name = at + users.Length + 1, end = name <= line.Length ? line.AsSpan(name).IndexOfAny('\\', '/') : -1;
            if (at > 0 && end > 0 && line[at - 1] is '\\' or '/' && line[name - 1] is '\\' or '/') line = line.Remove(name, end).Insert(name, "*");
        }
        return line;
    }

    /// <summary>Ошибка Windows одной строкой: вид, код и пояснение самой системы.</summary>
    public static string Describe(Exception error) => $"{error.GetType().Name} {error.HResult:x8} {error.Message.ReplaceLineEndings(" ")}";

    /// <summary>Ошибка чужой программы. Пояснение сочиняет она сама, и попасть туда может что угодно, даже имя собеседника, поэтому здесь его нет.</summary>
    public static string Code(Exception error) => $"{error.GetType().Name} {error.HResult:x8}";

    /// <summary>Путь без названия файла: только папка и вид.</summary>
    public static string Hide(string path) => Path.GetDirectoryName(path) is { Length: > 0 } folder ? $@"{folder}\*{Path.GetExtension(path)}" : Path.GetExtension(path);

    /// <summary>Строка в «$"…"», которая складывается, только если журнал включён.</summary>
    [InterpolatedStringHandler]
    public ref struct Line
    {
        DefaultInterpolatedStringHandler _text;

        public Line(int literalLength, int formattedCount, out bool isOn)
        {
            isOn = IsOn;
            if (isOn) _text = new(literalLength, formattedCount);
        }

        public void AppendLiteral(string text) => _text.AppendLiteral(text);
        public void AppendFormatted<T>(T value) => _text.AppendFormatted(value);
        public void AppendFormatted<T>(T value, string? format) => _text.AppendFormatted(value, format);

        internal string Finish() => _text.ToStringAndClear();
    }
}
