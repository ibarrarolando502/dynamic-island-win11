using Island.Core;
using Island.Core.Dock;
using Island.Interop;
using Island.Shell;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace Island.Dock;

/// <summary>
/// Устройства Bluetooth. Одно и то же устройство Windows называет и дважды: наушники бывают сразу и обычными, и LE. Поэтому строки собираются по «предмету» (container), а не по записям.
/// Спрашивать о своих в эфир выходить не заставляет, а поиск новых заставляет: он идёт, только пока открыта его страница.
/// </summary>
sealed class BluetoothService : IBluetoothService, IDisposable
{
    const double Never = double.PositiveInfinity;
    /// <summary>Столько секунд ждут, пока устройство подключится: дальше оно, похоже, выключено. И чаще, чем раз в столько, поиск не начинают заново: у иного адаптера он кончается сразу же.</summary>
    const double Patience = 12, SearchStep = 5;

    const string IsConnected = "System.Devices.Aep.IsConnected", Container = "System.Devices.Aep.ContainerId", Address = "System.Devices.Aep.DeviceAddress", Category = "System.Devices.Aep.Category", Protocol = "System.Devices.Aep.ProtocolId",
        Major = "System.Devices.Aep.Bluetooth.Cod.Major", Minor = "System.Devices.Aep.Bluetooth.Cod.Minor", HasAudio = "System.Devices.Aep.Bluetooth.Cod.Services.Audio", Appearance = "System.Devices.Aep.Bluetooth.Le.Appearance", CanPair = "System.Devices.Aep.CanPair";
    const string Classic = "{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}", Light = "{bb7bb05e-5972-42b5-94fc-76eaa7084d49}";
    const string Paired = $"(System.Devices.Aep.ProtocolId:=\"{Classic}\" OR System.Devices.Aep.ProtocolId:=\"{Light}\") AND System.Devices.Aep.IsPaired:=System.StructuredQueryType.Boolean#True";
    /// <summary>Заряд в процентах. Лежит он не у самого устройства, а у одной из его частей.</summary>
    const string Battery = "{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2";
    static readonly string[] s_asked = [IsConnected, Container, Address, Category, Protocol, Major, Minor, HasAudio, Appearance, CanPair];

    readonly SynchronizationContext _ui = SynchronizationContext.Current!;
    readonly MessageLoop _loop;
    readonly MessageLoop.Alarm _giveUp, _again;
    // Записи Windows по их номерам; разбирает их только поток интерфейса.
    readonly Dictionary<string, DeviceInformation> _own = [], _near = [];
    readonly Dictionary<string, int?> _batteries = [];
    readonly Dictionary<string, bool> _wanted = []; // кого просили подключить, а кого отключить
    readonly List<DeviceWatcher> _searches = [];
    readonly List<(string Query, HashSet<string> Seen)> _ended = []; // поиски, которые кончились и ждут повторения
    DeviceWatcher? _watcher;
    IReadOnlyList<string> _order = [], _foundOrder = [];
    TaskCompletionSource<string?>? _answer;
    bool _isLoading, _isSearching, _isDisposed; // _isSearching — страница поиска открыта; сам поиск на время знакомства замирает

    public BluetoothService(MessageLoop loop)
    {
        _loop = loop;
        _giveUp = loop.CreateAlarm(_ =>
        {
            _wanted.Clear();
            Publish();
        });
        _again = loop.CreateAlarm(_ =>
        {
            foreach (var (query, seen) in _ended) Search(query, seen);
            _ended.Clear();
        });
    }

    public IReadOnlyList<Gadget> Items { get; private set; } = [];
    public bool IsReady { get; private set; }
    public IReadOnlyList<Gadget> Found { get; private set; } = [];
    public Pairing? Pairing { get; private set; }
    public event Action? Changed;

    // ---- Свои ----

    public async void Load()
    {
        if (_isLoading || _watcher is not null || _isDisposed) return;
        _isLoading = true;
        var found = await Task.Run(static async () =>
        {
            try { return (IReadOnlyList<DeviceInformation>)await DeviceInformation.FindAllAsync(Paired, s_asked, DeviceInformationKind.AssociationEndpoint); }
            catch (Exception e)
            {
                Log.Write("Bluetooth", $"об устройствах Windows не говорит: {Log.Code(e)}");
                return null;
            }
        });
        _isLoading = false;
        if (_isDisposed || found is null || _watcher is not null) return;
        _own.Clear();
        foreach (var its in found) _own[its.Id] = its;
        IsReady = true;
        Publish();
    }

