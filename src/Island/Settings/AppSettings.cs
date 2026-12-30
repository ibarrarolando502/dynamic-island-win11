using System.Security;
using Island.Core;
using Island.Core.Dock;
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

    /// <summary>Своя панель задач вместо панели Windows. Меняет она слишком много, чтобы включаться самой: только по просьбе.</summary>
    public bool OwnTaskbar
    {
        get => Read(Key, nameof(OwnTaskbar)) is int value && value != 0;
        set => Write(Key, nameof(OwnTaskbar), value ? 1 : null);
    }

    public bool StartWithWindows
    {
        get => Startup is { } program && program.Equals(Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
        set => SetStartup(value ? Environment.ProcessPath : null);
    }

    /// <summary>Какой файл Windows запускает после входа; null, если никакой.</summary>
    public string? Startup => Read(RunKey, RunValue) is string command && (Read(ApprovedKey, RunValue) is not byte[] { Length: > 0 } mark || mark[0] % 2 == 0) ? SignInTask.ProgramOf(command) : null;

    /// <param name="program">null — ничего не запускать.</param>
    public void SetStartup(string? program)
    {
        Write(RunKey, RunValue, program is null ? null : $"\"{program}\" {Setup.SignIn.StartupArgument}");
        Write(ApprovedKey, RunValue, null); // иначе прежний запрет остался бы в силе
    }

    /// <summary>Что запускает задание планировщика, см. <see cref="Setup.SignIn"/>; null, если задания нет.</summary>
    public string? EarlyStart
    {
        get => Read(Key, nameof(EarlyStart)) as string;
        set => Write(Key, nameof(EarlyStart), value);
    }

    /// <summary>Версия, у которой ранний запуск не задался: проводник падал, пока собирал свою панель. Она больше не торопится, а следующая попробует снова.</summary>
    public string? LateStart
    {
        get => Read(Key, nameof(LateStart)) as string;
        set => Write(Key, nameof(LateStart), value);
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

    /// <summary>Что на карточке звука и сети и в каком порядке, см. <see cref="Core.Dock.QuickChoice"/>.</summary>
    public string[] QuickLayout
    {
        get => Read(Key, nameof(QuickLayout)) as string[] ?? [];
        set => Write(Key, nameof(QuickLayout), value.Length > 0 ? value : null);
    }

    /// <summary>Передатчики, которые выключил режим полёта; null — его нет.</summary>
    public string[]? SilencedRadios
    {
        get => Read(Key, nameof(SilencedRadios)) as string[];
        set => Write(Key, nameof(SilencedRadios), value);
    }

    /// <summary>То же для выпусков до 1.0.11 включительно: порядка и новых плиток они не знают.</summary>
    public string[] QuickItems
    {
        get => Read(Key, nameof(QuickItems)) as string[] ?? [];
        set => Write(Key, nameof(QuickItems), value.Length > 0 ? value : null);
    }

    /// <summary>Что открывали из поиска, см. <see cref="Core.Dock.SearchHistory"/>.</summary>
    public string[] SearchHistory
    {
        get => Read(Key, nameof(SearchHistory)) as string[] ?? [];
        set => Write(Key, nameof(SearchHistory), value.Length > 0 ? value : null);
    }

    /// <summary>Закреплённое в «Пуске», см. <see cref="Core.Dock.StartPins"/>.</summary>
    public string[] StartPins
    {
        get => Read(Key, nameof(StartPins)) as string[] ?? [];
        set => Write(Key, nameof(StartPins), value.Length > 0 ? value : null);
    }

    /// <summary>Папки в «Пуске» и то, что в них положили, см. <see cref="Core.Dock.StartFolders"/>.</summary>
    public string[] StartFolders
    {
        get => Read(Key, nameof(StartFolders)) as string[] ?? [];
        set => Write(Key, nameof(StartFolders), value.Length > 0 ? value : null);
    }

    /// <summary>Что было закреплено в «Пуске» самой Windows, когда с ней сверялись; null — ещё не сверялись, см. <see cref="Core.Dock.PinnedDiff"/>.</summary>
    public string[]? StartSeen
    {
        get => Read(Key, nameof(StartSeen)) as string[];
        set => Write(Key, nameof(StartSeen), value);
    }

    /// <summary>Закреплённое на своей панели, см. <see cref="Core.Dock.TaskbarPins"/>.</summary>
    public string[] TaskbarPins
    {
        get => Read(Key, nameof(TaskbarPins)) as string[] ?? [];
        set => Write(Key, nameof(TaskbarPins), value.Length > 0 ? value : null);
    }

    /// <summary>Что было закреплено на панели самой Windows, когда с ней сверялись; null — ещё не сверялись.</summary>
    public string[]? TaskbarSeen
    {
        get => Read(Key, nameof(TaskbarSeen)) as string[];
        set => Write(Key, nameof(TaskbarSeen), value);
    }

    /// <summary>Win и Win+S открывают «Пуск» и поиск своей панели, пока она есть.</summary>
    public bool CatchesWin
    {
        get => Read(Key, nameof(CatchesWin)) is not 0;
        set => Write(Key, nameof(CatchesWin), value ? null : 0);
    }

    /// <summary>Видна ли эта кнопка на своей панели. Поиск был на ней с самого начала, а остальные ждут, пока их попросят.</summary>
    public bool HasButton(DockButton button) => Read(Key, $"Button{button}") is int value ? value != 0 : IsUsual(button);
    public void SetButton(DockButton button, bool isShown) => Write(Key, $"Button{button}", isShown == IsUsual(button) ? null : isShown ? 1 : 0);
    static bool IsUsual(DockButton button) => button == DockButton.Search;

    /// <summary>Программы, которыми недавно пользовались, см. <see cref="Core.Dock.UsedPrograms"/>.</summary>
    public string[] RecentPrograms
    {
        get => Read(Key, nameof(RecentPrograms)) as string[] ?? [];
        set => Write(Key, nameof(RecentPrograms), value.Length > 0 ? value : null);
    }

    /// <summary>В этот список уже внесли то, что помнит Windows. Второй раз этого не делают: пустым его мог оставить и сам человек.</summary>
    public bool IsRecentFilled
    {
        get => Read(Key, nameof(IsRecentFilled)) is 1;
        set => Write(Key, nameof(IsRecentFilled), value ? 1 : null);
    }

    /// <summary>Панель задач Windows сейчас спрятана: номер процесса, который её спрятал, и каким до этого было автоскрытие (ABS_*). null — панель на месте. Одним числом: два значения сторож мог бы застать записанными наполовину.</summary>
    public (uint Owner, uint State)? HiddenTaskbar
    {
        get => Read(Key, nameof(HiddenTaskbar)) is long value ? ((uint)value, (uint)(value >> 32)) : null;
        set => Write(Key, nameof(HiddenTaskbar), value is { } its ? (long)its.State << 32 | its.Owner : null);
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
