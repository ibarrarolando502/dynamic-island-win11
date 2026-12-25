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
/// Свои события из файла и чужой календарь по ссылке. Скачивание, разбор и запись на диск идут в фоне, состояние меняется только в потоке интерфейса.
/// Пока событий нет и ничего не подключено, служба не просыпается.
/// </summary>
internal sealed class CalendarService : ICalendarService, IDisposable
{
    const string NoConnection = "Нет связи с календарём", BadLink = "Ссылка больше не работает", NotCalendar = "По ссылке не календарь", TooBig = "Календарь слишком большой";

    static readonly TimeSpan Period = TimeSpan.FromMinutes(30), Fresh = TimeSpan.FromMinutes(5);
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

    Feed? _feed;
    HANDLE _network;
    DateTime _askAt, _answeredAt; // всемирное время
    bool _isNetworkNew;

    public unsafe CalendarService(AppSettings settings)
    {
        (_settings, s_instance) = (settings, this);
        _timer = PInvoke.CreateThreadpoolTimer(&OnTimer, null, (TP_CALLBACK_ENVIRON_V3*)null);
        _own = _file.Read(attempts: 10) ?? new();
        Publish(isChanged: false);
        if (settings.Calendar is { } secret) Open(new Feed { Secret = secret });
    }

    public bool IsConnected => _feed is not null;
    public bool IsLoaded => _answeredAt != default;
    public string? Problem { get; private set; }
    public IReadOnlyList<CalendarEvent> Events { get; private set; } = [];
    public event Action? Changed;

    public bool IsSaved { get; private set; } = true;

    public async Task<IReadOnlyList<CalendarEvent>> Between(DateTime from, DateTime to)
    {
        var own = _own.Between(from, to);
        return _feed?.File is not { } file ? CalendarFile.Arrange(own) : await Task.Run(() => CalendarFile.Arrange(own.Concat(file.Between(from, to))));
    }

    public bool Knows(DateTime day) => _feed is null || _feed.File?.Knows(day) == true;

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

    // ---- Чужой календарь ----

    public bool Connect(string link)
    {
        if (ParseLink(link) is not { } uri) return false;
        Close();
        var feed = new Feed { Link = uri };
        Remember(feed);
        Open(feed);
        Publish(isChanged: true);
        return true;
    }

    public void Disconnect()
    {
        if (_feed is null) return;
        _settings.Calendar = null;
        Close();
        Publish(isChanged: true);
    }

    public void Reload()
    {
        byte[]? secret = _settings.Calendar;
        if (secret is null)
        {
            Disconnect();
            return;
        }
        if (_feed?.Secret is { } known && secret.AsSpan().SequenceEqual(known)) return;
        Close();
        Open(new Feed { Secret = secret });
        Publish(isChanged: true);
    }

    public void Refresh()
    {
        if (IsSaved && _file.IsChanged && _file.Read() is { } fresh)
        {
            (_own, _before) = (fresh, null);
            Publish(isChanged: true);
        }
        if (_feed is { IsBusy: false } && (DateTime.UtcNow - _answeredAt).Duration() > Fresh) _askAt = DateTime.UtcNow;
        Update();
    }

