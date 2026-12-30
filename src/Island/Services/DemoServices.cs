using System.Numerics;
using Island.Core;
using Island.Core.Calendars;
using Island.Core.Files;
using Island.Core.Holidays;
using Island.Core.Phrases;
using Island.Shell;

namespace Island.Services;

/// <summary>
/// Вымышленные данные для запуска с --demo: по кругу показывают музыку, громкость, яркость, уведомление и батарею (в том числе на компьютере без неё).
/// Кнопки работают, но меняют только эти данные, а не систему.
/// </summary>
static class DemoServices
{
    public static IslandServices Create(MessageLoop loop)
    {
        var (media, volume, brightness, power, notifications) = (new Media(), new Volume(), new Brightness(), new Power(), new Notifications());
        (double Pause, Action Step)[] script =
        [
            (2, () => media.Open(0)),
            (4, () => volume.SetLevel(0.46f)), (0.15, () => volume.SetLevel(0.52f)), (0.15, () => volume.SetLevel(0.58f)), (0.15, () => volume.SetLevel(0.64f)),
            (4, media.Next),
            (3, () => brightness.SetLevel(0.7f)), (0.15, () => brightness.SetLevel(0.8f)),
            (4, notifications.Receive),
            (8, () => power.Set(new(80, true))),
            (5, () => power.Set(new(79, false))),
            (5, () => power.Set(new(20, false))),
            (5, () => volume.SetLevel(0)),
            (3, media.TogglePlayPause),
            (3, media.Close),
            (2, () => power.Set(new(79, false), silently: true)),
        ];
        int step = 0;
        MessageLoop.Alarm? alarm = null;
        alarm = loop.CreateAlarm(now =>
        {
            script[step].Step();
            step = (step + 1) % script.Length;
            alarm!.Due = now + script[step].Pause;
        });
        alarm.Due = Clock.Now + script[0].Pause;
        var shelf = new Shelf();
        return new(media, volume, new Loudness(), brightness, new Microphone(), new Devices(), new Stars(), power, new Spectrum(), new Calendar(), new HolidaysOfYear(), notifications, shelf, new Jobs(shelf), new Monitor(), new Actions());
    }

    sealed class Media : IMediaService
    {
        static readonly (string Title, string Artist, Vector3 From, Vector3 To, Rgb Accent)[] s_tracks =
        [
            ("Midnight City", "M83", new(0.36f, 0.16f, 0.78f), new(1, 0.38f, 0.45f), new(0xFF, 0x7A, 0xA8)),
            ("Очень длинное название песни, которое не помещается", "Исполнитель с длинным именем и друзья", new(0.02f, 0.45f, 0.62f), new(0.35f, 0.9f, 0.6f), new(0x5E, 0xEA, 0xB8)),
            ("Без обложки", "", default, default, default),
            ("Собираем компьютер в прямом эфире", "Канал на Twitch", new(0.3f, 0.12f, 0.6f), new(0.57f, 0.27f, 1), new(0x91, 0x46, 0xFF)),
        ];
        int _track;

        public MediaSnapshot? Current { get; private set; }
        public event Action? Changed;

        public void Open(int track)
        {
            _track = track;
            var (title, artist, from, to, accent) = s_tracks[track];
            Set(new()
            {
                Title = title, Artist = artist, Cover = accent == default ? null : new(Paint(from, to, CoverDecoder.Size), CoverDecoder.Size, accent),
                IsPlaying = true, CanPlayPause = true, CanNext = true, CanPrevious = track > 0, CanSeek = track < s_tracks.Length - 1, CanRepeat = track < s_tracks.Length - 1,
                // У прямого эфира, последнего в списке, перематывать нечего.
                Duration = TimeSpan.FromSeconds(track == s_tracks.Length - 1 ? 0 : 244), Position = TimeSpan.FromSeconds(track == s_tracks.Length - 1 ? 0 : 83), PositionTime = Clock.Now,
            });
        }

        public void Close() => Set(null);
        public void Next() => Open((_track + 1) % s_tracks.Length);
        public void Previous() => Open(Math.Max(0, _track - 1));

        public void TogglePlayPause()
        {
            if (Current is { } media) Set(media with { IsPlaying = !media.IsPlaying, Position = media.PositionAt(Clock.Now), PositionTime = Clock.Now });
        }

