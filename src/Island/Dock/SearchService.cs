using System.Text;
using System.Threading.Channels;
using Island.Core;
using Island.Core.Dock;
using Island.Interop;
using Island.Services;
using Island.Settings;
using Island.Shell;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.UI.Shell;

namespace Island.Dock;

/// <summary>
/// Поиск по программам, параметрам Windows и файлам. Знает о них всё помощник, см. <see cref="SearchHelper"/>: он просыпается вместе с карточкой, отвечает по мере набора и завершается вскоре после того, как её закрыли.
/// Самому острову остаются только видимые строки и их картинки.
/// </summary>
sealed class SearchService : ISearchService, IDisposable
{
    const double Never = double.PositiveInfinity;
    /// <summary>Столько секунд помощник ещё ждёт после закрытия: поиск часто открывают снова. И столько дают ему на ответ, прежде чем завести другого.</summary>
    const double Rest = 20, Patience = 6;
    /// <summary>А столько — на список программ: сразу после входа в Windows диск занят не только этим.</summary>
    const double StartPatience = 25;
    /// <summary>Столько раз подряд его заводят заново, пока карточка открыта.</summary>
    const int MostFailures = 3;

    readonly SynchronizationContext _ui = SynchronizationContext.Current!;
    readonly MessageLoop _loop;
    readonly MessageLoop.Alarm _dismiss, _giveUp;
    readonly AppSettings _settings = new();
    readonly SearchHistory _history;
    readonly UsedPrograms _used;
    readonly IDockApps _apps;
    readonly Dictionary<string, Picture?> _pictures = new(StringComparer.OrdinalIgnoreCase); // null — уже спросили
    readonly HashSet<string> _undrawn = new(StringComparer.OrdinalIgnoreCase); // спросили, но ещё не ответили
    bool? _startAsked; // «Пуск» ждёт программ; true — вместе с закреплёнными
    string _drawing = ""; // над чем помощник сейчас трудится
    Channel<Action<BinaryWriter>>? _questions; // то, что ещё не сказано помощнику
    int _asked, _session, _failures;
    SearchHelper.FoundAnswer? _answer; // последний ответ целиком: из него отбирают раздел
    string _text = "";
    SearchSection _section;
    bool _isOpen, _isDisposed, _wasEnglish, _isFilling, _isWarm;

    /// <param name="apps">Программы на панели: закрытые попадают в недавнее.</param>
    public SearchService(MessageLoop loop, IDockApps apps)
    {
        (_loop, _apps) = (loop, apps);
        _history = new(_settings.SearchHistory);
        _used = new(_settings.RecentPrograms);
        apps.Changed += Look;
        _dismiss = loop.CreateAlarm(_ => Dismiss());
        _giveUp = loop.CreateAlarm(_ =>
        {
            Log.Write("поиск", $"помощник не ответил{(_answer is null ? "" : " о файлах")}");
            Dismiss();
            Recover(isStuck: true);
        });
    }

    /// <summary>Помощник прочитал программы для «Пуска» и, если просили, закреплённое в самой Windows.</summary>
    public event Action<IReadOnlyList<Found>, IReadOnlyList<Found>?>? StartTold;
    /// <summary>Ответил о картинке, см. <see cref="KeyOf"/>. false — её у этой программы не бывает.</summary>
    public event Action<string, bool>? Drawn;
    /// <summary>Помощник пропал, и вместо него будет другой. false — больше заводить не станут.</summary>
    public event Action<bool>? Restarted;
    /// <summary>Сколько картинок ещё не нарисовано. Последнюю просьбу помощник выполняет первой, поэтому то, что нужно лишь когда-нибудь, просят понемногу.</summary>
    public int Pending => _undrawn.Count;

    public IReadOnlyList<Found> Items { get; private set; } = [];
    public bool IsBusy { get; private set; }
    public event Action? Changed;

    // ---- Карточка ----

    public void Open()
    {
        (_isOpen, _dismiss.Due, _failures) = (true, Never, 0);
        if (_wasEnglish != IsEnglish) Dismiss(); // тот говорит на прежнем языке
        if (_questions is null) Start();
        AskRecent();
        Ask("", SearchSection.All);
    }