    public unsafe void Dispose()
    {
        s_instance = null;
        Close();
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

    /// <summary>Сразу, а не в фоне: окно настроек могут закрыть в следующий же миг, и ссылка пропала бы.</summary>
    void Remember(Feed feed) => _settings.Calendar = Crypt(Encoding.UTF8.GetBytes(feed.Link!.AbsoluteUri), isProtecting: true);

    unsafe void Open(Feed feed)
    {
        _feed = feed;
        _askAt = DateTime.UtcNow;
        HANDLE network;
        PInvoke.NotifyNetworkConnectivityHintChange(&OnNetwork, null, false, &network);
        _network = network;
        Update();
    }

    void Close()
    {
        if (_feed is null) return;
        (_feed, Problem, _answeredAt) = (null, null, default);
        PInvoke.CancelMibChangeNotify2(_network);
    }

    /// <summary>Если пора, спрашивает чужой календарь, и в любом случае пересчитывает список: одни события закончились, другие стали ближе двух месяцев.</summary>
    async void Update()
    {
        if (!IsSaved) Save();
        if (_feed is not { IsBusy: false } feed)
        {
            Publish(isChanged: false);
            return;
        }
        feed.IsBusy = true;
        bool isAsking = DateTime.UtcNow >= _askAt;
        var before = feed.File;
        _isNetworkNew = false;
        await Task.Run(() => feed.Read(isAsking));
        feed.IsBusy = false;
        if (feed != _feed) return; // тем временем подключили другой календарь или отключили этот

        if (feed.Link is null)
        {
            // Ссылку зашифровал другой пользователь или другой компьютер: её не прочитать, нужно подключаться заново.
            Close();
            Publish(isChanged: true);
            return;
        }
        bool wasLoaded = IsLoaded;
        if (isAsking)
        {
            bool isAnswered = feed.Problem != NoConnection;
            if (isAnswered) _answeredAt = DateTime.UtcNow;
            // Сеть могла появиться, пока шёл уже безнадёжный запрос.
            _askAt = DateTime.UtcNow + (!isAnswered && _isNetworkNew ? NetworkDelay : Period);
        }
        bool isChanged = IsLoaded != wasLoaded || feed.Problem != Problem || feed.File != before; // новый файл мог измениться и в тех днях, которых в списке ближайших нет
        Problem = feed.Problem;
        Publish(isChanged);
    }

    /// <summary>Собирает общий список из своих событий и чужих.</summary>
    /// <param name="isChanged">Изменилось что-то и кроме него.</param>
    void Publish(bool isChanged)
    {
        var now = WindowsLook.Now;
        // Чужие посчитаны до ответа сервера, а ждать его, бывает, приходится две минуты.
        var foreign = (_feed?.Events ?? []).Where(item => CalendarFile.LeavesAt(item) > now);
        var events = CalendarFile.Nearest(_own.Upcoming(now - Reminders.OwnLate, CalendarFile.LastDay(now)).Concat(foreign));
        isChanged |= !events.SequenceEqual(Events);
        Events = events;
        Schedule();
        if (isChanged) Changed?.Invoke();
    }

    /// <summary>Когда событие уходит из списка: своё остаётся в нём, пока о нём ещё стоит напомнить.</summary>
    static DateTime LeavesAt(CalendarEvent item) => CalendarFile.LeavesAt(item) + (item.Own is null ? default : Reminders.OwnLate);

    /// <summary>Заводит таймер на ближайшее: новый запрос, уход события из списка, полночь, когда становится виден ещё один день, или повтор неудавшейся записи.</summary>
    unsafe void Schedule()
    {
        if (_feed is null && _own.Items.Count == 0 && IsSaved)
        {
            PInvoke.SetThreadpoolTimer(_timer, (FILETIME*)null, 0, 0);
            return;
        }
        var now = WindowsLook.Now;
        var next = now.Date.AddDays(1);
        foreach (var item in Events)
            if (LeavesAt(item) is var end && end < next) next = end;
        var due = DateTime.UtcNow + (next - now);
        if (_feed is { IsBusy: false } && _askAt < due) due = _askAt; // начатый запрос заведёт таймер сам, когда закончится
        if (!IsSaved && DateTime.UtcNow + WriteDelay is var retry && retry < due) due = retry;

        // Срок абсолютный: время сна в него входит, и если он прошёл, пока компьютер спал, таймер сработает сразу после пробуждения.
        long time = due.ToFileTimeUtc();
        PInvoke.SetThreadpoolTimer(_timer, (FILETIME*)&time, 0, 1000);
    }

    void NetworkChanged()
    {
        _isNetworkNew = true;
        if (_feed is null || Problem is null) return;
        _askAt = DateTime.UtcNow + NetworkDelay;
        Schedule();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static unsafe void OnTimer(PTP_CALLBACK_INSTANCE instance, void* context, PTP_TIMER timer) =>
        s_instance?._ui.Post(static _ => s_instance?.Update(), null);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static unsafe void OnNetwork(void* context, NL_NETWORK_CONNECTIVITY_HINT hint) =>
        s_instance?._ui.Post(static _ => s_instance?.NetworkChanged(), null);

    /// <summary>Шифрует и расшифровывает средствами Windows; прочесть такое сможет только этот же пользователь.</summary>
    /// <returns>null, если Windows отказалась.</returns>
    static unsafe byte[]? Crypt(byte[] data, bool isProtecting)
    {
        fixed (byte* bytes = data)
        {
            CRYPT_INTEGER_BLOB input = new() { cbData = (uint)data.Length, pbData = bytes }, output;
            bool isDone = isProtecting
                ? PInvoke.CryptProtectData(&input, default, null, null, null, PInvoke.CRYPTPROTECT_UI_FORBIDDEN, &output)
                : PInvoke.CryptUnprotectData(&input, null, null, null, null, PInvoke.CRYPTPROTECT_UI_FORBIDDEN, &output);
            if (!isDone) return null;
            byte[] result = new ReadOnlySpan<byte>(output.pbData, (int)output.cbData).ToArray();
            PInvoke.LocalFree((HLOCAL)(nint)output.pbData);
            return result;
        }
    }

    /// <summary>
    /// Подключённый календарь. Поля меняет только фоновое чтение, а оно у каждого календаря одно; <see cref="IsBusy"/> принадлежит потоку интерфейса.
    /// <see cref="File"/> спрашивают и другие потоки: заменяется он только целиком.
    /// </summary>
    sealed class Feed
    {
        string? _tag, _modified;
        volatile CalendarFile? _file;

        public CalendarFile? File => _file;
        public bool IsBusy { get; set; }
        public byte[]? Secret { get; init; }
        /// <summary>null, пока ссылка не расшифрована и если расшифровать её не вышло.</summary>
        public Uri? Link { get; set; }
        public string? Problem { get; private set; }
        public List<CalendarEvent> Events { get; private set; } = [];

        public void Read(bool isAsking)
        {
            Link ??= Crypt(Secret!, isProtecting: false) is { } link ? ParseLink(Encoding.UTF8.GetString(link)) : null;
            if (Link is null) return;
            if (isAsking) Problem = Ask(Link);
            Events = _file?.Events(WindowsLook.Now) ?? [];
        }

        string? Ask(Uri link)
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
                        if (CalendarFile.Read(answer.Read, now, WindowsLook.ToLocal) is not { } file) return NotCalendar;
                        (_file, _tag, _modified) = (file, answer.Header(PInvoke.WINHTTP_QUERY_ETAG), answer.Header(PInvoke.WINHTTP_QUERY_LAST_MODIFIED));
                        return null;
                    case 304: return null;
                    case 0 or 408 or 429 or >= 500: return NoConnection; // сервер занят или сломался, это пройдёт
                    default: return BadLink;
                }
            }
            catch (IOException) { return NoConnection; } // ответ оборвался, прежние события остаются
            catch (InvalidDataException) { return TooBig; }
        }
    }
}
