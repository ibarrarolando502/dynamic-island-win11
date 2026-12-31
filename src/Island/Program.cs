using Island.Dock;
using Island.Interop;
using Island.Services;
using Island.Shell;
using Windows.System;

namespace Island;

static class Program
{
    /// <summary>Имя для реестра, автозапуска и папок. Просто «Island» занято: так называется браузер, и его раздел в реестре встречается даже без него самого.</summary>
    public const string Name = "DynamicIsland";
    /// <summary>Как программа названа для человека: в «Пуске», в «Параметрах» и на ярлыке.</summary>
    public static string Title => L(Titles[0], Titles[1]);
    /// <summary>Все её названия: язык могли сменить и после установки.</summary>
    public static readonly string[] Titles = ["Остров", "Island"];

    static bool s_isIsland; // а не помощник, не настройки и не показ

    [STAThread]
    static void Main(string[] args)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) => OnCrash(e.ExceptionObject);
        IsEnglish = new Settings.AppSettings().IsEnglish; // помощникам язык тоже нужен: о неудачах говорят они

        // Это не остров, а его короткоживущий помощник, см. ShellPicture.
        if (args is [ShellPicture.Argument, var size, .. var names])
        {
            ShellPicture.Serve(size, names);
            return;
        }

        if (args is [ToastDetails.Argument, var side, .. var ids])
        {
            ToastDetails.Serve(side, ids);
            return;
        }

        if (args is [ToastClick.Argument])
        {
            ToastClick.Serve();
            return;
        }

        if (args is [ToastPopup.Argument])
        {
            ToastPopup.Serve();
            return;
        }

        if (args is [Setup.Updates.Argument, .. var asked])
        {
            Setup.Updates.Serve(isAsked: asked.Length > 0);
            return;
        }

        if (args is [Workshop.Job.Argument])
        {
            Workshop.Job.Serve();
            return;
        }

        if (args is [AppHelper.Argument, .. var asks])
        {
            AppHelper.Serve(asks);
            return;
        }

        if (args is [SearchHelper.Argument])
        {
            SearchHelper.Serve();
            return;
        }

        // Сторож: вернёт панель задач Windows, если остров оборвут.
        if (args is [SystemTaskbar.GuardArgument, var parent])
        {
            SystemTaskbar.Serve(parent);
            return;
        }

        // Планировщик Windows запускает остров раньше остальных программ, см. SignIn.
        if (args is [Setup.SignIn.Argument])
        {
            Log.Start("посредник");
            Setup.SignIn.Serve();
            return;
        }

        if (args is [Setup.SignIn.SyncArgument])
        {
            Log.Start("помощник");
            Setup.SignIn.Sync();
            return;
        }

        // Настройки — отдельное окно со своим процессом, см. Preferences.
        if (args is [Preferences.SettingsApp.Argument, .. var page])
        {
            Preferences.SettingsApp.Run(page);
            return;
        }

        // Установка и удаление, см. Setup.
        bool isRemoving = args.Contains(Setup.SetupApp.RemoveArgument), isQuiet = args.Contains(Setup.SetupApp.QuietArgument);
        if (isRemoving || Setup.SetupApp.IsSetupFile && args.All(word => word is Setup.SetupApp.QuietArgument or Setup.SetupApp.UpdateArgument))
        {
            Setup.SetupApp.Run(isRemoving, isQuiet, isUpdate: args.Contains(Setup.SetupApp.UpdateArgument));
            return;
        }

        // --demo показывает все состояния на вымышленных данных и ничего не меняет в системе.
        bool isDemo = args.Contains("--demo");
        using var single = new Mutex(true, isDemo ? Name + ".Demo" : Name, out bool isFirst);
        bool isEarly = args.Contains(Setup.SignIn.EarlyArgument), isByPerson = !isEarly && !args.Contains(Setup.SignIn.StartupArgument);
        if (!isFirst)
        {
            if (isByPerson) Signals.Send(Signal.Show);
            return;
        }
        if (!isByPerson && Setup.Installer.IsWorking) return; // остров как раз обновляется, и запустит его сам установщик

        // Скачанное в прошлый раз: поставить его проще всего сейчас, пока острова ещё нет на экране. Но сразу после входа человек увидел бы вместо своей панели прежнюю, и тогда оно ждёт, пока он отойдёт.
        if (!isDemo && Setup.Updates.IsPossible && (!isEarly || Setup.Updates.IsOverdue) && new Settings.AppSettings().UpdatesItself && Setup.Updates.Install())
        {
            // Пока установщик не взялся за дело, место острова занято: иначе сюда вклинился бы автозапуск, и прежняя версия не дала бы себя заменить.
            for (double until = Core.Clock.Now + 10; !Setup.Installer.IsWorking && Core.Clock.Now < until;) Thread.Sleep(20);
            return;
        }

        // Свои части программа подгружает из этого файла и посреди работы. Пока он открыт, его не переименовать и не перенести.
        using var file = File.OpenHandle(Environment.ProcessPath!);

        CompositionInterop.CreateDispatcherQueue();
        SynchronizationContext.SetSynchronizationContext(new UiThreadContext(DispatcherQueue.GetForCurrentThread()));

        var loop = new MessageLoop();
        using var services = isDemo ? DemoServices.Create(loop) : IslandServices.CreateForSystem(loop);
        s_isIsland = !isDemo;
        using var app = new App(loop, services, isDemo);
        loop.Run();
    }

    /// <summary>Последнее, что программа делает перед падением.</summary>
    public static void OnCrash(object error)
    {
        try
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Name);
            Directory.CreateDirectory(folder);
            File.AppendAllText(Path.Combine(folder, "crash.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {error}\n\n");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Log.Write("падение", $"{error.GetType().Name}, подробности в crash.log");

        if (!s_isIsland) return;
        SystemTaskbar.Restore(); // без панели задач человек остаться не должен
        WinKeys.Restore(); // и без «Пуска»
        LevelWindow.Restore(); // иначе громкость не показывал бы уже никто
        Task.Run(ToastWindow.Restore).Wait(500); // а уведомления — Windows
    }
}
