using Island.Core.Calendars;
using Island.Core.Files;
using Island.Core.Holidays;
using Island.Core.Phrases;

namespace Island.Core;

// Договоры модулей раскрытой панели. Правила те же, что в Services.cs: службы живут в потоке интерфейса,
// события приходят в нём же и только при настоящем изменении, долгая работа идёт в фоне.

/// <summary>Чем день важен для задачи.</summary>
public enum TaskDay
{
    /// <summary>На этот день она назначена.</summary>
    Planned,
    /// <summary>Это её крайний срок.</summary>
    Deadline,
}

/// <param name="Start">Местное время.</param>
/// <param name="End">Местное время; у события на весь день — полночь следующего дня.</param>
/// <param name="Own">Запись, из которой взято это событие, если оно записано в самом острове; null у событий чужого календаря.</param>
public sealed record CalendarEvent(string Title, string Place, DateTime Start, DateTime End, bool IsAllDay, OwnEvent? Own = null)
{
    static readonly int[] s_usual = [10, 0];

    /// <summary>Чем этот день важен для задачи; null, если это не задача, а событие. Сделанных задач здесь не бывает.</summary>
    public TaskDay? Task { get; init; }

    /// <summary>Номер задачи: две задачи одного дня могут и называться одинаково, а часов, чтобы их различить, у них нет.</summary>
    public string Id { get; init; } = "";

    public bool IsTask => Task is not null;

    /// <summary>Задача на день, без часов.</summary>
    public bool IsDayTask => IsTask && IsAllDay;

    /// <summary>За сколько минут до начала напомнить. В чужом календаре о напоминаниях не спрашивают.</summary>
    public IReadOnlyList<int> Leads => Own?.Leads ?? (IsAllDay ? [] : s_usual);
}

/// <summary>Что остров читает по ссылке iCalendar.</summary>
public enum CalendarLink
{
    /// <summary>Чужой календарь: Google, Яндекс, Outlook, iCloud.</summary>
    Calendar,
    /// <summary>Задачи Google. В ссылку на календарь он их не включает, и отдаёт их сценарий в учётной записи самого пользователя, см. docs/google-tasks.md.</summary>
    Tasks,
}

/// <summary>Чем кончилась попытка подключить ссылку.</summary>
public enum LinkAnswer
{
    Connected,
    NotLink,
    /// <summary>Нужна ссылка на задачи, а это другая: на их страницу, на сам сценарий или, когда календарь уже подключён, на что угодно ещё.</summary>
    NotTasks,
}

/// <param name="IsLoaded">Ответ уже был хотя бы раз: если событий нет, то их действительно нет.</param>
/// <param name="IsEmpty">Показать пока нечего: на ближайшие два месяца там ничего нет.</param>
/// <param name="Problem">Что пошло не так, словами для пользователя; null, если всё в порядке. Прежние события при этом остаются.</param>
public sealed record LinkState(bool IsLoaded, bool IsEmpty, string? Problem);

/// <summary>
/// События, записанные в самом острове, и вместе с ними чужие: календарь и задачи по ссылкам iCalendar. Чужое остров только читает.
/// </summary>
public interface ICalendarService
{
    /// <summary>Как дела у того, что читается по ссылке; null, если её нет.</summary>
    LinkState? StateOf(CalendarLink link);

    /// <summary>События на ближайшие два месяца, по времени начала, и более далёкие, о которых просили напомнить заранее. Бывают среди них и недавно закончившиеся: о них ещё могут не успеть напомнить.</summary>
    IReadOnlyList<CalendarEvent> Events { get; }

    /// <summary>Задачи, которые не сделали вовремя; недавние первыми.</summary>
    IReadOnlyList<CalendarEvent> Overdue { get; }
    event Action? Changed;

    /// <summary>События, которые к from ещё не закончились, а начинаются раньше to, по времени начала. Считаются в фоне: у чужого календаря бывают тысячи повторений.</summary>
    Task<IReadOnlyList<CalendarEvent>> Between(DateTime from, DateTime to);

    /// <summary>Известны ли все события этого дня. Из чужого остров помнит прошлый месяц и год вперёд.</summary>
    bool Knows(DateTime day);