    public void Close()
    {
        if (!_isOpen) return;
        (_isOpen, _giveUp.Due) = (false, _isWarm ? StartDue : Never);
        (Items, IsBusy, _answer) = ([], false, null);
        _asked++; // ответы, которые ещё в пути, уже ни к чему
        if (_isWarm) return; // помощник ещё готовит «Пуск»
        _dismiss.Due = Clock.Now + Rest;
        ForgetPictures();
    }

    void ForgetPictures()
    {
        _startAsked = null;
        _pictures.Clear();
        _undrawn.Clear();
    }

    public void Ask(string text, SearchSection section)
    {
        if (_answer is { } answer && text == _text && text.Trim().Length > 0)
        {
            _section = section; // раздел сменили, а найденное то же
            Show(answer);
            return;
        }
        (_text, _section, _answer) = (text, section, null);
        _asked++;
        if (text.Trim().Length == 0)
        {
            (Items, IsBusy, _giveUp.Due) = (_history.With(_used.Closed), false, StartDue);
            Changed?.Invoke();
            return;
        }
        IsBusy = true;
        AskHelper();
    }

    void AskHelper()
    {
        var (number, text) = (_asked, _text);
        _giveUp.Due = Clock.Now + Patience;
        Say(writer => SearchHelper.WriteQuestion(writer, number, text));
    }

    /// <summary>Помощника больше нет. Роняют и подвешивают его чаще всего чужие расширения, которые рисуют картинки, поэтому о том же спрашивают другого, а ту картинку, на которой прежний кончился, больше не просят.</summary>
    /// <param name="isStuck">Он не упал, а замолчал. Если программы и параметры он назвал, виноват указатель Windows, и ждать от него файлов второй раз незачем.</param>
    void Recover(bool isStuck)
    {
        if (!_isOpen && !_isWarm) return;
        bool isHopeless = _failures++ >= MostFailures;
        if (!isHopeless)
        {
            AskRecent();
            foreach (string key in _undrawn) if (key != _drawing && _pictures.GetValueOrDefault(key) is null) _pictures.Remove(key);
            _undrawn.Clear();
            if (_startAsked is not null) AskStart(withPins: false); // если дело в закреплённых, программы хотя бы придут
        }
        Restarted?.Invoke(!isHopeless);
        if (!IsBusy) Changed?.Invoke();
        else if (isHopeless || isStuck && _answer is not null) Show(_answer = _answer is { } answer ? answer with { IsLast = true } : new(_asked, IsLast: true, [])); // без ответа останется искать в интернете
        else AskHelper();
    }

    // ---- «Пуск» ----

    /// <summary>Будит помощника, хотя карточка закрыта, и держит его, пока не скажут <see cref="Cool"/>.</summary>
    public void Warm()
    {
        (_isWarm, _dismiss.Due, _failures) = (true, Never, 0);
        if (_questions is null) Start();
    }

    /// <summary>Больше он не нужен.</summary>
    public void Cool()
    {
        if (!_isWarm) return;
        _isWarm = false;
        if (_isOpen) return;
        Dismiss();
        ForgetPictures();
    }

    /// <summary>Докуда ждать программ, если их ждут.</summary>
    double StartDue => _startAsked is null ? Never : Clock.Now + StartPatience;

    public void AskStart(bool withPins)
    {
        _startAsked = withPins;
        if (_giveUp.Due == Never) _giveUp.Due = StartDue;
        Say(writer => SearchHelper.WriteStart(writer, withPins));
    }

    /// <summary>Картинки, которые «Пуск» помнит с прошлого раза.</summary>
    public void Fill(IEnumerable<KeyValuePair<string, Picture>> pictures)
    {
        foreach (var (key, picture) in pictures) _pictures[key] = picture;
    }

