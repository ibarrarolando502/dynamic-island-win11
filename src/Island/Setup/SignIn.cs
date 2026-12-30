using System.Diagnostics;
using System.Runtime.InteropServices;
using Island.Core;
using Island.Core.Dock;
using Island.Dock;
using Island.Interop;
using Island.Settings;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.System.RemoteDesktop;
using Windows.Win32.System.TaskScheduler;
using Windows.Win32.System.Threading;

namespace Island.Setup;

/// <summary>
/// Ранний запуск. Своей панели задач нужно опередить панель Windows, а обычный автозапуск для этого слишком нетороплив, см. <see cref="SignInTask"/>. Поэтому, пока включены и своя панель, и автозапуск,
/// у острова есть ещё и задание планировщика. Обычный автозапуск остаётся: не сработает задание — остров запустится, как раньше, а сработает — вторая копия молча закроется.
/// </summary>
static unsafe class SignIn
{
    /// <summary>С этим параметром программу запускает планировщик, см. <see cref="Serve"/>.</summary>
    public const string Argument = "--sign-in";
    /// <summary>Привести задание в согласие с настройками, см. <see cref="Sync"/>.</summary>
    public const string SyncArgument = "--sign-in-task";
    /// <summary>Остров запустил не человек, а Windows: рано, через посредника, или обычным автозапуском.</summary>
    public const string EarlyArgument = "--early", StartupArgument = "--startup";

    /// <summary>Столько секунд после входа Windows ещё собирает себя: часть программ она в это время не знает, а службы отвечают через раз.</summary>
    const double Settling = 30;
    /// <summary>Сколько секунд посредник ждёт проводника и как часто его ищет, в миллисекундах.</summary>
    const double Patience = 30;
    const int Step = 15;

    // ---- Вход ----

    static readonly double s_at = Clock.Now - ReadAge();

    /// <summary>Сколько секунд назад человек вошёл в Windows; бесконечность, если она этого не говорит.</summary>
    public static double Age => Clock.Now - s_at;

    /// <summary>Через сколько секунд Windows можно будет верить на слово; 0, если уже.</summary>
    public static double CalmIn => Math.Max(0, Settling - Age);

    static double ReadAge()
    {
        PWSTR buffer;
        uint size;
        if (!PInvoke.WTSQuerySessionInformation(default, PInvoke.WTS_CURRENT_SESSION, WTS_INFO_CLASS.WTSSessionInfoEx, &buffer, &size)) return double.PositiveInfinity;
        long at = ((WTSINFOEXW*)buffer.Value)->Data.WTSInfoExLevel1.LogonTime;
        PInvoke.WTSFreeMemory(buffer);
        double age = at <= 0 ? -1 : (DateTime.UtcNow - DateTime.FromFileTimeUtc(at)).TotalSeconds;
        return age < 0 ? double.PositiveInfinity : age; // часы успели перевести
    }

    // ---- Посредник ----

    /// <summary>
    /// Всё, что запустил планировщик, он держит вместе с потомками и обрывает разом: туда попали бы и сторож панели, и каждая программа, открытая из «Пуска». Выйти оттуда нельзя, но можно родиться не там.
    /// Поэтому планировщик запускает посредника, а тот просит Windows записать острову в родители проводник: получается то же, что после обычного автозапуска. Сам посредник тут же закрывается.
    /// </summary>
    public static void Serve()
    {
        if (Wanted(new()) is null)
        {
            Log.Write("запуск", $"ранний запуск больше не нужен");
            Sync(); // автозапуск выключили, пока острова не было: например, в диспетчере задач
            return;
        }
        double start = Clock.Now;
        uint shell;
        while ((shell = FindShell()) == 0)
        {
            if (Clock.Now - start > Patience)
            {
                Log.Write("запуск", $"проводника нет, остров запустит обычный автозапуск");
                return;
            }
            Thread.Sleep(Step);
        }
        double found = Clock.Now;
        bool isStarted = Launch(shell);
        Log.Write("запуск", $"посредник: от входа {Age:0.00} с, проводника ждал {(found - start) * 1000:0} мс, остров {(isStarted ? "запущен" : $"не запустился, ошибка {Marshal.GetLastPInvokeError()}")}");
    }

    /// <summary>Проводник этого входа: он есть раньше, чем его окна.</summary>
    static uint FindShell()
    {
        using var own = Process.GetCurrentProcess();
        uint found = 0;
        foreach (var its in Process.GetProcessesByName("explorer"))
            using (its)
                if (found == 0 && its.SessionId == own.SessionId && AppHelper.IsExplorer(WindowOwner.PathOf((uint)its.Id))) found = (uint)its.Id;
        return found;
    }

    static bool Launch(uint parent)
    {
        var shell = PInvoke.OpenProcess(PROCESS_ACCESS_RIGHTS.PROCESS_CREATE_PROCESS, false, parent);
        if (shell.IsNull) return false;
        nuint size = 0;
        PInvoke.InitializeProcThreadAttributeList(default, 1, 0, &size);
        byte* room = stackalloc byte[(int)size];
        var traits = new LPPROC_THREAD_ATTRIBUTE_LIST(room);
        PROCESS_INFORMATION process = default;
        bool isStarted = false;
        if (PInvoke.InitializeProcThreadAttributeList(traits, 1, 0, &size))
        {
            string file = Environment.ProcessPath!;
            var command = $"\"{file}\" {EarlyArgument}\0".ToCharArray();
            var startup = new STARTUPINFOEXW { lpAttributeList = traits };
            (startup.StartupInfo.cb, startup.StartupInfo.dwFlags) = ((uint)sizeof(STARTUPINFOEXW), STARTUPINFOW_FLAGS.STARTF_FORCEOFFFEEDBACK);
            fixed (char* text = command, folder = Path.GetDirectoryName(file))
                isStarted = PInvoke.UpdateProcThreadAttribute(traits, 0, PInvoke.PROC_THREAD_ATTRIBUTE_PARENT_PROCESS, &shell, (nuint)sizeof(HANDLE), null, null)
                    && PInvoke.CreateProcess(default(PCWSTR), text, null, null, false, PROCESS_CREATION_FLAGS.EXTENDED_STARTUPINFO_PRESENT, null, folder, (STARTUPINFOW*)&startup, &process);
            PInvoke.DeleteProcThreadAttributeList(traits);
        }
        foreach (var handle in (ReadOnlySpan<HANDLE>)[process.hThread, process.hProcess, shell]) if (!handle.IsNull) PInvoke.CloseHandle(handle);
        return isStarted;
    }

