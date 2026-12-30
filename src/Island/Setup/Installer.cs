using System.Diagnostics;
using System.Security;
using Island.Services;
using Island.Settings;
using Island.Shell;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.UI.Shell;

namespace Island.Setup;

/// <summary>Причина, по которой не вышло, уже сказанная словами.</summary>
sealed class SetupException(string message) : Exception(message);

/// <summary>
/// Ставит остров на компьютер и убирает его. Установщик — это сама программа под другим именем: она кладёт свою копию в папку пользователя,
/// поэтому ни прав администратора, ни второго файла не нужно.
/// </summary>
static class Installer
{
    const string AppsKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + Program.Name;

    static readonly string s_folder = Path.Combine(FolderOf(Environment.SpecialFolder.LocalApplicationData), "Programs", Program.Name);
    /// <summary>Сюда встаёт программа.</summary>
    static readonly string s_target = Path.Combine(s_folder, Program.Name + ".exe");

    static string FolderOf(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder);

    /// <summary>«1.0»: версия этого файла.</summary>
    public static string Version { get; } = Name(typeof(Program).Assembly.GetName().Version!);

    public static string Name(Version version) => $"{version.Major}.{version.Minor}{(version.Build > 0 ? $".{version.Build}" : "")}";

    /// <summary>Какая версия уже стоит; null, если острова на компьютере нет.</summary>
    public static string? Installed
    {
        get
        {
            if (!File.Exists(s_target)) return null;
            using var key = Registry.CurrentUser.OpenSubKey(AppsKey);
            return key?.GetValue("DisplayVersion") as string;
        }
    }

    public static bool IsInstalled => Installed is not null;

