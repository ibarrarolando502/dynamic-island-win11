using Island.Core;
using Island.Core.Dock;
using Island.Interop;
using Island.Services;
using Island.Shell;

namespace Island.Dock;

/// <summary>Показные данные панели для запуска с --demo --dock: окна и значки вымышленные, а щелчки меняют только их.</summary>
static class DockDemo
{
    public static DockServices Create(MessageLoop loop)
    {
        var apps = new Apps();
        var search = new Search(apps);
        return new(apps, new Tray(), new Network(), new Radios(), new Wifi(), new Bluetooth(), new Quiet(), new Switches(), new Mixer(), new Spatial(), search, new Start(apps), new Keys(), new Language(), new Actions(), monitor => new Screen()) { IsDemo = true };
    }

    sealed class Apps : IDockApps
    {
        static readonly (string Id, string Name, string File)[] s_programs =
        [
            ("explorer", L("Проводник", "File Explorer"), @"C:\Windows\explorer.exe"),
            ("edge", "Microsoft Edge", @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"),
            ("paint", "Paint", @"shell:AppsFolder\Microsoft.Paint_8wekyb3d8bbwe!App"),
            ("calculator", L("Калькулятор", "Calculator"), @"shell:AppsFolder\Microsoft.WindowsCalculator_8wekyb3d8bbwe!App"),
            ("notepad", L("Блокнот", "Notepad"), @"shell:AppsFolder\Microsoft.WindowsNotepad_8wekyb3d8bbwe!App"),
            ("console", L("Терминал", "Terminal"), @"shell:AppsFolder\Microsoft.WindowsTerminal_8wekyb3d8bbwe!App"),
        ];

        readonly DockRow _row = new();
        readonly Dictionary<string, AppInfo> _infos = s_programs.ToDictionary(its => its.Id, its => new AppInfo(its.Id, its.Name, its.File, null));
        readonly List<(string App, AppWindow Window)> _windows = [("edge", new(3, L("Погода на завтра", "Weather tomorrow"))), ("edge", new(2, L("Новая вкладка", "New tab"))), ("explorer", new(1, L("Загрузки", "Downloads")))];
        readonly List<string> _pins = ["explorer", "edge", "paint", "calculator"];
        readonly HashSet<nint> _calling = [];
        nint _active = 3, _last = 3;

        public Apps()
        {
            Publish();
            Load();
        }

        async void Load()
        {
            int i = 0;
            await foreach (var icon in ShellPicture.LoadAsync([.. s_programs.Select(its => its.File)], 48))
            {
                string id = s_programs[i++].Id;
                _infos[id] = _infos[id] with { Icon = icon };
            }
            Publish();
        }

        public Picture? IconOf(string name) => _infos.Values.FirstOrDefault(its => its.Name == name)?.Icon;
        public IReadOnlyList<DockApp> Items { get; private set; } = [];
        public event Action? Changed;
        public event Action? Renamed { add { } remove { } }
        public bool ReadsTitles { set { } }

        void Publish()
        {
            Items = _row.Arrange([.. _pins.Select(id => _infos[id])], [.. _windows.Select(its => (_infos[its.App], its.Window))], _active, _calling);
            Changed?.Invoke();
        }

        public void Open(DockApp app)
        {
            if (!app.IsRunning) OpenNew(app);
            else if (app.IsActive) (_active, _) = (0, 0);
            else _active = app.Windows[0].Handle;
            Publish();
        }

        public void OpenNew(DockApp app)
        {
            _windows.Insert(0, (app.Id, new(_active = ++_last, $"{app.Info.Name} {_last}")));
            Publish();
        }

        public void Activate(nint window)
        {
            _active = window;
            Publish();
        }

        public void Close(nint window)
        {
            _windows.RemoveAll(its => its.Window.Handle == window);
            Publish();
        }

        public void Pin(DockApp app, bool isPinned, string file = "")
        {
            if (isPinned) _pins.Add(app.Id);
            else _pins.Remove(app.Id);
            Sort();
            Publish();
        }

        public void Move(DockApp app, int place)
        {
            _row.Move(app.Id, place);
            Sort();
            Publish();
        }

        void Sort()
        {
            string[] sorted = [.. _pins.OrderBy(id => _row.Order.TakeWhile(its => its != id).Count())];
            _pins.Clear();
            _pins.AddRange(sorted);
        }

        public void End(DockApp app)
        {
            _windows.RemoveAll(its => its.App == app.Id);
            Publish();
        }

        /// <summary>Программа, которой ещё нет на панели, открылась и просит внимания.</summary>
        public void Call()
        {
            _windows.Add(("notepad", new(++_last, L("Список дел", "To-do list"))));
            _calling.Add(_last);
            Publish();
        }

        public void Renew(IReadOnlyCollection<Found> programs, IReadOnlySet<string> before) { }
        public Task<IReadOnlyList<AppTask>> TasksOf(DockApp app) => Task.FromResult<IReadOnlyList<AppTask>>(app.Id == "edge" ? [new(L("Новое окно InPrivate", "New InPrivate window"), "", "", "")] : []);
        public void Run(AppTask task) { }
    }

