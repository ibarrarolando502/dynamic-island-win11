using Island.Core;
using Island.Core.Dock;
using Island.Services;
using Island.Shell;

namespace Island.Dock;

/// <summary>Всё, что панель показывает и чем управляет, кроме того, что уже умеет сам остров.</summary>
/// <param name="BrightnessOf">Яркость экрана (HMONITOR), если он не основной: основным управляет сам остров.</param>
sealed record DockServices(IDockApps Apps, ITrayIcons Tray, INetworkService Network, IRadioService Radios, IWifiService Wifi, IBluetoothService Bluetooth, IQuietService Quiet, IQuickSwitches Switches, IMixerService Mixer, ISpatialService Spatial, ISearchService Search, IStartService Start, IWinKeys Keys, IInputLanguage Language, IDockActions Actions, Func<nint, IBrightnessService> BrightnessOf) : IDisposable
{
    /// <summary>Сторона значка программы на странице звука, в точках: с запасом на крупный масштаб экрана.</summary>
    const int MixerIconSize = 48;

    public static DockServices CreateForSystem(MessageLoop loop)
    {
        var shell = new ShellMessages();
        var apps = new DockApps(loop, shell);
        var search = new SearchService(loop, apps);
        return new(apps, new TrayHost(), new NetworkService(), new RadioService(), new WifiService(loop), new BluetoothService(loop), new QuietService(), new QuickSwitches(), new MixerService(loop, MixerIconSize), new SpatialService(), search, new StartService(search, apps), new WinKeys(shell), new InputLanguage(loop, shell), new DockActions(shell), monitor => new BrightnessService(monitor)) { _shell = shell };
    }

    IDisposable? _shell;
    /// <summary>Всё это понарошку, см. <see cref="DockDemo"/>: в настоящих настройках от такой панели ничего не остаётся.</summary>
    public bool IsDemo { get; init; }

    /// <summary>Затишье: силу сигнала, пропавшие значки и снятую ловушку клавиш Windows не сообщает.</summary>
    public void CleanUp()
    {
        Network.Refresh();
        Keys.Renew();
        if (Tray is not TrayHost tray) return;
        tray.Sweep();
        tray.Check();
    }

    /// <summary>Windows закрывается, и времени прощаться не будет.</summary>
    public void Remember() => (Search as SearchService)?.Remember();

    public void Dispose()
    {
        foreach (object? service in (ReadOnlySpan<object?>)[Apps, Tray, Network, Radios, Wifi, Bluetooth, Quiet, Switches, Mixer, Spatial, Start, Search, Keys, Language, _shell]) (service as IDisposable)?.Dispose();
    }
}
