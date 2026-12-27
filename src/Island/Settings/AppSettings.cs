using System.Security;
using Island.Core;
using Island.Core.Keys;
using Microsoft.Win32;

namespace Island.Settings;

/// <summary>Настройки в реестре пользователя. Каждое чтение идёт в реестр, поэтому правки извне видны сразу.</summary>
internal sealed class AppSettings
{
    const string Key = @"Software\" + Program.Name, RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunValue = Program.Name;
    // Сюда Windows записывает, что автозапуск выключили в диспетчере задач. Формат не документирован: нечётный первый байт — выключен.
    const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    /// <summary>Язык острова: «ru» или «en»; null — такой же, как у Windows.</summary>
    public string? Language
    {
        get => Read(Key, nameof(Language)) as string;
        set => Write(Key, nameof(Language), value);
    }

    public bool IsEnglish => Language switch { "ru" => false, "en" => true, _ => !Services.WindowsLook.KnowsRussian };

    public bool HideInFullscreen
    {
        get => Read(Key, nameof(HideInFullscreen)) is not int value || value != 0;
        set => Write(Key, nameof(HideInFullscreen), value ? 1 : 0);
    }

    /// <summary>Раскрываться, когда над островом задержали мышь; иначе только по щелчку и по клавишам.</summary>
    public bool OpensOnHover
    {
        get => Read(Key, nameof(OpensOnHover)) is not int value || value != 0;
        set => Write(Key, nameof(OpensOnHover), value ? 1 : 0);
    }

    /// <summary>Громкость и яркость показывает только остров, а такое же окно Windows не появляется.</summary>
    public bool ReplacesLevelWindow
    {
        get => Read(Key, nameof(ReplacesLevelWindow)) is not int value || value != 0;
        set => Write(Key, nameof(ReplacesLevelWindow), value ? 1 : 0);
    }

    public KeyBindings Keys
    {
        get => KeyBindings.Read(Read(Key, nameof(Keys)) as string[] ?? []);
        set => Write(Key, nameof(Keys), value.Write() is { Length: > 0 } lines ? lines : null);
    }

    public Placement Placement
    {
        get => Read(Key, nameof(Placement)) is int value ? (Placement)value : default;
        set => Write(Key, nameof(Placement), (int)value);
    }

    public bool StartWithWindows
    {
        get => Startup is { } program && program.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
        set => SetStartup(value ? Environment.ProcessPath : null);
    }

    /// <summary>Какой файл Windows запускает после входа; null, если никакой.</summary>
    public string? Startup => Read(RunKey, RunValue) is string command && (Read(ApprovedKey, RunValue) is not byte[] { Length: > 0 } mark || mark[0] % 2 == 0) ? command.Trim().Trim('"') : null;

    /// <param name="program">null — ничего не запускать.</param>
    public void SetStartup(string? program)
    {
        Write(RunKey, RunValue, program is null ? null : $"\"{program}\"");
        Write(ApprovedKey, RunValue, null); // иначе прежний запрет остался бы в силе
    }

    /// <summary>Согласие читать уведомления других программ. У обычной программы Windows его не спрашивает, поэтому спрашивает и помнит сам остров.</summary>
    public bool ReadNotifications
    {
        get => Read(Key, nameof(ReadNotifications)) is int value && value != 0;
        set => Write(Key, nameof(ReadNotifications), value ? 1 : null);
    }

    public bool ShowNotifications
    {
        get => Read(Key, nameof(ShowNotifications)) is not int value || value != 0;
        set => Write(Key, nameof(ShowNotifications), value ? 1 : 0);
    }

    /// <summary>Остров уже рассказал о себе.</summary>
    public bool HasSeenTips
    {
        get => Read(Key, nameof(HasSeenTips)) is int value && value != 0;
        set => Write(Key, nameof(HasSeenTips), value ? 1 : null);
    }

    /// <summary>Ставить новые версии без вопросов.</summary>
    public bool UpdatesItself
    {
        get => Read(Key, nameof(UpdatesItself)) is not int value || value != 0;
        set => Write(Key, nameof(UpdatesItself), value ? null : 0);
    }

    /// <summary>Версия, которая работала в прошлый раз.</summary>
    public string? Version
    {
        get => Read(Key, nameof(Version)) as string;
        set => Write(Key, nameof(Version), value);
    }