    // ---- Задание ----

    /// <summary>Что должно запускать задание: эту самую программу или ничего. Без своей панели торопиться незачем, а без автозапуска нельзя.</summary>
    public static string? Wanted(AppSettings settings) => settings.OwnTaskbar && settings.StartWithWindows && settings.LateStart != Installer.Version ? Environment.ProcessPath : null;

    /// <summary>Вместе с Windows запускается другая копия острова. Задание тогда её дело, а прежняя о заданиях могла и не слышать.</summary>
    public static bool IsForeign(AppSettings settings) => settings.Startup is not null && !settings.StartWithWindows;

    /// <summary>Заводит задание, если оно нужно, и убирает, если нет. Звать не из острова: библиотека планировщика осталась бы у него в памяти.</summary>
    public static void Sync()
    {
        using var turn = new Mutex(false, Program.Name + ".SignIn"); // помощников бывает и два сразу
        try { if (!turn.WaitOne(TimeSpan.FromMinutes(1))) return; }
        catch (AbandonedMutexException) { }
        var settings = new AppSettings();
        try
        {
            while (!IsForeign(settings))
            {
                string? program = Wanted(settings);
                string outcome = program is null ? Remove() ? "убрано" : "его и не было" : Register(program);
                settings.EarlyStart = program;
                Log.Write("запуск", $"задание планировщика: {outcome}");
                if (Wanted(settings) == program) break; // иначе переключатель вернули, пока планировщик думал
            }
        }
        // Планировщик выключен или запрещён политикой. Тогда остров запускается, как и раньше, вместе с остальными программами.
        catch (Exception e) { Log.Write("запуск", $"задание планировщика не вышло: {Log.Describe(e)}"); }
        finally { turn.ReleaseMutex(); }
    }

    static string Register(string program)
    {
        string user = Account.Sid, name = SignInTask.Name(Program.Name, user);
        if (user.Length == 0) throw new UnauthorizedAccessException("неизвестно, для кого");
        var folder = Open();
        IRegisteredTask* task = null;
        try
        {
            string? its = Read(folder, name);
            if (its is not null && SignInTask.IsSame(its, program, Argument)) return SignInTask.IsEnabled(its) ? "на месте" : "на месте, но выключено человеком";
            string text = SignInTask.Write(program, Argument, user, L("Запускает остров сразу после входа, чтобы его панель задач появилась раньше панели Windows. Включается и выключается в настройках острова.", "Starts the island right after you sign in, so that its taskbar appears before the Windows one. Turn it on or off in the island settings."), isEnabled: its is null || SignInTask.IsEnabled(its));
            using var path = new Text(name);
            using var body = new Text(text);
            folder->RegisterTask(path.Value, body.Value, (int)TASK_CREATION.TASK_CREATE_OR_UPDATE, default, default, TASK_LOGON_TYPE.TASK_LOGON_INTERACTIVE_TOKEN, default, &task);
            return its is null ? "заведено" : "обновлено";
        }
        finally
        {
            if (task is not null) task->Release();
            folder->Release();
        }
    }

    /// <returns>false, если убирать было нечего.</returns>
    public static bool Remove()
    {
        string name = SignInTask.Name(Program.Name, Account.Sid);
        var folder = Open();
        try
        {
            if (Read(folder, name) is null) return false;
            using var path = new Text(name);
            folder->DeleteTask(path.Value, 0);
            return true;
        }
        finally { folder->Release(); }
    }

    static ITaskFolder* Open()
    {
        PInvoke.CoCreateInstance(typeof(Windows.Win32.System.TaskScheduler.TaskScheduler).GUID, null, CLSCTX.CLSCTX_INPROC_SERVER, out ITaskService* service).ThrowOnFailure();
        try
        {
            ITaskFolder* folder;
            using var root = new Text(@"\");
            service->Connect(default, default, default, default);
            service->GetFolder(root.Value, &folder);
            return folder;
        }
        finally { service->Release(); }
    }

    /// <returns>Задание, как его пересказывает планировщик; null, если такого нет.</returns>
    static string? Read(ITaskFolder* folder, string name)
    {
        IRegisteredTask* task;
        using var path = new Text(name);
        try { folder->GetTask(path.Value, &task); }
        catch (FileNotFoundException) { return null; }
        try
        {
            using var its = new Text(task->Xml);
            return its.Value.ToString();
        }
        finally { task->Release(); }
    }

    /// <summary>Строка, какой её ждёт и отдаёт планировщик.</summary>
    readonly struct Text(BSTR value) : IDisposable
    {
        public Text(string text) : this(new BSTR(Marshal.StringToBSTR(text))) { }
        public BSTR Value { get; } = value;
        public void Dispose() => Marshal.FreeBSTR((nint)Value.Value);
    }
}
