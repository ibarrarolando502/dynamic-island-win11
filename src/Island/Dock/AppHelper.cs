using System.Text;
using Island.Core;
using Island.Core.Dock;
using Island.Interop;
using Island.Services;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Diagnostics.Debug;

namespace Island.Dock;

/// <summary>
/// Что закреплено на панели задач и чьи на ней окна. Отвечает оболочка Windows, та же, что и её собственной панели, поэтому окна собираются вместе точно так же.
/// В процессе она занимает мегабайты, и спрашивает её помощник, см. <see cref="ShellPicture"/>.
/// </summary>
static class AppHelper
{
    /// <summary>Параметр, с которым запускается помощник; за ним вопрос и то, о чём он.</summary>
    public const string Argument = "--apps";

    const string Pins = "pins", Owners = "owners", Tasks = "tasks", Programs = "programs";


    static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    /// <summary>Если помощник не справился со столькими окнами, дело не в окнах.</summary>
    const int MaxFailures = 3;

    // ---- Остров ----

    /// <summary>Закреплённые программы слева направо.</summary>
    /// <param name="size">Сторона значка в точках.</param>
    /// <returns>null, если помощник не ответил.</returns>
    public static Task<AppInfo[]?> PinsAsync(int size) => AskAsync($"{Pins} {size}", reader =>
    {
        var all = new AppInfo[reader.ReadInt32()];
        for (int i = 0; i < all.Length; i++) all[i] = Read(reader)!;
        return all;
    });

    /// <summary>Чьи это окна: по ответу на каждое, в том же порядке.</summary>
    /// <returns>null на месте окна, которого уже нет или на котором помощник споткнулся; null вместо всего, если он не ответил.</returns>
    public static Task<AppInfo?[]?> OwnersAsync(IReadOnlyList<nint> windows, int size)
    {
        nint[] asked = [.. windows]; // пока помощник работает, список у панели уже другой
        return Task.Run(async () =>
        {
            var all = new AppInfo?[asked.Length];
            for (int next = 0, failures = 0; next < asked.Length; next++)
            {
                using var helper = Helper.Start($"{Argument} {Owners} {size} {string.Join(' ', asked[next..])}");
                if (helper is null) return null;
                var reader = new BinaryReader(helper.Output, Encoding.UTF8);
                try
                {
                    for (; next < asked.Length; next++) all[next] = await Task.Run(() => Read(reader)).WaitAsync(Patience);
                }
                catch (Exception e) when (e is IOException or TimeoutException)
                {
                    helper.Kill();
                    Log.Write("панель", $"помощник не разобрался с окном: {Log.Code(e)}");
                    if (++failures == MaxFailures) return null; // об этом окне ответа нет, а остальным отвечает уже следующий
                }
            }
            return all;
        });
    }

    /// <summary>Задачи программы: «Новое окно», «Новое приватное окно».</summary>
    /// <returns>Пусто, если программа их не назвала; null, если помощник не ответил.</returns>
    public static Task<AppTask[]?> TasksAsync(string id) => AskAsync($"{Tasks} {Quote(id)}", reader =>
    {
        var all = new AppTask[reader.ReadInt32()];
        for (int i = 0; i < all.Length; i++) all[i] = new(reader.ReadString(), reader.ReadString(), reader.ReadString(), reader.ReadString());
        return all;
    });

    /// <summary>Как зовут эти программы и какие у них значки. Окон у них может и не быть.</summary>
    /// <param name="ids">Пути к файлам или имена из магазина (AUMID).</param>
    /// <returns>По ответу на каждую, в том же порядке; null, если помощник не ответил.</returns>
    public static Task<AppInfo[]?> ProgramsAsync(string[] ids, int size) => AskAsync($"{Programs} {size} {string.Join(' ', ids.Select(Quote))}", reader =>
    {
        var all = new AppInfo[ids.Length];
        for (int i = 0; i < all.Length; i++) all[i] = Read(reader)!;
        return all;
    });

