using System.Text;
using Island.Core.Calendars;

namespace Island.Services;

/// <summary>Файл с событиями, которые записаны в самом острове: %LOCALAPPDATA%\DynamicIsland\events.ics.</summary>
sealed class EventsFile
{
    static readonly string s_folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Program.Name);
    static readonly string s_path = Path.Combine(s_folder, "events.ics");

    Task<bool> _written = Task.FromResult(true);
    DateTime _seen;  // каким остров оставил файл или прочитал
    bool _isForeign; // в нём есть и то, чего остров сам не записал бы

    /// <summary>Файл поменяли без острова: поправили в блокноте или подложили другой.</summary>
    public bool IsChanged => _written.IsCompleted && File.GetLastWriteTimeUtc(s_path) != _seen;

    /// <summary>Файл маленький и читается сразу: при запуске без своих событий остров решил бы, что напоминать не о чем.</summary>
    /// <param name="attempts">Сколько раз пробовать, если файл занят.</param>
    /// <returns>null, если файла нет, прочитать его не вышло или это не календарь.</returns>
    public OwnCalendar? Read(int attempts = 1)
    {
        OwnCalendar? calendar = null;
        Try(attempts, () =>
        {
            var time = File.GetLastWriteTimeUtc(s_path);
            byte[] bytes = File.Exists(s_path) ? File.ReadAllBytes(s_path) : [];
            using var file = new MemoryStream(bytes);
            calendar = OwnCalendar.Read(buffer => file.Read(buffer));
            (_seen, _isForeign) = (time, bytes.Length > 0 && (calendar is null || !IsOwn(Encoding.UTF8.GetString(bytes), calendar)));
        });
        return calendar;
    }

    /// <summary>Записывает в фоне, по очереди.</summary>
    /// <returns>false, если записать не вышло.</returns>
    public Task<bool> Write(OwnCalendar calendar) => _written = _written.ContinueWith(_ => Try(10, () =>
    {
        Directory.CreateDirectory(s_folder);
        var time = File.GetLastWriteTimeUtc(s_path);
        if ((_isForeign || time != _seen) && File.Exists(s_path))
        {
            File.Copy(s_path, $"{s_path}.{DateTime.UtcNow:yyyyMMddHHmmss}.old", overwrite: true); // чужое молча не стирается
            (_seen, _isForeign) = (time, false);
        }
        // Новый файл встаёт на место прежнего уже целым: если в этот миг пропадёт питание, останется один из них.
        string fresh = s_path + ".new";
        using (var file = File.Create(fresh))
        {
            file.Write(Encoding.UTF8.GetBytes(calendar.Write(DateTime.UtcNow)));
            file.Flush(flushToDisk: true);
        }
        File.Move(fresh, s_path, overwrite: true);
        _seen = File.GetLastWriteTimeUtc(s_path);
    }), TaskScheduler.Default);

    /// <summary>Ждёт начатую запись: программа закрывается.</summary>
    public void Finish() => _written.Wait(2000);

    /// <summary>Антивирус и резервное копирование держат файл доли секунды, поэтому пробовать стоит несколько раз.</summary>
    static bool Try(int attempts, Action action)
    {
        for (; ; Thread.Sleep(100))
        {
            try
            {
                action();
                return true;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                if (--attempts <= 0) return false;
            }
        }
    }

    /// <summary>Записал бы остров то же самое. Разница только во времени записи, если файл его.</summary>
    static bool IsOwn(string text, OwnCalendar calendar)
    {
        static IEnumerable<string> Lines(string text) => text.Split("\r\n").Where(line => !line.StartsWith("DTSTAMP:", StringComparison.Ordinal));
        return Lines(text).SequenceEqual(Lines(calendar.Write(default)));
    }
}