        public void Seek(TimeSpan position)
        {
            if (Current is { } media) Set(media with { Position = position, PositionTime = Clock.Now });
        }

        public bool IsLooping => false;

        public void SetRepeat(bool isOn)
        {
            if (Current is { } media) Set(media with { Repeat = isOn ? MediaRepeat.Track : MediaRepeat.None, Position = media.PositionAt(Clock.Now), PositionTime = Clock.Now });
        }

        void Set(MediaSnapshot? media)
        {
            Current = media;
            Changed?.Invoke();
        }
    }

    /// <summary>Переход между двумя цветами с бликом.</summary>
    static byte[] Paint(Vector3 from, Vector3 to, int size)
    {
        var pixels = new byte[size * size * 4];
        for (int i = 0; i < size * size; i++)
        {
            var point = new Vector2(i % size, i / size) / size;
            var color = Vector3.Lerp(from, to, (point.X + point.Y) / 2) + new Vector3(0.5f, 0.42f, 0.25f) * MathF.Max(0, 1 - Vector2.Distance(point, new(0.68f, 0.34f)) * 3.4f);
            color = Vector3.Clamp(color, Vector3.Zero, Vector3.One) * 255;
            (pixels[4 * i], pixels[4 * i + 1], pixels[4 * i + 2], pixels[4 * i + 3]) = ((byte)color.Z, (byte)color.Y, (byte)color.X, 255);
        }
        return pixels;
    }

    /// <summary>Картинка учётной записи для показа.</summary>
    public static Picture CreateFace() => PaintFace(new(0.62f, 0.6f, 0.86f), new(0.2f, 0.13f, 0.12f), new(0.98f, 0.82f, 0.72f), new(0.24f, 0.33f, 0.6f), 96);

    /// <summary>Человек по плечи на цветном фоне.</summary>
    static Picture PaintFace(Vector3 back, Vector3 hair, Vector3 skin, Vector3 shirt, int size)
    {
        var pixels = new byte[size * size * 4];
        for (int i = 0; i < size * size; i++)
        {
            var point = new Vector2(i % size + 0.5f, i / size + 0.5f) / size;
            var color = back * (1.15f - 0.4f * point.Y);
            Put(hair, new(0.5f, 0.41f), new(0.215f, 0.235f));
            Put(shirt, new(0.5f, 1.02f), new(0.38f, 0.32f));
            Put(skin * 0.92f, new(0.5f, 0.66f), new(0.075f, 0.13f));
            Put(skin, new(0.5f, 0.465f), new(0.165f, 0.2f));
            color = Vector3.Clamp(color, Vector3.Zero, Vector3.One) * 255;
            (pixels[4 * i], pixels[4 * i + 1], pixels[4 * i + 2], pixels[4 * i + 3]) = ((byte)color.Z, (byte)color.Y, (byte)color.X, 255);

            void Put(Vector3 paint, Vector2 center, Vector2 radius) => color = Vector3.Lerp(color, paint, Math.Clamp((1 - ((point - center) / radius).Length()) * radius.X * size + 0.5f, 0, 1));
        }
        return new Picture(pixels, size).ToCircle();
    }

    sealed class Volume : IVolumeService
    {
        public float Level { get; private set; } = 0.4f;
        public bool IsMuted { get; private set; }
        public event Action? Changed;
        public event Action? DeviceChanged { add { } remove { } }

        public void SetLevel(float level)
        {
            (Level, IsMuted) = (level, level == 0);
            Changed?.Invoke();
        }

        public void Step(float by) => SetLevel(Math.Clamp(Level + by, 0, 1));

        public void ToggleMute()
        {
            IsMuted = !IsMuted;
            Changed?.Invoke();
        }
    }

    /// <summary>Своя громкость показного плеера: общей она не меняет.</summary>
    sealed class Loudness : IPlayerVolume
    {
        public float? Level { get; private set; } = 1;
        public bool IsMuted => false;
        public event Action? Answered;

        public void Step(MediaSnapshot media, float by)
        {
            Level = Math.Clamp(Level!.Value + by, 0, 1);
            Answered?.Invoke();
        }
    }