    sealed class Tray : ITrayIcons
    {
        public IReadOnlyList<TrayItem> Items { get; } = [.. Enumerable.Range(0, 7).Select(i => new TrayItem(new(i + 1, 1, default), 0, 4, $"{L("Программа", "App")} {i + 1}", Paint(i), false))];
        public event Action? Changed { add { } remove { } }
        public void Press(TrayItem item, TrayPress press, System.Drawing.Point at) { }

        static Picture Paint(int number)
        {
            const int size = 16;
            var pixels = new byte[size * size * 4];
            for (int i = 0; i < size * size; i++)
            {
                float x = i % size - 7.5f, y = i / size - 7.5f;
                if (x * x + y * y > 56) continue;
                (pixels[4 * i], pixels[4 * i + 1], pixels[4 * i + 2], pixels[4 * i + 3]) = ((byte)(60 + 27 * number), (byte)(220 - 25 * number), (byte)(40 + 60 * (number % 4)), 255);
            }
            return new(pixels, size);
        }
    }

    sealed class Network : INetworkService
    {
        public NetworkState State => new(NetworkKind.Wireless, 4, HasWifi: true, "Home-5G");
        public event Action? Changed { add { } remove { } }
        public void Refresh() { }
    }

    sealed class Radios : IRadioService
    {
        readonly RadioStatus[] _items = [new(RadioKind.Wifi, IsOn: true, IsBusy: false), new(RadioKind.Bluetooth, IsOn: false, IsBusy: false)];
        public IReadOnlyList<RadioStatus> Items => _items;
        public event Action? Changed;
        public void Load() { }

        public void Set(RadioKind kind, bool isOn)
        {
            _items[(int)kind] = new(kind, isOn, IsBusy: false);
            Changed?.Invoke();
        }
    }

    /// <summary>Пускает с паролем «12345678».</summary>
    sealed class Wifi : IWifiService
    {
        readonly List<WifiNetwork> _items =
        [
            new("home", "Home-5G", 4, WifiLock.Password, IsKnown: true, IsConnected: true), new("home2", "Home-2G", 3, WifiLock.Password, IsKnown: true, IsConnected: false),
            new("flat", L("Квартира 42", "Apartment 42"), 3, WifiLock.Password, IsKnown: false, IsConnected: false), new("cafe", "Cafe Guest", 2, WifiLock.Open, IsKnown: false, IsConnected: false),
            new("office", "Office", 2, WifiLock.Windows, IsKnown: false, IsConnected: false), new("router", L("Роутер с очень длинным именем соседей", "Neighbours' router with a long name"), 1, WifiLock.Password, IsKnown: false, IsConnected: false),
        ];

        public IReadOnlyList<WifiNetwork> Items => CanLook ? [.. _items] : [.. _items.Where(its => its.IsKnown).Select(its => its with { Bars = 0 })];
        public bool IsReady => true;
        public bool CanLook { get; private set; } = true;
        public WifiAttempt? Attempt { get; private set; }
        public event Action? Changed;
        public void Watch(bool isOn) { }
        public void Search(bool isOn) { }

        public async void Connect(WifiNetwork network, string? password)
        {
            const int time = 900;
            Tell(new(network.Id, null));
            await Task.Delay(time);
            if (password is not (null or "12345678")) Tell(new(network.Id, WifiTrouble.Password));
            else
            {
                Change(its => its with { IsConnected = its.Id == network.Id, IsKnown = its.IsKnown || its.Id == network.Id });
                Tell(null);
            }
        }

        public void Forgive() => Tell(null);
        public void Disconnect() => Change(its => its with { IsConnected = false });
        public void Forget(WifiNetwork network) => Change(its => its.Id == network.Id ? its with { IsConnected = false, IsKnown = false } : its);

        public void AskToLook()
        {
            CanLook = true;
            Changed?.Invoke();
        }