    /// <summary>Просит нарисовать заранее.</summary>
    /// <param name="isAgain">Даже если картинка уже есть: пока новой нет, видна прежняя.</param>
    public void Draw(Found item, int side, bool isAgain)
    {
        string key = KeyOf(item.Launch, side);
        if (_undrawn.Contains(key) || !isAgain && _pictures.ContainsKey(key)) return;
        _pictures.TryAdd(key, null);
        _undrawn.Add(key);
        Say(writer => SearchHelper.WritePicture(writer, side, item.Launch, isIcon: item.Kind == FoundKind.App));
    }

    public Picture? DrawnOf(Found item, int side) => _pictures.GetValueOrDefault(KeyOf(item.Launch, side));

    /// <summary>Список недавнего только начинается: пусть в нём сразу будет то, что помнит Windows.</summary>
    void AskRecent()
    {
        if (_isFilling = !_settings.IsRecentFilled) Say(SearchHelper.WriteRecent);
    }

    void Look()
    {
        if (_used.Look(_apps.Items, DateTime.Now, IsKept)) _settings.RecentPrograms = _used.Lines;
    }

    /// <summary>Окно есть, пусть его сейчас и не видно: оно на другом рабочем столе. От закрытой программы из магазина ещё какое-то время остаётся рамка, но уже пустая.</summary>
    static unsafe bool IsKept(nint window)
    {
        if (!PInvoke.IsWindowVisible((HWND)window)) return false; // и у того, которого нет, ответ такой же
        const int length = 32;
        char* name = stackalloc char[length];
        return new ReadOnlySpan<char>(name, PInvoke.GetClassName((HWND)window, name, length)) is not "ApplicationFrameWindow" || !PInvoke.FindWindowEx((HWND)window, default, "Windows.UI.Core.CoreWindow", null).IsNull;
    }

    /// <summary>Остров или сама Windows закрывается: с чем сейчас работают, то и станет недавним.</summary>
    public void Remember()
    {
        if (_used.Leave(DateTime.Now)) _settings.RecentPrograms = _used.Lines;
    }

    public bool HasRecent => !_history.IsEmpty || !_used.IsEmpty;
    public bool Has(SearchSection section) => IsBusy || _answer?.Items.Any(its => its.Item.IsIn(section)) == true;
    public bool IsPinned(Found app) => PinOf(app) is not null;
    /// <summary>В недавнем программа бывает названа и ярлыком, которым её запускает панель.</summary>
    DockApp? PinOf(Found app) => _apps.Items.FirstOrDefault(its => its.IsPinned && (its.Id.Equals(IdOf(app), StringComparison.OrdinalIgnoreCase) || its.Info.Launch.Equals(app.Launch, StringComparison.OrdinalIgnoreCase) || app.Path.Length > 0 && TaskbarPins.IsByPath(IdOf(app)) && its.Info.File.Equals(app.Path, StringComparison.OrdinalIgnoreCase)));
    static string IdOf(Found app) => app.Launch.StartsWith(SearchPrograms.Start, StringComparison.OrdinalIgnoreCase) ? app.Launch[SearchPrograms.Start.Length..] : app.Launch;

    public Picture? PictureOf(Found item, int side)
    {
        if (item.Kind is FoundKind.Web or FoundKind.Setting) return null;
        string key = KeyOf(item.Launch, side);
        if (_pictures.TryGetValue(key, out var picture)) return picture ?? IconOf(item);
        _pictures[key] = null;
        _undrawn.Add(key);
        Say(writer => SearchHelper.WritePicture(writer, side, item.Launch, isIcon: item.Kind == FoundKind.App));
        return IconOf(item);
    }

    public static string KeyOf(string launch, int side) => $"{side} {launch}";

    /// <summary>Значок с панели: он мельче, зато уже есть. Помощник просыпается треть секунды, и без него недавнее открывалось бы пустым.</summary>
    Picture? IconOf(Found item) => item.Kind == FoundKind.App ? _apps.Items.FirstOrDefault(app => app.Info.Launch == item.Launch || app.Info.Name == item.Name)?.Info.Icon : null;

    // ---- Помощник ----