    sealed class Devices : ISoundDevices
    {
        static readonly SoundDevice[] s_devices = [new("1", "Динамики (Realtek(R) Audio)", SoundDeviceKind.Laptop), new("2", "Наушники (WH-1000XM5)", SoundDeviceKind.Headphones), new("3", "Динамики (Колонки на столе с очень длинным именем)", SoundDeviceKind.Speakers), new("4", "LG ULTRAGEAR (NVIDIA High Definition Audio)", SoundDeviceKind.Monitor)];
        int _chosen;

        public SoundDevice? Current => s_devices[_chosen];
        public IReadOnlyList<SoundDevice> Items => s_devices;
        public bool CanSwitch => true;
        public event Action? Changed;
        public void Load() { }

        public void Next()
        {
            _chosen = (_chosen + 1) % s_devices.Length;
            Changed?.Invoke();
        }

        public void Choose(SoundDevice device)
        {
            _chosen = Array.IndexOf(s_devices, device);
            Changed?.Invoke();
        }

        public void Mark(SoundDevice device, bool isHeadphones)
        {
            var its = new SoundTraits(device.Name, Form: 1);
            var kind = its.Kind(hasBattery: device.Id == "1", isHeadphones);
            s_devices[Array.IndexOf(s_devices, device)] = device with { Kind = kind, Name = its.NameAs(kind) };
            Changed?.Invoke();
        }
    }

    sealed class Stars : IFavorites
    {
        readonly List<Favorite> _items = [new("Nightcall", "Kavinsky"), new("Группа крови", "Кино"), new("Очень длинное название, которое в одну строку не помещается", "Исполнитель")];
        public IReadOnlyList<Favorite> Items => [.. _items];

        public bool? Toggle(Favorite track)
        {
            if (_items.Remove(track)) return false;
            _items.Insert(0, track);
            return true;
        }

        public void Remove(Favorite track) => _items.Remove(track);
        public void Reload() { }
        public void OpenFile() { }
    }

    sealed class Brightness : IBrightnessService
    {
        public float? Level { get; private set; } = 0.6f;
        public event Action? Changed;
        public event Action? Loaded { add { } remove { } }
        public void Load() { }

        public void SetLevel(float level)
        {
            Level = level;
            Changed?.Invoke();
        }
    }

    sealed class Calendar : ICalendarService
    {
        public LinkState? StateOf(CalendarLink link) => link == CalendarLink.Calendar && _isConnected ? new(IsLoaded: true, IsEmpty: false, Problem: null) : null;
        public bool IsSaved => true;
        public IReadOnlyList<CalendarEvent> Events { get; private set; }
        public IReadOnlyList<CalendarEvent> Overdue => [];
        public OwnCalendar Own => _own;
        public event Action? Changed;

        bool _isConnected = true;
        IReadOnlyList<CalendarEvent> _foreign;
        OwnCalendar _own;
        OwnCalendar? _before;

        public Calendar()
        {
            (_foreign, _own) = (CreateEvents(), new(CreateOwn()));
            Events = Collect(WindowsLook.Now, CalendarFile.LastDay(WindowsLook.Now));
        }

        static CalendarEvent[] CreateEvents()
        {
            var now = WindowsLook.Now;
            CalendarEvent Timed(string title, string place, DateTime start, double hours) => new(title, place, start, start.AddHours(hours), false);
            return
            [
                Timed("Планёрка", "Переговорная 2", now.AddMinutes(-20), 0.75),
                Timed("Созвон с дизайнером", "Телемост", now.AddMinutes(10).AddSeconds(12), 0.5), // о нём остров напомнит через 12 секунд после запуска
                Timed("Поезд в Казань", "Казанский вокзал, вагон 7", now.Date.AddDays(5).AddHours(8), 11.5),
            ];
        }

