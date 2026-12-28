namespace Island.Dock;

/// <summary>
/// Как всё это называют в жизни. Windows часто зовёт иначе: «Планировщик задач» у неё был когда-то «Планировщиком заданий», страница о звуке называется «Параметры звука», а на слово «блютуз» она не откликается вовсе.
/// Слова идут через запятую, вместо «ё» в них «е». Нужны они только помощнику: остров этот класс не трогает.
/// </summary>
static class SearchWords
{
    public static string[] Split(string? words) => words?.Split(", ") ?? [];

    /// <summary>Страница «Параметров», а у остального — конец строки запуска.</summary>
    public static readonly Dictionary<string, string> Settings = new(StringComparer.OrdinalIgnoreCase)
    {
        ["SettingsPagePCSystemDisplay"] = "экран, дисплей, монитор, разрешение, разрешение экрана, яркость, масштаб, масштаб экрана, второй монитор, второй экран, несколько мониторов, частота обновления, частота экрана, герцовка, герцы, настройка экрана, настройки экрана, display, screen, monitor, brightness, resolution, scale, refresh rate",
        ["SettingsPageAudio"] = "звук, звуки, громкость, микрофон, наушники, колонки, динамики, sound, audio, volume, microphone, headphones, speakers",
        ["SettingsPageDevices"] = "блютуз, блютус, устройства, bluetooth, devices",
        ["SettingsPageDevicesPrinters"] = "принтер, принтеры, сканер, печать, устройства и принтеры, printer, printers, scanner, devices and printers",
        ["SettingsPagePCSystemDeviceSettings"] = "мышь, мышка, скорость мыши, скорость курсора, чувствительность мыши, mouse",
        ["SettingsPageEaseOfAccessMousePointer"] = "курсор, курсор мыши, размер курсора, указатель мыши, cursor",
        ["SettingsPageDevicesKeyboard"] = "клавиатура, keyboard",
        ["SettingsPageDevicesMobileDevices"] = "телефон, связь с телефоном, подключить телефон, phone",
        ["SettingsPageNetworkWiFi"] = "вайфай, вай фай, wifi, wi fi",
        ["SettingsPageNetworkVPN"] = "впн, vpn",
        ["SettingsPageNetworkMobileHotspot"] = "точка доступа, раздача интернета, раздать интернет, хотспот, мобильный хотспот, hotspot",
        ["SettingsPageNetworkAirplaneMode"] = "режим полета, авиарежим, самолет, airplane mode",
        ["SettingsPageNetworkProxy"] = "прокси, proxy",
        ["SettingsPageNetworkEthernet"] = "днс, dns, ip адрес, айпи адрес",
        ["SettingsPageRestoreMusUpdate"] = "обновление, обновления, обновление windows, центр обновления, update, windows update",
        ["SettingsPageRestoreRestore"] = "сброс, сброс windows, сбросить компьютер, восстановление, reset, recovery",
        ["SettingsPageRestoreOneBackup"] = "резервная копия, резервное копирование, бэкап, бекап, backup",
        ["SettingsPageActivate"] = "активация, активация windows, ключ windows, activation",
        ["SettingsPageAbout"] = "о системе, свойства системы, свойства компьютера, характеристики, характеристики компьютера, имя компьютера, версия windows, оперативная память, озу, видеокарта, процессор, сколько памяти, about, system properties, specs",
        ["SettingsPageBackground"] = "обои, фон, фон рабочего стола, wallpaper, background",
        ["SettingsPageLockScreen"] = "экран блокировки, блокировка экрана, lock screen",
        ["SettingsPageLockScreenOld"] = "экран блокировки, блокировка экрана, lock screen",
        ["SettingsPageThemes"] = "тема, тему, темы, тема оформления, оформление, значки, иконки, значки рабочего стола, иконки рабочего стола, theme, themes",
        ["SettingsPageColors"] = "цвет, цвета, цвет акцента, темная тема, светлая тема, colors, accent color, dark mode, dark theme, light theme",
        ["SettingsPageTaskbar"] = "панель задач, taskbar",
        ["SettingsPageFonts"] = "шрифт, шрифты, fonts",
        ["SettingsPageEaseOfAccessTextSize"] = "размер шрифта, размер текста, увеличить шрифт, крупный шрифт, text size, font size",
        ["SettingsPageStartup"] = "автозагрузка, автозапуск, startup, autostart",
        ["SettingsPageInstalledApps"] = "программы, приложения, программы и компоненты, приложения и возможности, установка и удаление программ, установленные программы, удалить программу, удаление программ, удалить приложение, удаление приложений, удалить игру, uninstall, apps, programs, programs and features, add or remove programs, apps and features",
        ["SettingsPageAppsDefaults"] = "программы по умолчанию, браузер по умолчанию, default apps, default browser",
        ["SettingsPageAppsNotifications"] = "уведомления, не беспокоить, notifications, do not disturb",
        ["SettingsPageMultiTasking"] = "многозадачность, прикрепление окон, multitasking",
        ["SettingsPagePowerAndBattery"] = "питание, электропитание, управление питанием, схема питания, план питания, спящий режим, сон, батарея, заряд, power, power options, power plan, sleep, battery",
        ["SettingsPageStorageSenseStorageOverview"] = "память, место на диске, свободное место, хранилище, storage, disk space",
        ["SettingsPageRemoteDesktop"] = "удаленный рабочий стол, удаленный доступ, remote desktop",
        ["SettingsPageTimeRegionDateTime"] = "время, дата, часы, часовой пояс, time, date, clock, time zone",
        ["SettingsPageTimeRegionLanguage"] = "язык, раскладка, language, keyboard layout",
        ["SettingsPageSignInOptions"] = "пароль, пин код, отпечаток пальца, password, pin, sign in",
        ["SettingsPageAccountsPicture"] = "учетная запись, учетные записи, аккаунт, аватарка, аватар, фото профиля, account, accounts",
        ["SettingsPageOtherUsers"] = "пользователи, добавить пользователя, users",
        ["SettingsPageYourFamilyGroup"] = "семья, родительский контроль, family",
        ["SettingsPageGameMode"] = "игровой режим, режим игры, game mode",
        ["SettingsPagePrivacyLocation"] = "геолокация, местоположение, местонахождение, расположение, location",
        ["desk.cpl,screensaver,@screensaver"] = "заставка, скринсейвер, screensaver",
        ["Microsoft.Sound /page 2"] = "системные звуки, звуки windows",
        ["/name Microsoft.WindowsFirewall"] = "брандмауэр, фаервол, файрвол, firewall",
        ["windowsdefender://threat"] = "вирусы, проверка на вирусы",
    };