    async void Start()
    {
        int session = ++_session;
        var questions = _questions = Channel.CreateUnbounded<Action<BinaryWriter>>();
        _wasEnglish = IsEnglish;
        await Task.Run(() => Talk(session, questions));
        if (_isDisposed || session != _session) return;
        Log.Write("поиск", $"помощник закончился сам"); // упал, или его оборвали
        (_questions, _giveUp.Due) = (null, Never);
        Recover(isStuck: false);
    }

    async Task Talk(int session, Channel<Action<BinaryWriter>> questions)
    {
        using var helper = Helper.Start(SearchHelper.Argument, hasInput: true);
        if (helper is null)
        {
            Log.Write("поиск", $"помощник не запустился");
            return;
        }
        var speaking = Task.Run(async () =>
        {
            using var writer = new BinaryWriter(helper.Input!, Encoding.UTF8);
            try
            {
                await foreach (var say in questions.Reader.ReadAllAsync())
                {
                    say(writer);
                    writer.Flush();
                }
            }
            catch (IOException) { } // его уже нет
        }); // вход закрывается, и помощник завершается сам
        try
        {
            var reader = new BinaryReader(helper.Output, Encoding.UTF8);
            while (true)
            {
                switch (SearchHelper.Read(reader))
                {
                    case SearchHelper.FoundAnswer found: _ui.Post(_ => Take(session, found), null); break;
                    case SearchHelper.StartAnswer start: _ui.Post(_ => Take(session, start), null); break;
                    case SearchHelper.PictureAnswer picture: _ui.Post(_ => Take(session, picture), null); break;
                    case SearchHelper.DrawingAnswer drawing: _ui.Post(_ => { if (!IsStale(session)) _drawing = KeyOf(drawing.Launch, drawing.Side); }, null); break;
                }
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException) { } // помощник закончил
        questions.Writer.TryComplete(); // говорить больше не с кем
        await speaking;
    }

    void Say(Action<BinaryWriter> say)
    {
        if (_questions is null) Start();
        _questions!.Writer.TryWrite(say);
    }

    void Dismiss()
    {
        _dismiss.Due = _giveUp.Due = Never;
        _session++;
        _questions?.Writer.TryComplete();
        _questions = null;
    }

    bool IsStale(int session) => _isDisposed || session != _session || !_isOpen && !_isWarm;

    void Take(int session, SearchHelper.FoundAnswer answer)
    {
        if (answer.Number == SearchHelper.Recent)
        {
            if (!_isFilling || _isDisposed) return; // пока спрашивали, список успели очистить
            _isFilling = false;
            _used.Fill(answer.Items.Select(its => its.Item));
            (_settings.RecentPrograms, _settings.IsRecentFilled) = (_used.Lines, answer.Items.Length > 0); // пустой ответ — это, скорее, неудача
            if (_isOpen && _text.Trim().Length == 0) Ask("", _section);
            return;
        }
        if (IsStale(session) || answer.Number != _asked) return;
        (_giveUp.Due, _answer) = (answer.IsLast ? Never : Clock.Now + Patience, answer);
        if (answer.IsLast) _failures = 0;
        Show(answer);
    }

    void Show(SearchHelper.FoundAnswer answer)
    {
        var found = SearchList.Arrange(answer.Items, _section, DateTime.Now);
        (Items, IsBusy) = (_section == SearchSection.All ? [.. found, new(FoundKind.Web, _text.Trim(), _text.Trim())] : found, !answer.IsLast);
        Changed?.Invoke();
    }

    void Take(int session, SearchHelper.StartAnswer answer)
    {
        if (_isDisposed || session != _session || _startAsked is null) return;
        _startAsked = null;
        if (!IsBusy) _giveUp.Due = Never;
        StartTold?.Invoke(answer.Programs, answer.Pins);
    }

    void Take(int session, SearchHelper.PictureAnswer answer)
    {
        if (IsStale(session)) return;
        string key = KeyOf(answer.Launch, answer.Side);
        if (answer.Picture is not null || _pictures.GetValueOrDefault(key) is null) _pictures[key] = answer.Picture;
        _undrawn.Remove(key);
        Drawn?.Invoke(key, answer.Picture is not null);
        if (answer.Picture is not null) Changed?.Invoke();
    }

    // ---- Что с найденным делают ----

    public void Run(Found item, FoundAction action)
    {
        Log.Write("поиск", $"{action}: {item.Kind}");
        PInvoke.AllowSetForegroundWindow(uint.MaxValue); // клавиатуру прежнему окну карточка уже вернула, а вперёд должно выйти новое
        switch (action)
        {
            case FoundAction.Open when item.Kind == FoundKind.Web:
                Explorer.Run($"https://www.google.com/search?q={Uri.EscapeDataString(item.Launch)}", null, null);
                break;
            case FoundAction.Open when item.Kind == FoundKind.Setting: OpenSetting(item.Launch); break;
            case FoundAction.Open:
                Explorer.Run(item.Launch, null, FolderOf(item.Launch));
                break;
            case FoundAction.Elevate: Explorer.Run(item.Launch, null, null, isElevated: true); break;
            case FoundAction.Reveal: Explorer.Reveal(item.Path); break;
            case FoundAction.Unpin when PinOf(item) is { } pinned: _apps.Pin(pinned, false); break;
            case FoundAction.Pin when PinOf(item) is null: _apps.Pin(new(new(IdOf(item), item.Name, item.Launch, null), false, []), true, TaskbarPins.IsByPath(IdOf(item)) ? item.Path : ""); break;
            case FoundAction.CopyPath: return; // это делает сама карточка: буфер обмена нужен её окну
        }
        if (action is not (FoundAction.Open or FoundAction.Elevate) || item.Kind == FoundKind.Web) return;
        _history.Add(item, DateTime.Now);
        _settings.SearchHistory = _history.Lines;
    }

    /// <summary>В какой папке начинает работу то, что открыли: в своей, а средства Windows, как и из окна «Выполнить», — в папке пользователя.</summary>
    static string? FolderOf(string launch) =>
        !Path.IsPathFullyQualified(launch) ? null
        : launch.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows) + '\\', StringComparison.OrdinalIgnoreCase) ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) : Path.GetDirectoryName(launch);

    /// <param name="launch">См. <see cref="SearchSettings"/>.</param>
    static void OpenSetting(string launch)
    {
        if (launch.StartsWith("page=", StringComparison.Ordinal)) Task.Run(() => OpenPage(launch));
        else if (launch.IndexOf(".exe ", StringComparison.OrdinalIgnoreCase) is > 0 and var at) Explorer.Run(launch[..(at + 4)], launch[(at + 5)..], null);
        else Explorer.Run(launch, null, null);
    }

    /// <summary>Адреса «ms-settings:» есть только у страниц, а эти слова приводят и к отдельному переключателю на странице. Так «Параметры» открывают и сам поиск Windows, и браузеры, когда просят сделать их главными.</summary>
    static unsafe void OpenPage(string page)
    {
        const string settings = "windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel";
        if (PInvoke.CoCreateInstance(new Guid("45ba127d-10a8-46ea-8ab7-56ea9078943c"), null, CLSCTX.CLSCTX_LOCAL_SERVER, out IApplicationActivationManager* manager).Failed) return;
        PInvoke.CoAllowSetForegroundWindow((IUnknown*)manager, null);
        uint process;
        try
        {
            fixed (char* app = settings, words = page) manager->ActivateApplication(app, words, ACTIVATEOPTIONS.AO_NONE, &process);
        }
        catch (System.Runtime.InteropServices.COMException e) { Log.Write("поиск", $"страница параметров не открылась: {Log.Code(e)}"); }
        manager->Release();
    }

    public void Forget(Found? item)
    {
        if (item is null)
        {
            _history.Clear();
            _used.Clear();
        }
        else
        {
            _history.Remove(item);
            _used.Remove(item);
        }
        _isFilling = false;
        (_settings.SearchHistory, _settings.RecentPrograms, _settings.IsRecentFilled) = (_history.Lines, _used.Lines, true);
        if (_text.Trim().Length == 0) Ask("", _section);
    }

    public void Dispose()
    {
        _isDisposed = true;
        _apps.Changed -= Look;
        Remember();
        Dismiss();
        _loop.Remove(_dismiss, _giveUp);
    }
}
