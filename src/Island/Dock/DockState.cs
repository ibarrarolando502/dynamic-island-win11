using Island.Core.Dock;
using Island.Interop;
using Island.Services;
using Island.Shell;
using Microsoft.Win32;
using Windows.Networking.Connectivity;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Island.Dock;

/// <summary>Чем компьютер подключён к сети. Имя своей сети Windows говорит всем: это имя её профиля. Разрешение нужно только на то, чтобы узнать чужие вокруг, см. <see cref="WifiService"/>.</summary>
sealed class NetworkService : INetworkService, IDisposable
{
    readonly SynchronizationContext _ui = SynchronizationContext.Current!;
    bool _isDisposed, _isListening;

    public NetworkService()
    {
        State = new(NetworkKind.Cable); // пока ответа нет, пугать отключённой сетью незачем
        Refresh();
    }

    public NetworkState State { get; private set; }
    public event Action? Changed;

    void OnChanged(object sender) => _ui.Post(_ => Refresh(), null);

    public async void Refresh()
    {
        if (_isDisposed) return;
        if (!_isListening) Listen();
        if (await Task.Run(Read) is not { } state || _isDisposed || state == State) return;
        State = state;
        Changed?.Invoke();
    }

    /// <summary>Сразу после входа в Windows служба сети бывает ещё не готова, а у кого-то и выключена. Из-за неё остров падать не должен: попросит в следующий раз.</summary>
    void Listen()
    {
        try
        {
            NetworkInformation.NetworkStatusChanged += OnChanged;
            _isListening = true;
        }
        catch (Exception e) { Log.Write("панель", $"сеть не отвечает: {Log.Code(e)}"); }
    }

    /// <returns>null, если служба не ответила.</returns>
    static NetworkState? Read()
    {
        try
        {
            var wireless = NetworkInformation.GetConnectionProfiles().Where(its => IsWireless(its) && its.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None).ToArray();
            var wifi = Array.Find(wireless, its => its.IsWlanConnectionProfile);
            var (hasWifi, name) = (wifi is not null, wifi?.ProfileName ?? "");
            if (NetworkInformation.GetInternetConnectionProfile() is not { } profile) return new NetworkState(NetworkKind.None, HasWifi: hasWifi, Wifi: name);
            // Через VPN видно только его самого, а настоящая сеть под ним может быть и беспроводной.
            const uint cable = 6;
            if (!IsWireless(profile) && profile.NetworkAdapter?.IanaInterfaceType != cable) profile = wireless.FirstOrDefault() ?? profile;
            return new NetworkState(profile.IsWlanConnectionProfile ? NetworkKind.Wireless : profile.IsWwanConnectionProfile ? NetworkKind.Mobile : NetworkKind.Cable, profile.GetSignalBars() ?? 4, hasWifi, name);
        }
        catch (Exception) { return null; }
    }

    /// <summary>Под каким именем Windows помнит сеть Wi-Fi, к которой подключена; пусто, если ни к какой.</summary>
    public static string WifiName()
    {
        try { return NetworkInformation.GetConnectionProfiles().FirstOrDefault(its => its.IsWlanConnectionProfile && its.GetNetworkConnectivityLevel() != NetworkConnectivityLevel.None)?.ProfileName ?? ""; }
        catch (Exception) { return ""; }
    }

    static bool IsWireless(ConnectionProfile profile) => profile.IsWlanConnectionProfile || profile.IsWwanConnectionProfile;

    public void Dispose()
    {
        _isDisposed = true;
        if (!_isListening) return;
        try { NetworkInformation.NetworkStatusChanged -= OnChanged; }
        catch (Exception) { } // службу остановили раньше: отписываться уже не от кого
    }
}

/// <summary>Раскладка того окна, в котором печатают.</summary>
sealed unsafe class InputLanguage : IInputLanguage, IDisposable
{
    /// <summary>
    /// О смене раскладки Windows 11 никому не сообщает, поэтому её сверяют: раз в столько секунд, а когда за компьютером никого, реже. Окно, которое только что стало активным, первое мгновение называет прежнюю,
    /// и впервые его спрашивают на следующем шаге: иначе на панели мигала бы чужая раскладка.
    /// </summary>
    const double Step = 0.3, SlowStep = 1.5, Away = 5;

    readonly MessageLoop _loop;
    readonly MessageLoop.Alarm _look;
    readonly ShellMessages _shell;
    HWND _window;
    bool _isTypedIn;
    nint _layout;
    int _count;

    public InputLanguage(MessageLoop loop, ShellMessages shell)
    {
        (_loop, _shell) = (loop, shell);
        _look = loop.CreateAlarm(Look);
        _shell.Received += OnMessage;
        Read();
        Refresh();
    }

