using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Island.Core;
using Island.Core.Calendars;
using Island.Core.Phrases;
using Island.Interop;
using Island.Settings;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Networking.WinSock;
using Windows.Win32.Security.Cryptography;
using Windows.Win32.System.Threading;
using FILETIME = System.Runtime.InteropServices.ComTypes.FILETIME;

namespace Island.Services;

/// <summary>
/// Свои события из файла и чужие по ссылкам: календарь и задачи. Скачивание, разбор и запись на диск идут в фоне, состояние меняется только в потоке интерфейса.
/// Пока событий нет и ничего не подключено, служба не просыпается.
/// </summary>
internal sealed class CalendarService : ICalendarService, IDisposable
{
    enum Trouble { None, NoConnection, BadLink, NotCalendar, TooBig }

    static readonly TimeSpan Period = TimeSpan.FromMinutes(30), Fresh = TimeSpan.FromMinutes(5);
    /// <summary>Задачу только что отметили выполненной, и на острове ищут уже новый список.</summary>
    static readonly TimeSpan FreshTasks = TimeSpan.FromSeconds(20);
    /// <summary>Сеть появляется в несколько шагов, и в первые мгновения имена серверов ещё не находятся.</summary>
    static readonly TimeSpan NetworkDelay = TimeSpan.FromSeconds(3);
    /// <summary>Через сколько снова попробовать записать свои события, если не вышло.</summary>
    static readonly TimeSpan WriteDelay = TimeSpan.FromMinutes(1);

    // Таймер и сеть могут отозваться и во время отключения, поэтому обработчики ищут службу здесь.
    static volatile CalendarService? s_instance;

    readonly AppSettings _settings;
    readonly SynchronizationContext _ui = SynchronizationContext.Current!;
    readonly PTP_TIMER _timer;

    readonly EventsFile _file = new();
    OwnCalendar _own;
    OwnCalendar? _before; // каким календарь был до правки или удаления

    readonly Dictionary<CalendarLink, Feed> _feeds = [];
    HANDLE _network;

    public unsafe CalendarService(AppSettings settings)
    {
        (_settings, s_instance) = (settings, this);
        _timer = PInvoke.CreateThreadpoolTimer(&OnTimer, null, (TP_CALLBACK_ENVIRON_V3*)null);
        _own = _file.Read(attempts: 10) ?? new();
        Publish(isChanged: false);
        foreach (var link in Enum.GetValues<CalendarLink>())
            if (settings.GetLink(link) is { } secret) Open(link, new Feed { Secret = secret });
    }

    /// <summary>Словами это говорится каждый раз заново: язык острова могли сменить.</summary>
    public LinkState? StateOf(CalendarLink link)
    {
        if (!_feeds.TryGetValue(link, out var feed)) return null;
        bool isTasks = link == CalendarLink.Tasks;
        return new(feed.IsLoaded, feed.Events.Count + feed.Overdue.Count == 0, feed.Trouble switch
        {
            Trouble.None => null,
            Trouble.NoConnection => isTasks ? L("Нет связи", "No connection") : L("Нет связи с календарём", "No connection to the calendar"),
            Trouble.BadLink => L("Ссылка не работает", "The link doesn't work"),
            // Чаще всего это значит, что сценарий открыт только своему хозяину: вместо задач Google предлагает войти.
            Trouble.NotCalendar => isTasks ? L("Сценарий не ответил, проверьте доступ «Все»", "The script didn't answer, check that anyone has access") : L("По ссылке не календарь", "The link is not a calendar"),
            _ => isTasks ? L("Задач слишком много", "There are too many tasks") : L("Календарь слишком большой", "The calendar is too big"),
        });
    }

    public IReadOnlyList<CalendarEvent> Events { get; private set; } = [];
    public IReadOnlyList<CalendarEvent> Overdue { get; private set; } = [];
    public event Action? Changed;

    public bool IsSaved { get; private set; } = true;

    public async Task<IReadOnlyList<CalendarEvent>> Between(DateTime from, DateTime to)
    {
        var own = _own.Between(from, to);
        CalendarFile[] files = [.. _feeds.Values.Select(feed => feed.File).OfType<CalendarFile>()];
        return files.Length == 0 ? CalendarFile.Arrange(own) : await Task.Run(() => CalendarFile.Arrange(own.Concat(files.SelectMany(file => file.Between(from, to)))));
    }

    public bool Knows(DateTime day) => _feeds.Values.All(feed => feed.File?.Knows(day) == true);

