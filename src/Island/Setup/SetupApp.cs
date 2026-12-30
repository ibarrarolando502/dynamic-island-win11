using System.Numerics;
using Island.Core;
using Island.Interop;
using Island.Preferences;
using Island.Rendering;
using Island.Shell;
using Windows.System;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;

namespace Island.Setup;

/// <summary>Окно, в котором остров ставят, обновляют и удаляют. Как и настройки, это отдельный запуск той же программы.</summary>
sealed class SetupApp : IDisposable
{
    /// <summary>С этим параметром программу запускают «Параметры» Windows, чтобы её удалить.</summary>
    public const string RemoveArgument = "--uninstall";
    /// <summary>Без окна и вопросов: для тех, кто ставит программы командами.</summary>
    public const string QuietArgument = "--quiet";
    /// <summary>Вместе с --quiet: так остров обновляет себя сам.</summary>
    public const string UpdateArgument = "--update";

    /// <summary>Пока он занят, установщик открыт.</summary>
    public const string MutexName = Program.Name + ".Setup";
    /// <summary>Открыт ли установщик.</summary>
    public static bool IsRunning => IsHeld(MutexName);

    public static bool IsHeld(string mutex)
    {
        try
        {
            if (!Mutex.TryOpenExisting(mutex, out var its)) return false;
            its.Dispose();
        }
        catch (UnauthorizedAccessException) { } // установщик запустили от имени администратора
        return true;
    }

    /// <summary>Так об этом сообщает и установщик самой Windows.</summary>
    const int AlreadyRunning = 1618;

    /// <summary>Столько секунд живёт прежняя картинка после смены масштаба, см. Animations.</summary>
    const double RetiredTime = 2;

    /// <summary>Установщик отличается от программы только именем файла: DynamicIslandSetup.exe, в том числе «DynamicIslandSetup (1).exe».</summary>
    public static bool IsSetupFile => Path.GetFileName(Environment.ProcessPath!).Contains("Setup", StringComparison.OrdinalIgnoreCase);

    readonly SettingsWindow _window;
    readonly Painter _painter;
    readonly ContainerVisual _root;
    readonly DesktopWindowTarget _target; // без этой ссылки сборщик мусора уберёт обёртку и окно опустеет
    readonly MessageLoop.Alarm _refresh, _cleanup;
    readonly SetupWork _work;
    SetupView _view;
    object? _retired;

    /// <param name="isUpdate">Остров обновляет себя сам, и, чем бы это ни кончилось, он должен вернуться.</param>
    public static void Run(bool isRemoving, bool isQuiet, bool isUpdate)
    {
        using var single = new Mutex(true, MutexName, out bool isFirst);
        if (!isFirst)
        {
            if (!isQuiet) SettingsWindow.ShowExisting(SetupWork.WindowClass);
            else
            {
                Environment.ExitCode = AlreadyRunning;
                if (!isUpdate) return;
                try { single.WaitOne(TimeSpan.FromMinutes(1)); } // тот установщик, может быть, как раз меняет файл
                catch (AbandonedMutexException) { }
                Installer.Resume();
            }
            return;
        }
        if (isQuiet) Environment.ExitCode = RunQuietly(isRemoving, isUpdate) ? 0 : 1;
        else
        {
            CompositionInterop.CreateDispatcherQueue();
            SynchronizationContext.SetSynchronizationContext(new UiThreadContext(DispatcherQueue.GetForCurrentThread()));
            var loop = new MessageLoop();
            var work = new SetupWork(isRemoving);
            using (new SetupApp(loop, work)) loop.Run();
            if (!isRemoving && work.Stage == SetupStage.Failed && Installer.HasClosedIsland) Installer.Resume();
        }
        if (isRemoving && !Installer.IsInstalled) Installer.RemoveFilesAfterExit();
    }

    static bool RunQuietly(bool isRemoving, bool isUpdate)
    {
        try
        {
            if (isRemoving) Installer.Uninstall(withData: false);
            else
            {
                bool isInstalled = Installer.IsInstalled; // тогда всё остаётся так, как выбрал пользователь
                Installer.Install(startsWithWindows: !isInstalled || new Settings.AppSettings().Startup is not null, hasDesktopLink: isInstalled && Installer.HasDesktopLink, _ => { });
                Installer.Launch();
            }
            return true;
        }
        catch (Exception e)
        {
            if (isUpdate || !isRemoving && Installer.HasClosedIsland) Installer.Resume(); // не обновился, но без острова человек остаться не должен
            Program.OnCrash(e);
            return false;
        }
    }