    /// <summary>Версия, которую остров ставил сам, а со второй строки — что в ней нового: скажет об этом уже она. Если она так и не встала, без спроса её больше не пробуют.</summary>
    public string? TriedUpdate
    {
        get => Read(Key, nameof(TriedUpdate)) as string;
        set => Write(Key, nameof(TriedUpdate), value);
    }

    /// <summary>Вести подробный журнал, см. <see cref="Interop.Log"/>.</summary>
    public bool KeepsLog
    {
        get => Read(Key, nameof(KeepsLog)) is int value && value != 0;
        set => Write(Key, nameof(KeepsLog), value ? 1 : null);
    }

    /// <summary>Что остров сделал с пробным уведомлением, см. <see cref="Services.NotificationCheck"/>; 0 — ещё ничего.</summary>
    public int CheckAnswer
    {
        get => Read(Key, nameof(CheckAnswer)) is int value ? value : 0;
        set => Write(Key, nameof(CheckAnswer), value != 0 ? value : null);
    }

    /// <summary>Файлы на полке.</summary>
    public string[] Shelf
    {
        get => Read(Key, nameof(Shelf)) as string[] ?? [];
        set => Write(Key, nameof(Shelf), value.Length > 0 ? value : null);
    }

    /// <summary>На сколько ставили таймер в прошлый раз, в секундах: с этого времени ползунок и начинает.</summary>
    public TimeSpan Timer
    {
        get => Read(Key, nameof(Timer)) is int seconds && seconds > 0 && seconds <= TimerScale.Longest.TotalSeconds ? TimeSpan.FromSeconds(seconds) : TimeSpan.FromMinutes(15);
        set => Write(Key, nameof(Timer), (int)value.TotalSeconds);
    }

    /// <summary>Устройства звука, о которых сказали, наушники это или нет: «номер=Headphones», «номер=Speakers».</summary>
    public string[] SoundKinds
    {
        get => Read(Key, nameof(SoundKinds)) as string[] ?? [];
        set => Write(Key, nameof(SoundKinds), value.Length > 0 ? value : null);
    }

    /// <summary>Папки, куда недавно перемещали файлы с полки.</summary>
    public string[] MoveFolders
    {
        get => Read(Key, nameof(MoveFolders)) as string[] ?? [];
        set => Write(Key, nameof(MoveFolders), value.Length > 0 ? value : null);
    }

    /// <summary>Ссылка на календарь или на задачи. Она открывает их любому, поэтому хранится зашифрованной; шифрует служба календаря.</summary>
    public byte[]? GetLink(CalendarLink link) => Read(Key, $"{link}") as byte[];
    public void SetLink(CalendarLink link, byte[]? secret) => Write(Key, $"{link}", secret);

    public bool ShowHolidays
    {
        get => Read(Key, nameof(ShowHolidays)) is not int value || value != 0;
        set => Write(Key, nameof(ShowHolidays), value ? null : 0);
    }

    /// <summary>Страна, чьи праздники выбраны вручную; null — как в Windows.</summary>
    public string? HolidayCountry
    {
        get => Read(Key, nameof(HolidayCountry)) as string;
        set => Write(Key, nameof(HolidayCountry), value);
    }

    /// <summary>До этого момента местного времени о событиях уже напомнили.</summary>
    public DateTime? RemindedAt
    {
        get => Read(Key, nameof(RemindedAt)) is long ticks and > 0 && ticks < DateTime.MaxValue.Ticks ? new DateTime(ticks) : null;
        set => Write(Key, nameof(RemindedAt), value?.Ticks);
    }

    static object? Read(string path, string name)
    {
        try
        {
            using var opened = Registry.CurrentUser.OpenSubKey(path);
            return opened?.GetValue(name);
        }
        catch (Exception e) when (IsDenied(e)) { return null; }
    }

    /// <summary>null удаляет значение.</summary>
    static void Write(string path, string name, object? value)
    {
        try
        {
            using var opened = Registry.CurrentUser.CreateSubKey(path);
            if (value is null) opened.DeleteValue(name, throwOnMissingValue: false);
            else opened.SetValue(name, value, value is long ? RegistryValueKind.QWord : RegistryValueKind.Unknown); // без подсказки long записался бы строкой
        }
        // Запись может запретить политика или антивирус. Настройка останется прежней, и меню это покажет.
        catch (Exception e) when (IsDenied(e)) { }
    }

    static bool IsDenied(Exception e) => e is UnauthorizedAccessException or SecurityException or IOException;
}