    // ---- Свои события ----

    public OwnCalendar Own => _own;

    public void Add(EventPlan plan) => Change(_own.With(plan), before: null);

    public void Apply(EventEdit edit) => Change(_own.Apply(edit), before: _own);

    public void Remove(CalendarEvent item, bool isSeries) => Change(_own.Without(item, isSeries), before: _own);

    public bool CanRestore => _before is not null;

    public void Restore()
    {
        if (_before is { } before) Change(before, before: null);
    }

    void Change(OwnCalendar calendar, OwnCalendar? before)
    {
        (_own, _before) = (calendar, before);
        Publish(isChanged: true);
        Save();
    }

    async void Save()
    {
        bool isSaved = await _file.Write(_own);
        if (isSaved == IsSaved || s_instance is null) return;
        IsSaved = isSaved;
        Schedule();
        Changed?.Invoke();
    }

    // ---- По ссылкам ----

    public LinkAnswer Connect(string address)
    {
        if (ParseLink(address) is not { } uri) return LinkAnswer.NotLink;
        // Сценарии пользователей Google живут на своём сервере, и календарей там не бывает. Нет их и на страницах самих задач.
        bool isTasks = uri.IdnHost is "script.google.com" or "tasks.google.com" || uri.IdnHost == "calendar.google.com" && uri.AbsolutePath.EndsWith("/tasks", StringComparison.Ordinal);
        var link = isTasks ? CalendarLink.Tasks : CalendarLink.Calendar;
        // Легко взять не ту ссылку: на задачи, на сам сценарий или на его черновик, который видит только хозяин.
        // А когда календарь уже есть, ждут только задачи: второй календарь остров не читает.
        if (isTasks ? !uri.AbsolutePath.EndsWith("/exec", StringComparison.Ordinal) : _feeds.ContainsKey(link)) return LinkAnswer.NotTasks;
        Close(link);
        // Записывается она сразу, а не в фоне: окно настроек могут закрыть в следующий же миг, и ссылка пропала бы.
        _settings.SetLink(link, Secret.Protect(Encoding.UTF8.GetBytes(uri.AbsoluteUri)));
        Open(link, new Feed { Link = uri });
        Publish(isChanged: true);
        return LinkAnswer.Connected;
    }

    public void Disconnect(CalendarLink link)
    {
        if (!_feeds.ContainsKey(link)) return;
        _settings.SetLink(link, null);
        Close(link);
        Publish(isChanged: true);
    }

    public void Reload()
    {
        bool isChanged = false;
        foreach (var link in Enum.GetValues<CalendarLink>())
        {
            byte[]? secret = _settings.GetLink(link);
            var feed = _feeds.GetValueOrDefault(link);
            if (secret is null ? feed is null : feed?.Secret is { } known && secret.AsSpan().SequenceEqual(known)) continue;
            Close(link);
            if (secret is not null) Open(link, new Feed { Secret = secret });
            isChanged = true;
        }
        if (isChanged) Publish(isChanged: true);
    }

    public void Refresh()
    {
        if (IsSaved && _file.IsChanged && _file.Read() is { } fresh)
        {
            (_own, _before) = (fresh, null);
            Publish(isChanged: true);
        }
        var now = DateTime.UtcNow;
        // Неудачный ответ свежим не бывает: ссылка та же, а сценарий тем временем могли исправить.
        foreach (var (link, feed) in _feeds)
            if (!feed.IsBusy && (feed.Trouble != Trouble.None || (now - feed.AnsweredAt).Duration() > (link == CalendarLink.Tasks ? FreshTasks : Fresh))) feed.AskAt = now;
        Update();
    }

    public unsafe void Dispose()
    {
        s_instance = null;
        foreach (var link in Enum.GetValues<CalendarLink>()) Close(link);
        // Начатый обработчик должен закончиться раньше, чем исчезнет таймер.
        PInvoke.SetThreadpoolTimer(_timer, (FILETIME*)null, 0, 0);
        PInvoke.WaitForThreadpoolTimerCallbacks(_timer, true);
        PInvoke.CloseThreadpoolTimer(_timer);
        if (!IsSaved) _file.Write(_own);
        _file.Finish();
    }

