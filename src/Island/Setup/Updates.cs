using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Island.Core;
using Island.Interop;
using Island.Services;
using Island.Settings;
using Windows.Win32;

namespace Island.Setup;

/// <summary>Failed — до GitHub не достучались, Broken — выпуск там есть, но установщик в нём не тот, о котором говорит описание: исправит это только автор.</summary>
enum UpdateState { None, Ready, Failed, Broken }

/// <summary>
/// Новые версии с GitHub. В сеть ходит помощник: он читает описание последнего выпуска, проверяет подпись, скачивает установщик и сверяет его отпечаток.
/// Самому острову остаётся запустить готовое. Обновляет себя только поставленная программа; та, что запущена из случайной папки, не трогается.
/// </summary>
static class Updates
{
    /// <summary>Параметр, с которым запускается помощник; если проверить просит человек, за ним второй.</summary>
    public const string Argument = "--check-update", AskedArgument = "--asked";

    /// <summary>Откуда брать обновления: «владелец/репозиторий». Пусто — ниоткуда.</summary>
    const string Repository = "ibarrarolando502/dynamic-island-win11";
    /// <summary>Открытая часть ключа, которым подписаны выпуски. Закрытая хранится у автора, см. release.ps1.</summary>
    const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEiksnqlIdeMhOSNAQ6/F3kgSdfI03bVyjJdd1UaSjdIzAyClSRrxGKMmQfxRytjXx5NTeNjAFcioQxwDSOLpLgA==";
    /// <summary>Страница острова: там и описание, и выпуски.</summary>
    public const string Site = $"https://github.com/{Repository}";
    const string Releases = $"{Site}/releases/";

    const string SetupName = "DynamicIslandSetup.exe", NoteName = "update.txt";
    /// <summary>Больше этого установщик не бывает, и дольше этого его не ждут.</summary>
    const long MaxSize = 256 << 20;
    const int DownloadMinutes = 30;
    const int OverdueDays = 3;

