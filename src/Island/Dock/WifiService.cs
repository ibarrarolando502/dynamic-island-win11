using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Island.Core;
using Island.Core.Dock;
using Island.Interop;
using Island.Services;
using Island.Shell;
using Windows.Security.Authorization.AppCapabilityAccess;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.NetworkManagement.WiFi;

namespace Island.Dock;

/// <summary>
/// Сети Wi-Fi. Пока их страница закрыта, служба ничего не держит и сети не ищет. Сохранённые сети, подключение и отключение Windows доверяет любой программе,
/// а то, какие сети вокруг, — только с разрешения знать местоположение: без него о них не спрашивают вовсе, иначе своё окошко Windows показала бы сама и невпопад.
/// </summary>
sealed class WifiService : IWifiService, IDisposable
{
    const double Never = double.PositiveInfinity;
    /// <summary>Как часто искать, пока страница открыта; сколько ждать найденного, если Windows о нём не сообщит; и сколько ждать самого подключения.</summary>
    const double ScanStep = 15, ScanTime = 4, ConnectTime = 30;

    /// <param name="Seen">null, если Windows не говорит, что вокруг.</param>
    /// <param name="Current">Под каким именем она помнит сеть, к которой подключена.</param>
    /// <param name="IsRefused">Разрешение есть, а список всё равно не отдали.</param>
    sealed record Answer(SeenNetwork[]? Seen, string[] Profiles, string Current, bool IsRefused = false);

    static WifiService? s_instance; // вызов из Windows не принимает свой параметр

    readonly SynchronizationContext _ui = SynchronizationContext.Current!;
    readonly MessageLoop _loop;
    readonly MessageLoop.Alarm _scan, _look, _giveUp;
    readonly Lazy<AppCapability?> _access = new(Access);
    readonly Dictionary<string, SeenNetwork[]> _met = []; // сети, какими их слышали в последний раз: слабая из ответа может и пропасть, пока к ней набирают пароль
    Task _background = Task.CompletedTask;
    HANDLE _handle; // открывается и закрывается только в фоне, по очереди с остальным
    Guid _adapter;
    Answer _answer = new(null, [], "");
    IReadOnlyList<string> _order = [];
    (string Id, string Profile, WifiLock Lock)? _attempt;
    uint _reason; // почему не вышло: точнее всего об этом говорят по дороге, а не в конце
    bool _isWatching, _isSearching, _isRefused, _isDisposed;

    public WifiService(MessageLoop loop)
    {
        _loop = loop;
        _scan = loop.CreateAlarm(_ => Scan());
        _look = loop.CreateAlarm(_ => Look());
        _giveUp = loop.CreateAlarm(_ => Finish(uint.MaxValue));
        s_instance = this;
    }

    public IReadOnlyList<WifiNetwork> Items { get; private set; } = [];
    public bool IsReady { get; private set; }
    public bool CanLook { get; private set; }
    public WifiAttempt? Attempt { get; private set; }
    public event Action? Changed;

    /// <summary>Спрашивать, разрешено ли, можно всегда: окошка от этого не бывает.</summary>
    static AppCapability? Access()
    {
        try { return AppCapability.Create("wifiControl"); }
        catch (Exception e)
        {
            Log.Write("сети", $"о разрешении не узнать: {Log.Code(e)}");
            return null;
        }
    }

    bool IsAllowed()
    {
        try { return !_isRefused && _access.Value?.CheckAccess() == AppCapabilityAccessStatus.Allowed; }
        catch (Exception) { return false; }
    }

    // ---- Страница ----

    public void Watch(bool isOn)
    {
        if (_isWatching == isOn || _isDisposed) return;
        _isWatching = isOn;
        if (isOn)
        {
            _isRefused = false;
            CanLook = IsAllowed();
            Run(Open);
            Look();
            return;
        }
        _look.Due = Never;
        if (_attempt is not null) return; // подключение доводят до конца и с закрытой страницей, см. Finish
        Leave();
    }