    public string? Name { get; private set; }
    public event Action? Changed;

    void OnMessage(uint what, nint window) => Refresh();
    public void Refresh() => _look.Due = Math.Min(_look.Due, Core.Clock.Now + Step);

    void Look(double now)
    {
        _look.Due = now + (Keyboard.IdleTime < Away ? Step : SlowStep);
        var window = PInvoke.GetForegroundWindow();
        if (window != _window)
        {
            (_window, _isTypedIn) = (window, IsTypedIn(window));
            return;
        }
        if ((_isTypedIn || DockWindow.IsTyping) && Read()) Changed?.Invoke(); // пароль к сети печатают в самой панели, и раскладка важна её
    }

    /// <summary>В быстрых настройках, в центре уведомлений и на самой панели не печатают, и раскладка у них своя: судить по ней не о чем.</summary>
    static bool IsTypedIn(HWND window) => !window.IsNull && !DockWindow.IsOwn(window) && Path.GetFileName(WindowOwner.PathOf(window))?.ToLowerInvariant() is not ("shellhost.exe" or "shellexperiencehost.exe");

    /// <returns>true, если надпись сменилась.</returns>
    bool Read()
    {
        var window = Typing();
        // Окно классической консоли Windows приписывает самой программе, а у той раскладки или нет вовсе, или она та, с которой программу запустили. Настоящего хозяина выдаёт окно ввода: у обычных окон он тот же.
        nint layout = window.IsNull ? 0 : LayoutOf(PInvoke.ImmGetDefaultIMEWnd(window)); // без окна назвали бы своё
        if (layout == 0) layout = LayoutOf(window);
        int count = PInvoke.GetKeyboardLayoutList(0, null);
        if (layout == 0 || (layout, count) == (_layout, _count)) return false;
        (_layout, _count) = (layout, count);
        string? before = Name;
        Name = count < 2 ? null : NameOf(layout);
        return Name != before;
    }

    /// <returns>0, если Windows её не говорит.</returns>
    static nint LayoutOf(HWND window) => PInvoke.GetWindowThreadProcessId(window, null) is not 0 and var thread ? (nint)PInvoke.GetKeyboardLayout(thread).Value : 0;

    static string? NameOf(nint layout)
    {
        const int length = 80;
        char* locale = stackalloc char[length], name = stackalloc char[length];
        if (PInvoke.LCIDToLocaleName((uint)layout & 0xFFFF, locale, length, 0) == 0 || PInvoke.GetLocaleInfoEx(locale, PInvoke.LOCALE_SNATIVELANGUAGENAME, name, length) < 3) return null;
        return new string(name, 0, 2).ToUpperInvariant(); // «русский» — РУ, «English» — EN
    }

    /// <summary>Окно, в котором печатают. У приложений из магазина это не само активное окно: оно лишь рамка и живёт в чужом процессе со своей раскладкой.</summary>
    static HWND Typing()
    {
        var window = PInvoke.GetForegroundWindow();
        var info = new GUITHREADINFO { cbSize = (uint)sizeof(GUITHREADINFO) };
        if (PInvoke.GetGUIThreadInfo(PInvoke.GetWindowThreadProcessId(window, null), ref info) && !info.hwndFocus.IsNull) return info.hwndFocus;
        var inner = PInvoke.FindWindowEx(window, default, "Windows.UI.Core.CoreWindow", null);
        return inner.IsNull ? window : inner;
    }

    public void Dispose()
    {
        _loop.Remove(_look);
        _shell.Received -= OnMessage;
    }
}

/// <summary>Окошки и меню самой Windows: панель нажимает за человека те же клавиши, и открывается в точности то же самое.</summary>
/// <param name="shell">Чьё окно сделать активным, чтобы нажатие дошло и при программе с правами администратора.</param>
sealed class DockActions(ShellMessages shell) : IDockActions
{
    public void OpenStartMenu() => Press(VIRTUAL_KEY.VK_LWIN, VIRTUAL_KEY.VK_X);
    public void OpenTaskView() => Press(VIRTUAL_KEY.VK_LWIN, VIRTUAL_KEY.VK_TAB);
    public void OpenWidgets() => Press(VIRTUAL_KEY.VK_LWIN, VIRTUAL_KEY.VK_W);

    public void Open(QuickItem item)
    {
        switch (item)
        {
            case QuickItem.Cast: Press(VIRTUAL_KEY.VK_LWIN, VIRTUAL_KEY.VK_K); break;
            case QuickItem.Project: Press(VIRTUAL_KEY.VK_LWIN, VIRTUAL_KEY.VK_P); break;
            case QuickItem.Captions: Press(VIRTUAL_KEY.VK_LWIN, VIRTUAL_KEY.VK_CONTROL, VIRTUAL_KEY.VK_L); break;
            case QuickItem.Screenshot: Press(VIRTUAL_KEY.VK_LWIN, VIRTUAL_KEY.VK_SHIFT, VIRTUAL_KEY.VK_S); break;
        }
    }