        /// <summary>Эти события можно менять фразами.</summary>
        static OwnEvent[] CreateOwn()
        {
            var today = WindowsLook.Now.Date;
            OwnEvent Timed(string title, DateTime start, double hours, string? rule = null) => new(title, title, start, start.AddHours(hours), false, rule, [10, 0], []);
            OwnEvent Days(string title, int from, int count, string? rule = null) => new(title, title, today.AddDays(from), today.AddDays(from + count), true, rule, [-540], []);
            return
            [
                Timed("Тренировка", today.AddDays(1).AddHours(19), 1.5, "FREQ=WEEKLY"),
                Timed("Стоматолог", today.AddDays(1).AddHours(15), 1),
                Days("День рождения Кати", 2, 1, "FREQ=YEARLY"),
                Timed("Созвон с Анной", today.AddDays(3).AddHours(11), 0.5),
                Days("Отпуск", 5, 9),
            ];
        }

        IReadOnlyList<CalendarEvent> Collect(DateTime from, DateTime to) => CalendarFile.Arrange(_own.Between(from, to).Concat(_foreign.Where(item => item.Start < to && item.End > from)));

        public Task<IReadOnlyList<CalendarEvent>> Between(DateTime from, DateTime to) => Task.FromResult(Collect(from, to));
        public bool Knows(DateTime day) => true;

        public void Add(EventPlan plan) => Change(_own.With(plan), null);
        public void Apply(EventEdit edit) => Change(_own.Apply(edit), _own);
        public void Remove(CalendarEvent item, bool isSeries) => Change(_own.Without(item, isSeries), _own);
        public bool CanRestore => _before is not null;
        public void Restore() => Change(_before ?? _own, null);

        void Change(OwnCalendar own, OwnCalendar? before)
        {
            (_own, _before) = (own, before);
            var now = WindowsLook.Now;
            Events = Collect(now, CalendarFile.LastDay(now));
            Changed?.Invoke();
        }

        public LinkAnswer Connect(string link)
        {
            if (!link.Contains("://")) return LinkAnswer.NotLink;
            (_isConnected, _foreign) = (true, CreateEvents());
            Change(_own, null);
            return LinkAnswer.Connected;
        }

        public void Disconnect(CalendarLink link)
        {
            (_isConnected, _foreign) = (false, []);
            Change(_own, null);
        }

        public void Reload() { }
        public void Refresh() { }
    }

    /// <summary>Несколько праздников с постоянной датой: за настоящими пришлось бы идти в сеть.</summary>
    sealed class HolidaysOfYear : IHolidayService
    {
        static readonly (int Month, int Day, string Name)[] s_days = [(1, 1, "Новый год"), (1, 6, "Богоявление"), (4, 25, "День освобождения"), (5, 1, "День труда"), (6, 2, "День Республики"), (8, 15, "Успение Богородицы"), (12, 8, "Непорочное зачатие Девы Марии"), (12, 25, "Рождество"), (12, 26, "День святого Стефана")];
        HolidayBook? _made;
        bool _isEnabled = true;
        string? _chosen;

        public bool IsEnabled { get => _isEnabled; set { _isEnabled = value; Changed?.Invoke(); } }
        public string? Chosen { get => _chosen; set { _chosen = value; Changed?.Invoke(); } }
        public string Country => _chosen ?? "IT";
        public HolidayState State => _isEnabled ? HolidayState.Ready : HolidayState.Off;
        public int LastYear => Book.LastYear;
        public ReadOnlySpan<Holiday> On(DateTime day) => _isEnabled ? Book.On(day) : default;
        public Holiday? After(DateTime day, int days) => _isEnabled ? Book.After(day, days) : null;
        public event Action? Changed;
        public void Reload() { }
        public void Refresh() { }

        HolidayBook Book => _made ??= Make();

        static HolidayBook Make()
        {
            var now = WindowsLook.Now;
            var items = new List<Holiday>();
            for (int year = now.Year - 1; year < now.Year + 3; year++)
                foreach (var (month, day, name) in s_days) items.Add(new(new(year, month, day), name, HolidayKind.National));
            return new("IT", now, items);
        }
    }