    static async Task<T?> AskAsync<T>(string question, Func<BinaryReader, T?> read) where T : class
    {
        using var helper = await Task.Run(() => Helper.Start($"{Argument} {question}"));
        if (helper is null) return null;
        try { return await Task.Run(() => read(new(helper.Output, Encoding.UTF8))).WaitAsync(Patience); }
        catch (Exception e) when (e is IOException or TimeoutException)
        {
            helper.Kill();
            Log.Write("панель", $"помощник не ответил: {Log.Code(e)}");
            return null;
        }
    }

    /// <summary>То, что об окне известно и без оболочки. Имя и здесь одно на всю программу, а не на каждое её окно: иначе значков стало бы столько, сколько окон.</summary>
    public static AppInfo Guess(nint window)
    {
        uint process = WindowOwner.ProcessOf((HWND)window);
        string path = WindowOwner.PathOf(process) ?? "", id = path.Length > 0 ? path : WindowOwner.ImageOf(process) ?? $"process:{process}";
        bool isExplorer = IsExplorer(path); // он закреплён почти у всех, и рядом с ним встал бы второй
        return new(isExplorer ? AppCategories.Explorer : id, isExplorer ? L("Проводник", "File Explorer") : Path.GetFileNameWithoutExtension(id), path, null, path);
    }

    public static bool IsExplorer(string? path) => s_explorer.Equals(path, StringComparison.OrdinalIgnoreCase);

    static readonly string s_explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    /// <summary>Кавычек не бывает ни в путях, ни в именах программ, а косая черта в конце отменила бы закрывающую.</summary>
    static string Quote(string word) => $"\"{word.Replace("\"", "")}{(word.EndsWith('\\') ? "\\" : "")}\"";

    static AppInfo? Read(BinaryReader reader)
    {
        if (!reader.ReadBoolean()) return null;
        string id = reader.ReadString(), name = reader.ReadString(), launch = reader.ReadString(), file = reader.ReadString();
        int side = reader.ReadInt32();
        if (side == 0) return new(id, name, launch, null, file);
        var pixels = new byte[side * side * 4];
        reader.BaseStream.ReadExactly(pixels);
        return new(id, name, launch, new(pixels, side), file);
    }

    static void Write(BinaryWriter writer, AppInfo? app)
    {
        writer.Write(app is not null);
        if (app is not null)
        {
            writer.Write(app.Id);
            writer.Write(app.Name);
            writer.Write(app.Launch);
            writer.Write(app.File);
            writer.Write(app.Icon?.Size ?? 0);
            if (app.Icon is { } icon) writer.Write(icon.Pixels);
        }
        writer.Flush();
    }

    // ---- Помощник ----

    /// <summary>Вся работа помощника. Освобождать за собой ему незачем: он сейчас завершится.</summary>
    public static void Serve(string[] words)
    {
        PInvoke.SetErrorMode(THREAD_ERROR_MODE.SEM_FAILCRITICALERRORS | THREAD_ERROR_MODE.SEM_NOGPFAULTERRORBOX);
        // Зависшего помощника завершает остров, но сам остров к тому времени мог и закрыться.
        using var patience = new Timer(_ => PInvoke.TerminateProcess(PInvoke.GetCurrentProcess(), 1), null, 2 * Patience, Timeout.InfiniteTimeSpan);
        using var writer = new BinaryWriter(Console.OpenStandardOutput(), Encoding.UTF8);
        switch (words)
        {
            case [Pins, var size]:
                var all = ShellApps.Pinned(int.Parse(size));
                writer.Write(all.Count);
                foreach (var app in all) Write(writer, app);
                break;
            case [Owners, var size, .. var windows]:
                foreach (string window in windows)
                {
                    patience.Change(2 * Patience, Timeout.InfiniteTimeSpan);
                    Write(writer, ShellApps.OwnerOf((HWND)nint.Parse(window), int.Parse(size)));
                }
                break;
            case [Programs, var size, .. var ids]:
                foreach (string id in ids)
                {
                    patience.Change(2 * Patience, Timeout.InfiniteTimeSpan);
                    Write(writer, ShellApps.Of(id, int.Parse(size)));
                }
                break;
            case [Tasks, var id]:
                var tasks = JumpList.TasksOf(id);
                writer.Write(tasks.Count);
                foreach (var (title, file, arguments, folder) in tasks)
                    foreach (string text in (ReadOnlySpan<string>)[title, file, arguments, folder]) writer.Write(text);
                break;
        }
    }
}