        void Change(Func<WifiNetwork, WifiNetwork> change)
        {
            for (int i = 0; i < _items.Count; i++) _items[i] = change(_items[i]);
            Changed?.Invoke();
        }

        void Tell(WifiAttempt? attempt)
        {
            Attempt = attempt;
            Changed?.Invoke();
        }
    }

    /// <summary>Клавиатура просит набрать код, телефон — сверить, а старый приёмник — ввести его здесь.</summary>
    sealed class Bluetooth : IBluetoothService
    {
        const int Time = 900;

        readonly List<Gadget> _items =
        [
            new("buds", "WH-1000XM5", GadgetKind.Headphones, IsConnected: true, Battery: 80, CanConnect: true, CanDisconnect: true), new("mouse", "MX Master 3S", GadgetKind.Mouse, IsConnected: true, Battery: 45),
            new("speaker", "JBL Flip 6", GadgetKind.Speaker, CanConnect: true, CanDisconnect: true), new("pad", "Xbox Wireless Controller", GadgetKind.Gamepad, CanDisconnect: true), new("old", L("Старая гарнитура", "Old headset"), GadgetKind.Headphones, CanConnect: true, CanDisconnect: true),
        ];
        readonly List<Gadget> _near = [new("keys", "Keychron K3", GadgetKind.Keyboard), new("phone", "Pixel 9", GadgetKind.Phone), new("radio", L("Старый приёмник", "Old receiver"), GadgetKind.Speaker), new("buds2", "Galaxy Buds3", GadgetKind.Headphones)];
        bool _isSearching;

        public IReadOnlyList<Gadget> Items => [.. _items];
        public bool IsReady => true;
        public IReadOnlyList<Gadget> Found => _isSearching ? [.. _near] : [];
        public Pairing? Pairing { get; private set; }
        public event Action? Changed;
        public void Load() { }
        public void Watch(bool isOn) { }

        public void Search(bool isOn)
        {
            if (_isSearching == isOn) return;
            (_isSearching, Pairing) = (isOn, null);
            Changed?.Invoke();
        }

        public void Connect(Gadget gadget) => Link(gadget, true);
        public void Disconnect(Gadget gadget) => Link(gadget, false);

        async void Link(Gadget gadget, bool isConnected)
        {
            Change(gadget.Id, its => its with { IsBusy = true });
            await Task.Delay(Time);
            isConnected &= gadget.Id != "old"; // эта давно потеряна
            Change(gadget.Id, its => its with { IsBusy = false, IsConnected = isConnected, Battery = isConnected ? 60 : null });
        }

        void Change(string id, Func<Gadget, Gadget> change)
        {
            int at = _items.FindIndex(its => its.Id == id);
            if (at >= 0) _items[at] = change(_items[at]);
            Changed?.Invoke();
        }

        public void Forget(Gadget gadget)
        {
            _items.RemoveAll(its => its.Id == gadget.Id);
            Changed?.Invoke();
        }

        public async void Pair(Gadget gadget)
        {
            Tell(new(gadget.Id, PairStage.Waiting));
            await Task.Delay(Time);
            if (Pairing?.Id != gadget.Id) return;
            if (gadget.Id == "buds2") Tell(new(gadget.Id, PairStage.Failed));
            else Tell(gadget.Id switch { "keys" => new(gadget.Id, PairStage.Show, "481902"), "phone" => new(gadget.Id, PairStage.Compare, "482915"), _ => new(gadget.Id, PairStage.Enter) });
        }

        public void Answer(string? code)
        {
            if (Pairing is not { } pairing || code is null)
            {
                Tell(null);
                return;
            }
            _items.Add(_near.Find(its => its.Id == pairing.Id)! with { IsConnected = true });
            _near.RemoveAll(its => its.Id == pairing.Id);
            Tell(new(pairing.Id, PairStage.Done));
        }

        void Tell(Pairing? pairing)
        {
            Pairing = pairing;
            Changed?.Invoke();
        }
    }

    sealed class Quiet : IQuietService
    {
        public bool? IsOn { get; private set; } = false;
        public event Action? Changed;
        public void Load() { }

        public void Set(bool isOn)
        {
            IsOn = isOn;
            Changed?.Invoke();
        }
    }

