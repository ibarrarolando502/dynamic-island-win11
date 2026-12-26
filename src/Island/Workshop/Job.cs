using System.Runtime.InteropServices;
using System.Text;
using Island.Convert;
using Island.Core;
using Island.Core.Files;
using Island.Services;
using Windows.Win32;
using Windows.Win32.System.Diagnostics.Debug;
using Windows.Win32.System.Threading;

namespace Island.Workshop;

/// <summary>
/// Помощник, который собирает архивы, перемещает и превращает файлы: эта же программа с особым параметром. Острову это не добавляет ни памяти, ни риска:
/// картинки на сотню мегабайт, чужие кодеки и окна проводника живут и умирают вместе с помощником.
/// Поручение он читает из одного канала, о ходе дела пишет в другой. Если первый закрылся, остров передумал или закрылся сам, и работу пора бросать.
/// </summary>
static class Job
{
    public const string Argument = "--work";

    static StreamWriter s_output = null!;
    static readonly CancellationTokenSource s_cancel = new();
    static double s_saidAt = double.NegativeInfinity;

    /// <summary>Работу попросили бросить.</summary>
    public static CancellationToken Cancel => s_cancel.Token;

    /// <summary>Открыто окно, в котором ещё только выбирают, что делать: бросать тут нечего, и помощник просто закрывается вместе с ним.</summary>
    public static bool IsAsking { get; set; }

    /// <summary>Строка для острова: слово и то, что к нему относится. Знаков табуляции и перевода строки в именах файлов Windows не допускает.</summary>
    public static void Say(string word, params ReadOnlySpan<string> values)
    {
        var line = new StringBuilder(word);
        foreach (string value in values) line.Append('\t').Append(value.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' '));
        lock (s_cancel) s_output.WriteLine(line);
    }

    /// <summary>Доля готового. Чаще десяти раз в секунду о ней не говорит.</summary>
    public static void Report(double part, string name)
    {
        lock (s_cancel)
        {
            if (Clock.Now - s_saidAt < 0.1) return;
            s_saidAt = Clock.Now;
        }
        Say("progress", $"{(int)(part * 1000)}", name);
    }

    public static void Serve()
    {
        // Если упадёт чужой кодек, Windows не станет писать отчёт о сбое острова.
        PInvoke.SetErrorMode(THREAD_ERROR_MODE.SEM_FAILCRITICALERRORS | THREAD_ERROR_MODE.SEM_NOGPFAULTERRORBOX);
        PInvoke.SetPriorityClass(PInvoke.GetCurrentProcess(), PROCESS_CREATION_FLAGS.BELOW_NORMAL_PRIORITY_CLASS); // то, чем человек занят сейчас, важнее
        TextFile.CodePage = WindowsLook.CodePage;
        using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        s_output = new(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        string kind = input.ReadLine() ?? "", argument = input.ReadLine() ?? "";
        var paths = new List<string>();
        while (input.ReadLine() is { Length: > 0 } path) paths.Add(path);
        new Thread(() =>
        {
            try { while (input.Read() >= 0) { } }
            catch (IOException) { }
            s_cancel.Cancel();
            if (!IsAsking) Thread.Sleep(4000);
            PInvoke.TerminateProcess(PInvoke.GetCurrentProcess(), 1); // застрял в чужом коде
        }) { IsBackground = true }.Start();

        try
        {
            switch (kind)
            {
                case "zip": Zip(paths); break;
                case "move": Mover.Move(paths, argument); break;
                case "convert": Converter.Convert(paths, Enum.Parse<FileFormat>(argument)); break;
            }
        }
        catch (OperationCanceledException) { Say("canceled"); }
        catch (FileException e) { Say("failed", e.Name, Reason(e.InnerException!)); }
        catch (Exception e) { Say("failed", "", Reason(e)); }
        Say("end");
    }

    static void Zip(List<string> paths)
    {
        using var draft = Draft.Create(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(paths[0])) ?? "", FileNames.Archive(paths, WindowsLook.Now));
        using (var file = new FileStream(draft.Path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16)) Zipper.Pack(paths, file, Report, Cancel);
        Say("made", draft.Finish());
    }

    /// <summary>Причина неудачи словами, со строчной буквы и без точки.</summary>
    public static string Reason(Exception e) => e switch
    {
        WorkException => e.Message,
        AggregateException { InnerException: { } inner } => Reason(inner),
        FileNotFoundException or DirectoryNotFoundException => L("файла больше нет на прежнем месте", "the file is no longer there"),
        UnauthorizedAccessException => L("нет прав на этот файл или папку", "no permission for this file or folder"),
        OutOfMemoryException => L("не хватило памяти", "not enough memory"),
        PathTooLongException => L("слишком длинный путь", "the path is too long"),
        _ => (uint)e.HResult switch
        {
            0x80070020 or 0x80070021 => L("файл занят другой программой", "another app is using the file"),
            0x80070070 or 0x80070027 => L("на диске не хватает места", "not enough disk space"),
            0x80070005 => L("нет прав на этот файл или папку", "no permission for this file or folder"),
            0x80070002 or 0x80070003 => L("файла больше нет на прежнем месте", "the file is no longer there"),
            0x80070015 or 0x800703EE => L("диск отключён", "the drive is disconnected"),
            0x8007052B => L("файл открывается только с паролем", "the file needs a password"),
            0x88982F07 or 0x88982F50 or 0x88982F41 or 0xC00D36C4 or 0xC00D5212 or 0x80070032 => L("Windows не умеет читать такие файлы", "Windows cannot read such files"),
            0x88982F60 or 0x88982F61 or 0x88982F62 or 0x88982F63 or 0x88982F72 or 0x8007000D or 0x80070057 or 0x80004005 => L("файл повреждён", "the file is damaged"),
            _ => e is IOException ? L($"ошибка чтения или записи ({(uint)e.HResult:X8})", $"read or write error ({(uint)e.HResult:X8})") : e is COMException ? L($"файл не читается ({(uint)e.HResult:X8})", $"the file cannot be read ({(uint)e.HResult:X8})") : L($"что-то пошло не так: {e.Message}", $"something went wrong: {e.Message}"),
        },
    };
}