    public void Search(bool isOn)
    {
        if (_isSearching == isOn || _isDisposed) return;
        _isSearching = isOn;
        if (isOn) Scan();
        else _scan.Due = Never;
    }

    void Leave()
    {
        (Items, IsReady, _order, Attempt) = ([], false, [], null);
        _met.Clear();
        Run(Close);
    }

    void Run(Action action) => _background = _background.ContinueWith(_ =>
    {
        try { action(); }
        catch (Exception e) { Log.Write("сети", $"не вышло: {Log.Code(e)}"); }
    }, TaskScheduler.Default);

    unsafe void Open()
    {
        if (!_handle.IsNull) return;
        uint version;
        HANDLE handle;
        uint result = PInvoke.WlanOpenHandle(PInvoke.WLAN_API_VERSION_2_0, null, &version, &handle);
        if (result != 0)
        {
            Log.Write("сети", $"служба Wi-Fi не отвечает: {result}");
            return;
        }
        _handle = handle;
        FindAdapter();
        PInvoke.WlanRegisterNotification(_handle, WLAN_NOTIFICATION_SOURCES.WLAN_NOTIFICATION_SOURCE_ACM, true, &OnNotified, null, null, null); // об остальном без разрешения отказали бы
    }

    /// <summary>Адаптеров бывает и два, встроенный и на USB: нужен тот, который подключён.</summary>
    unsafe void FindAdapter()
    {
        _adapter = default;
        WLAN_INTERFACE_INFO_LIST* list = null;
        if (_handle.IsNull || PInvoke.WlanEnumInterfaces(_handle, null, &list) != 0 || list is null) return;
        foreach (ref readonly var its in list->InterfaceInfo.AsSpan((int)list->dwNumberOfItems))
            if (_adapter == default || its.isState == WLAN_INTERFACE_STATE.wlan_interface_state_connected) _adapter = its.InterfaceGuid;
        PInvoke.WlanFreeMemory(list);
    }

