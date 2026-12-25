using Island.Core;

namespace Island.Services;

/// <summary>История уведомлений на диске. В ней чужие сообщения, поэтому она зашифрована.</summary>
static class HistoryFile
{
    static readonly string s_file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Program.Name, "notifications.dat");
    static readonly Lock s_lock = new();

    /// <returns>Пустая, если файла нет или прочесть его не вышло.</returns>
    public static NotificationHistory Read()
    {
        lock (s_lock)
        {
            try { return (Secret.Unprotect(File.ReadAllBytes(s_file)) is { } data ? NotificationHistory.Read(data) : null) ?? new(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return new(); }
        }
    }

    public static void Write(byte[] data)
    {
        lock (s_lock)
        {
            try
            {
                if (Secret.Protect(data) is not { } secret) return; // незашифрованной ей на диске не место
                Directory.CreateDirectory(Path.GetDirectoryName(s_file)!);
                File.WriteAllBytes(s_file + ".new", secret);
                File.Move(s_file + ".new", s_file, overwrite: true); // если питание пропадёт посреди записи, останется прежняя
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // следующее уведомление запишет её снова
        }
    }

    public static void Delete()
    {
        lock (s_lock)
        {
            try
            {
                File.Delete(s_file);
                File.Delete(s_file + ".new");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