    SetupApp(MessageLoop loop, SetupWork work)
    {
        _work = work;
        _window = new(SetupWork.WindowClass, work.IsRemoving ? L("Удаление острова", "Island removal") : L("Установка острова", "Island setup"), SetupView.Size);
        _refresh = loop.CreateAlarm(Refresh);
        _cleanup = loop.CreateAlarm(_ => _retired = null);
        var compositor = new Compositor();
        _painter = new(compositor, _window.Scale);
        _root = compositor.CreateContainerVisual();
        _target = CompositionInterop.CreateWindowTarget(compositor, _window.Hwnd);
        _target.Root = _root;
        _view = CreateView();

        _work.Changed += Refresh;
        _work.Finished += loop.Quit;
        _window.PointerMoved += point => Do(() => _view.PointerMoved(point));
        _window.PointerPressed += point => Do(() => _view.PointerPressed(point));
        _window.PointerReleased += point => Do(() => _view.PointerReleased(point));
        _window.PointerLeft += () => Do(() => _view.PointerLeft());
        _window.KeyPressed += (key, isRepeat) => Do(() =>
        {
            if (!_view.Press(key, isRepeat) && !_work.IsBusy) loop.Quit();
        });
        _window.ScaleChanged += () => Do(() =>
        {
            (_retired, _cleanup.Due) = (_view, Clock.Now + RetiredTime);
            _painter.Scale = _window.Scale;
            _root.Children.RemoveAll();
            _view = CreateView();
        });
        _window.CloseRequested += () =>
        {
            if (!_work.IsBusy) loop.Quit(); // посреди копирования закрывать нельзя, а длится оно секунды
        };

        Refresh();
        _window.Show();

        void Do(Action action)
        {
            action();
            Refresh();
        }
    }

    SetupView CreateView()
    {
        var view = new SetupView(_painter, _work);
        view.Visual.Scale = new(_window.Scale, _window.Scale, 1);
        _root.Children.InsertAtTop(view.Visual);
        return view;
    }

    void Refresh() => Refresh(Clock.Now);

    void Refresh(double now)
    {
        if (_view is not null) _refresh.Due = _view.Update(now);
    }

    public void Dispose()
    {
        _window.Hide();
        _target.Dispose();
        _window.Dispose();
        Thread.Sleep(100); // вместе с программой исчезнут и предметы только что запущенных пружин, см. Animations
    }
}

enum SetupStage { Asking, Working, Done, Failed }

/// <summary>Сама установка: что выбрано, на чём она сейчас и чем кончилась. Живёт в потоке интерфейса, а работает в своём.</summary>
sealed class SetupWork
{
    /// <summary>Имя программы здесь затем, чтобы пробная копия не нашла настоящее окно.</summary>
    public const string WindowClass = Program.Name + ".Setup";

    /// <summary>Копируется всё за долю секунды. Чтобы было видно, что произошло, каждая часть показывается не меньше этого.</summary>
    const double WorkTime = 1, DoneTime = 1.3;

    readonly SynchronizationContext _ui = SynchronizationContext.Current!;

    public SetupWork(bool isRemoving)
    {
        IsRemoving = isRemoving;
        Installed = Installer.Installed;
        if (isRemoving) Options = [new(L("Вместе с событиями и настройками", "With events and settings"), L("И с любимыми треками. Безвозвратно", "And favorite tracks. This cannot be undone"), false)];
        else Options =
        [
            new(L("Запускать вместе с Windows", "Start with Windows"), L("Остров появится сразу после входа", "The island appears right after you sign in"), Installed is null || new Settings.AppSettings().Startup is not null),
            new(L("Ярлык на рабочем столе", "Desktop shortcut"), L("В меню «Пуск» он будет в любом случае", "It will be in the Start menu anyway"), Installer.HasDesktopLink),
        ];
    }

    public bool IsRemoving { get; }
    /// <summary>Версия, которая стояла до этого.</summary>
    public string? Installed { get; }
    public IReadOnlyList<SetupOption> Options { get; }

    public SetupStage Stage { get; private set; }
    public double Progress { get; private set; }
    public string Problem { get; private set; } = "";
    public bool IsBusy => Stage is SetupStage.Working or SetupStage.Done;

    public event Action? Changed;
    /// <summary>Всё сделано и показано, окно больше не нужно.</summary>
    public event Action? Finished;

    public void Start()
    {
        if (IsBusy) return;
        (Stage, Progress, Problem) = (SetupStage.Working, 0, "");
        Changed?.Invoke();
        bool first = Options[0].IsOn, second = Options.Count > 1 && Options[1].IsOn;
        // Ярлыки и запуск — дело оболочки Windows, а ей нужен свой однопоточный поток.
        var thread = new Thread(() =>
        {
            double start = Clock.Now;
            try
            {
                if (IsRemoving) Installer.Uninstall(withData: first);
                else Installer.Install(first, second, part => Post(() => Progress = part));
                Post(() => Progress = 1);
                Wait(start + WorkTime);
                Post(() => Stage = SetupStage.Done);
                if (!IsRemoving) Installer.Launch();
                Wait(Clock.Now + DoneTime);
                Post(() => Finished?.Invoke());
            }
            catch (Exception e)
            {
                Wait(start + WorkTime);
                Post(() => (Stage, Problem) = (SetupStage.Failed, Installer.Reason(e)));
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        void Post(Action change) => _ui.Post(_ =>
        {
            change();
            Changed?.Invoke();
        }, null);

        static void Wait(double until) => Thread.Sleep(TimeSpan.FromSeconds(Math.Max(0, until - Clock.Now)));
    }
}

/// <summary>То, что можно выбрать до начала.</summary>
sealed class SetupOption(string name, string about, bool isOn)
{
    public string Name => name;
    public string About => about;
    public bool IsOn { get; set; } = isOn;
}
