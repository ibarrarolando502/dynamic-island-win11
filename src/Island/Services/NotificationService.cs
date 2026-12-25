using System.ComponentModel;
using System.Diagnostics;
using Island.Core;
using Island.Interop;
using Island.Settings;
using Microsoft.Win32;
using Windows.Win32;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Island.Services;

/// <summary>
/// Уведомления других программ через слушатель Windows. Обычной программе он открыт сразу, без вопроса пользователю,
/// поэтому согласие спрашивает сам остров, и до него служба ничего не подключает и не читает.
/// Сигнал системы лишь помечает, что список устарел, и он читается заново: у заменённого уведомления новый номер, а об уходе прежнего отдельно не сообщают.
/// Чтение идёт в фоне и строго по очереди, состояние меняется только в потоке интерфейса.
/// </summary>
internal sealed class NotificationService : INotificationService, IDisposable
{
    const string AppsFolder = @"shell:AppsFolder\";
    const int IconSize = 48;

    /// <param name="Arrived">Пришедшие с прошлого чтения, о которых стоит сообщить.</param>
    /// <param name="IsQuiet">Новое пришло, но включено «не беспокоить».</param>
    sealed record Reading(NotificationAccess Access, AppNotification[] Entries, AppNotification[] Arrived, bool IsQuiet = false);

    readonly AppSettings _settings;
    readonly SynchronizationContext _ui = SynchronizationContext.Current!;
    readonly Dictionary<string, Picture?> _icons = [];
    AppNotification[]? _entries; // без значков, новые сначала; null, пока список ни разу не прочитан
    bool _isConnected, _isReading, _isStale;

    public NotificationAccess Access { get; private set; } = NotificationAccess.NeedsSetup;
    public IReadOnlyList<AppNotification> Items { get; private set; } = [];
    public event Action? Changed;
    public event Action<AppNotification>? Arrived;
    public event Action? Passed;

    public NotificationService(AppSettings settings)
    {
        _settings = settings;
        if (settings.ReadNotifications) Connect();
    }

    public async void RequestAccess()
    {
        switch (Access)
        {
            case NotificationAccess.NeedsSetup:
                _settings.ReadNotifications = true;
                Connect();
                break;
            case NotificationAccess.NeedsPermission:
                // Вопрос Windows показывает только из потока интерфейса.
                try { await UserNotificationListener.Current.RequestAccessAsync(); }
                catch (Exception) { } // те же причины, что в ReadAsync
                Refresh();
                break;
            case NotificationAccess.Denied:
                await Task.Run(() => Launch("ms-settings:privacy-notifications"));
                break;
        }
    }

    public void Reload()
    {
        if (_settings.ReadNotifications == _isConnected) return;
        if (_isConnected) Disconnect();
        else Connect();
    }

    void Connect()
    {
        _isConnected = true;
        NotificationSignal.Start(() => _ui.Post(static self => ((NotificationService)self!).Refresh(), this));
        Refresh();
    }

    public void Disconnect()
    {
        _settings.ReadNotifications = false;
        Dispose();
        _entries = null;
        _icons.Clear();
        Publish(NotificationAccess.NeedsSetup);
    }

    public void Dispose()
    {
        _isConnected = false;
        NotificationSignal.Stop();
    }

    // async void: ошибка в самом приложении должна быть видна, а не остаться в забытой задаче.
    public async void Refresh()
    {
        _isStale = true;
        if (_isReading) return;
        _isReading = true;
        while (_isStale && _isConnected)
        {
            _isStale = false;
            var known = _entries;
            var reading = await Task.Run(() => ReadAsync(known));
            if (reading is not null && _isConnected) Apply(reading);
        }
        _isReading = false;
    }

    // ---- Фон: чтение ----

    /// <param name="known">Уже прочитанное: само уведомление не меняется, поэтому второй раз его не разбирают.</param>
    /// <returns>null, если служба уведомлений не ответила. Повтором станет следующий сигнал или открытие страницы.</returns>
    static async Task<Reading?> ReadAsync(AppNotification[]? known)
    {
        try
        {
            var listener = UserNotificationListener.Current;
            var access = listener.GetAccessStatus() switch
            {
                UserNotificationListenerAccessStatus.Allowed => NotificationAccess.Granted,
                UserNotificationListenerAccessStatus.Denied => NotificationAccess.Denied,
                _ => NotificationAccess.NeedsPermission,
            };
            if (access != NotificationAccess.Granted) return new(access, [], []);

            var entries = new List<AppNotification>();
            foreach (var source in await listener.GetNotificationsAsync(NotificationKinds.Toast))
            {
                uint id = source.Id;
                if ((Array.Find(known ?? [], entry => entry.Id == id) ?? Describe(source)) is { } entry) entries.Add(entry);
            }
            entries.Sort((a, b) => (b.Time, b.Id).CompareTo((a.Time, a.Id))); // у пришедших разом время бывает одинаковым

            AppNotification[] arrived = known is null ? [] : [.. entries.Except(known).Where(HasBanner)];
            bool isQuiet = arrived.Length > 0 && ToastNotificationManager.GetDefault().NotificationMode != ToastNotificationMode.Unrestricted;
            return new(access, [.. entries], isQuiet ? [] : arrived, isQuiet);
        }
        // Служба уведомлений Windows ещё не запустилась после входа или перезапускается; CsWinRT превращает её коды в исключения разных типов.
        catch (Exception) { return null; }
    }