    /// <summary>События, записанные в самом острове: их можно менять.</summary>
    OwnCalendar Own { get; }

    /// <summary>Записывает событие.</summary>
    void Add(EventPlan plan);

    /// <summary>Меняет или удаляет то, о чём просили.</summary>
    void Apply(EventEdit edit);

    /// <summary>Удаляет событие, записанное в острове.</summary>
    /// <param name="isSeries">У повторяющегося — все повторения, а не только это.</param>
    void Remove(CalendarEvent item, bool isSeries);

    /// <summary>Есть ли что вернуть: последней была правка или удаление.</summary>
    bool CanRestore { get; }
    void Restore();

    /// <summary>false, если свои события не вышло записать на диск: до перезапуска они есть, а потом пропадут.</summary>
    bool IsSaved { get; }

    /// <summary>Ссылки могли сменить в настройках: это другая программа, и служба проверяет, те ли они ещё.</summary>
    void Reload();

    /// <summary>Подключает календарь или задачи: что именно, видно по самой ссылке. Новая ссылка на задачи заменяет прежнюю.</summary>
    LinkAnswer Connect(string link);
    void Disconnect(CalendarLink link);

    /// <summary>Спрашивает чужое заново, если прошлый ответ не свежий. Вызывается, когда календарь открывают; а так чужое обновляется раз в полчаса.</summary>
    void Refresh();
}

public enum HolidayState
{
    Off,
    /// <summary>Праздники этой страны ещё ни разу не загружены, но вот-вот будут.</summary>
    Loading,
    Ready,
    /// <summary>Праздников этой страны на диске нет, а загрузить их не вышло.</summary>
    Offline,
    /// <summary>Для такой страны календаря праздников нет.</summary>
    Unknown,
}

/// <summary>Официальные праздники страны. Загружаются редко и лежат на диске, поэтому видны и без сети.</summary>
public interface IHolidayService
{
    bool IsEnabled { get; set; }

    /// <summary>Страна, выбранная вручную, кодом ISO 3166; null — та, что указана в Windows.</summary>
    string? Chosen { get; set; }

    /// <summary>Страна, чьи праздники показаны.</summary>
    string Country { get; }

    HolidayState State { get; }

    /// <summary>По какой год праздники известны.</summary>
    int LastYear { get; }

    /// <summary>Праздники этого дня; обычно ни одного.</summary>
    ReadOnlySpan<Holiday> On(DateTime day);

    /// <summary>Ближайший выходной после этого дня; null, если он дальше, чем через столько дней.</summary>
    Holiday? After(DateTime day, int days);

    event Action? Changed;

    /// <summary>Страну или сами праздники могли сменить в настройках.</summary>
    void Reload();

    /// <summary>Читает праздники с диска, а если они устарели, загружает заново. Вызывается, когда открывают календарь и когда в Windows сменили регион.</summary>
    void Refresh();
}

public static class HolidayServiceExtensions
{
    /// <summary>Отдыхает ли в этот день вся страна.</summary>
    public static bool IsDayOff(this IHolidayService holidays, DateTime day)
    {
        foreach (var holiday in holidays.On(day))
            if (holiday.IsDayOff) return true;
        return false;
    }
}

public enum NotificationAccess
{
    /// <summary>Пользователь ещё не разрешал острову читать уведомления. Обычную программу Windows пускает к ним без вопроса, поэтому спрашивает сам остров.</summary>
    NeedsSetup,
    /// <summary>Windows ещё не спрашивала разрешения.</summary>
    NeedsPermission,
    /// <summary>Пользователь отказал; передумать можно в параметрах Windows.</summary>
    Denied,
    Granted,
}

