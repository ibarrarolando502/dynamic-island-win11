namespace Island.Core.Dock;

// Договор между панелью и системой, как в Services.cs: реализаций тоже две, настоящая и показная.

public interface IDockApps
{
    /// <summary>Программы слева направо.</summary>
    IReadOnlyList<DockApp> Items { get; }
    /// <summary>Изменилось то, что на панели видно: сами программы, их окна и отметки.</summary>
    event Action? Changed;
    /// <summary>Изменились только заголовки окон.</summary>
    event Action? Renamed;
    /// <summary>Открыт список окон, и заголовки в нём должны быть свежими. В остальное время за ними никто не следит: у иных программ они меняются по десять раз в секунду.</summary>
    bool ReadsTitles { set; }

    /// <summary>Щелчок по значку: запускает программу, выводит её окно вперёд, а то, с которым и так работают, сворачивает или сменяет следующим.</summary>
    void Open(DockApp app);
    /// <summary>Открывает ещё одно окно.</summary>
    void OpenNew(DockApp app);
    void Activate(nint window);
    void Close(nint window);
    /// <summary>Завершает программу, даже если она зависла. С панели её окна пропадают сразу.</summary>
    void End(DockApp app);
    /// <summary>Переставляет программу. Порядок закреплённых помнится и после перезапуска, остальных — пока работает остров.</summary>
    /// <param name="place">Каким по счёту слева ей теперь стоять.</param>
    void Move(DockApp app, int place);
    /// <summary>Закрепляет программу на своей панели или открепляет. Если она открыта, место за ней остаётся прежнее.</summary>
    /// <param name="file">Файл программы, если её запускают без параметров и он известен.</param>
    void Pin(DockApp app, bool isPinned, string file = "");
    /// <summary>Меню «Пуск» прочитали заново: закреплённые могли обновиться, см. <see cref="TaskbarPins.Renew"/>.</summary>
    /// <param name="before">Чем запускали всё, что было в нём в прошлый раз.</param>
    void Renew(IReadOnlyCollection<Found> programs, IReadOnlySet<string> before);
    /// <summary>Что программа предлагает в своём списке переходов: «Новое окно InPrivate».</summary>
    Task<IReadOnlyList<AppTask>> TasksOf(DockApp app);
    void Run(AppTask task);
}

public enum NetworkKind { None, Cable, Wireless, Mobile }

/// <param name="Bars">Уровень беспроводной сети, 0..4.</param>
/// <param name="HasWifi">Wi-Fi подключён, пусть даже интернет идёт по кабелю.</param>
/// <param name="Wifi">Как эта сеть называется; пусто, если неизвестно.</param>
public readonly record struct NetworkState(NetworkKind Kind, int Bars = 4, bool HasWifi = false, string Wifi = "");

public interface INetworkService
{
    NetworkState State { get; }
    event Action? Changed;
    /// <summary>О силе сигнала Windows сама не сообщает: её переспрашивают вместе с часами.</summary>
    void Refresh();
}

public enum RadioKind { Wifi, Bluetooth }

/// <param name="IsOn">Включён ли, а пока переключается — каким его просили сделать.</param>
/// <param name="IsBusy">Попросили, а Windows ещё не ответила: Wi-Fi включается секунду-другую.</param>
public readonly record struct RadioStatus(RadioKind Kind, bool IsOn, bool IsBusy);

/// <summary>Wi-Fi и Bluetooth этого компьютера.</summary>
public interface IRadioService
{
    /// <summary>Только те, что есть; пусто, пока о них не спрашивали.</summary>
    IReadOnlyList<RadioStatus> Items { get; }
    event Action? Changed;

    /// <summary>Узнаёт, что есть и включено ли. Вызывается, когда вот-вот откроют карточку: в остальное время знать это незачем.</summary>
    void Load();
    void Set(RadioKind kind, bool isOn);

    bool Has(RadioKind kind) => Items.Any(its => its.Kind == kind);
    RadioStatus StatusOf(RadioKind kind) => Items.FirstOrDefault(its => its.Kind == kind);
    void Toggle(RadioKind kind) => Set(kind, !StatusOf(kind).IsOn);
}

/// <param name="IsOn">Включено ли, а пока переключается — каким его просили сделать.</param>
/// <param name="IsBusy">Попросили, а Windows ещё не ответила.</param>
public readonly record struct SwitchState(bool IsOn, bool IsBusy);