    /// <summary>webcal принято читать как http, но тайную ссылку открытому соединению доверять незачем, а по https отвечают все известные календари.</summary>
    static Uri? ParseLink(string link)
    {
        const string webcal = "webcal:";
        link = link.Trim();
        if (link.StartsWith(webcal, StringComparison.OrdinalIgnoreCase)) link = "https:" + link[webcal.Length..];
        // Uri принимает и такие имена сервера, которые не записать латиницей. Запрос с ними упал бы, причём и при каждом следующем запуске: ссылка уже сохранена.
        try { return new Uri(new Uri(link).AbsoluteUri) is { Scheme: "http" or "https", IdnHost.Length: > 0 } uri ? uri : null; }
        catch (Exception e) when (e is UriFormatException or IndexOutOfRangeException) { return null; } // вторая — ошибка в самой .NET
    }

    unsafe void Open(CalendarLink link, Feed feed)
    {
        if (_feeds.Count == 0)
        {
            HANDLE network;
            PInvoke.NotifyNetworkConnectivityHintChange(&OnNetwork, null, false, &network);
            _network = network;
        }
        _feeds.Add(link, feed);
        Update(link, feed);
    }

    void Close(CalendarLink link)
    {
        if (_feeds.Remove(link) && _feeds.Count == 0) PInvoke.CancelMibChangeNotify2(_network);
    }

    /// <summary>Если пора, спрашивает чужое, и в любом случае пересчитывает списки: одни события закончились, другие стали ближе двух месяцев.</summary>
    void Update()
    {
        if (!IsSaved) Save();
        var idle = _feeds.Where(item => !item.Value.IsBusy).ToList();
        foreach (var (link, feed) in idle) Update(link, feed);
        if (idle.Count == 0) Publish(isChanged: false);
    }

    async void Update(CalendarLink link, Feed feed)
    {
        (feed.IsBusy, feed.IsNetworkNew) = (true, false);
        bool isAsking = DateTime.UtcNow >= feed.AskAt, wasLoaded = feed.IsLoaded;
        var before = (feed.File, feed.Trouble);
        await Task.Run(() => feed.Read(isAsking));
        feed.IsBusy = false;
        if (_feeds.GetValueOrDefault(link) != feed) return; // тем временем подключили другую ссылку или отключили эту

        if (feed.Link is null)
        {
            // Ссылку зашифровал другой пользователь или другой компьютер: её не прочитать, нужно подключаться заново.
            Close(link);
            Publish(isChanged: true);
            return;
        }
        if (isAsking)
        {
            bool isAnswered = feed.Trouble != Trouble.NoConnection;
            if (isAnswered) feed.AnsweredAt = DateTime.UtcNow;
            // Сеть могла появиться, пока шёл уже безнадёжный запрос.
            feed.AskAt = DateTime.UtcNow + (!isAnswered && feed.IsNetworkNew ? NetworkDelay : Period);
        }
        Publish(feed.IsLoaded != wasLoaded || (feed.File, feed.Trouble) != before); // новый файл мог измениться и в тех днях, которых в списке ближайших нет
    }

    /// <summary>Собирает общий список из своих событий и чужих.</summary>
    /// <param name="isChanged">Изменилось что-то и кроме него.</param>
    void Publish(bool isChanged)
    {
        var now = WindowsLook.Now;
        // Чужие посчитаны до ответа сервера, а ждать его, бывает, приходится две минуты.
        var foreign = _feeds.Values.SelectMany(feed => feed.Events).Where(item => CalendarFile.LeavesAt(item) > now);
        var events = CalendarFile.Nearest(_own.Upcoming(now - Reminders.OwnLate, CalendarFile.LastDay(now)).Concat(foreign));
        List<CalendarEvent> overdue = [.. _feeds.Values.SelectMany(feed => feed.Overdue).OrderByDescending(task => task.Start)];
        isChanged |= !events.SequenceEqual(Events) || !overdue.SequenceEqual(Overdue);
        (Events, Overdue) = (events, overdue);
        Schedule();
        if (isChanged) Changed?.Invoke();
    }

    /// <summary>Когда событие уходит из списка: своё остаётся в нём, пока о нём ещё стоит напомнить.</summary>
    static DateTime LeavesAt(CalendarEvent item) => CalendarFile.LeavesAt(item) + (item.Own is null ? default : Reminders.OwnLate);