    unsafe void Close()
    {
        if (_handle.IsNull) return;
        PInvoke.WlanCloseHandle(_handle, null);
        (_handle, _adapter) = (default, default);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static unsafe void OnNotified(L2_NOTIFICATION_DATA* note, void* context)
    {
        var (code, reason, profile) = ((WLAN_NOTIFICATION_ACM)note->NotificationCode, 0u, "");
        if (code is WLAN_NOTIFICATION_ACM.wlan_notification_acm_connection_complete or WLAN_NOTIFICATION_ACM.wlan_notification_acm_connection_attempt_fail && note->pData is not null)
        {
            var its = (WLAN_CONNECTION_NOTIFICATION_DATA*)note->pData;
            (reason, profile) = (its->wlanReasonCode, its->strProfileName.ToString());
        }
        if (s_instance is { } service) service._ui.Post(_ => service.OnNotified(code, reason, profile), null);
    }

    void OnNotified(WLAN_NOTIFICATION_ACM code, uint reason, string profile)
    {
        if (_isDisposed) return;
        switch (code)
        {
            case WLAN_NOTIFICATION_ACM.wlan_notification_acm_connection_attempt_fail when _attempt is { } its && its.Profile == profile:
                _reason = reason;
                break;
            case WLAN_NOTIFICATION_ACM.wlan_notification_acm_connection_complete when _attempt is { } its && its.Profile == profile:
                Finish(reason == 0 ? 0 : _reason != 0 ? _reason : reason);
                break;
        }
        if (code is WLAN_NOTIFICATION_ACM.wlan_notification_acm_interface_arrival or WLAN_NOTIFICATION_ACM.wlan_notification_acm_interface_removal) Run(FindAdapter);
        if (code is WLAN_NOTIFICATION_ACM.wlan_notification_acm_scan_complete or WLAN_NOTIFICATION_ACM.wlan_notification_acm_scan_fail or WLAN_NOTIFICATION_ACM.wlan_notification_acm_scan_list_refresh
            or WLAN_NOTIFICATION_ACM.wlan_notification_acm_connection_complete or WLAN_NOTIFICATION_ACM.wlan_notification_acm_disconnected or WLAN_NOTIFICATION_ACM.wlan_notification_acm_profile_change
            or WLAN_NOTIFICATION_ACM.wlan_notification_acm_interface_arrival or WLAN_NOTIFICATION_ACM.wlan_notification_acm_interface_removal) Look();
    }

    // ---- Список ----

    unsafe void Scan()
    {
        if (!_isSearching) return;
        bool isAllowed = IsAllowed();
        if (isAllowed != CanLook)
        {
            // Разрешили, пока страница открыта: об этом Windows сообщает не всем, поэтому её переспрашивают.
            CanLook = isAllowed;
            Look();
        }
        _scan.Due = Clock.Now + (isAllowed ? ScanStep : 1);
        if (!isAllowed) return;
        _look.Due = Clock.Now + ScanTime;
        Run(() =>
        {
            var adapter = _adapter;
            if (!_handle.IsNull) PInvoke.WlanScan(_handle, &adapter, null, null, null);
        });
    }

    void Look()
    {
        if (!_isWatching) return;
        bool canLook = CanLook;
        Run(() =>
        {
            var answer = Read(canLook);
            _ui.Post(_ => Take(answer), null);
        });
    }

    void Take(Answer answer)
    {
        if (_isDisposed || !_isWatching) return;
        if (answer.IsRefused) (_isRefused, CanLook) = (true, false);
        _answer = answer;
        foreach (var its in answer.Seen?.GroupBy(WifiList.IdOf) ?? []) _met[its.Key] = [.. its];
        var items = WifiList.Arrange(answer.Seen, answer.Profiles, answer.Current, _order);
        _order = [.. items.Select(its => its.Id)];
        bool isMended = Attempt is { Trouble: not null } attempt && items.Any(its => its.Id == attempt.Id && its.IsConnected); // не вышло, а потом подключилось само
        if (IsReady && !isMended && !answer.IsRefused && items.SequenceEqual(Items)) return;
        (Items, IsReady) = (items, true);
        if (isMended) Attempt = null;
        Changed?.Invoke();
    }

    unsafe Answer Read(bool canLook)
    {
        if (_handle.IsNull || _adapter == default) return new(null, [], "");
        var adapter = _adapter;
        List<string> profiles = [];
        WLAN_PROFILE_INFO_LIST* known = null;
        if (PInvoke.WlanGetProfileList(_handle, &adapter, null, &known) == 0 && known is not null)
        {
            foreach (ref readonly var its in known->ProfileInfo.AsSpan((int)known->dwNumberOfItems)) profiles.Add(its.strProfileName.ToString());
            PInvoke.WlanFreeMemory(known);
        }
        List<SeenNetwork>? seen = null;
        bool isRefused = false;
        if (canLook)
        {
            WLAN_AVAILABLE_NETWORK_LIST* list = null;
            uint result = PInvoke.WlanGetAvailableNetworkList(_handle, &adapter, 0, null, &list);
            if (result == 0 && list is not null)
            {
                seen = [];
                foreach (ref readonly var its in list->Network.AsSpan((int)list->dwNumberOfItems))
                    if (its.dot11BssType == DOT11_BSS_TYPE.dot11_BSS_type_infrastructure)
                        seen.Add(new(System.Convert.ToHexString(its.dot11Ssid.ucSSID.AsReadOnlySpan()[..(int)Math.Min(32, its.dot11Ssid.uSSIDLength)]), (int)its.wlanSignalQuality, (int)its.dot11DefaultAuthAlgorithm, (int)its.dot11DefaultCipherAlgorithm, its.strProfileName.ToString(), (its.dwFlags & PInvoke.WLAN_AVAILABLE_NETWORK_CONNECTED) != 0));
                PInvoke.WlanFreeMemory(list);
            }
            else if (result != 0)
            {
                isRefused = result == (uint)WIN32_ERROR.ERROR_ACCESS_DENIED;
                Log.Write("сети", $"список не отдали: {result}");
            }
        }
        return new(seen?.ToArray(), [.. profiles], NetworkService.WifiName(), isRefused);
    }

    // ---- Подключение ----

    public void Connect(WifiNetwork network, string? password)
    {
        if (_attempt is not null) return;
        var seen = _met.GetValueOrDefault(network.Id) ?? [];
        string known = seen.FirstOrDefault(its => its.Profile.Length > 0).Profile ?? (network.IsKnown ? network.Name : "");
        string name = known.Length > 0 ? known : WifiList.FreeName(network.Name, _answer.Profiles);
        string? profile = seen.Length > 0 && (known.Length == 0 || password is not null) ? WifiList.ProfileOf(seen.MaxBy(its => its.Quality), password, name) : null;
        if (known.Length == 0 && profile is null)
        {
            Tell(new(network.Id, WifiTrouble.Other));
            return;
        }
        (_attempt, _reason) = ((network.Id, name, network.Lock), 0);
        _giveUp.Due = Clock.Now + ConnectTime;
        Tell(new(network.Id, null));
        Run(() =>
        {
            uint result = Start(name, profile, isKnown: known.Length > 0);
            if (result != 0) _ui.Post(_ => Finish(result), null);
        });
    }

    /// <summary>
    /// Новую сеть запоминают и подключаются к ней по имени. А если запомненная не пустила со своим паролем, с новым к ней сначала подключаются как к незнакомой: прежний пропадёт, только когда новый подойдёт.
    /// </summary>
    /// <param name="profile">null, если хватит того, что Windows помнит.</param>
    unsafe uint Start(string name, string? profile, bool isKnown)
    {
        if (_handle.IsNull) return uint.MaxValue;
        var adapter = _adapter;
        uint reason, result;
        bool isTemporary = profile is not null && isKnown;
        fixed (char* text = profile, title = name)
        {
            if (profile is not null && !isKnown)
            {
                result = PInvoke.WlanSetProfile(_handle, &adapter, 0, text, null, false, null, &reason);
                if (result == (uint)WIN32_ERROR.ERROR_ACCESS_DENIED) result = PInvoke.WlanSetProfile(_handle, &adapter, PInvoke.WLAN_PROFILE_USER, text, null, false, null, &reason);
                if (result != 0)
                {
                    Log.Write("сети", $"запомнить не вышло: {result}, причина {reason:x}");
                    return reason != 0 ? reason : result;
                }
                _created = name;
            }
            var how = new WLAN_CONNECTION_PARAMETERS
            {
                wlanConnectionMode = isTemporary ? WLAN_CONNECTION_MODE.wlan_connection_mode_temporary_profile : WLAN_CONNECTION_MODE.wlan_connection_mode_profile,
                strProfile = isTemporary ? text : title,
                dot11BssType = DOT11_BSS_TYPE.dot11_BSS_type_infrastructure,
            };
            result = PInvoke.WlanConnect(_handle, &adapter, &how, null);
        }
        _fresh = isTemporary ? profile : null;
        return result;
    }

    // Только в фоне: с чем подключаются к знакомой сети на пробу и какую запомнили только что. При неудаче забывают её, и никакую другую.
    string? _fresh, _created;

    /// <param name="reason">0 — подключились.</param>
    unsafe void Finish(uint reason)
    {
        if (_attempt is not { } its) return;
        (_attempt, _giveUp.Due) = (null, Never);
        Log.Write("сети", $"подключение: {(reason == 0 ? "есть" : $"не вышло, причина {reason:x}")}");
        Run(() =>
        {
            var adapter = _adapter;
            uint why;
            fixed (char* name = _created, fresh = _fresh)
            {
                if (reason == 0 && _fresh is not null)
                {
                    // Записи у Windows двух видов, общие и свои у каждого, и заменить одну другой она не даёт.
                    uint result = PInvoke.WlanSetProfile(_handle, &adapter, 0, fresh, null, true, null, &why);
                    if (result != 0) result = PInvoke.WlanSetProfile(_handle, &adapter, PInvoke.WLAN_PROFILE_USER, fresh, null, true, null, &why);
                    if (result != 0) Log.Write("сети", $"новый пароль не записан: {result}");
                }
                else if (reason != 0 && _created is not null) PInvoke.WlanDeleteProfile(_handle, &adapter, name, null);
            }
            (_fresh, _created) = (null, null);
        });
        if (_isWatching) Tell(reason == 0 ? null : new(its.Id, WhyOf(reason) is WifiTrouble.Password && its.Lock == WifiLock.Open ? WifiTrouble.Silence : WhyOf(reason)));
        else Leave();
        Look();
    }

    void Tell(WifiAttempt? attempt)
    {
        Attempt = attempt;
        Changed?.Invoke();
    }

    public void Forgive()
    {
        if (Attempt is { Trouble: not null }) Tell(null);
    }

    /// <summary>
    /// Прямо «пароль не тот» Windows говорит редко. Чаще сеть просто перестаёт отвечать посреди знакомства или отказывает без причины, и дело почти всегда тоже в пароле.
    /// </summary>
    static WifiTrouble WhyOf(uint reason) => reason switch
    {
        0x2800D or 0x48014 or 0x48012 or 0x40003 or 0x40004 or 0x40016 or 0x40017 or 0x4001D => WifiTrouble.Password,
        0x48004 or 0x48005 or 0x38002 or 0x38006 or 0x38007 => WifiTrouble.Password,
        0x28002 or 0x2800B or 0x38014 or uint.MaxValue => WifiTrouble.Silence,
        _ => WifiTrouble.Other,
    };

    public unsafe void Disconnect() => Run(() =>
    {
        var adapter = _adapter;
        if (!_handle.IsNull) Log.Write("сети", $"отключиться: {PInvoke.WlanDisconnect(_handle, &adapter, null)}");
    });

    public unsafe void Forget(WifiNetwork network)
    {
        // Имя сети и имя, под которым её помнят, — не одно и то же: под своим именем может быть записана чужая.
        string? name = _met.TryGetValue(network.Id, out var seen) ? seen.FirstOrDefault(its => its.Profile.Length > 0).Profile : network.Name;
        if (name is null) return;
        Run(() =>
        {
            var adapter = _adapter;
            if (_handle.IsNull) return;
            fixed (char* profile = name) Log.Write("сети", $"забыть: {PInvoke.WlanDeleteProfile(_handle, &adapter, profile, null)}");
        });
        Look();
    }

    /// <summary>Спрашивает сама Windows, своим окошком. Если в нём отказали или местоположение выключено для всего компьютера, остаётся её страница «Расположение».</summary>
    public async void AskToLook()
    {
        AppCapabilityAccessStatus answer;
        try { answer = _access.Value is not { } access ? AppCapabilityAccessStatus.NotDeclaredByApp : await access.RequestAccessAsync(); }
        catch (Exception e)
        {
            Log.Write("сети", $"разрешение не спросить: {Log.Code(e)}");
            answer = AppCapabilityAccessStatus.NotDeclaredByApp;
        }
        Log.Write("сети", $"разрешение: {answer}");
        if (answer != AppCapabilityAccessStatus.Allowed) Explorer.Run("ms-settings:privacy-location", null, null);
        _isRefused = false;
        if (!_isDisposed) Scan();
    }

    public void Dispose()
    {
        _isDisposed = true;
        s_instance = null;
        _loop.Remove(_scan, _look, _giveUp);
        Run(Close);
    }
}