/// <param name="Text">Все строки, кроме заголовка, через пробел.</param>
/// <param name="Time">Всемирное время: часовой пояс могут сменить, пока уведомление лежит.</param>
/// <param name="Id">Номер в центре уведомлений Windows; 0, если его там уже нет.</param>
/// <param name="Icon">Значок сайта или программы; null, если его нет или он ещё не загружен (тогда следом придёт Changed).</param>
/// <param name="AppId">Имя программы для Windows (AUMID).</param>
/// <param name="Link">Сайт, от имени которого прислал уведомление браузер; пусто, если это обычная программа.</param>
/// <param name="Face">Картинка отправителя, круглая, если это фотография; null, если программа её не приложила.</param>
/// <param name="IsWaiting">Висит, пока на него не ответят: звонок, будильник, напоминание.</param>
/// <param name="Banner">Показывает ли Windows окошки этого отправителя.</param>
/// <param name="IsReady">Картинки уже нашли или убедились, что их нет: показывать можно сразу.</param>
/// <param name="Chat">Разговор, о котором оно: адрес чата или хотя бы имя, по которому узнаётся другое уведомление о том же, см. <see cref="ToastChat"/>.</param>
/// <param name="Profile">Профиль браузера, который его прислал; пусто, если это не браузер.</param>
public sealed record AppNotification(uint Id, string App, string Title, string Text, DateTime Time, Picture? Icon, string AppId = "", string Link = "", Picture? Face = null, bool IsWaiting = false, BannerState Banner = BannerState.On, bool IsReady = true, string Chat = "", string Profile = "")
{
    /// <summary>Что нарисовать: лицо отправителя, а в его углу значок того, откуда он пишет. Лица нет — один значок.</summary>
    public (Picture? Main, Picture? Badge) Pictures => Face is null || Icon is not null && Icon.LooksLike(Face) ? (Icon, null) : (Face, Icon);

    /// <summary>
    /// О нём ли окошко Windows, в котором написано это. Подпись сайта и всё, что набрано не простыми строками, в окошке стоит отдельно, а слушатель отдаёт вместе с текстом.
    /// </summary>
    public bool Says(string title, string text) => Title == title && (text.Length == 0 || Text == text || Text.StartsWith(text + ' ', StringComparison.Ordinal));
}

/// <summary>
/// Окошки отдельной программы или сайта можно выключить в параметрах Windows. Но слушатель называет только программу, а у сайтов Edge переключатели свои,
/// поэтому о них ответ известен чуть позже самого уведомления.
/// </summary>
public enum BannerState { On, Unknown, Off }

public interface INotificationService
{
    NotificationAccess Access { get; }

    /// <summary>То, что лежит в центре уведомлений Windows, новые сначала.</summary>
    IReadOnlyList<AppNotification> Items { get; }
    /// <summary>Последние уведомления, в том числе прочитанные и уже убранные оттуда; новые сначала.</summary>
    IReadOnlyList<AppNotification> History { get; }
    event Action? Changed;

    /// <summary>
    /// Только что пришло новое. Для уже лежащих при запуске не вызывается. Второе — включено ли «не беспокоить»: важное Windows показывает и тогда,
    /// а остальное молча кладёт в центр уведомлений.
    /// </summary>
    event Action<AppNotification, bool>? Arrived;

    /// <summary>Окошко Windows уже на экране, а сигнала о новом могло и не быть: проверяет сама.</summary>
    void Check();

    /// <summary>Читает сами окошки Windows, которые сейчас на экране: бывают и такие, о которых слушатель не скажет никогда, например её собственные советы.</summary>
    /// <returns>Известные возвращает такими, какими их знает остров, а об остальных известно только написанное: программы у них нет, а номер им даёт остров.</returns>
    Task<AppNotification[]> ReadToasts();

    /// <summary>Кладёт в историю прочитанное в окошке: больше его нигде нет.</summary>
    void Keep(AppNotification notification);

    /// <summary>Делает следующий шаг к доступу: подключает уведомления, запрашивает разрешение или открывает параметры Windows.</summary>
    void RequestAccess();

    /// <summary>Отключает уведомления: остров перестаёт их читать.</summary>
    void Disconnect();

    /// <summary>Подключить их или отключить могли в настройках.</summary>
    void Reload();

    /// <summary>Читает список заново. Вызывается, когда открывают страницу, на случай, если Windows о чём-то не сообщила.</summary>
    void Refresh();

