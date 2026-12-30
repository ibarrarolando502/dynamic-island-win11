using Island.Core;
using Island.Core.Dock;
using Island.Interop;
using Island.Services;
using Island.Settings;

namespace Island.Dock;

/// <summary>
/// Меню «Пуск». Программы читает и рисует помощник поиска: карточка у них общая, и он уже наготове. Пока он просыпается, видно то, что запомнено в файле, см. <see cref="StartFile"/>.
/// </summary>
sealed class StartService : IStartService, IDisposable
{
    /// <summary>Столько дней значки берутся из файла без вопросов: программа могла обновиться и сменить свой.</summary>
    const double Fresh = 3;

    readonly SearchService _search;
    readonly IDockApps _apps;
    readonly AppSettings _settings = new();
    readonly StartPins _pins;
    readonly HashSet<string> _known = new(StringComparer.OrdinalIgnoreCase); // чем запускаются программы, которые есть
    IReadOnlyList<Found> _all = [];
    Found? _face; // картинка учётной записи: рисуют и помнят её вместе со значками
    (int Row, int Tile) _sides;
    DateTime _drawnAt;
    readonly Queue<(Found Item, int Side)> _later = []; // значки, до которых ещё не долистали
    bool _isAgain; // их рисуют заново: прежние устарели
    bool _isOpen, _isPreparing, _isStale, _isAskingUser; // _isStale — файл пора переписать

    /// <param name="apps">Закреплённые на панели: они обновляются вместе со всеми.</param>
    public StartService(SearchService search, IDockApps apps)
    {
        (_search, _apps) = (search, apps);
        _pins = new(_settings.StartPins);
        Pins = _pins.Items.ToArray();
        Folders = new(_settings.StartFolders);
        search.StartTold += Take;
        search.Drawn += OnDrawn;
        search.Restarted += OnRestarted;
    }

    public IReadOnlyList<Found> Pins { get; private set; }
    public IReadOnlyList<StartGroup> Programs { get; private set; } = [];
    public StartFolders Folders { get; }
    public event Action? Changed;

    // ---- Карточка ----

    public void Open(int rowSide, int tileSide)
    {
        bool isReady = _isPreparing && _all.Count > 0 && _sides == (rowSide, tileSide); // программы уже названы, и часть значков нарисована
        (_isOpen, _isPreparing, _sides) = (true, false, (rowSide, tileSide));
        _search.Cool(); // теперь помощника держит карточка
        AskUser();
        if (isReady)
        {
            Feed();
            return;
        }
        _later.Clear();
        (_isStale, _isAgain) = (false, false); // не устарели ли значки, решат, когда придёт список
        if (StartFile.Load(rowSide) is { } file)
        {
            _search.Fill(file.Pictures);
            _drawnAt = file.At;
            Show(file.Programs);
        }
        _search.AskStart(withPins: true);
    }

    /// <summary>Панель только что появилась, а файла может ещё не быть. Пусть «Пуск» и в первый раз откроется сразу целиком.</summary>
    public void Prepare(int rowSide, int tileSide)
    {
        AskUser();
        if (_isOpen || _isPreparing || _settings.StartSeen is not null && StartFile.Has(rowSide)) return;
        (_isPreparing, _isStale, _sides) = (true, true, (rowSide, tileSide));
        _search.Warm();
        _search.AskStart(withPins: true);
    }

    /// <summary>Вызывается раньше, чем закроется поиск: рисунки ещё у него.</summary>
    public void Close()
    {
        if (!_isOpen) return;
        _isOpen = false;
        Save();
        Forget();
    }

    void Save()
    {
        if (_isStale && _all.Count > 0)
        {
            Dictionary<string, Picture> pictures = new(StringComparer.OrdinalIgnoreCase);
            foreach (var (item, side) in Wanted) if (_search.DrawnOf(item, side) is { } picture) pictures[SearchService.KeyOf(item.Launch, side)] = picture;
            var content = new StartFile.Content([.. _all], pictures, _drawnAt == default ? DateTime.Now : _drawnAt);
            int rowSide = _sides.Row;
            Task.Run(() => StartFile.Save(content, rowSide));
        }
    }

    /// <summary>До следующего раза всё это лежит в файле.</summary>
    void Forget()
    {
        _later.Clear();
        _known.Clear();
        (_all, Programs) = ([], []);
    }