    /// <summary>Нажатие не дошло бы до программы с правами администратора: тогда вперёд сначала выходит своё невидимое окно.</summary>
    void Press(params ReadOnlySpan<VIRTUAL_KEY> keys)
    {
        if (Keyboard.Press(keys)) return;
        PInvoke.SetForegroundWindow((HWND)shell.Hwnd);
        Keyboard.Press(keys);
    }

    public void OpenNetworks() => Explorer.Run("ms-availablenetworks:", null, null);

    /// <summary>Программе с правами администратора нажатие не дошло бы. Но раскладка у всех окон общая: её меняет своё невидимое окно, а клавиатура возвращается, едва это случится.</summary>
    public async void NextLanguage()
    {
        const double patience = 0.4;
        if (Keyboard.Press(VIRTUAL_KEY.VK_LWIN, VIRTUAL_KEY.VK_SPACE)) return;
        var (active, own) = (PInvoke.GetForegroundWindow(), (HWND)shell.Hwnd);
        if (!PInvoke.SetForegroundWindow(own)) return;
        var before = PInvoke.GetKeyboardLayout(0);
        Keyboard.Press(VIRTUAL_KEY.VK_LWIN, VIRTUAL_KEY.VK_SPACE);
        for (double until = Core.Clock.Now + patience; PInvoke.GetKeyboardLayout(0) == before && Core.Clock.Now < until;) await Task.Delay(20);
        if (PInvoke.GetForegroundWindow() == own) PInvoke.SetForegroundWindow(active);
    }

    public void ShowDesktop()
    {
        if (!Keyboard.Press(VIRTUAL_KEY.VK_LWIN, VIRTUAL_KEY.VK_D)) Explorer.Run("explorer.exe", "shell:::{3080F90D-D7AD-11D9-BD95-0000947B0257}", null); // «Показать рабочий стол», каким его знает проводник
    }

    public void OpenTaskManager() => Explorer.Run("taskmgr.exe", null, null);
    public void OpenWindowsSettings(string page) => Explorer.Run($"ms-settings:{page}", null, null);
}

/// <summary>Мини-приложения Windows. Рисует их её собственный пакет, и в иной Windows его нет: удалили или запретили.</summary>
static class Widgets
{
    const string Family = "MicrosoftWindows.Client.WebExperience_cw5n1h2txyewy";

    public static bool AreHere => Packages.NameOf(Family) is not null && !IsBarred;

    static bool IsBarred
    {
        get
        {
            try
            {
                using var policy = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Dsh");
                return policy?.GetValue("AllowNewsAndInterests") is 0;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
        }
    }
}

/// <summary>Игра ли это. Windows ведёт список игр для своего игрового режима, а человек, который играет, курсором у края экрана целится, а не зовёт панель.</summary>
static class Games
{
    /// <summary>Столько секунд верен ответ «это не игра»: новую Windows вписывает в свой список, когда та уже запустилась.</summary>
    const double Memory = 20;

    static readonly HashSet<string> s_games = new(StringComparer.OrdinalIgnoreCase);
    static (string Path, double At) s_other = ("", double.NegativeInfinity);

    public static unsafe bool IsGame(nint window)
    {
        if (WindowOwner.PathOf((HWND)window) is not { } path) return IsExclusive;
        if (s_games.Contains(path) || IsExclusive) return true;
        double now = Core.Clock.Now;
        if (path == s_other.Path && now - s_other.At < Memory) return false;
        if (IsListed(path)) return s_games.Add(path);
        s_other = (path, now);
        return false;
    }

    /// <summary>Экран отдан одной программе целиком, как в старых играх: рисовать поверх неё нельзя совсем.</summary>
    public static unsafe bool IsExclusive
    {
        get
        {
            QUERY_USER_NOTIFICATION_STATE state;
            return PInvoke.SHQueryUserNotificationState(&state).Succeeded && state == QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN;
        }
    }

    static bool IsListed(string path)
    {
        try
        {
            using var games = Registry.CurrentUser.OpenSubKey(@"System\GameConfigStore\Children");
            foreach (string name in games?.GetSubKeyNames() ?? [])
            {
                using var game = games!.OpenSubKey(name);
                if (game?.GetValue("MatchedExeFullPath") is string file && file.Equals(path, StringComparison.OrdinalIgnoreCase)) return true;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return false;
    }
}