    /// <summary>
    /// Открывает уведомление и убирает его из центра уведомлений. Окошка Windows уже нет — открывает сайт или программу, которые его прислали,
    /// а если и её открыть нечем, центр уведомлений Windows. В истории оно остаётся.
    /// </summary>
    /// <param name="isByKey">Выбрали клавишей: сначала её нужно отпустить.</param>
    void Open(AppNotification notification, bool isByKey = false);
    /// <summary>Убирает и из истории, и из центра уведомлений Windows.</summary>
    void Dismiss(AppNotification notification);
    void DismissAll();

    /// <summary>Записывает историю сейчас же: Windows завершает работу.</summary>
    void Flush();
}

/// <param name="Icon">Миниатюра или значок; null, пока не загружен.</param>
public sealed record ShelfItem(string Path, string Name, bool IsFolder, Picture? Icon);

/// <summary>Полка для файлов: их кладут сюда перетаскиванием и так же берут. Сами файлы остаются на своих местах, а на полке лежат, пока их не уберут.</summary>
public interface IShelfService
{
    /// <summary>В порядке добавления: последний — тот, что положили только что.</summary>
    IReadOnlyList<ShelfItem> Items { get; }
    event Action? Changed;

    /// <summary>Загружает картинки, а исчезнувшие с диска файлы убирает. Вызывается, когда файлы положили и когда открыли их карточку.</summary>
    void Load();

    /// <summary>Файл, который на полке уже лежит, просто ложится сверху.</summary>
    /// <returns>false, если новые файлы не помещаются; тогда полка не берёт ни одного.</returns>
    bool Add(IReadOnlyList<string> paths);
    void Remove(IReadOnlyList<ShelfItem> items);
    void Open(ShelfItem item);

    /// <summary>Эти файлы сейчас перемещают: если на прежнем месте их уже нет, они не пропали. Пустой список — переезд кончился.</summary>
    void Expect(IReadOnlyList<string> moving);

    /// <summary>Файл или папку переместили: на полке они остаются, но лежат уже на новом месте. Если оно неизвестно, путь пустой, и такой файл с полки уходит.</summary>
    void Follow(string from, string to);

    /// <summary>
    /// Начинает перетаскивание наружу; вызывается, пока нажата кнопка мыши, и возвращается, когда её отпустят.
    /// Получатель берёт копию, а файлы остаются на полке.
    /// </summary>
    void DragOut(IReadOnlyList<ShelfItem> items);
}

/// <summary>Работа с файлами: архив, перемещение, превращение в другой формат. Делается в фоне и по одной.</summary>
public interface IFileJobs
{
    /// <summary>Что делается сейчас или чем кончилось последнее дело; null, если показывать нечего.</summary>
    FileJob? Current { get; }
    event Action? Changed;

    /// <summary>Папки, куда перемещали недавно; последняя первой.</summary>
    IReadOnlyList<string> Folders { get; }

    /// <summary>Складывает файлы и папки в один архив рядом с первым из них.</summary>
    void Zip(IReadOnlyList<string> paths);

    /// <param name="folder">null — спросить окном выбора папки.</param>
    void Move(IReadOnlyList<string> paths, string? folder);

    void Convert(IReadOnlyList<string> paths, FileFormat format);

    void Cancel();

    /// <summary>Убирает итог последнего дела.</summary>
    void Dismiss();

    /// <summary>Показывает итог в проводнике.</summary>
    void Reveal();
}

/// <param name="Cpu">Загрузка процессора, 0..1.</param>
/// <param name="Memory">Занятая память, 0..1.</param>
/// <param name="UsedMemory">Байты.</param>
/// <param name="TotalMemory">Байты.</param>
/// <param name="Gpu">Загрузка видеокарты, 0..1; null, если неизвестна.</param>
/// <param name="GpuTemperature">Градусы Цельсия; null, если неизвестна.</param>
/// <param name="Download">Байты в секунду.</param>
/// <param name="Upload">Байты в секунду.</param>
public readonly record struct SystemSample(float Cpu, float Memory, ulong UsedMemory, ulong TotalMemory, float? Gpu, float? GpuTemperature, double Download, double Upload);

/// <summary>Показатели системы. Между Start и Stop вызывается Read раз в секунду, в остальное время служба ничего не держит.</summary>
public interface ISystemMonitor
{
    void Start();
    void Stop();

    /// <summary>Показатели за время с прошлого вызова.</summary>
    SystemSample Read();
}
