using System.Diagnostics;
using System.Text;
using Island.Convert;
using Microsoft.Win32;

namespace Island.Workshop;

/// <summary>
/// Печатает страницу в PDF невидимым браузером: Edge есть в каждой Windows 11. Профиль у него временный, поэтому ни вкладки, ни история, ни пароли пользователя не затрагиваются.
/// </summary>
static class Browser
{
    static readonly TimeSpan s_patience = TimeSpan.FromMinutes(3);

    /// <summary>Путь к Edge или Chrome; null, если нет ни того ни другого.</summary>
    public static string? Find()
    {
        foreach (string name in (ReadOnlySpan<string>)["msedge.exe", "chrome.exe"])
            foreach (var root in (ReadOnlySpan<RegistryKey>)[Registry.LocalMachine, Registry.CurrentUser])
            {
                using var key = root.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{name}");
                if (key?.GetValue(null) is string path && File.Exists(path.Trim('"'))) return path.Trim('"');
            }
        return null;
    }

    /// <param name="html">Сама страница.</param>
    public static void Print(string html, string target) => Run(folder =>
    {
        string page = Path.Combine(folder, "page.html");
        File.WriteAllText(page, html, new UTF8Encoding(true));
        return page;
    }, target);

    public static void PrintFile(string path, string target) => Run(_ => path, target);

    static void Run(Func<string, string> page, string target)
    {
        string browser = Find() ?? throw new WorkException(L("для печати в PDF нужен браузер Edge или Chrome", "printing to PDF needs Edge or Chrome"));
        string folder = Directory.CreateTempSubdirectory("DynamicIsland-").FullName;
        try
        {
            var start = new ProcessStartInfo(browser) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true };
            foreach (string argument in (ReadOnlySpan<string>)["--headless=new", "--disable-gpu", "--no-first-run", "--no-default-browser-check", "--disable-extensions", "--disable-sync", "--disable-background-networking",
                $"--user-data-dir={Path.Combine(folder, "profile")}", "--no-pdf-header-footer", $"--print-to-pdf={target}", new Uri(page(folder)).AbsoluteUri]) start.ArgumentList.Add(argument);
            using var process = Process.Start(start) ?? throw new WorkException(L("браузер не запустился", "the browser did not start"));
            // Каналы читаются до конца, иначе разговорчивый браузер застрял бы на полном.
            process.OutputDataReceived += (_, _) => { };
            process.ErrorDataReceived += (_, _) => { };
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(Job.Cancel);
            patience.CancelAfter(s_patience);
            try { process.WaitForExitAsync(patience.Token).GetAwaiter().GetResult(); }
            catch (OperationCanceledException)
            {
                process.Kill(entireProcessTree: true);
                Job.Cancel.ThrowIfCancellationRequested();
                throw new WorkException(L("браузер слишком долго не отвечал", "the browser took too long to answer"));
            }
            if (new FileInfo(target) is not { Exists: true, Length: > 0 }) throw new WorkException(L("браузер не смог напечатать страницу", "the browser could not print the page"));
        }
        finally { Clean(folder); }
    }

    /// <summary>Последние процессы браузера держат профиль ещё мгновение после его закрытия.</summary>
    static void Clean(string folder)
    {
        for (int i = 0; i < 20; i++)
        {
            try
            {
                Directory.Delete(folder, recursive: true);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
        }
    }
}