    /// <summary>Общие страницы, которых в списке Windows нет: там только то, что на них.</summary>
    public static readonly (string Launch, string Name, string English, string Glyph, string Words)[] Hubs =
    [
        ("ms-settings:network", "Сеть и Интернет", "Network & internet", "\uE774", "сеть и интернет, интернет, настройки сети, internet, network and internet"),
        ("ms-settings:personalization", "Персонализация", "Personalization", "\uE771", "персонализация, внешний вид, personalization"),
        ("ms-settings:easeofaccess", "Специальные возможности", "Accessibility", "\uE776", "специальные возможности, accessibility, ease of access"),
        ("ms-settings:privacy", "Конфиденциальность и защита", "Privacy & security", "\uE72E", "конфиденциальность, приватность, privacy"),
    ];

    /// <summary>Имя программы, её адрес в «Пуске» целиком или до первого «_» или «!», файл без расширения или английское имя.</summary>
    public static readonly Dictionary<string, string> Programs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["windows.immersivecontrolpanel"] = "настройки, параметры, настройки windows, параметры windows, настройки компьютера, settings, windows settings",
        ["Microsoft.Windows.Explorer"] = "проводник, проводник windows, эксплорер, explorer, file explorer, windows explorer",
        ["Microsoft.Windows.ControlPanel"] = "панель управления, control, control panel",
        ["Microsoft.Windows.AdministrativeTools"] = "администрирование, средства администрирования, administrative tools, windows tools",
        ["Microsoft.WindowsStore"] = "магазин, магазин приложений, store",
        ["Microsoft.SecHealthUI"] = "антивирус, защитник, защитник windows, дефендер, defender, windows defender, windows security",
        ["Microsoft.ScreenSketch"] = "скриншот, снимок экрана, запись экрана, записать экран, видео с экрана, вырезать экран, screenshot, snipping tool, screen recording, screen recorder",
        ["Microsoft.WindowsCalculator"] = "калк, посчитать, calculator, calc",
        ["Microsoft.WindowsNotepad"] = "нотпад, ноутпад, текстовый редактор, notepad",
        ["Microsoft.WindowsCamera"] = "вебкамера, веб камера, camera, webcam",
        ["Microsoft.Paint"] = "паинт, пейнт, рисовалка, рисовать, нарисовать, рисование, paint",
        ["Microsoft.ZuneMusic"] = "плеер, медиа плеер, проигрыватель, видеоплеер, музыкальный плеер, media player",
        ["Microsoft.Windows.Photos"] = "фото, фотки, фотографии, photos",
        ["Microsoft.WindowsAlarms"] = "часы, будильник, таймер, секундомер, clock, alarm, timer",
        ["Microsoft.WindowsSoundRecorder"] = "диктофон, запись звука, sound recorder",
        ["Microsoft.MicrosoftStickyNotes"] = "заметки, записки, sticky notes",
        ["Microsoft.BingWeather"] = "погода, weather",
        ["Microsoft.OutlookForWindows"] = "почта, аутлук, mail, outlook",
        ["Microsoft.WindowsMaps"] = "карты, maps",
        ["Microsoft.YourPhone"] = "телефон, связь с телефоном, phone link",
        ["Microsoft.GamingApp"] = "иксбокс, хбокс, экзбокс, икс бокс, х бокс, екс бокс, xbox",
        ["Microsoft.XboxGamingOverlay"] = "геймбар, гейм бар, игровая панель, game bar, xbox game bar",
        ["MicrosoftWindows.Client.CBS_cw5n1h2txyewy!WindowsBackup"] = "бэкап, бекап, резервная копия, backup",
        ["Microsoft.WindowsTerminal"] = "терминал, консоль, terminal",
        ["cmd"] = "консоль, консоль windows, цмд, command prompt",
        ["powershell"] = "повершелл, повершел, пауэршелл, павершелл",
        ["mstsc"] = "удаленный рабочий стол, удаленка, удаленное подключение, удаленный доступ, рдп, rdp, remote desktop",
        ["taskmgr"] = "диспетчер задач, таск менеджер, task manager",
        ["charmap"] = "символы, специальные символы, спецсимволы, смайлики, character map",
        ["osk"] = "клавиатура на экране, виртуальная клавиатура, on screen keyboard",
        ["magnify"] = "лупа, magnifier",
        ["MdSched"] = "проверка памяти, проверка оперативной памяти, тест памяти, memory test",
        ["Task Scheduler"] = "планировщик заданий, планировщик",
        ["Event Viewer"] = "журнал событий, журналы windows, event log",
        ["Performance Monitor"] = "монитор производительности, производительность",
        ["MSEdge"] = "браузер, эдж, browser", ["Chrome"] = "браузер, гугл, browser", ["Firefox"] = "браузер, browser", ["opera"] = "опера, браузер, browser", ["Tor Browser"] = "тор, тор браузер", ["MAX"] = "макс", ["browser"] = "браузер, яндекс, яндекс браузер",
        ["Telegram.TelegramDesktop"] = "тг, телега, телеграм, телеграмм, tg", ["Telegram"] = "тг, телега, телеграм, телеграмм, tg",
        ["com.squirrel.Discord.Discord"] = "дс, дискорд, дискорт", ["Discord"] = "дс, дискорд, дискорт",
        ["WhatsApp"] = "ватсап, вотсап, вацап", ["5319275A.WhatsAppDesktop"] = "ватсап, вотсап, вацап", ["VK"] = "вк, вконтакте",
        ["Microsoft.4297127D64EC6"] = "майн, майнкрафт", ["Microsoft.MinecraftUWP"] = "майн, майнкрафт", ["Microsoft.MinecraftJavaEdition"] = "майн, майнкрафт",
        ["uTorrent"] = "торрент, уторрент, утор, ютор, мю торрент, мьюторрент", ["qbittorrent"] = "торрент, кьюбит",
        ["com.nvidia.nvapp"] = "видеокарта, видюха, нвидиа, geforce, джифорс", ["NVIDIACorp.NVIDIAControlPanel"] = "панель управления nvidia, панель nvidia, панель нвидиа",
        ["MSIAfterburner"] = "афтербернер, мси афтербернер", ["cpuz"] = "цпу з, цпу, процессор", ["GPU-Z"] = "гпу з, гпу", ["Core Temp"] = "температура, температура процессора",
        ["lghub"] = "г хаб, джи хаб, логитек", ["lghub_system_tray"] = "г хаб, джи хаб, логитек",
        ["9426MICRO-STARINTERNATION.MSICenter"] = "мси, мси центр",
        ["WINWORD"] = "ворд, word", ["EXCEL"] = "эксель, ексель, таблица, excel", ["POWERPNT"] = "поверпоинт, пауэрпоинт, презентация, powerpoint", ["OUTLOOK"] = "аутлук, почта, outlook",
        ["obs64"] = "обс, запись экрана, obs", ["WinRAR"] = "винрар, архиватор", ["7zFM"] = "архиватор, семь зип, 7zip", ["Code"] = "вс код, вскод, vscode",
        ["Claude"] = "клод, клод код, claude code", ["ChatGPT"] = "чат гпт, чатгпт", ["v2rayN"] = "вирей, вийсер, впн",
    };

    /// <summary>Этого в «Пуске» нет, а искать будут.</summary>
    public static readonly (string File, string Name, string English, string Words)[] Tools =
    [
        ("rstrui.exe", "Восстановление системы", "System Restore", "откат системы, точка восстановления, system restore"),
        ("devmgmt.msc", "Диспетчер устройств", "Device Manager", "диспетчер устройств, драйверы, device manager"),
        ("diskmgmt.msc", "Управление дисками", "Disk Management", "разделы диска, disk management"),
        ("ncpa.cpl", "Сетевые подключения", "Network Connections", "центр управления сетями, сетевые адаптеры, network connections"),
        ("gpedit.msc", "Редактор групповой политики", "Group Policy Editor", "групповая политика, групповые политики, group policy"),
        ("fsmgmt.msc", "Общие папки", "Shared Folders", "shared folders"),
        ("dxdiag.exe", "Средство диагностики DirectX", "DirectX Diagnostic Tool", "директ икс, directx"),
    ];

    /// <summary>Нужны редко: на первых буквах они не должны опережать остальное, а по полному имени найдутся всё равно.</summary>
    public static readonly HashSet<string> Rare = new(StringComparer.OrdinalIgnoreCase)
    {
        "LiveCaptions", "RecoveryDrive", "printmanagement", "comexp", "WF", "iscsicpl", "odbcad32", "PowerShell_ISE", "SettingsPageAIComponents", "SettingsPageMaps", "SettingsPageVideo", "SettingsPageYourFamilyGroup",
    };

    /// <summary>Так называется файл у множества программ, и о самой программе это не говорит ничего.</summary>
    public static readonly HashSet<string> Common = new(StringComparer.OrdinalIgnoreCase) { "launcher", "app", "setup", "update", "updater", "editor", "main", "start", "client", "python", "pythonw", "node", "java", "javaw" };

    /// <summary>Как букву диска называют по-русски.</summary>
    public static string InRussian(char letter) => letter switch { 'C' => "С, Ц", 'D' => "Д", 'E' => "Е", 'F' => "Ф", 'G' => "Г", _ => $"{letter}" };
}
