using Island.Core;
using Island.Interop;
using Island.Rendering;
using Island.Services;
using Island.Settings;
using Island.Shell;
using Windows.System;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;

namespace Island.Preferences;

/// <summary>
/// Настройки — отдельный процесс этой же программы с обычным окном: пока оно закрыто, памяти острова оно не занимает.
/// Всё выбранное сразу ложится в реестр, а острову об этом говорит сигнал.
/// </summary>
sealed class SettingsApp : IDisposable
{
    public const string Argument = "--settings";
    /// <summary>Имя программы здесь затем, чтобы пробная копия не нашла настоящее окно.</summary>
    public const string WindowClass = Program.Name + ".Settings";

    /// <summary>Столько секунд живёт прежняя картинка после смены масштаба: у её пружин должен пройти хотя бы кадр, см. Animations.</summary>
    const double RetiredTime = 2;

    static string Title => L("Настройки острова", "Island settings");

    readonly SettingsWindow _window = new(WindowClass, Title, new(620, 720)); // ниже страницы «Остров» и «Система» листались бы на несколько точек
    readonly AppSettings _settings = new();
    readonly CalendarService _calendar;
    readonly HolidayService _holidays;
    readonly NotificationService _notifications;
    readonly Painter _painter;
    readonly ContainerVisual _root;
    readonly DesktopWindowTarget _target; // без этой ссылки сборщик мусора уберёт обёртку и окно опустеет
    readonly MessageLoop.Alarm _refresh, _cleanup;
    SettingsView _view;
    object? _retired;

    /// <param name="words">С чем окно открывают: имя страницы, если нужна не первая.</param>
    public static void Run(string[] words)
    {
        SettingsTab? wanted = words is [var word] && Enum.TryParse(word, out SettingsTab its) && Enum.IsDefined(its) ? its : null;
        using var single = new Mutex(true, Program.Name + ".Settings", out bool isFirst);
        if (!isFirst)
        {
            SettingsWindow.ShowExisting(WindowClass, (int?)wanted);
            return;
        }
        using var file = File.OpenHandle(Environment.ProcessPath!); // см. Program
        CompositionInterop.CreateDispatcherQueue();
        SynchronizationContext.SetSynchronizationContext(new UiThreadContext(DispatcherQueue.GetForCurrentThread()));
        var loop = new MessageLoop();
        using var app = new SettingsApp(loop, wanted ?? SettingsTab.Keys);
        loop.Run();
    }

    SettingsApp(MessageLoop loop, SettingsTab tab)
    {
        _refresh = loop.CreateAlarm(Refresh);
        _cleanup = loop.CreateAlarm(_ => _retired = null);
        (_calendar, _holidays, _notifications) = (new(_settings), new(_settings), new(_settings, hasHistory: false)); // историю ведёт только сам остров

        var compositor = new Compositor();
        _painter = new(compositor, _window.Scale);
        _root = compositor.CreateContainerVisual();
        _target = CompositionInterop.CreateWindowTarget(compositor, _window.Hwnd);
        _target.Root = _root;
        _view = CreateView(tab);

        _calendar.Changed += Refresh;
        _holidays.Changed += Refresh;
        _notifications.Changed += Refresh;

        _window.PointerMoved += point => Do(() => _view.PointerMoved(point));
        _window.PointerPressed += point => Do(() => _view.PointerPressed(point));
        _window.PointerReleased += point => Do(() => _view.PointerReleased(point));
        _window.PointerLeft += () => Do(() => _view.PointerLeft());
        _window.Scrolled += steps => Do(() => _view.Scroll(steps));
        _window.Typed += letter => Do(() => _view.Type(letter));
        _window.KeyPressed += (key, isRepeat) => Do(() =>
        {
            if (!_view.Press(key, isRepeat)) loop.Quit();
        });
        _window.Recorded += (key, modifiers) => Do(() => _view.Record(key, modifiers));
        _window.Activated += () => Do(() => _view.Activate());
        _window.Deactivated += () => Do(() => _view.Deactivate());
        _window.ScaleChanged += () => Do(Rebuild);
        _window.CloseRequested += loop.Quit;
        _window.PageAsked += page => Do(() => _view.Turn((SettingsTab)page));

        Refresh();
        _window.Show();

        void Do(Action action)
        {
            action();
            Refresh();
        }
    }

    /// <summary>Собирает картинку заново: сменился масштаб экрана или язык.</summary>
    void Rebuild()
    {
        _view.Close();
        (_retired, _cleanup.Due) = (_view, Clock.Now + RetiredTime);
        _painter.Scale = _window.Scale;
        _root.Children.RemoveAll();
        _view = CreateView(_view.Current);
    }

    /// <summary>Выбрали другой язык. Просит об этом строка прежней картинки, и сменить её можно, только когда она закончит.</summary>
    void Retell() => SynchronizationContext.Current!.Post(_ =>
    {
        IsEnglish = _settings.IsEnglish;
        _window.Title = Title;
        _holidays.Reload(); // у каждого языка свои названия
        Rebuild();
        Refresh();
    }, null);

    SettingsView CreateView(SettingsTab tab)
    {
        var view = new SettingsView(_painter, _window.Size, tab, new(_window, _settings, _calendar, _holidays, _notifications, Refresh, Retell));
        view.Visual.Scale = new(_window.Scale, _window.Scale, 1); // дальше все размеры логические
        _root.Children.InsertAtTop(view.Visual);
        return view;
    }

    void Refresh() => Refresh(Clock.Now);

    void Refresh(double now)
    {
        if (_view is null) return; // службы отзываются и раньше, чем готова картинка
        _refresh.Due = _view.Update(now);
        _window.IsOverText = _view.IsOverText;
    }

    public void Dispose()
    {
        _view.Close(); // если окно закрыли посреди записи, остров получит свои клавиши обратно
        _window.Hide();
        _target.Dispose();
        _window.Dispose();
        _notifications.Dispose();
        _calendar.Dispose();
        Thread.Sleep(100); // вместе с программой исчезнут и предметы только что запущенных пружин, см. Animations
    }
}

/// <summary>То, чем пользуются страницы настроек.</summary>
sealed record Desk(SettingsWindow Window, AppSettings Settings, ICalendarService Calendar, IHolidayService Holidays, INotificationService Notifications, Action Refresh, Action Retell)
{
    /// <summary>Остров перечитает настройки.</summary>
    public static void Tell() => Signals.Send(Signal.SettingsChanged);
}
