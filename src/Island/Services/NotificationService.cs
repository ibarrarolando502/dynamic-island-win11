using System.ComponentModel;
using System.Diagnostics;
using Island.Core;
using Island.Interop;
using Island.Settings;
using Island.Shell;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Island.Services;

/// <summary>
/// Уведомления других программ через слушатель Windows. Обычной программе он открыт сразу, без вопроса пользователю,
/// поэтому согласие спрашивает сам остров, и до него служба ничего не подключает и не читает.
/// Сигнал системы лишь помечает, что список устарел, и он читается заново: у заменённого уведомления новый номер, а об уходе прежнего отдельно не сообщают.
/// Чтение идёт в фоне и строго по очереди, состояние меняется только в потоке интерфейса.
/// Кто пишет и от какого сайта, слушатель не говорит, это узнаёт <see cref="ToastDetails"/>. А прочитанное Windows забывает, поэтому историю служба ведёт сама.
/// </summary>
internal sealed class NotificationService : INotificationService, IDisposable
{
    const string AppsFolder = @"shell:AppsFolder\";
    /// <summary>Edge в меню «Пуск»: у имени, под которым он пишет, значка нет, один пустой листок.</summary>
    public const string EdgeItem = AppsFolder + "MSEdge";
    /// <summary>В пикселях экрана: на крупном масштабе 48 точек растянулись бы, и лица стали бы мутными.</summary>
    static readonly int s_side = Math.Max(48, (int)MathF.Ceiling(Views.PeekView.PictureSize * PInvoke.GetDpiForSystem() / 96f));
    /// <summary>Пока на уведомление смотрят, программа может его заменить; что было раньше, к делу не относится.</summary>
    static readonly TimeSpan ReplaceTime = TimeSpan.FromMinutes(1);
    static readonly TimeSpan JustNow = TimeSpan.FromSeconds(10);
    /// <summary>Дольше семи секунд клавишу держат разве что по ошибке.</summary>
    const int MaxKeyChecks = 450;
    /// <summary>По стольким последним собеседникам узнают вкладку, которая названа именем чата.</summary>
    const int MaxTalks = 20;
    /// <summary>О том, что пришло раньше, говорить уже поздно: сигнала Windows не подала, и нашлось оно лишь сейчас.</summary>
    static readonly TimeSpan Late = TimeSpan.FromMinutes(1);
    /// <summary>Полторы минуты: дольше служба уведомлений после входа не запускается.</summary>
    const int MaxMisses = 10;
    /// <summary>Сообщения часто идут одно за другим, и писать историю на диск после каждого незачем.</summary>
    static readonly TimeSpan SaveDelay = TimeSpan.FromSeconds(10);

    /// <param name="Arrived">Только что пришедшие, о которых стоит сказать.</param>
    /// <param name="IsQuiet">Включено «не беспокоить».</param>
    sealed record Reading(NotificationAccess Access, AppNotification[] Entries, AppNotification[] Arrived, bool IsQuiet = false);

    readonly AppSettings _settings;
    readonly bool _hasHistory;
    readonly SynchronizationContext _ui = SynchronizationContext.Current!;
    readonly Dictionary<string, Picture?> _icons = []; // программ и сайтов, см. IconOf
    readonly HashSet<string> _asked = []; // чьи значки уже ищут
    readonly Dictionary<uint, ToastDetails> _details = []; // о тех, что лежат в центре уведомлений
    readonly List<AppNotification> _unasked = []; // о ком ещё не спрашивали; мессенджер мог их уже и убрать
    readonly HashSet<uint> _dismissed = []; // убранные: начатое раньше чтение могло бы вернуть их в историю
    AppNotification[]? _entries; // как их отдал слушатель, новые сначала; null, пока список ни разу не прочитан
    NotificationHistory? _history; // null, пока не прочитана с диска и если её не ведут
    bool _isConnected, _isReading, _isStale, _isLooking, _isShown, _isDirty, _isSaving;
    int _misses; // столько раз служба ещё не ответила
    uint _lastRead = uint.MaxValue; // Windows считает свои от нуля вверх, а прочитанным в окошках остров даёт номера с другого конца
    Task _writing = Task.CompletedTask; // файл один, и пишут в него по очереди: старая запись не должна лечь поверх новой