    /// <summary>Отвечают не сразу, а хот-спот отказывает.</summary>
    sealed class Switches : IQuickSwitches
    {
        readonly Dictionary<QuickItem, SwitchState> _states = new() { [QuickItem.Airplane] = default, [QuickItem.NightLight] = new(IsOn: true, IsBusy: false), [QuickItem.Hotspot] = default };
        public SwitchState? this[QuickItem item] => _states.TryGetValue(item, out var state) ? state : null;
        public event Action? Changed;
        public void Load(IEnumerable<QuickItem> items) { }

        public async void Set(QuickItem item, bool isOn)
        {
            const int time = 500;
            _states[item] = new(isOn, IsBusy: true);
            Changed?.Invoke();
            await Task.Delay(time);
            _states[item] = new(isOn && item != QuickItem.Hotspot, IsBusy: false);
            Changed?.Invoke();
        }
    }

    sealed class Mixer : IMixerService
    {
        MixerItem[] _items = [new("edge", "Microsoft Edge", null, 1, false), new("music", L("Музыка с очень длинным названием, которое не помещается", "Music with a very long name that doesn't fit"), null, 0.7f, false), new("chat", "Discord", null, 0.45f, true), new("", L("Системные звуки", "System sounds"), null, 1, false)];
        public IReadOnlyList<MixerItem> Items => _items;
        public bool IsReady => true;
        public event Action? Changed;
        public void Watch(bool isOn) { }
        public void SetLevel(string id, float level) => Change(its => its.Id == id, its => its with { Level = Math.Clamp(level, 0, 1), IsMuted = false });
        public void ToggleMute(string id) => Change(its => its.Id == id, its => its with { IsMuted = !its.IsMuted });
        public void Reset() => Change(_ => true, its => its with { Level = 1, IsMuted = false });

        void Change(Predicate<MixerItem> isIt, Func<MixerItem, MixerItem> change)
        {
            _items = [.. _items.Select(its => isIt(its) ? change(its) : its)];
            Changed?.Invoke();
        }
    }

    sealed class Spatial : ISpatialService
    {
        public IReadOnlyList<SpatialFormat> Items { get; } = [new("sonic", "Windows Sonic"), new("atmos", "Dolby Atmos")];
        public string Current { get; private set; } = "";
        public event Action? Changed;
        public void Load(string device) { }

        public void Choose(string format)
        {
            Current = format;
            Changed?.Invoke();
        }
    }

    /// <summary>Находит среди выдуманного, а открывая, только запоминает.</summary>
    sealed class Search(Apps apps) : ISearchService
    {
        /// <summary>Файлы, как и у настоящего, отстают от программ.</summary>
        static readonly TimeSpan s_time = TimeSpan.FromMilliseconds(250);
        static readonly string s_home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        static readonly DateTime s_now = DateTime.Now;

        static Found File(string name, string folder, double hours, long size = 0) => new(size == 0 ? FoundKind.Folder : FoundKinds.Of(name), name, $@"{s_home}\{folder}\{name}", $@"{s_home}\{folder}\{name}", At: s_now.AddHours(-hours), Size: size);
        static Found Setting(string name, string note, string glyph) => new(FoundKind.Setting, name, "page=" + name, Note: note, Glyph: glyph);

        readonly Found[] _settings =
        [
            Setting(L("Параметры звука", "Sound settings"), "", "\uE767"), Setting(L("Панель задач", "Taskbar"), L("Персонализация", "Personalization"), "\uE771"), Setting(L("Панель управления", "Control Panel"), "", ""),
            Setting(L("Параметры экрана", "Display settings"), "", "\uE7F4"), Setting(L("Программы по умолчанию", "Default apps"), L("Приложения", "Apps"), "\uE71D"),
        ];
        readonly Found[] _files =
        [
            File(L("План поездки.docx", "Travel plan.docx"), "Documents", 3, 48_000), File(L("Панорама парка.jpg", "Park panorama.jpg"), "Pictures", 30, 5_400_000), File(L("Планы", "Plans"), "Documents", 90),
            File(L("Плейлист для поездки.m3u8", "Playlist for the trip.m3u8"), "Music", 400, 900), File(L("Очень длинное название отчёта о том, как прошло лето, окончательный вариант.pdf", "A very long title of the report on how the summer went, the final version.pdf"), @"Documents\Archive\2025\Reports", 9000, 2_300_000),
            File(L("Пляж.png", "Beach.png"), "Desktop", 0.2, 700_000), File(L("Проекты", "Projects"), "Desktop", 1000), .. Enumerable.Range(1, 14).Select(i => File(L($"Палитра {i}.png", $"Palette {i}.png"), "Pictures", 24 * i, 90_000 * i)),
        ];
        readonly SearchHistory _history = new([]);
        readonly UsedPrograms _used = Before();