    public void Watch(bool isOn)
    {
        if (isOn == _watcher is not null || _isDisposed) return;
        if (!isOn)
        {
            Stop(ref _watcher);
            _order = [];
            return;
        }
        _batteries.Clear();
        _watcher = Start(Paired, _own, isOwn: true);
        foreach (var its in Items) AskBattery(its.Id);
    }

    /// <param name="its">Куда складывать записи.</param>
    /// <param name="before">Кого нашёл прошлый поиск: если теперь их не слышно, они ушли.</param>
    DeviceWatcher? Start(string query, Dictionary<string, DeviceInformation> its, bool isOwn, HashSet<string>? before = null)
    {
        try
        {
            var watcher = DeviceInformation.CreateWatcher(query, s_asked, DeviceInformationKind.AssociationEndpoint);
            HashSet<string> seen = [];
            double startedAt = Clock.Now;
            // Ответы приходят из чужих потоков и уже после остановки: тогда они ни к чему.
            watcher.Added += (sender, info) => _ui.Post(_ =>
            {
                if (!IsAlive(sender)) return;
                seen.Add(info.Id);
                its[info.Id] = info;
                if (isOwn) AskBattery(IdOf(info));
                Publish();
            }, null);
            watcher.Updated += (sender, change) => _ui.Post(_ =>
            {
                if (!IsAlive(sender) || !its.TryGetValue(change.Id, out var info)) return;
                bool was = Is(info, IsConnected);
                info.Update(change);
                if (isOwn && !was && Is(info, IsConnected)) AskBattery(IdOf(info));
                Publish();
            }, null);
            watcher.Removed += (sender, change) => _ui.Post(_ =>
            {
                if (!IsAlive(sender) || !its.Remove(change.Id)) return;
                Publish();
            }, null);
            watcher.EnumerationCompleted += (sender, _) => _ui.Post(_ =>
            {
                if (!IsAlive(sender)) return;
                foreach (string gone in (isOwn ? (IEnumerable<string>)its.Keys : before ?? []).Where(id => !seen.Contains(id)).ToArray()) its.Remove(gone); // удалили, пока страница была закрыта
                IsReady |= isOwn;
                Publish(isForced: isOwn);
                if (isOwn) return;
                // Ищет Windows с полминуты, а потом почти замолкает. Человек же мог только сейчас найти на наушниках нужную кнопку.
                _searches.Remove(sender);
                Stop(ref sender!);
                _ended.Add((query, seen));
                _again.Due = Math.Max(Clock.Now, startedAt + SearchStep);
            }, null);
            watcher.Start();
            return watcher;
        }
        catch (Exception e)
        {
            Log.Write("Bluetooth", $"следить не вышло: {Log.Code(e)}");
            return null;
        }
    }

    bool IsAlive(DeviceWatcher watcher) => !_isDisposed && (watcher == _watcher || _searches.Contains(watcher));

    static void Stop(ref DeviceWatcher? watcher)
    {
        try { if (watcher?.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) watcher.Stop(); }
        catch (Exception) { } // адаптер могли и вынуть
        watcher = null;
    }