    public NotificationAccess Access { get; private set; } = NotificationAccess.NeedsSetup;
    public IReadOnlyList<AppNotification> Items { get; private set; } = [];
    public IReadOnlyList<AppNotification> History { get; private set; } = [];
    public event Action? Changed;
    public event Action<AppNotification, bool>? Arrived;

    /// <param name="hasHistory">Вести историю. Файл у неё один, поэтому и вести её должен кто-то один.</param>
    public NotificationService(AppSettings settings, bool hasHistory)
    {
        (_settings, _hasHistory) = (settings, hasHistory);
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
                try
                {
                    var answer = await UserNotificationListener.Current.RequestAccessAsync();
                    Log.Write("слушатель", $"на просьбу о доступе Windows ответила: {answer}");
                }
                catch (Exception e) { Log.Write("слушатель", $"просьба о доступе не удалась: {Log.Describe(e)}"); } // те же причины, что в ReadAsync
                Read();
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
        NotificationSignal.Raised += OnSignal;
        NotificationSignal.Start();
        Read();
    }

    void OnSignal() => _ui.Post(static self => ((NotificationService)self!).Read(), this);

    public void Disconnect()
    {
        _settings.ReadNotifications = false;
        Stop();
        (_entries, _history, _isDirty) = (null, null, false);
        _icons.Clear();
        _asked.Clear();
        _details.Clear();
        _unasked.Clear();
        EraseFile(); // раз читать их больше нельзя, то и хранить
        Publish(NotificationAccess.NeedsSetup);
    }

    void Stop()
    {
        _isConnected = false;
        NotificationSignal.Raised -= OnSignal;
        NotificationSignal.Stop();
    }

    public void Dispose()
    {
        Stop();
        Flush();
    }

    public void Refresh()
    {
        _isShown = true;
        Read();
    }

    public void Check()
    {
        if (_isConnected) Read();
    }

    public async Task<AppNotification[]> ReadToasts()
    {
        var found = await Task.Run(ToastPopup.Read);
        var now = DateTime.UtcNow;
        AppNotification[] all = [.. found.Select(its => Items.Concat(History).FirstOrDefault(item => item.AppId.Length > 0 && item.Says(its.Title, its.Text)) ?? new AppNotification(--_lastRead, its.Sender, its.Title, its.Text, now, null))];
        Log.Write("слушатель", $"окошек на экране прочитано {all.Length}, из них известны {all.Count(item => item.AppId.Length > 0)}");
        return all;
    }

    public void Keep(AppNotification notification)
    {
        if (_history?.Merge([notification], DateTime.UtcNow) != true) return;
        SaveLater();
        Publish(Access);
    }

    // async void: ошибка в самом приложении должна быть видна, а не остаться в забытой задаче.
    async void Read()
    {
        _isStale = true;
        if (_isReading) return;
        _isReading = true;
        if (_hasHistory && _history is null && await Task.Run(HistoryFile.Read) is var history && _isConnected) _history = history;
        while (_isStale && _isConnected)
        {
            _isStale = false;
            var known = _entries;
            AppNotification[] past = [.. _history?.Items ?? []];
            var reading = await Task.Run(() => ReadAsync(known, past, isTelling: _hasHistory)); // окно настроек читает то же самое, и в журнале хватит острова
            if (reading is not null && _isConnected) Apply(reading);
        }
        _isReading = false;
        if (_isConnected && _entries is null && Access == NotificationAccess.NeedsSetup && _misses < MaxMisses) ReadAgain();
    }