    /// <summary>Готовить больше нечего или некому.</summary>
    void EndPreparing()
    {
        _isPreparing = false;
        Forget();
        _search.Cool();
    }

    /// <summary>Все значки, какие «Пуску» могут понадобиться.</summary>
    IEnumerable<(Found Item, int Side)> Wanted => (_face is null ? [] : new[] { (_face, _sides.Tile) }).Concat(_pins.Items.Select(its => (its, _sides.Tile))).Concat(_all.Select(its => (its, _sides.Row)));

    /// <summary>Помощник прочитал меню «Пуск».</summary>
    /// <param name="pins">Закреплённые в самой Windows, если о них спрашивали.</param>
    void Take(IReadOnlyList<Found> programs, IReadOnlyList<Found>? pins)
    {
        // Сразу после входа Windows знает ещё не все программы. Верно пока то, что запомнено, а учиться на таком списке нельзя: чего в нём нет, то сочли бы удалённым.
        if (Setup.SignIn.CalmIn > 0)
        {
            if (!_isOpen) return;
            if (_all.Count == 0) Show(programs);
            FeedAll();
            return;
        }
        var before = Launches.Of(_all);
        bool isRenewed = _pins.Renew(programs, before); // раньше сверки: в Windows обновившаяся программа стоит уже под новым именем и закрепилась бы второй раз
        if (pins is not null) Meet(pins, programs, before);
        if (isRenewed) Remember();
        if (Folders.Renew(programs, before)) _settings.StartFolders = Folders.Lines;
        _apps.Renew(programs, before);
        if (!_isOpen && !_isPreparing) return;
        if (programs.Count == 0) // так отвечают, когда меню «Пуск» прочитать не вышло
        {
            if (_isPreparing) EndPreparing();
            return;
        }
        if (!_all.SequenceEqual(programs))
        {
            _isStale = true;
            Show(programs);
        }
        _isAgain = _drawnAt != default && (DateTime.Now - _drawnAt).TotalDays > Fresh;
        FeedAll();
    }

    /// <summary>В «Пуске» самой Windows что-то закрепили или открепили: закрепится и открепится и здесь.</summary>
    /// <param name="programs">Все программы. Той, которая как раз обновляется, среди них на минуту нет, и в закреплённых Windows тоже: это не значит, что её открепили.</param>
    /// <param name="before">Чем запускали всё, что было в прошлый раз.</param>
    void Meet(IReadOnlyList<Found> windows, IReadOnlyList<Found> programs, HashSet<string> before)
    {
        if (windows.Count == 0) return;
        var alive = Launches.Of(programs);
        string[]? seen = _settings.StartSeen?.Select(its => alive.Contains(its) ? its : Launches.Heir(its, programs, before)?.Launch ?? its).ToArray(); // обновилась и та, которую открепили только здесь: под новым именем она не новая
        string[] now = [.. windows.Select(its => its.Launch), .. (seen ?? []).Where(its => !alive.Contains(its))];
        var (added, removed) = PinnedDiff.Between(seen, now);
        if (added.Length == 0 && removed.Length == 0) return;
        foreach (var its in _pins.Items.Where(its => removed.Contains(its.Launch, StringComparer.OrdinalIgnoreCase)).ToArray()) _pins.Remove(its);
        foreach (string launch in added) _pins.Add(windows.First(its => its.Launch == launch));
        _settings.StartSeen = now;
        _isStale = true;
        Log.Write("пуск", $"из меню Windows: прибавилось {added.Length}, убавилось {removed.Length}");
        Remember();
    }

    void FeedAll()
    {
        _later.Clear();
        foreach (var its in Wanted) _later.Enqueue(its);
        Feed();
    }

    void OnRestarted(bool isAlive)
    {
        if (!isAlive)
        {
            if (_isAgain) SetDrawn(); // обновить значки не вышло: иначе он каждый раз падал бы на том же
            if (_isPreparing) EndPreparing();
            return;
        }
        if (!_isOpen && !_isPreparing || _all.Count == 0) return; // список программ он назовёт и сам
        if (_isAgain) Feed(); // дальше по очереди: того, на чём упал прежний, в ней уже нет
        else FeedAll();
    }

    void SetDrawn() => (_isAgain, _drawnAt, _isStale) = (false, DateTime.Now, true);

