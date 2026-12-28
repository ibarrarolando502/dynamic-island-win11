using Island.Core.Dock;
using Island.Shell;

namespace Island.Dock;

/// <summary>Всё, что панель показывает и чем управляет, кроме того, что уже умеет сам остров.</summary>
sealed record DockServices(IDockApps Apps, ITrayIcons Tray, INetworkService Network, IRadioService Radios, IWifiService Wifi, IBluetoothService Bluetooth, IQuietService Quiet, IMixerService Mixer, ISpatialService Spatial, ISearchService Search, IStartService Start, IWinKeys Keys, IInputLanguage Language, IDockActions Actions) : IDisposable
{
    /// <summary>Сторона значка программы на странице звука, в точках: с запасом на крупный масштаб экрана.</summary>
    const int MixerIconSize = 48;

    public static DockServices CreateForSystem(MessageLoop loop)
    {
        var shell = new ShellMessages();
        var apps = new DockApps(loop, shell);
        var search = new SearchService(loop, apps);
        return new(apps, new TrayHost(), new NetworkService(), new RadioService(), new WifiService(loop), new BluetoothService(loop), new QuietService(), new MixerService(loop, MixerIconSize), new SpatialService(), search, new StartService(search), new WinKeys(shell), new InputLanguage(loop, shell), new DockActions(shell)) { _shell = shell };
    }

    IDisposable? _shell;

    /// <summary>Затишье: силу сигнала и пропавшие значки Windows не сообщает.</summary>
    public void CleanUp()
    {
        Network.Refresh();
        if (Tray is not TrayHost tray) return;
        tray.Sweep();
        tray.Check();
    }

    /// <summary>Windows закрывается, и времени прощаться не будет.</summary>
    public void Remember() => (Search as SearchService)?.Remember();

    public void Dispose()
    {
        foreach (object? service in (ReadOnlySpan<object?>)[Apps, Tray, Network, Radios, Wifi, Bluetooth, Quiet, Mixer, Spatial, Start, Search, Keys, Language, _shell]) (service as IDisposable)?.Dispose();
    }
}