    sealed class Notifications : INotificationService
    {
        static readonly (string App, string Title, string Text, Vector3 Color)[] s_samples =
        [
            ("Сообщения", "Мария", "Ты завтра в офисе? Захвати, пожалуйста, зарядку от ноутбука, моя осталась дома", new(0.16f, 0.6f, 0.95f)),
            ("Почта", "Счёт за декабрь", "Спасибо за оплату, чек во вложении", new(0.95f, 0.55f, 0.15f)),
            ("Магазин", "Заказ приехал", "Он ждёт вас в пункте выдачи до 30 декабря", new(0.55f, 0.35f, 0.9f)),
            ("Обновления", "", "Доступна новая версия программы", default),
            ("Сообщения", "Андрей", "Готово", new(0.16f, 0.6f, 0.95f)),
        ];
        /// <summary>У людей есть лица, а почта и магазин пишут от себя.</summary>
        static readonly Dictionary<string, Picture> s_faces = new()
        {
            ["Мария"] = PaintFace(new(0.98f, 0.72f, 0.55f), new(0.36f, 0.17f, 0.1f), new(0.99f, 0.84f, 0.74f), new(0.75f, 0.25f, 0.35f), 48),
            ["Андрей"] = PaintFace(new(0.45f, 0.68f, 0.72f), new(0.13f, 0.12f, 0.14f), new(0.93f, 0.75f, 0.62f), new(0.2f, 0.27f, 0.4f), 48),
        };
        readonly NotificationHistory _history = new();
        uint _count;

        public Notifications()
        {
            for (int i = 0; i < s_samples.Length; i++) Items = [Create(minutesAgo: 170 - 40 * i), .. Items];
            _history.Merge(Items, DateTime.UtcNow);
            Items = [.. Items.Take(3)]; // остальные уже прочитали
        }

        public NotificationAccess Access => NotificationAccess.Granted;
        public IReadOnlyList<AppNotification> Items { get; private set; } = [];
        public IReadOnlyList<AppNotification> History => [.. _history.Items.Select(WithIcon)];
        public event Action? Changed;
        public event Action<AppNotification, bool>? Arrived;

        AppNotification Create(double minutesAgo)
        {
            var (app, title, text, color) = s_samples[_count % s_samples.Length];
            return WithIcon(new(++_count, app, title, text, DateTime.UtcNow.AddMinutes(-minutesAgo), null, app, Face: s_faces.GetValueOrDefault(title)));
        }

        static AppNotification WithIcon(AppNotification item) =>
            Array.Find(s_samples, sample => sample.App == item.AppId).Color is var color && color == default ? item : item with { Icon = new(Paint(color, color * 0.7f, 48), 48) };

        public void Receive()
        {
            var item = Create(minutesAgo: 0);
            Set([item, .. Items]);
            Arrived?.Invoke(item, false);
        }

        void Set(IReadOnlyList<AppNotification> items)
        {
            Items = items;
            _history.Merge(items, DateTime.UtcNow);
            Changed?.Invoke();
        }

        public void RequestAccess() { }
        public void Disconnect() { }
        public void Reload() { }
        public void Refresh() { }
        public void Check() { }
        public Task<AppNotification[]> ReadToasts() => Task.FromResult<AppNotification[]>([]);
        public void Keep(AppNotification notification) { }
        public void Open(AppNotification notification, bool isByKey = false) => Set([.. Items.Where(item => item.Id != notification.Id)]);

        public void Dismiss(AppNotification notification)
        {
            _history.Remove(notification);
            Open(notification);
        }

        public void DismissAll()
        {
            _history.Clear();
            Set([]);
        }

        public void Flush() { }
    }

    sealed class Shelf : IShelfService
    {
        public IReadOnlyList<ShelfItem> Items { get; private set; } =
        [
            new("Отчёт за декабрь.pdf", "Отчёт за декабрь.pdf", false, null),
            new("Горы.jpg", "Горы.jpg", false, new(Paint(new(0.1f, 0.35f, 0.6f), new(0.9f, 0.6f, 0.5f), 96), 96)),
            new("Проект", "Проект", true, null),
        ];
        public event Action? Changed;

        void Set(IReadOnlyList<ShelfItem> items)
        {
            Items = items;
            Changed?.Invoke();
        }

        public void Load() { }
        public bool Add(IReadOnlyList<string> paths)
        {
            Set([.. Items, .. paths.Where(path => Items.All(item => item.Path != path)).Select(path => new ShelfItem(path, Path.GetFileName(path), false, null))]);
            return true;
        }
        public void Remove(IReadOnlyList<ShelfItem> items) => Set([.. Items.Where(other => items.All(item => item.Path != other.Path))]);
        public void Expect(IReadOnlyList<string> moving) { }
        public void Follow(string from, string to) { }
        public void Open(ShelfItem item) { }
        public void DragOut(IReadOnlyList<ShelfItem> items) { }
    }