        static UsedPrograms Before()
        {
            var used = new UsedPrograms([]);
            used.Fill([Old("Блокнот", "Notepad", 0.4), Old("Терминал", "Terminal", 5), Old("Калькулятор", "Calculator", 26), Old("Paint", "Paint", 74), Old("Проводник", "File Explorer", 1)]);
            return used;

            static Found Old(string name, string english, double hours) => new(FoundKind.App, L(name, english), "app:" + english, At: s_now.AddHours(-hours));
        }
        string _text = "";
        SearchSection _section;
        IReadOnlyList<Found> _all = [];
        int _asked;

        Found[] Programs => [.. apps.Items.Select(app => new Found(FoundKind.App, app.Info.Name, app.Info.Launch, app.Info.Launch.EndsWith(".exe", StringComparison.Ordinal) ? app.Info.Launch : "", app.IsRunning ? L("открыта", "open") : "", CanElevate: app.Id != "calculator"))];

        public IReadOnlyList<Found> Items { get; private set; } = [];
        public bool IsBusy { get; private set; }
        public bool HasRecent => !_history.IsEmpty || !_used.IsEmpty;
        public bool Has(SearchSection section) => IsBusy || _all.Any(its => its.IsIn(section));
        public bool IsPinned(Found app) => apps.Items.Any(its => its.IsPinned && its.Info.Launch == app.Launch);
        public event Action? Changed;

        public void Open() => Ask("", SearchSection.All);
        public void Close() => _asked++;

        public async void Ask(string text, SearchSection section)
        {
            bool isSame = text == _text && !IsBusy;
            (_text, _section) = (text, section);
            int number = ++_asked;
            var query = new SearchQuery(text);
            _used.Look(apps.Items, DateTime.Now, _ => false);
            if (text.Trim().Length == 0) Take(_history.With(_used.Closed), false);
            else if (isSame) Answer(_files);
            else
            {
                Answer([], isBusy: true);
                await Task.Delay(s_time);
                if (number == _asked) Answer(_files);
            }

            void Answer(Found[] files, bool isBusy = false)
            {
                (Found, int)[] scored = [.. Programs.Select(its => (its, query.Score(its.Name, "", Path.GetFileNameWithoutExtension(its.Path)) is > 0 and var score ? score + 80 : 0)), .. _settings.Concat(files).Select(its => (its, query.Score(its.Name)))];
                var found = SearchList.Arrange(scored, section, DateTime.Now);
                _all = [.. scored.Where(its => its.Item2 > 0).Select(its => its.Item1)];
                Take(section == SearchSection.All ? [.. found, new(FoundKind.Web, text.Trim(), text.Trim())] : found, isBusy);
            }
        }

        void Take(IReadOnlyList<Found> items, bool isBusy)
        {
            (Items, IsBusy) = (items, isBusy);
            Changed?.Invoke();
        }

        public Picture? PictureOf(Found item, int side) => item.Kind == FoundKind.App ? apps.IconOf(item.Name) : null;

        public void Run(Found item, FoundAction action)
        {
            Log.Write("поиск", $"{action}: {item.Name}");
            if (action is FoundAction.Pin or FoundAction.Unpin && apps.Items.FirstOrDefault(its => its.Info.Launch == item.Launch) is { } app) apps.Pin(app, action == FoundAction.Pin);
            if (action is FoundAction.Open or FoundAction.Elevate && item.Kind != FoundKind.Web) _history.Add(item, DateTime.Now);
        }

        public void Forget(Found? item)
        {
            if (item is null)
            {
                _history.Clear();
                _used.Clear();
            }
            else
            {
                _history.Remove(item);
                _used.Remove(item);
            }
            Ask("", _section);
        }
    }

    sealed class Keys : IWinKeys
    {
        public bool IsOn { set { } }
        public event Action<WinWish>? Pressed { add { } remove { } }
        public void Renew() { }
        public void Watch(nint start, nint search) { }
    }

