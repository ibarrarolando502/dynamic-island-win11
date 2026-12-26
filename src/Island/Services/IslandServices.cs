using Island.Core;
using Island.Interop;
using Island.Rendering;
using Island.Settings;
using Island.Shell;

namespace Island.Services;

/// <summary>Всё, из чего остров берёт данные и чем управляет.</summary>
sealed record IslandServices(
    IMediaService Media,
    IVolumeService Volume,
    IPlayerVolume PlayerVolume,
    IBrightnessService Brightness,
    IMicrophoneService Microphone,
    ISoundDevices Devices,
    IFavorites Favorites,
    IPowerService Power,
    ISpectrumSource Spectrum,
    ICalendarService Calendar,
    IHolidayService Holidays,
    INotificationService Notifications,
    IShelfService Shelf,
    IFileJobs Jobs,
    ISystemMonitor Monitor,
    ISystemActions Actions) : IDisposable
{
    public static IslandServices CreateForSystem(MessageLoop loop)
    {
        var settings = new AppSettings();
        var media = new MediaService();
        media.Start();
        var shelf = new ShelfService(settings, loop);
        var volume = new EndpointVolume(DataFlow.Render, Role.Console);
        return new(media, volume, new PlayerVolume(), new BrightnessService(), new MicrophoneService(), new SoundDevices(volume, settings), new Favorites(), new PowerService(),
            new SpectrumSource(Equalizer.Bars), new CalendarService(settings), new HolidayService(settings), new NotificationService(settings, hasHistory: true), shelf, new FileJobs(settings, shelf), new SystemMonitor(), new SystemActions());
    }

    public void Dispose()
    {
        foreach (object service in (ReadOnlySpan<object>)[Media, Devices, Volume, PlayerVolume, Brightness, Microphone, Power, Spectrum, Calendar, Holidays, Notifications, Jobs, Shelf, Monitor, Actions])
            (service as IDisposable)?.Dispose();
    }
}