    /// <summary>Заводит таймер на ближайшее: новый запрос, уход события из списка, полночь, когда становится виден ещё один день, или повтор неудавшейся записи.</summary>
    unsafe void Schedule()
    {
        if (_feeds.Count == 0 && _own.Items.Count == 0 && IsSaved)
        {
            PInvoke.SetThreadpoolTimer(_timer, (FILETIME*)null, 0, 0);
            return;
        }
        var now = WindowsLook.Now;
        var next = now.Date.AddDays(1);
        foreach (var item in Events)
            if (LeavesAt(item) is var end && end < next) next = end;
        var due = DateTime.UtcNow + (next - now);
        foreach (var feed in _feeds.Values)
            if (!feed.IsBusy && feed.AskAt < due) due = feed.AskAt; // начатый запрос заведёт таймер сам, когда закончится
        if (!IsSaved && DateTime.UtcNow + WriteDelay is var retry && retry < due) due = retry;

        // Срок абсолютный: время сна в него входит, и если он прошёл, пока компьютер спал, таймер сработает сразу после пробуждения.
        long time = due.ToFileTimeUtc();
        PInvoke.SetThreadpoolTimer(_timer, (FILETIME*)&time, 0, 1000);
    }

    void NetworkChanged()
    {
        foreach (var feed in _feeds.Values)
        {
            feed.IsNetworkNew = true;
            if (feed.Trouble != Trouble.None) feed.AskAt = DateTime.UtcNow + NetworkDelay;
        }
        Schedule();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static unsafe void OnTimer(PTP_CALLBACK_INSTANCE instance, void* context, PTP_TIMER timer) =>
        s_instance?._ui.Post(static _ => s_instance?.Update(), null);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static unsafe void OnNetwork(void* context, NL_NETWORK_CONNECTIVITY_HINT hint) =>
        s_instance?._ui.Post(static _ => s_instance?.NetworkChanged(), null);

    /// <summary>
    /// То, что подключено по одной ссылке. Прочитанное меняет только фоновое чтение, а оно у каждой ссылки одно; когда спрашивать, решает поток интерфейса.
    /// <see cref="File"/> спрашивают и другие потоки: заменяется он только целиком, как и списки.
    /// </summary>
    sealed class Feed
    {
        string? _tag, _modified;
        volatile CalendarFile? _file;

        // Поток интерфейса. Время здесь всемирное.
        public bool IsBusy { get; set; }
        /// <summary>Пока шло чтение, сеть изменилась.</summary>
        public bool IsNetworkNew { get; set; }
        /// <summary>Когда спросить снова; у только что подключённого — сразу.</summary>
        public DateTime AskAt { get; set; }
        public DateTime AnsweredAt { get; set; }
        public bool IsLoaded => AnsweredAt != default;

        public CalendarFile? File => _file;
        public byte[]? Secret { get; init; }
        /// <summary>null, пока ссылка не расшифрована и если расшифровать её не вышло.</summary>
        public Uri? Link { get; set; }
        public Trouble Trouble { get; private set; }
        public List<CalendarEvent> Events { get; private set; } = [];
        public List<CalendarEvent> Overdue { get; private set; } = [];

        public void Read(bool isAsking)
        {
            Link ??= Services.Secret.Unprotect(Secret!) is { } link ? ParseLink(Encoding.UTF8.GetString(link)) : null;
            if (Link is null) return;
            if (isAsking) Trouble = Ask(Link);
            var now = WindowsLook.Now;
            (Events, Overdue) = (_file?.Events(now) ?? [], _file?.Overdue(now) ?? []);
        }

        Trouble Ask(Uri link)
        {
            var now = WindowsLook.Now;
            string headers = "Accept: text/calendar, */*\r\n";
            // Если календарь не изменился, сервер ответит 304 и ничего не пришлёт.
            bool canReuse = _file?.Covers(now) == true;
            if (canReuse && _tag is not null) headers += $"If-None-Match: {_tag}\r\n";
            if (canReuse && _modified is not null) headers += $"If-Modified-Since: {_modified}\r\n";
            try
            {
                using var answer = new HttpGet(link, headers);
                switch (answer.Status)
                {
                    case 200:
                        if (CalendarFile.Read(answer.Read, now, WindowsLook.ToLocal) is not { } file) return Trouble.NotCalendar;
                        (_file, _tag, _modified) = (file, answer.Header(PInvoke.WINHTTP_QUERY_ETAG), answer.Header(PInvoke.WINHTTP_QUERY_LAST_MODIFIED));
                        return Trouble.None;
                    case 304: return Trouble.None;
                    case 0 or 408 or 429 or >= 500: return Trouble.NoConnection; // сервер занят или сломался, это пройдёт
                    default: return Trouble.BadLink;
                }
            }
            catch (IOException) { return Trouble.NoConnection; } // ответ оборвался, прежние события остаются
            catch (InvalidDataException) { return Trouble.TooBig; }
        }
    }
}