    sealed class Start : IStartService
    {
        static readonly string[] s_names =
        [
            "Adobe Photoshop", "Blender", "Discord", "Docker Desktop", "Epic Games Launcher", "Figma", "Git Bash", "GitHub Desktop", "Google Chrome", "Kodi", "Minecraft Launcher", "Mozilla Firefox", "Node.js", "Obsidian", "Photoshop Beta", "Python 3.14", "Steam", "Telegram",
            "Visual Studio Code", "VLC media player", "WinRAR", "Zoom", "7-Zip", L("Камера", "Camera"), L("Медиаплеер", "Media Player"), L("Ножницы", "Snipping Tool"),
        ];
        static readonly string[] s_tools =
        [
            L("Диспетчер задач", "Task Manager"), L("Командная строка", "Command Prompt"), L("Настройки", "Settings"), L("Панель управления", "Control Panel"), L("Подключение к удалённому рабочему столу", "Remote Desktop Connection"), L("Просмотр событий", "Event Viewer"),
            L("Редактор реестра", "Registry Editor"), L("Службы", "Services"), L("Экранная клавиатура", "On-Screen Keyboard"),
        ];

        readonly StartPins _pins = new([]);
        readonly Found[] _all;

        public Start(Apps apps)
        {
            Found[] own = [.. apps.Items.Concat([]).Select(app => new Found(FoundKind.App, app.Info.Name, app.Info.Launch, app.Info.Launch.EndsWith(".exe", StringComparison.Ordinal) ? app.Info.Launch : "", CanElevate: true, Category: app.Id == "explorer" ? AppCategory.System : AppCategory.User))];
            _all = [.. own, .. s_names.Select(name => new Found(FoundKind.App, name, "app:" + name, CanElevate: name.Length % 2 == 0)), .. s_tools.Select(name => new Found(FoundKind.App, name, "app:" + name, CanElevate: name.Length % 2 == 0, Category: AppCategory.System))];
            foreach (var its in own.Concat(_all.Where((_, i) => i % 4 == 1))) _pins.Add(its);
            (Pins, Programs) = (_pins.Items.ToArray(), Folders.Sort(_all));
        }

        public IReadOnlyList<Found> Pins { get; private set; }
        public IReadOnlyList<StartGroup> Programs { get; private set; }
        public StartFolders Folders { get; } = new([]);
        public event Action? Changed;
        public void Open(int rowSide, int tileSide) { }
        public void Prepare(int rowSide, int tileSide) { }
        public void Close() { }
        public bool IsPinned(Found item) => _pins.Has(item);
        public void Pin(Found item) => Change(_pins.Add(item));
        public void Unpin(Found item) => Change(_pins.Remove(item));
        public void Move(Found item, int place) => Change(_pins.Move(item, place));

        public void Sort(Func<StartFolders, bool> change)
        {
            if (!change(Folders)) return;
            Programs = Folders.Sort(_all);
            Changed?.Invoke();
        }

        void Change(bool isChanged)
        {
            if (!isChanged) return;
            Pins = _pins.Items.ToArray();
            Changed?.Invoke();
        }

        public StartUser User { get; } = new(L("Анна", "Anna"), "anna@example.com");
        public Picture? Face { get; } = DemoServices.CreateFace();
        public bool CanLock => true;
        public bool CanSignOut => true;
        public bool CanUninstall(Found item) => !item.Launch.Contains(@"\Windows\", StringComparison.OrdinalIgnoreCase);
        public IReadOnlyList<PowerAction> Powers => [PowerAction.Lock, PowerAction.Sleep, PowerAction.ShutDown, PowerAction.Restart];
        public bool HasOthers => false;
        public void Do(PowerAction action, bool evenOthers) => Log.Write("пуск", $"{action}{(evenOthers ? ", хотя здесь не одни" : "")}");
        public void OpenUninstall() => Log.Write("пуск", $"удаление");
        public void OpenAccount() => Log.Write("пуск", $"учётная запись");
    }

    /// <summary>Второй экран: яркость у него своя.</summary>
    sealed class Screen : IBrightnessService
    {
        public float? Level { get; private set; } = 0.8f;
        public event Action? Changed;
        public event Action? Loaded { add { } remove { } }
        public void Load() { }

        public void SetLevel(float level)
        {
            Level = level;
            Changed?.Invoke();
        }
    }

    sealed class Language : IInputLanguage
    {
        public string? Name => null;
        public event Action? Changed { add { } remove { } }
        public void Refresh() { }
    }

    sealed class Actions : IDockActions
    {
        public void OpenNetworks() { }
        public void OpenStartMenu() { }
        public void NextLanguage() { }
        public void OpenTaskView() => Log.Write("панель", $"представление задач");
        public void OpenWidgets() => Log.Write("панель", $"мини-приложения");
        public void Open(QuickItem item) => Log.Write("панель", $"{item}");
        public void ShowDesktop() { }
        public void OpenTaskManager() { }
        public void OpenWindowsSettings(string page) { }
    }
}