    static T? Get<T>(DeviceInformation info, string key) => info.Properties.TryGetValue(key, out object? value) && value is T its ? its : default;
    static bool Is(DeviceInformation info, string key) => Get<bool>(info, key);
    static int? Number(DeviceInformation info, string key) => info.Properties.TryGetValue(key, out object? value) && value is IConvertible and not string ? System.Convert.ToInt32(value) : null;
    static bool IsClassic(DeviceInformation info) => Get<Guid>(info, Protocol) == new Guid(Classic) || Get<string>(info, Protocol)?.Equals(Classic, StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Чей это предмет; если Windows не говорит, то по адресу.</summary>
    static string IdOf(DeviceInformation info) => Get<Guid>(info, Container) is var its && its != default ? $"{its:B}" : Get<string>(info, Address) is { Length: > 0 } address ? address : info.Id;

    Gadget Describe(IGrouping<string, DeviceInformation> all)
    {
        var main = all.OrderByDescending(IsClassic).First();
        var kind = all.Select(its => Gadgets.KindOf(Get<string[]>(its, Category) ?? [], Number(its, Major), Number(its, Minor), Number(its, Appearance))).FirstOrDefault(its => its != GadgetKind.Other);
        bool isConnected = all.Any(its => Is(its, IsConnected));
        if (_wanted.TryGetValue(all.Key, out bool wanted) && wanted == isConnected) _wanted.Remove(all.Key);
        bool hasSound = kind is GadgetKind.Headphones or GadgetKind.Speaker || kind == GadgetKind.Other && all.Any(its => Is(its, HasAudio));
        bool canCut = kind is not (GadgetKind.Mouse or GadgetKind.Keyboard) && (hasSound || all.Any(its => IsClassic(its) && Get<string>(its, Address) is { Length: > 0 })); // с LE связь отсюда не оборвать
        return new(all.Key, all.Select(its => its.Name).FirstOrDefault(name => name.Length > 0) ?? "", kind, isConnected, isConnected ? _batteries.GetValueOrDefault(all.Key) : null, hasSound, canCut, _wanted.ContainsKey(all.Key));
    }

    void Publish() => Publish(isForced: false);

    void Publish(bool isForced)
    {
        if (_isDisposed) return;
        var items = Gadgets.Arrange(_own.Values.GroupBy(IdOf).Select(Describe).Where(its => its.Name.Length > 0), _order);
        var found = Gadgets.Arrange(_near.Values.Where(its => Is(its, CanPair)).GroupBy(IdOf).Where(its => !items.Any(own => own.Id == its.Key)).Select(Describe).Where(its => its.Name.Length > 0), _foundOrder);
        if (_watcher is not null) _order = [.. items.Select(its => its.Id)];
        _foundOrder = [.. found.Select(its => its.Id)];
        if (!isForced && items.SequenceEqual(Items) && found.SequenceEqual(Found)) return;
        (Items, Found) = (items, found);
        Changed?.Invoke();
    }

    async void AskBattery(string id)
    {
        if (!Guid.TryParse(id, out var container)) return;
        int? battery = await Task.Run(async () =>
        {
            try
            {
                foreach (var part in await DeviceInformation.FindAllAsync($"System.Devices.ContainerId:=\"{container:B}\"", [Battery], DeviceInformationKind.Device))
                    if (Number(part, Battery) is { } its) return its;
            }
            catch (Exception e) { Log.Write("Bluetooth", $"заряд не узнать: {Log.Code(e)}"); }
            return (int?)null;
        });
        if (_isDisposed || _batteries.GetValueOrDefault(id) == battery) return;
        _batteries[id] = battery;
        Publish();
    }

    // ---- Подключить, отключить, забыть ----

    public void Connect(Gadget gadget) => Ask(gadget, isConnected: true);
    public void Disconnect(Gadget gadget) => Ask(gadget, isConnected: false);

    async void Ask(Gadget gadget, bool isConnected)
    {
        if (!_wanted.TryAdd(gadget.Id, isConnected)) return;
        _giveUp.Due = Clock.Now + Patience;
        Publish();
        string address = _own.Values.Where(its => IdOf(its) == gadget.Id && IsClassic(its)).Select(its => Get<string>(its, Address)).FirstOrDefault() ?? "";
        bool isAsked = await Task.Run(() =>
        {
            try { return gadget.CanConnect && Guid.TryParse(gadget.Id, out var container) && BluetoothLink.Ask(container, isConnected) || !isConnected && BluetoothLink.Cut(address); }
            catch (Exception e)
            {
                Log.Write("Bluetooth", $"не вышло: {Log.Code(e)}");
                return false;
            }
        });
        Log.Write("Bluetooth", $"{(isConnected ? "подключить" : "отключить")} {gadget.Kind}: {(isAsked ? "попросили" : "просить некого")}");
        if (isAsked || _isDisposed) return;
        _wanted.Remove(gadget.Id);
        Publish();
    }

    public async void Forget(Gadget gadget)
    {
        foreach (var its in _own.Values.Where(its => IdOf(its) == gadget.Id).ToArray())
        {
            string answer = await Task.Run(async () =>
            {
                try { return $"{(await its.Pairing.UnpairAsync()).Status}"; }
                catch (Exception e) { return Log.Code(e); }
            });
            Log.Write("Bluetooth", $"забыть {gadget.Kind}: {answer}");
        }
    }

    // ---- Новые ----

    public void Search(bool isOn)
    {
        if (_isDisposed || isOn == _isSearching) return;
        _isSearching = isOn;
        _near.Clear();
        _foundOrder = [];
        if (isOn) StartSearch();
        else
        {
            StopSearch();
            Answer(null);
            Pairing = null;
        }
        Publish();
    }

    /// <summary>Найденные раньше остаются в списке, пока новый поиск не закончится без них.</summary>
    void StartSearch()
    {
        Search(BluetoothDevice.GetDeviceSelectorFromPairingState(false), [.. _near.Values.Where(IsClassic).Select(its => its.Id)]);
        Search(BluetoothLEDevice.GetDeviceSelectorFromPairingState(false), [.. _near.Values.Where(its => !IsClassic(its)).Select(its => its.Id)]);
    }

    void Search(string query, HashSet<string> before)
    {
        if (Start(query, _near, isOwn: false, before) is { } watcher) _searches.Add(watcher);
    }

    void StopSearch()
    {
        foreach (var search in _searches)
        {
            var watcher = search;
            Stop(ref watcher!);
        }
        _searches.Clear();
        _ended.Clear();
        _again.Due = Never;
    }

    bool IsPairing => Pairing is { Stage: not (PairStage.Failed or PairStage.Done) };

    public async void Pair(Gadget gadget)
    {
        if (IsPairing || _near.Values.Where(its => IdOf(its) == gadget.Id).OrderByDescending(IsClassic).FirstOrDefault() is not { } device) return;
        StopSearch(); // пока адаптер ищет, знакомится он плохо; найденное остаётся в списке
        Tell(new(gadget.Id, PairStage.Waiting));
        var status = await Task.Run(() => PairAsync(device, gadget.Id));
        Log.Write("Bluetooth", $"познакомиться с {gadget.Kind}: {status}");
        if (_isDisposed || !_isSearching) return;
        bool isDone = status is DevicePairingResultStatus.Paired or DevicePairingResultStatus.AlreadyPaired, isAsked = Pairing?.Id == gadget.Id; // от знакомства могли и отказаться
        if (isDone) foreach (string its in _near.Where(its => IdOf(its.Value) == gadget.Id).Select(its => its.Key).ToArray()) _near.Remove(its);
        if (isDone || isAsked) Pairing = new(gadget.Id, isDone ? PairStage.Done : PairStage.Failed);
        if (!isDone && !IsPairing) // пока отказывались от одного, могли начать знакомиться с другим
        {
            StopSearch();
            StartSearch();
        }
        Publish(isForced: true);
    }

    async Task<DevicePairingResultStatus> PairAsync(DeviceInformation device, string id)
    {
        try
        {
            var pairing = device.Pairing.Custom;
            pairing.PairingRequested += OnRequested;
            var result = await pairing.PairAsync(DevicePairingKinds.ConfirmOnly | DevicePairingKinds.DisplayPin | DevicePairingKinds.ProvidePin | DevicePairingKinds.ConfirmPinMatch, DevicePairingProtectionLevel.Default);
            pairing.PairingRequested -= OnRequested;
            return result.Status;
        }
        catch (Exception e)
        {
            Log.Write("Bluetooth", $"знакомство прервалось: {Log.Code(e)}");
            return DevicePairingResultStatus.Failed;
        }

        async void OnRequested(DeviceInformationCustomPairing sender, DevicePairingRequestedEventArgs ask)
        {
            var delay = ask.GetDeferral();
            try
            {
                switch (ask.PairingKind)
                {
                    case DevicePairingKinds.ConfirmOnly: // с этим устройством человек и щёлкнул знакомиться
                        ask.Accept();
                        break;
                    case DevicePairingKinds.DisplayPin:
                        _ui.Post(_ => Tell(new(id, PairStage.Show, ask.Pin)), null);
                        ask.Accept();
                        break;
                    case DevicePairingKinds.ConfirmPinMatch when await AskAsync(new(id, PairStage.Compare, ask.Pin)) is not null:
                        ask.Accept();
                        break;
                    case DevicePairingKinds.ProvidePin when await AskAsync(new(id, PairStage.Enter)) is { Length: > 0 } code:
                        ask.Accept(code);
                        break;
                }
            }
            catch (Exception e) { Log.Write("Bluetooth", $"ответ не принят: {Log.Code(e)}"); }
            finally { delay.Complete(); }
        }
    }

    Task<string?> AskAsync(Pairing question)
    {
        var answer = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _ui.Post(_ =>
        {
            if (_isDisposed || Pairing?.Id != question.Id)
            {
                answer.TrySetResult(null); // страницу уже закрыли
                return;
            }
            _answer = answer;
            Tell(question);
        }, null);
        return answer.Task;
    }

    public void Answer(string? code)
    {
        if (_answer is not { } answer) return;
        _answer = null;
        answer.TrySetResult(code);
        if (Pairing is { } its) Tell(code is null ? null : its with { Stage = PairStage.Waiting, Code = "" });
    }

    void Tell(Pairing? pairing)
    {
        if (_isDisposed) return;
        Pairing = pairing;
        Changed?.Invoke();
    }

    public void Dispose()
    {
        _isDisposed = true;
        _answer?.TrySetResult(null);
        Stop(ref _watcher);
        StopSearch();
        _loop.Remove(_giveUp, _again);
    }
}
