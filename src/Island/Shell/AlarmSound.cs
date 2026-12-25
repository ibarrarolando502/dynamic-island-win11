using Windows.Win32;
using Windows.Win32.Media.Audio;

namespace Island.Shell;

/// <summary>Звуки, выбранные в самой Windows: будильник для таймера и короткий сигнал для напоминаний.</summary>
static class AlarmSound
{
    const SND_FLAGS Flags = SND_FLAGS.SND_ALIAS | SND_FLAGS.SND_ASYNC | SND_FLAGS.SND_NODEFAULT;

    public static void PlayReminder() => PInvoke.PlaySound("Notification.Reminder", null, Flags);

    public static void Play() => PInvoke.PlaySound("Notification.Looping.Alarm", null, Flags);

    public static void Stop() => PInvoke.PlaySound(null, null, 0);
}