/// <summary>Переключатели быстрых настроек, у которых нет своей службы: режим полёта, ночной свет, хот-спот.</summary>
public interface IQuickSwitches
{
    /// <returns>null — на этом компьютере такого нет или Windows о нём ещё не ответила.</returns>
    SwitchState? this[QuickItem item] { get; }
    event Action? Changed;

    /// <summary>Узнаёт, есть ли они и включены ли. Вызывается, когда вот-вот откроют карточку: о переменах Windows сообщает не всегда.</summary>
    /// <param name="items">Только те, что нужны: чужие библиотеки ради остальных грузить незачем.</param>
    void Load(IEnumerable<QuickItem> items);
    void Set(QuickItem item, bool isOn);
}

/// <summary>Строка микшера: программа, у которой есть звук, со всеми её вкладками и устройствами вместе.</summary>
/// <param name="Id">Файл программы или её имя в магазине; у системных звуков пусто.</param>
/// <param name="Icon">null, пока он не готов, и у системных звуков.</param>
/// <param name="Level">Место на такой же шкале, как у общей громкости, 0..1.</param>
public sealed record MixerItem(string Id, string Name, Picture? Icon, float Level, bool IsMuted);

/// <summary>Громкость каждой программы отдельно: то же, что в микшере Windows.</summary>
public interface IMixerService
{
    /// <summary>Пусто, пока за микшером не следят.</summary>
    IReadOnlyList<MixerItem> Items { get; }
    /// <summary>Windows уже ответила, и если строк нет, то не звучит действительно никто.</summary>
    bool IsReady { get; }
    event Action? Changed;

    /// <summary>Страницу звука открыли или закрыли. Пока она открыта, строки сверяются с Windows, в остальное время служба ничего не держит.</summary>
    void Watch(bool isOn);
    /// <summary>Ставит громкость 0..1 и включает звук, если он был выключен. Пока ползунок ведут мышью, вызывается десятки раз в секунду.</summary>
    void SetLevel(string id, float level);
    void ToggleMute(string id);
    /// <summary>Возвращает всем программам полную громкость.</summary>
    void Reset();
}

/// <summary>Способ, которым звук в наушниках делают объёмным: Windows Sonic есть в самой Windows, остальные ставят отдельно.</summary>
public readonly record struct SpatialFormat(string Id, string Name);

/// <summary>Пространственный звук.</summary>
public interface ISpatialService
{
    /// <summary>Что умеет нынешнее устройство. Пусто, если ничего или если его ещё не спрашивали.</summary>
    IReadOnlyList<SpatialFormat> Items { get; }
    /// <summary>Что включено; пусто — ничего.</summary>
    string Current { get; }
    event Action? Changed;

    /// <param name="device">Устройство вывода, см. <see cref="SoundDevice"/>.</param>
    void Load(string device);
    /// <param name="format">Пусто — выключить.</param>
    void Choose(string format);
}

/// <summary>Что можно сделать с найденным.</summary>
public enum FoundAction { Open, Elevate, Reveal, CopyPath, Pin, Unpin }

/// <summary>Поиск по программам, параметрам и файлам.</summary>
public interface ISearchService
{
    /// <summary>Найденное по последнему вопросу, лучшее первым, а пока вопроса нет — недавнее.</summary>
    IReadOnlyList<Found> Items { get; }
    /// <summary>Ответ ещё дополнится.</summary>
    bool IsBusy { get; }
    /// <summary>Есть недавнее, которое можно забыть.</summary>
    bool HasRecent { get; }
    event Action? Changed;

    /// <summary>Поиск открыли: пора готовиться. Пока он закрыт, служба ничего не держит.</summary>
    void Open();
    void Close();
    /// <summary>Вызывается на каждую букву; ответ на прежний вопрос после этого не приходит.</summary>
    /// <param name="text">Пусто — показать недавнее.</param>
    void Ask(string text, SearchSection section);
    /// <param name="side">Сторона в точках.</param>
    /// <returns>null, если картинки ещё нет; когда появится, об этом сообщат.</returns>
    Picture? PictureOf(Found item, int side);
    void Run(Found item, FoundAction action);
    /// <summary>Есть ли в этом разделе что-нибудь из найденного.</summary>
    bool Has(SearchSection section);
    /// <summary>Закреплена ли программа на панели.</summary>
    bool IsPinned(Found app);
    /// <summary>Убирает из недавнего.</summary>
    /// <param name="item">null — всё.</param>
    void Forget(Found? item);
}