    void OnDrawn(string key, bool isDrawn)
    {
        if (!_isOpen && !_isPreparing) return;
        _isStale |= isDrawn && Wanted.Any(its => SearchService.KeyOf(its.Item.Launch, its.Side).Equals(key, StringComparison.OrdinalIgnoreCase)); // остальное нарисовано для поиска
        Feed();
    }

    /// <summary>Просит следующие значки, когда помощник почти свободен.</summary>
    void Feed()
    {
        const int few = 3;
        while (_search.Pending < few && _later.TryDequeue(out var its)) _search.Draw(its.Item, its.Side, _isAgain);
        if (_later.Count > 0 || _search.Pending > 0 || _all.Count == 0) return; // без программ готовить ещё нечего: ответили о картинке для поиска
        if (_isAgain) SetDrawn();
        if (!_isPreparing) return;
        Save();
        EndPreparing();
        Log.Write("пуск", $"программы и значки готовы");
    }

    void Show(IReadOnlyList<Found> programs)
    {
        (_all, Programs) = (programs, Folders.Sort(programs));
        _known.Clear();
        foreach (var its in programs) _known.Add(its.Launch);
        ShowPins();
    }

    /// <summary>Закреплённую программу могли удалить. Место за ней остаётся: при обновлении программы на минуту пропадают и возвращаются.</summary>
    void ShowPins()
    {
        Pins = [.. _pins.Items.Where(its => _known.Count == 0 || _known.Contains(its.Launch))]; // новый список: по нему карточка и видит, что пора переставить
        Changed?.Invoke();
    }

    // ---- Закреплённые ----

    public bool IsPinned(Found item) => _pins.Has(item);

    public void Pin(Found item)
    {
        if (!_pins.Add(item)) return;
        _isStale = true;
        Remember();
    }

    public void Unpin(Found item)
    {
        if (_pins.Remove(item)) Remember();
    }

    public void Move(Found item, int place)
    {
        if (place < 0 || place >= Pins.Count || !_pins.Move(item, _pins.IndexOf(Pins[place]))) return; // место названо среди видимых
        Remember();
    }

    void Remember()
    {
        _settings.StartPins = _pins.Lines;
        ShowPins();
    }

    // ---- Папки ----

    public void Sort(Func<StartFolders, bool> change)
    {
        if (!change(Folders)) return;
        _settings.StartFolders = Folders.Lines;
        Programs = Folders.Sort(_all);
        Changed?.Invoke();
    }

    // ---- Компьютер ----

    public StartUser User { get; private set; } = new(Environment.UserName, null);
    public Picture? Face => _face is null ? null : _search.DrawnOf(_face, _sides.Tile);

    async void AskUser()
    {
        string picture = Account.Picture; // его меняют в любой день, а спросить об этом недорого
        _face = picture.Length > 0 ? new(FoundKind.Picture, "", picture) : null;
        if (_isAskingUser) return;
        _isAskingUser = true;
        var user = await Task.Run(Account.Read);
        _isAskingUser = false;
        if (user.Name.Length == 0) user = user with { Name = User.Name }; // сервер не ответил: остаётся то, что знали
        if (user == User) return;
        User = user;
        Changed?.Invoke();
    }

    public IReadOnlyList<PowerAction> Powers => PowerControl.Actions;
    public bool CanLock => PowerControl.CanLock;
    public bool CanSignOut => PowerControl.CanSignOut;

    public bool HasOthers => PowerControl.HasOthers;

    public void Do(PowerAction action, bool evenOthers)
    {
        Log.Write("пуск", $"{action}");
        Task.Run(() => PowerControl.Do(action, evenOthers));
    }

    /// <summary>Частей самой Windows на странице удаления нет.</summary>
    public bool CanUninstall(Found item)
    {
        string id = AppCategories.NameOf(item.Launch);
        if (!AppCategories.IsFromStore(id)) return !AppCategories.IsPart(id, item.Path) && (item.Path.Length > 0 || !AppCategories.IsMade(id));
        return !id.StartsWith("Microsoft.SecHealthUI_", StringComparison.OrdinalIgnoreCase) && !AppCategories.IsInside(Packages.FolderOf(id[..id.IndexOf('!')]) ?? "");
    }

    public void OpenUninstall() => Explorer.Run("ms-settings:appsfeatures", null, null);
    public void OpenAccount() => Explorer.Run("ms-settings:yourinfo", null, null);

    public void Dispose()
    {
        _search.StartTold -= Take;
        _search.Drawn -= OnDrawn;
        _search.Restarted -= OnRestarted;
    }
}