    /// <returns>null, если программа не представилась Windows: слушатель отдаёт и такие уведомления, но в самом центре уведомлений их нет.</returns>
    static AppNotification? Describe(UserNotification source)
    {
        try
        {
            var app = source.AppInfo;
            string[] lines = [.. source.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements().Select(line => OneLine(line.Text)) ?? []];
            string title = lines.FirstOrDefault() ?? "", text = string.Join(' ', lines.Skip(1).Where(line => line.Length > 0));
            return new(source.Id, app.DisplayInfo.DisplayName, title, text, source.CreationTime.UtcDateTime, null, app.AppUserModelId);
        }
        // Для таких AppInfo отвечает ошибкой. Другие ошибки документация тоже советует ловить у каждого уведомления отдельно, чтобы не пропали остальные.
        catch (Exception) { return null; }
    }

    /// <summary>Окошки отдельной программы можно выключить в параметрах Windows: тогда её уведомления молча ложатся в центр, и остров о них тоже не говорит.</summary>
    static bool HasBanner(AppNotification item) =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Notifications\Settings\" + item.AppId, "ShowBanner", null) is not 0;

    /// <summary>В пустом заголовке приходят переводы строк и табуляции из разметки, а внутри текста бывают абзацы.</summary>
    static string OneLine(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Файл, который программа записала в реестр как значок своих уведомлений, а если его нет — сама программа из меню «Пуск».</summary>
    static string IconSource(string app)
    {
        string file = Environment.ExpandEnvironmentVariables(Registry.GetValue(@"HKEY_CLASSES_ROOT\AppUserModelId\" + app, "IconUri", null) as string ?? "");
        return File.Exists(file) ? file : AppsFolder + app;
    }

    // ---- Поток интерфейса: состояние ----

    void Apply(Reading reading)
    {
        // Когда доступ вернут, прежние уведомления не должны сойти за новые.
        _entries = reading.Access == NotificationAccess.Granted ? reading.Entries : null;
        Publish(reading.Access);
        if (reading.IsQuiet) Passed?.Invoke();
        foreach (var entry in reading.Arrived.Reverse()) Arrived?.Invoke(WithIcon(entry));
        LoadIcons();
    }

    void Publish(NotificationAccess access)
    {
        AppNotification[] items = [.. (_entries ?? []).Select(WithIcon)];
        if (access == Access && items.SequenceEqual(Items)) return;
        (Access, Items) = (access, items);
        Changed?.Invoke();
    }

    AppNotification WithIcon(AppNotification entry) => entry with { Icon = _icons.GetValueOrDefault(entry.AppId) };

    /// <summary>Значки программ, которых ещё не было. Пока они не готовы, уведомления показываются без них.</summary>
    async void LoadIcons()
    {
        string[] apps = [.. (_entries ?? []).Select(entry => entry.AppId).Distinct().Except(_icons.Keys)];
        if (apps.Length == 0) return;
        foreach (string app in apps) _icons[app] = null;

        string[] sources = await Task.Run(() => apps.Select(IconSource).ToArray());
        int next = 0;
        await foreach (var icon in ShellPicture.LoadAsync(sources, IconSize))
        {
            _icons[apps[next++]] = icon;
            Publish(Access);
        }
    }

    // ---- Команды ----

    public async void Open(AppNotification notification)
    {
        // Пока на него смотрели, программа могла его заменить, и тогда открывается новое. А если убрала совсем, остаётся открыть её саму.
        var entries = _entries ?? [];
        var its = Array.Find(entries, entry => entry.Id == notification.Id)
            ?? Array.Find(entries, entry => entry.AppId == notification.AppId && entry.Title == notification.Title) ?? notification;
        PInvoke.AllowSetForegroundWindow(uint.MaxValue); // щёлкнули по острову, а на передний план выйдет другая программа
        // Окошко узнают по заголовку, а он бывает одинаковым: нажимать можно, только если новее с таким же нет.
        bool isNewest = Array.Find(entries, entry => entry.Title == its.Title)?.Id == its.Id;
        if (isNewest && await Task.Run(() => ToastPress.Press(its.Title)))
        {
            Refresh(); // из центра уведомлений Windows убирает его сама
            return;
        }
        // Окошка уже нет, и о чём было уведомление, программа не узнает: остаётся открыть её саму.
        Run(listener =>
        {
            if (Launch(AppsFolder + its.AppId)) listener.RemoveNotification(its.Id);
            else Launch("ms-actioncenter:"); // программы нет в меню «Пуск», но в центре уведомлений Windows это уведомление откроется как обычно
        });
    }

    public void Dismiss(AppNotification notification) => Run(listener => listener.RemoveNotification(notification.Id));

    /// <summary>По одному, а не ClearNotifications: тот убрал бы и то, что пришло только что и на странице ещё не показано.</summary>
    public void DismissAll()
    {
        var items = Items;
        Run(listener => { foreach (var item in items) listener.RemoveNotification(item.Id); });
    }

    async void Run(Action<UserNotificationListener> command)
    {
        try { await Task.Run(() => command(UserNotificationListener.Current)); }
        catch (Exception) { } // те же причины, что в ReadAsync; что вышло на самом деле, покажет свежий список
        Refresh();
    }

    /// <returns>false, если открывать нечего.</returns>
    static bool Launch(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Win32Exception) { return false; } // у программы нет ярлыка в меню «Пуск», или её успели удалить
    }
}