    /// <summary>Остров запустился раньше, чем служба уведомлений: сигнала, что она уже отвечает, не будет, а до первого ответа окошки показывала бы сама Windows.</summary>
    async void ReadAgain()
    {
        await Task.Delay(TimeSpan.FromSeconds(Math.Min(0.5 * Math.Pow(2, _misses++), 15)));
        if (_isConnected && _entries is null) Read();
    }

    // ---- Фон: чтение ----

    /// <param name="known">Уже прочитанное: само уведомление не меняется, поэтому второй раз его не разбирают.</param>
    /// <returns>null, если служба уведомлений не ответила. Повтором станет следующий сигнал или открытие страницы.</returns>
    /// <param name="past">История: по ней после перезапуска видно, о чём остров уже говорил.</param>
    /// <param name="isTelling">Писать ли об этом в журнал.</param>
    static async Task<Reading?> ReadAsync(AppNotification[]? known, AppNotification[] past, bool isTelling)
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

            // При запуске в центре лежит всякое, но о пришедшем только что остров скажет: окошко Windows он уже спрятал.
            var now = DateTime.UtcNow;
            AppNotification[] fresh = [.. known is not null ? entries.Except(known).Where(entry => now - entry.Time < Late) : entries.Where(entry => now - entry.Time < JustNow && !past.Any(old => NotificationHistory.IsSame(old, entry)))];
            var mode = fresh.Length > 0 ? ToastNotificationManager.GetDefault().NotificationMode : ToastNotificationMode.Unrestricted;
            if (isTelling)
            {
                Log.Write("слушатель", $"в центре {entries.Count}, новых {fresh.Length}, режим {mode}");
                foreach (var entry in fresh)
                    Log.Write("слушатель", $"№{entry.Id} от {entry.AppId}: знаков в заголовке {entry.Title.Length}, в тексте {entry.Text.Length}, отправлено {(now - entry.Time).TotalSeconds:0.00} с назад, окошки: {entry.Banner}");
            }
            return new(access, [.. entries], fresh, IsQuiet: mode != ToastNotificationMode.Unrestricted);
        }
        // Служба уведомлений Windows ещё не запустилась после входа или перезапускается; CsWinRT превращает её коды в исключения разных типов.
        catch (Exception e)
        {
            Log.Write("слушатель", $"не ответил: {Log.Describe(e)}");
            return null;
        }
    }

    /// <returns>null, если программа не представилась Windows: слушатель отдаёт и такие уведомления, но в самом центре уведомлений их нет.</returns>
    static AppNotification? Describe(UserNotification source)
    {
        try
        {
            var app = source.AppInfo;
            string[] lines = [.. source.Notification.Visual.GetBinding(KnownNotificationBindings.ToastGeneric)?.GetTextElements().Select(line => OneLine(line.Text)) ?? []];
            string title = lines.FirstOrDefault() ?? "", text = string.Join(' ', lines.Skip(1).Where(line => line.Length > 0));
            // У каждого сайта Edge отправитель свой, а слушатель называет только браузер: у него самого окошки могут быть и выключены.
            var banner = app.AppUserModelId.StartsWith(ToastContent.Edge) ? BannerState.Unknown : ToastDetails.IsMuted(app.AppUserModelId) ? BannerState.Off : BannerState.On;
            return new(source.Id, app.DisplayInfo.DisplayName, title, text, source.CreationTime.UtcDateTime, null, app.AppUserModelId, Banner: banner);
        }
        // Для таких AppInfo отвечает ошибкой. Другие ошибки документация тоже советует ловить у каждого уведомления отдельно, чтобы не пропали остальные.
        catch (Exception e)
        {
            Log.Write("слушатель", $"№{source.Id} пропущено: {Log.Describe(e)}");
            return null;
        }
    }

    /// <summary>В пустом заголовке приходят переводы строк и табуляции из разметки, а внутри текста бывают абзацы.</summary>
    public static string OneLine(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Файл, который программа записала в реестр как значок своих уведомлений, а если его нет — сама программа из меню «Пуск».</summary>
    static string IconSource(string app)
    {
        if (app.StartsWith(ToastDetails.SitePrefix)) return app;
        string file = Environment.ExpandEnvironmentVariables(Registry.GetValue(@"HKEY_CLASSES_ROOT\AppUserModelId\" + app, "IconUri", null) as string ?? "");
        return File.Exists(file) ? file : InStartMenu(app);
    }

    /// <summary>Сама программа, какой её открывает меню «Пуск».</summary>
    public static string InStartMenu(string app) => app.StartsWith(ToastContent.Edge) ? EdgeItem : AppsFolder + app;

    // ---- Поток интерфейса: состояние ----

    void Apply(Reading reading)
    {
        if (_hasHistory) _unasked.AddRange(reading.Entries.Except(_entries ?? []));
        // Когда доступ вернут, прежние уведомления не должны сойти за новые.
        _entries = reading.Access == NotificationAccess.Granted ? reading.Entries : null;
        foreach (uint gone in _details.Keys.Except((_entries ?? []).Select(entry => entry.Id)).ToArray()) _details.Remove(gone);
        if (reading.Access == NotificationAccess.Denied && _history is { Items.Count: > 0 })
        {
            (_history, _isDirty) = (new(), false); // читать их запретила сама Windows
            EraseFile();
        }
        Publish(reading.Access);
        foreach (var entry in reading.Arrived.Reverse()) Arrived?.Invoke(WithIcon(Complete(entry)), reading.IsQuiet);
        LoadDetails();
    }

    /// <param name="late">О нём только что узнали, кто это. Мессенджер мог убрать его и раньше, но в истории оно должно стоять с фотографией.</param>
    void Publish(NotificationAccess access, AppNotification? late = null)
    {
        AppNotification[] entries = [.. (_entries ?? []).Select(Complete)], items = [.. entries.Select(WithIcon)];
        IEnumerable<AppNotification> fresh = late is null ? entries : entries.Append(Complete(late));
        if (_history?.Merge(fresh.Where(entry => !_dismissed.Contains(entry.Id) && entry.AppId != NotificationCheck.App), DateTime.UtcNow) == true) SaveLater();
        AppNotification[] history = [.. (_history?.Items ?? []).Select(WithIcon)];
        if (access == Access && items.SequenceEqual(Items) && history.SequenceEqual(History)) return;
        if (access != Access) Log.Write("слушатель", $"доступ: {Access} → {access}");
        (Access, Items, History) = (access, items, history);
        Changed?.Invoke();
    }

    /// <summary>Добавляет к уведомлению то, что о нём узнали отдельно.</summary>
    AppNotification Complete(AppNotification entry)
    {
        bool isAnswered = _details.TryGetValue(entry.Id, out var its);
        its ??= ToastDetails.Unknown;
        entry = entry with { Link = its.Link, Chat = its.Chat, Profile = its.Profile, Face = its.Face, IsWaiting = its.IsWaiting, Banner = its.Banner != BannerState.Unknown ? its.Banner : isAnswered && entry.Banner == BannerState.Unknown ? BannerState.On : entry.Banner };
        // Тот же человек только что писал: ждать ответа незачем. А если спрашивать уже не о чем, то и выручить может только прежнее.
        var known = its.IsLost ? _history?.Recall(entry) : null;
        if (known is not null) entry = entry with { Link = its.Link.Length > 0 ? its.Link : known.Link, Face = known.Face };
        // Фотографию можно и угадать, а чат нет: тёзки бывают, и ответ ушёл бы не тому.
        if (known is not null && its.Chat.Length == 0 && NotificationHistory.IsSame(known, entry)) entry = entry with { Chat = known.Chat, Profile = known.Profile };
        return entry with { IsReady = (isAnswered || known is not null) && _icons.ContainsKey(IconOf(entry)) };
    }

    /// <summary>Значки сайтов хранит только Edge. У остальных браузеров все сайты стоят под значком самого браузера.</summary>
    static string IconOf(AppNotification entry) => entry.Link.Length > 0 && entry.AppId.StartsWith(ToastContent.Edge) ? ToastDetails.SitePrefix + entry.Link : entry.AppId;

    AppNotification WithIcon(AppNotification entry) => entry with { Icon = _icons.GetValueOrDefault(IconOf(entry)) };

    /// <summary>Узнаёт о новых, кто их прислал. Пока ответа нет, они стоят под значком программы.</summary>
    async void LoadDetails()
    {
        if (!_hasHistory) return; // окну настроек довольно знать, пускают ли остров к уведомлениям
        LoadIcons();
        if (_isLooking) return;
        _isLooking = true;
        while (_isConnected && _unasked.Count > 0)
        {
            AppNotification[] asked = [.. _unasked];
            _unasked.Clear();
            int next = 0;
            await foreach (var its in ToastDetails.LoadAsync([.. asked.Select(entry => entry.Id)], s_side)) Learn(asked[next++], its);
            while (next < asked.Length) Learn(asked[next++], ToastDetails.Unknown); // помощник не запустился
        }
        _isLooking = false;
    }

    void Learn(AppNotification entry, ToastDetails its)
    {
        if (!_isConnected) return;
        // Двадцать сообщений одного человека обходятся одной фотографией.
        if (its.Face is { } face) its = its with { Face = _details.Values.Select(known => known.Face).Concat((_history?.Items ?? []).Select(known => known.Face)).FirstOrDefault(known => known?.IsSame(face) == true) ?? face };
        _details[entry.Id] = its;
        Log.Write("отправитель", $"№{entry.Id}: сайт {(its.Link.Length > 0 ? new Uri(its.Link).Host : "нет")}, лицо: {(its.Face is not null ? "есть" : its.IsLost ? "найти не вышло" : "не приложено")}, ждёт ответа: {its.IsWaiting}");
        // Догадка, чьё это, могла и не оправдаться: сайт оказался другим.
        bool isWrongGuess = its.IsLost && its.Link.Length > 0 && _history?.Items.FirstOrDefault(known => NotificationHistory.IsSame(known, entry)) is { Link.Length: > 0 } guess && guess.Link != its.Link;
        if (!its.IsLost && _history?.Settle(Complete(entry)) == true || isWrongGuess && _history!.Settle(entry with { Link = its.Link })) SaveLater();
        LoadIcons(entry);
        Publish(Access, late: Access == NotificationAccess.Granted ? entry : null);
        if (!Array.Exists(_entries ?? [], known => known.Id == entry.Id)) _details.Remove(entry.Id);
    }

    /// <summary>
    /// Значки, которых ещё не было. Для истории они нужны, только когда её открыли.
    /// </summary>
    /// <param name="late">О нём только что узнали, от кого оно, но мессенджер мог его уже и убрать.</param>
    async void LoadIcons(AppNotification? late = null)
    {
        var all = (_entries ?? []).Where(entry => !ToastContent.IsBrowser(entry.AppId) || _details.ContainsKey(entry.Id)).Select(Complete); // от какого сайта, нужно узнать сначала
        if (late is not null) all = all.Append(Complete(late));
        if (_isShown) all = all.Concat(_history?.Items ?? []);
        string[] names = [.. all.Select(IconOf).Where(name => name.Length > 0).Distinct().Except(_asked)]; // у прочитанного в окошке программы нет
        if (names.Length == 0) return;
        _asked.UnionWith(names);

        string[] sources = await Task.Run(() => names.Select(IconSource).ToArray());
        int next = 0;
        await foreach (var icon in ShellPicture.LoadAsync(sources, s_side))
        {
            if (icon is null) Log.Write("отправитель", $"у {names[next]} нет значка");
            _icons[names[next++]] = icon;
            Publish(Access);
        }
        while (next < names.Length) _icons[names[next++]] = null;
        Publish(Access);

        // Сразу после входа Windows знает ещё не все программы. Без второй попытки они остались бы без значка до перезапуска.
        if (Setup.SignIn.CalmIn is not (> 0 and var rest) || !names.Any(IsBlank)) return;
        await Task.Delay(TimeSpan.FromSeconds(rest));
        _asked.ExceptWith(names.Where(IsBlank));
        if (_isConnected) LoadIcons(late);

        bool IsBlank(string name) => _icons.GetValueOrDefault(name) is null;
    }

    async void SaveLater()
    {
        _isDirty = true;
        if (_isSaving) return;
        _isSaving = true;
        await Task.Delay(SaveDelay);
        _isSaving = false;
        Save();
    }

    void Save()
    {
        if (!_isDirty || _history is null) return;
        _isDirty = false;
        byte[] data = _history.Write();
        _writing = _writing.ContinueWith(_ => HistoryFile.Write(data), TaskScheduler.Default);
    }

    void EraseFile() => _writing = _writing.ContinueWith(_ => HistoryFile.Delete(), TaskScheduler.Default);

    public void Flush()
    {
        Save();
        _writing.Wait(1000);
    }

    // ---- Команды ----

    public async void Open(AppNotification notification, bool isByKey)
    {
        // Пока клавишу, которой выбрали строку, держат, она повторяется, и повторы достались бы окну, которое выйдет вперёд, а в нём, может быть, недописанное сообщение.
        // К тому же вперёд Windows пускает лишь до следующего нажатия. Щёлкнувшего мышью это не касается: пробел он, может быть, держит, чтобы говорить в Zoom.
        for (int i = 0; isByKey && (Keyboard.IsHeld(VIRTUAL_KEY.VK_RETURN) || Keyboard.IsHeld(VIRTUAL_KEY.VK_SPACE)); i++)
        {
            if (i > MaxKeyChecks) return;
            await Task.Delay(15);
        }
        var entries = (_entries ?? []).Select(Complete).ToArray();
        // Остров прочёл его в самом окошке, а слушатель сказал о нём позже: тогда известно и куда вести.
        if (notification.AppId.Length == 0 && Array.Find([.. entries, .. _history?.Items ?? []], entry => entry.AppId.Length > 0 && entry.Says(notification.Title, notification.Text) && (entry.Time - notification.Time).Duration() < ReplaceTime) is { } late) notification = late;
        // Кто его прислал, могли узнать уже после того, как оно вышло на капсулу.
        if (_history?.Items.FirstOrDefault(known => NotificationHistory.IsSame(known, notification)) is { } its) notification = Join(notification, its);
        bool isRecent = DateTime.UtcNow - notification.Time < ReplaceTime;
        // Новое сообщение часто занимает место прежнего. Щелчок по нему ведёт в тот же чат, а по самому прежнему щёлкать уже не по чему.
        var present = Array.Find(entries, entry => NotificationHistory.IsSame(entry, notification)) ?? Array.Find(entries, IsNext);
        // Если чат не назван, то только что пришедшее могло смениться другим под тем же заголовком. У давно прочитанного под ним бывает уже совсем другое.
        if (present is null && !ToastChat.IsAddress(notification.Chat) && isRecent) present = Array.Find(entries, IsFromSame);
        // Окошко узнают по заголовку, а он бывает одинаковым: нажимать можно, только если новее с таким же нет, а прежние, которые ещё могут стоять на экране, о том же чате.
        bool isNewest = present is not null && Array.Find(entries, entry => entry.Title == present.Title)?.Id == present.Id
            && !Array.Exists(entries, entry => entry.Title == present.Title && (entry.IsWaiting || DateTime.UtcNow - entry.Time < ReplaceTime) && (entry.AppId != present.AppId || !ToastChat.MayBeSame(entry.Chat, present.Chat)));
        bool isRead = notification.AppId.Length == 0; // его прочли в самом окошке, и открыть его может только оно же
        PInvoke.AllowSetForegroundWindow(uint.MaxValue); // щёлкнули по острову, а на передний план выйдет другая программа
        var order = present is null ? notification : Join(present, notification);
        string[] talks = [.. (_history?.Items ?? []).Where(known => order.Link.Length > 0 && known.Link == order.Link).Select(known => known.Title).Prepend(order.Title).Where(title => title.Length > 0).Distinct().Take(MaxTalks)];
        var result = await Task.Run(() => ToastClick.Repeat(order, present?.Id ?? 0, isNewest || isRead, talks));
        Log.Write("щелчок", $"№{notification.Id} от {notification.AppId}, в центре уведомлений {(present is null ? "нет" : "есть")}: {result}");
        if (result == ClickResult.Opened && present is not null)
        {
            Run(listener => listener.RemoveNotification(present.Id));
            return;
        }
        // Программы нет в меню «Пуск», но в центре уведомлений Windows это уведомление откроется как обычно.
        if (result == ClickResult.Nothing || result == ClickResult.Failed && !await Task.Run(() => ToastClick.OpenPlainly(order))) await Task.Run(() => Launch("ms-actioncenter:"));
        Read(); // нажатое окошко Windows убирает из центра уведомлений сама

        // Под другим заголовком это уже другая тема той же группы, а в другом профиле браузера — другая учётная запись. Если метка у сайта одна на всё, то и новое через минуту уже о другом.
        bool IsNext(AppNotification entry) =>
            notification.Chat.Length > 0 && entry.AppId == notification.AppId && entry.Chat == notification.Chat && entry.Title == notification.Title && IsSameProfile(entry) && (isRecent || ToastChat.IsNamed(notification.Chat));

        // Тёзки пишут и в одну минуту. Различают их имена чатов, а если их нет, то фотографии.
        bool IsFromSame(AppNotification entry) =>
            NotificationHistory.IsSameChat(entry, notification) && IsSameProfile(entry) && ToastChat.MayBeSame(entry.Chat, notification.Chat) && (entry.Face is null || notification.Face is null || entry.Face.IsSame(notification.Face));

        bool IsSameProfile(AppNotification entry) => entry.Profile == notification.Profile || entry.Profile.Length == 0 || notification.Profile.Length == 0;

        static AppNotification Join(AppNotification its, AppNotification other) => its with { Link = its.Link.Length > 0 ? its.Link : other.Link, Chat = its.Chat.Length > 0 ? its.Chat : other.Chat, Profile = its.Profile.Length > 0 ? its.Profile : other.Profile };
    }

    /// <summary>Вместе с повторами: в списке они стоят одной строкой, и убранная строка не должна тут же вернуться.</summary>
    public void Dismiss(AppNotification notification) =>
        Forget([notification], [.. (_entries ?? []).Where(entry => NotificationHistory.IsSame(entry, notification) || NotificationHistory.IsEcho(Complete(entry), notification))]);

    /// <summary>По одному, а не ClearNotifications: тот убрал бы и то, что пришло только что и на карточке ещё не показано.</summary>
    public void DismissAll() => Forget([.. History], [.. Items]);

    /// <param name="rows">Строки истории.</param>
    /// <param name="present">То из них, что ещё лежит в центре уведомлений Windows.</param>
    void Forget(AppNotification[] rows, AppNotification[] present)
    {
        if (_dismissed.Count > 1000) _dismissed.Clear(); // нужны они на доли секунды
        foreach (var item in rows.Concat(present))
        {
            if (item.Id != 0) _dismissed.Add(item.Id);
            _isDirty |= _history?.Remove(item) == true;
        }
        Save(); // сразу: убирают и то, что не хотят хранить
        Publish(Access);
        if (present.Length > 0) Run(listener => { foreach (var item in present) listener.RemoveNotification(item.Id); });
    }

    async void Run(Action<UserNotificationListener> command)
    {
        try { await Task.Run(() => command(UserNotificationListener.Current)); }
        catch (Exception) { } // те же причины, что в ReadAsync; что вышло на самом деле, покажет свежий список
        Read();
    }

    static void Launch(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose(); }
        catch (Win32Exception) { } // открывать нечего или запрещено политикой
    }
}