    /// <summary>Работает ли сейчас сама поставленная программа, а не её копия из другой папки.</summary>
    public static bool IsRunningInstalled => s_target.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);

    public static bool HasDesktopLink => Array.Exists(LinksIn(Environment.SpecialFolder.DesktopDirectory), PointsHere);

    /// <summary>Сколько места займёт программа, в мегабайтах.</summary>
    public static int Megabytes => (int)Math.Round(new FileInfo(Environment.ProcessPath!).Length / 1048576.0);

    // ---- Установка ----

    /// <summary>Пока он есть, файл программы меняют или удаляют.</summary>
    const string WorkMutex = Program.Name + ".Installing";

    /// <summary>Меняют ли файл программы прямо сейчас. Окно установщика, в котором ещё не ответили, не в счёт.</summary>
    public static bool IsWorking => SetupApp.IsHeld(WorkMutex);

    /// <param name="report">Доля готового, 0..1.</param>
    public static void Install(bool startsWithWindows, bool hasDesktopLink, Action<double> report)
    {
        using var work = new Mutex(false, WorkMutex);
        CloseIsland();
        report(0.1);
        Copy(part => report(0.1 + 0.7 * part));
        PutLink(Environment.SpecialFolder.Programs, isWanted: true);
        PutLink(Environment.SpecialFolder.DesktopDirectory, hasDesktopLink);
        new AppSettings().SetStartup(startsWithWindows ? s_target : null);
        Register();
        report(1);
    }

    /// <summary>Файл сначала встаёт рядом под другим именем: если копирование оборвётся, прежняя версия останется целой.</summary>
    static void Copy(Action<double> report)
    {
        string source = Environment.ProcessPath!;
        if (source.Equals(s_target, StringComparison.OrdinalIgnoreCase)) return;
        Directory.CreateDirectory(s_folder);
        string draft = s_target + ".new";
        try { Put(source, draft, report); }
        catch
        {
            try { File.Delete(draft); } // на полном диске каждый мегабайт на счету
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }

    static void Put(string source, string draft, Action<double> report)
    {
        using (var from = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
        using (var to = new FileStream(draft, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            var buffer = new byte[1 << 20];
            for (int read; (read = from.Read(buffer)) > 0;)
            {
                to.Write(buffer, 0, read);
                report((double)from.Position / from.Length);
            }
            to.Flush(flushToDisk: true);
        }
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                File.Move(draft, s_target, overwrite: true);
                return;
            }
            // Новый файл первым делом проверяет антивирус, а прежний мог ещё не закрыться.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && attempt < 20) { Thread.Sleep(250); }
        }
    }

    /// <summary>Строка в «Параметры → Приложения», из которой программу удаляют.</summary>
    static void Register()
    {
        using var key = Registry.CurrentUser.CreateSubKey(AppsKey);
        key.SetValue("DisplayName", Program.Title);
        key.SetValue("DisplayVersion", Version);
        key.SetValue("DisplayIcon", s_target);
        key.SetValue("InstallLocation", s_folder);
        key.SetValue("InstallDate", $"{WindowsLook.Now:yyyyMMdd}");
        key.SetValue("UninstallString", $"\"{s_target}\" {SetupApp.RemoveArgument}");
        key.SetValue("QuietUninstallString", $"\"{s_target}\" {SetupApp.RemoveArgument} {SetupApp.QuietArgument}");
        key.SetValue("EstimatedSize", (int)(new FileInfo(s_target).Length / 1024));
        key.SetValue("NoModify", 1);
        key.SetValue("NoRepair", 1);
    }

    /// <summary>Запускает поставленный остров и разрешает ему взять клавиатуру: он начнёт с подсказок.</summary>
    public static void Launch()
    {
        PInvoke.AllowSetForegroundWindow(uint.MaxValue);
        Explorer.Execute(s_target, null, s_folder);
    }

    /// <summary>Остров работал, и ради установки его попросили закрыться.</summary>
    public static bool HasClosedIsland { get; private set; }

    /// <summary>Поставить не вышло, а остров уже закрыт или вот-вот закроется: прежний возвращается.</summary>
    public static void Resume()
    {
        if (!IsInstalled) return;
        // Закрываться он может долго, а второй рядом с ним не запустится. Не закрылся и за минуту — значит, работает.
        using (var single = new Mutex(false, Program.Name))
        {
            try { if (!single.WaitOne(TimeSpan.FromMinutes(1))) return; }
            catch (AbandonedMutexException) { }
            single.ReleaseMutex();
        }
        Launch();
    }

    /// <summary>
    /// Просит работающий остров и окно его настроек закрыться: пока они открыты, файл программы не заменить. Закрываются они сами и всё своё успевают записать.
    /// </summary>
    static unsafe void CloseIsland()
    {
        foreach (string name in (ReadOnlySpan<string>)[Preferences.SettingsApp.WindowClass, Signals.WindowClass])
        {
            for (double until = Core.Clock.Now + 10; PInvoke.FindWindow(name, null) is { IsNull: false } window; Thread.Sleep(50))
            {
                if (Core.Clock.Now > until) throw new SetupException(L("Остров открыт и не закрывается. Закройте его сами и попробуйте ещё раз", "The island is open and will not close. Close it yourself and try again"));
                if (name == Signals.WindowClass) HasClosedIsland = true;
                uint id;
                PInvoke.GetWindowThreadProcessId(window, &id);
                PInvoke.PostMessage(window, PInvoke.WM_CLOSE, 0, 0);
                try
                {
                    using var process = Process.GetProcessById((int)id);
                    process.WaitForExit(3000); // окно пропадает раньше, чем закрывается файл
                }
                catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { } // уже закрылся
            }
        }
    }

    // ---- Удаление ----

    /// <param name="withData">Вместе с событиями, любимыми треками и настройками.</param>
    public static void Uninstall(bool withData)
    {
        using var work = new Mutex(false, WorkMutex);
        CloseIsland();
        Dock.SystemTaskbar.RestoreForGood();
        new AppSettings { EarlyStart = null }.SetStartup(null);
        try { SignIn.Remove(); }
        catch (Exception e) { Interop.Log.Write("запуск", $"задание планировщика осталось: {Interop.Log.Describe(e)}"); } // без программы оно ничего не запустит
        PutLink(Environment.SpecialFolder.Programs, isWanted: false);
        PutLink(Environment.SpecialFolder.DesktopDirectory, isWanted: false);
        Registry.CurrentUser.DeleteSubKeyTree(AppsKey, throwOnMissingSubKey: false);
        HistoryFile.Delete(); // чужие сообщения без острова хранить незачем
        NotificationCheck.Forget();
        Interop.Log.Delete();
        if (!withData) return;
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\" + Program.Name, throwOnMissingSubKey: false);
        string data = Path.Combine(FolderOf(Environment.SpecialFolder.LocalApplicationData), Program.Name);
        if (Directory.Exists(data)) Directory.Delete(data, recursive: true);
    }

    /// <summary>
    /// Работающий файл сам себя удалить не может, поэтому за собой прибирает командная строка: ждёт, пока программа закроется, и удаляет её.
    /// Папку — только если в ней больше ничего нет.
    /// </summary>
    public static void RemoveFilesAfterExit()
    {
        // Пути — в переменных: в самой команде знаки вроде & и ^ из имени пользователя значили бы другое.
        const string command = "/d /c for /l %i in (1,1,60) do @(del /f /q \"%ISLAND_FILE%\" 2>nul & if not exist \"%ISLAND_FILE%\" (rd \"%ISLAND_FOLDER%\" 2>nul & exit) & ping -n 2 127.0.0.1 >nul)";
        var start = new ProcessStartInfo("cmd.exe", command) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory };
        (start.Environment["ISLAND_FILE"], start.Environment["ISLAND_FOLDER"]) = (s_target, s_folder);
        Process.Start(start)?.Dispose();
    }

    // ---- Ярлыки ----

    /// <summary>Ярлык назван на языке, на котором остров поставили. С тех пор язык могли сменить, поэтому свой узнаётся под любым из имён.</summary>
    static string[] LinksIn(Environment.SpecialFolder folder) => [.. Program.Titles.Select(title => Path.Combine(FolderOf(folder), title + ".lnk"))];

    /// <summary>Оставляет в этой папке один ярлык с нынешним именем или ни одного.</summary>
    static void PutLink(Environment.SpecialFolder folder, bool isWanted)
    {
        string own = Path.Combine(FolderOf(folder), Program.Title + ".lnk");
        foreach (string link in LinksIn(folder))
            if (!(isWanted && link == own) && PointsHere(link)) File.Delete(link);
        if (isWanted) CreateLink(own);
    }

    static unsafe void CreateLink(string link)
    {
        PInvoke.CoCreateInstance(typeof(ShellLink).GUID, null, CLSCTX.CLSCTX_INPROC_SERVER, out IShellLinkW* its).ThrowOnFailure();
        fixed (char* path = s_target, folder = s_folder, about = L("Остров у верхнего края экрана", "An island at the top of the screen"))
        {
            its->SetPath(path);
            its->SetWorkingDirectory(folder);
            its->SetDescription(about);
        }
        its->QueryInterface(out IPersistFile* file).ThrowOnFailure();
        fixed (char* name = link) file->Save(name, true);
        file->Release();
        its->Release();
    }

    /// <summary>Ведёт ли этот ярлык к поставленному острову. Чужой с таким же именем трогать нельзя.</summary>
    static unsafe bool PointsHere(string link)
    {
        if (!File.Exists(link)) return false;
        const int length = 1024;
        char* target = stackalloc char[length];
        PInvoke.CoCreateInstance(typeof(ShellLink).GUID, null, CLSCTX.CLSCTX_INPROC_SERVER, out IShellLinkW* its).ThrowOnFailure();
        try
        {
            its->QueryInterface(out IPersistFile* file).ThrowOnFailure();
            fixed (char* name = link) file->Load(name, STGM.STGM_READ);
            file->Release();
            its->GetPath(target, length, null, 0);
        }
        catch (System.Runtime.InteropServices.COMException) { return false; } // это не ярлык
        finally { its->Release(); }
        return new string(target).Equals(s_target, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Почему не вышло, для окна: со строчной буквы и без точки.</summary>
    public static string Reason(Exception e) => e switch
    {
        SetupException => e.Message,
        UnauthorizedAccessException or SecurityException => L("Windows не дала заменить файл программы. Возможно, его держит антивирус", "Windows did not let the program file be replaced. An antivirus may be holding it"),
        IOException when (uint)e.HResult is 0x80070070 or 0x80070027 => L("На диске не хватает места", "There is not enough disk space"),
        IOException => L("Файл программы занят. Подождите минуту и попробуйте ещё раз", "The program file is busy. Wait a minute and try again"),
        _ => L($"Что-то пошло не так: {e.Message}", $"Something went wrong: {e.Message}"),
    };
}