/// <summary>Меню «Пуск»: закреплённое, все программы и то, что делают с самим компьютером.</summary>
public interface IStartService
{
    /// <summary>Закреплённые, в своём порядке. Когда он меняется, это уже другой список.</summary>
    IReadOnlyList<Found> Pins { get; }
    /// <summary>Все программы по папкам, а в них по буквам; пусто, пока их не прочитали. Когда что-то меняется, это уже другой список.</summary>
    IReadOnlyList<StartGroup> Programs { get; }
    /// <summary>Сами папки. Меняют их через <see cref="Sort"/>.</summary>
    StartFolders Folders { get; }
    event Action? Changed;

    /// <summary>«Пуск» открыли. Поиск к этому времени уже открыт: программы читает его помощник, и картинки тоже его.</summary>
    /// <param name="rowSide">Стороны значков в точках: в общем списке и у закреплённых.</param>
    void Open(int rowSide, int tileSide);
    /// <summary>Панель появилась: самое время приготовить всё для первого раза.</summary>
    void Prepare(int rowSide, int tileSide);
    /// <summary>Закрывают его раньше поиска.</summary>
    void Close();

    bool IsPinned(Found item);
    void Pin(Found item);
    void Unpin(Found item);
    /// <param name="place">Каким по счёту.</param>
    void Move(Found item, int place);
    /// <summary>Меняет папки, запоминает это и раскладывает программы заново.</summary>
    /// <param name="change">Отвечает, изменилось ли что-то.</param>
    void Sort(Func<StartFolders, bool> change);

    StartUser User { get; }
    /// <summary>Картинка его учётной записи; null, если он её не выбирал или её ещё рисуют.</summary>
    Picture? Face { get; }
    bool CanLock { get; }
    bool CanSignOut { get; }
    /// <summary>Что можно сделать с компьютером: сна у него может и не быть, а обновления ждут не всегда.</summary>
    IReadOnlyList<PowerAction> Powers { get; }
    /// <summary>Работает ли на этом компьютере кто-то ещё.</summary>
    bool HasOthers { get; }
    /// <param name="evenOthers">Выключить, даже если у него что-то не сохранено.</param>
    void Do(PowerAction action, bool evenOthers);
    /// <summary>false — это часть самой Windows.</summary>
    bool CanUninstall(Found item);
    /// <summary>Страница, на которой программы удаляют.</summary>
    void OpenUninstall();
    /// <summary>Страница учётной записи.</summary>
    void OpenAccount();
}

/// <summary>Клавиши, которыми Windows открывает свои «Пуск» и поиск, а панель — свои.</summary>
public interface IWinKeys
{
    /// <summary>Хочет ли этого человек.</summary>
    bool IsOn { set; }
    event Action<WinWish>? Pressed;
    /// <summary>Ставит ловушку заново: Windows могла её снять, и сообщать об этом она не станет.</summary>
    void Renew();
    /// <summary>Окна «Пуска» и поиска самой Windows; 0, если таких ещё нет. Если какое-то из них всё же откроется, вместо него попросят своё.</summary>
    void Watch(nint start, nint search);
}

/// <summary>«Не беспокоить» самой Windows: с ним молчит и она, и остров.</summary>
public interface IQuietService
{
    /// <summary>null, если Windows об этом не говорит или её ещё не спрашивали.</summary>
    bool? IsOn { get; }
    event Action? Changed;

    /// <summary>О переменах Windows не сообщает: спрашивают, когда вот-вот откроют карточку.</summary>
    void Load();
    void Set(bool isOn);
}

public interface IInputLanguage
{
    /// <summary>«РУ»; null, если раскладка одна и показывать нечего.</summary>
    string? Name { get; }
    event Action? Changed;
    /// <summary>Раскладку только что попросили сменить.</summary>
    void Refresh();
}

/// <summary>То, что панель просит у самой Windows.</summary>
public interface IDockActions
{
    /// <summary>Меню по правому щелчку на «Пуске».</summary>
    void OpenStartMenu();
    /// <summary>Список сетей самой Windows: ей, в отличие от остальных, разрешение на местоположение не нужно.</summary>
    void OpenNetworks();
    void NextLanguage();
    /// <summary>Представление задач: все окна и рабочие столы разом.</summary>
    void OpenTaskView();
    /// <summary>Доска мини-приложений.</summary>
    void OpenWidgets();
    /// <summary>То, что плитка не включает, а открывает: трансляция, проецирование, субтитры, снимок экрана. Окошко появляется то же, что и от клавиш Windows.</summary>
    void Open(QuickItem item);
    void ShowDesktop();
    void OpenTaskManager();
    /// <param name="page">Страница «Параметров», например «dateandtime».</param>
    void OpenWindowsSettings(string page);
}