    static readonly string s_folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Program.Name, "update");
    static readonly string s_setup = Path.Combine(s_folder, SetupName), s_note = Path.Combine(s_folder, NoteName);

    /// <summary>Есть ли откуда обновляться и что обновлять.</summary>
    public static bool IsPossible => Repository.Length > 0 && Installer.IsRunningInstalled;

    static Version Current => Update.Normal(typeof(Program).Assembly.GetName().Version!);

    // ---- Остров и настройки ----

    /// <summary>Что нового в этой версии, если остров поставил её сам.</summary>
    public static string News => new AppSettings().TriedUpdate?.Split('\n', 2) is [var version, var news] && version == Installer.Version ? Update.InTongue(news) : "";

    /// <summary>Спрашивает помощника. Это секунды, а если есть что качать, то и минуты: поток интерфейса ждать не должен.</summary>
    /// <param name="isAsked">Проверить просит человек: тогда годится и версия, которая в прошлый раз не встала.</param>
    /// <returns>Версия — та, что скачана и готова встать.</returns>
    public static (UpdateState State, string Version) Ask(bool isAsked)
    {
        using var helper = Helper.Start(isAsked ? $"{Argument} {AskedArgument}" : Argument, hasInput: true);
        if (helper is null) return (UpdateState.Failed, "");
        string[] answer = new StreamReader(helper.Output, Encoding.UTF8).ReadToEnd().Trim().Split(' ');
        return answer switch
        {
            ["ready", var version] => (UpdateState.Ready, version),
            ["none"] => (UpdateState.None, ""),
            ["broken"] => (UpdateState.Broken, ""),
            _ => (UpdateState.Failed, ""),
        };
    }

    /// <summary>
    /// Ставит скачанное: установщик попросит остров закрыться, заменит его и запустит заново. Описание перед этим убирается, а версия запоминается:
    /// если что-то пойдёт не так, остров не должен пробовать снова и снова.
    /// </summary>
    /// <returns>false, если ставить нечего или установщик не запустился.</returns>
    public static bool Install()
    {
        if (!File.Exists(s_setup) || ReadNote() is not { } update || update.Version <= Current) return false;
        if (SetupApp.IsRunning) return false; // второй сразу закрылся бы, ничего не сделав
        try
        {
            if (HashOf(s_setup) != update.Hash) return false; // компьютер выключился, не успев дописать файл
            string aside = s_note + ".tried";
            File.Move(s_note, aside, overwrite: true);
            var settings = new AppSettings { TriedUpdate = $"{Installer.Name(update.Version)}\n{update.Notes}" };
            try
            {
                Process.Start(new ProcessStartInfo(s_setup, $"{SetupApp.QuietArgument} {SetupApp.UpdateArgument}") { UseShellExecute = false, WorkingDirectory = s_folder })?.Dispose();
                return true;
            }
            catch (Win32Exception)
            {
                // Установщик даже не запустился: например, его ещё проверяет антивирус. В другой раз может и выйти, и качать заново не придётся.
                settings.TriedUpdate = null;
                File.Move(aside, s_note, overwrite: true);
                return false;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Скачанное лежит уже несколько дней: минуты, когда за компьютером никого нет, за это время не нашлось.</summary>
    public static bool IsOverdue => File.Exists(s_setup) && DateTime.UtcNow - File.GetLastWriteTimeUtc(s_setup) > TimeSpan.FromDays(OverdueDays); // описание переписывается при каждой проверке, а установщик — нет

    /// <summary>Убирает установщик, который уже сделал своё дело.</summary>
    public static void Forget()
    {
        try { if (Directory.Exists(s_folder) && (ReadNote() is not { } update || update.Version <= Current)) Directory.Delete(s_folder, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // он ещё закрывается; уберётся в следующий раз
    }

    static Update? ReadNote()
    {
        try { return Update.Read(File.ReadAllText(s_note), System.Convert.FromBase64String(PublicKey)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    // ---- Помощник ----

    /// <param name="isAsked">См. <see cref="Ask"/>.</param>
    public static unsafe void Serve(bool isAsked)
    {
        // Вместе с тем, кто спросил, уходит и помощник: он держит файл программы, а её, может быть, как раз удаляют или обновляют вручную.
        new Thread(() =>
        {
            using var input = Console.OpenStandardInput();
            try { while (input.ReadByte() >= 0) { } }
            catch (IOException) { }
            PInvoke.TerminateProcess(PInvoke.GetCurrentProcess(), 1);
        }) { IsBackground = true }.Start();

        using var output = new StreamWriter(Console.OpenStandardOutput());
        // Проверять могут остров и настройки одновременно: второй подождёт и найдёт всё уже скачанным.
        using var turn = new Mutex(false, Program.Name + ".Update");
        try { turn.WaitOne(); }
        catch (AbandonedMutexException) { } // прошлого помощника оборвали
        Log.Start("помощник");
        string answer;
        try { answer = Fetch(isAsked) is { } version ? $"ready {Installer.Name(version)}" : "none"; }
        catch (InvalidDataException) { answer = "broken"; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Write("обновление", $"{Log.Describe(e)}");
            answer = "failed";
        }
        Log.Write("обновление", $"стоит {Installer.Version}, ответ: {answer}");
        output.Write(answer);
        turn.ReleaseMutex();
    }

    /// <returns>Скачанная версия; null, если новее нет.</returns>
    static Version? Fetch(bool isAsked)
    {
        using var note = new MemoryStream();
        try { Download(new(Releases + "latest/download/" + NoteName), note, 1 << 16, minutes: 1); }
        catch (FileNotFoundException) { return null; } // выпусков там ещё нет
        catch (InvalidDataException) { throw new IOException(); }
        string text = Encoding.UTF8.GetString(note.ToArray());
        if (Update.Read(text, System.Convert.FromBase64String(PublicKey)) is not { } update) throw new IOException(); // вместо GitHub могла ответить страница входа в чужую сеть Wi-Fi
        if (update.Version <= Current || !isAsked && new AppSettings().TriedUpdate?.Split('\n')[0] == Installer.Name(update.Version)) return null;

        Directory.CreateDirectory(s_folder);
        if (!File.Exists(s_setup) || HashOf(s_setup) != update.Hash)
        {
            string draft = s_setup + ".part";
            using (var file = new FileStream(draft, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                // Ссылка с номером версии: между двумя запросами автор мог выложить следующую.
                try { Download(new($"{Releases}download/v{Installer.Name(update.Version)}/{SetupName}"), file, MaxSize, DownloadMinutes); }
                catch (FileNotFoundException) { Download(new($"{Releases}latest/download/{SetupName}"), file, MaxSize, DownloadMinutes); } // метку выпуска написали иначе; отпечаток всё равно сверяется
                file.Flush(flushToDisk: true);
            }
            if (HashOf(draft) != update.Hash)
            {
                File.Delete(draft);
                throw new InvalidDataException();
            }
            File.Move(draft, s_setup, overwrite: true);
        }
        File.WriteAllText(s_note, text);
        return update.Version;
    }

    static string HashOf(string file)
    {
        using var stream = File.OpenRead(file);
        return System.Convert.ToHexString(SHA256.HashData(stream));
    }

    static void Download(Uri link, Stream target, long maxSize, int minutes)
    {
        using var answer = new HttpGet(link, "", maxSize, minutes * 60_000);
        if (answer.Status != 200) throw answer.Status == 404 ? new FileNotFoundException() : new IOException();
        var buffer = new byte[1 << 16];
        for (int read; (read = answer.Read(buffer)) > 0;) target.Write(buffer, 0, read);
    }
}