    /// <summary>Делает вид, что работает: файлы здесь вымышленные.</summary>
    sealed class Jobs(IShelfService shelf) : IFileJobs
    {
        bool _isCanceled;

        public FileJob? Current { get; private set; }
        public event Action? Changed;
        public IReadOnlyList<string> Folders => [];

        public void Zip(IReadOnlyList<string> paths) => Run(FileJobKind.Zip, paths, FileNames.Archive(paths, WindowsLook.Now));
        public void Convert(IReadOnlyList<string> paths, FileFormat format) => Run(FileJobKind.Convert, paths, Path.ChangeExtension(paths[0], FileFormats.ExtensionOf(format)));
        public void Move(IReadOnlyList<string> paths, string? folder) => Run(FileJobKind.Move, paths, folder ?? "Документы");
        public void Cancel() => _isCanceled = true;
        public void Dismiss() { if (Current is { IsBusy: false }) Set(null); }
        public void Reveal() { }

        async void Run(FileJobKind kind, IReadOnlyList<string> paths, string result)
        {
            if (Current is { IsBusy: true }) return;
            _isCanceled = false;
            var report = new FileJobReport(kind, paths.Count);
            for (int i = 0; i <= 30 && !_isCanceled; i++)
            {
                Set(report.Take($"progress\t{i * 1000 / 30}\t{paths[i * (paths.Count - 1) / 30]}"));
                await Task.Delay(100);
            }
            if (_isCanceled) report.Take("canceled");
            else if (kind == FileJobKind.Move)
            {
                report.Take($"folder\t{result}");
                foreach (string path in paths) report.Take($"moved\t{path}");
            }
            else
            {
                report.Take($"made\t{result}");
                shelf.Add([result]);
            }
            report.Take("end");
            Set(report.Finish());
        }

        void Set(FileJob? job)
        {
            Current = job;
            Changed?.Invoke();
        }
    }

    sealed class Monitor : ISystemMonitor
    {
        public void Start() { }
        public void Stop() { }

        public SystemSample Read()
        {
            const ulong total = 32ul << 30;
            double now = Clock.Now, wave = 0.5 + 0.5 * Math.Sin(now * 0.9), slow = 0.5 + 0.5 * Math.Sin(now * 0.31);
            float memory = (float)(0.41 + 0.02 * slow);
            return new((float)(0.12 + 0.3 * wave), memory, (ulong)(total * memory), total, (float)(0.05 + 0.4 * slow), (float)(41 + 9 * slow), 9e6 * wave * wave, 4e5 * slow);
        }
    }

    sealed class Microphone : IMicrophoneService
    {
        public bool IsAvailable => true;
        public bool IsMuted { get; private set; }
        public event Action? Changed;

        public void ToggleMute()
        {
            IsMuted = !IsMuted;
            Changed?.Invoke();
        }
    }

    sealed class Power : IPowerService
    {
        public PowerStatus? Status { get; private set; } = new(79, false);
        public event Action? Changed;
        public event Action? ScreenTurnedOff { add { } remove { } }

        public void Set(PowerStatus status, bool silently = false)
        {
            // Возврат заряда к началу круга — не событие: сначала «исчезновение» батареи, потом новое значение.
            if (silently) Raise(null);
            Raise(status);
        }

        void Raise(PowerStatus? status)
        {
            Status = status;
            Changed?.Invoke();
        }
    }

    sealed class Spectrum : ISpectrumSource
    {
        public void Start() { }
        public void Stop() { }

        public void Read(Span<float> levels)
        {
            double now = Clock.Now;
            for (int i = 0; i < levels.Length; i++)
                levels[i] = (float)(0.5 + 0.28 * Math.Sin(now * (7.3 - i * 0.6) + i * 1.7) + 0.2 * Math.Sin(now * (3.1 + i) + i));
        }
    }

    sealed class Actions : ISystemActions
    {
        public bool IsLocked => false;
        public void OpenSettings(bool ofTaskbar) { }
        public void Search(string track) { }
    }
}
