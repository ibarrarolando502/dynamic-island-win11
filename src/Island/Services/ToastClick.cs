using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Island.Core;
using Island.Interop;
using Island.Shell;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.System.Diagnostics.Debug;
using Windows.Win32.UI.Accessibility;

namespace Island.Services;

enum ClickResult : byte
{
    /// <summary>Помощник не справился.</summary>
    Failed,
    /// <summary>Нажато само окошко Windows, и уведомление она уберёт сама.</summary>
    Pressed,
    Opened,
    /// <summary>Открывать нечего: ни сайта, ни программы в меню «Пуск».</summary>
    Nothing,
}

/// <summary>
/// Щелчок по уведомлению ведёт туда же, куда привёл бы щелчок по окошку Windows: в тот самый чат. Слушатель уведомлений такого не умеет, поэтому способов несколько, от точного к грубому:
/// нажать на окошко, пока оно есть; повторить щелчок, пока уведомление лежит в центре уведомлений; найти открытую вкладку мессенджера и перейти в ней к чату; открыть сайт или программу.
/// Делает всё это помощник: специальные возможности, база и чужие приёмники заняли бы в самом острове место навсегда.
/// </summary>
static class ToastClick
{
    /// <summary>Параметр, с которым запускается помощник. О самом уведомлении ему говорят через канал: командную строку видят и другие программы.</summary>
    public const string Argument = "--open-toast";

    /// <summary>Дольше ждать нельзя: значит, зависла чужая программа.</summary>
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);
    /// <summary>За столько миллисекунд программа, принявшая щелчок, успевает выйти вперёд.</summary>
    const int AnswerTime = 1500;
    /// <summary>А за столько откликается закрытая: Windows сначала её запускает. Дольше остров ответа не ждёт.</summary>
    const int StartTime = 4000;
    /// <summary>Но на медленном компьютере она запускается и дольше, и столько помощник ещё ждёт её сам. Больше нельзя: пока он жив, остров не обновить, а обновляется тот через полминуты после последнего движения мыши.</summary>
    const int LateTime = 25000;
    /// <summary>Если же она отказалась, открывать её самому острову стоит, только пока о щелчке ещё помнят: позже человек занят другим.</summary>
    const int FreshTime = 12000;
    /// <summary>За столько миллисекунд только что запущенная программа успевает показать своё первое окно.</summary>
    const int ColdTime = 8000;
    /// <summary>А браузер на медленном компьютере или сразу после включения — и за столько. Откроешь сайт раньше сам — и вкладок будет две.</summary>
    const int SlowTime = 16000;

    /// <summary>Обрывает помощника, если тот завис.</summary>
    static Timer? s_patience;

    /// <summary>Щелчок уже передан или вкладка уже на виду. Что бы ни случилось после, открывать то же ещё раз нельзя.</summary>
    static volatile bool s_isDone;

    /// <summary>То, что помощник доделывает, когда остров свой ответ уже получил.</summary>
    static Action? s_rest;

    /// <param name="Id">Номер в центре уведомлений; 0, если его там уже нет.</param>
    /// <param name="CanPress">Окошко на экране, скорее всего, его или о том же самом.</param>
    /// <param name="Text">Само сообщение. Писем под одним заголовком бывает несколько, а Windows показывает их по одному: на экране может стоять ещё прежнее.</param>
    /// <param name="Talks">С кем на этом сайте переписываются.</param>
    sealed record Order(uint Id, bool CanPress, DateTime Time, string Title, string Text, string App, string Link, string Chat, string Profile, string[] Talks);

    /// <summary>Потоку интерфейса звать нельзя: бывает, что помощник работает и секунду, и две.</summary>
    /// <param name="notification">Уведомление, по которому щёлкнули.</param>
    /// <param name="id">Номер, под которым оно или другое о том же чате ещё лежит в центре уведомлений; 0, если такого нет.</param>
    /// <param name="isNewest">Новее с таким же заголовком нет, а окошко Windows узнают по нему.</param>
    /// <param name="talks">Заголовки последних уведомлений оттуда же: вкладка бывает названа именем открытого чата.</param>
    public static ClickResult Repeat(AppNotification notification, uint id, bool isNewest, string[] talks)
    {
        using var helper = Helper.Start(Argument, hasInput: true);
        if (helper is null) return ClickResult.Failed;
        try
        {
            using var writer = new BinaryWriter(helper.Input!, Encoding.UTF8);
            writer.Write(id);
            writer.Write(isNewest && notification.Title.Length > 0 && ToastWindow.IsAnyOnScreen);
            writer.Write(notification.Time.Ticks);
            foreach (string text in (ReadOnlySpan<string>)[notification.Title, notification.Text, notification.AppId, notification.Link, notification.Chat, notification.Profile]) writer.Write(text);
            writer.Write(talks.Length);
            foreach (string talk in talks) writer.Write(talk);
        }
        catch (IOException) { return ClickResult.Failed; } // помощник не запустился как следует
        int answer = helper.Output.ReadByte();
        return answer < 0 ? ClickResult.Failed : (ClickResult)answer;
    }

    /// <summary>Вся работа помощника.</summary>
    public static void Serve()
    {
        Log.Start("помощник");
        PInvoke.SetErrorMode(THREAD_ERROR_MODE.SEM_FAILCRITICALERRORS | THREAD_ERROR_MODE.SEM_NOGPFAULTERRORBOX);
        using var output = Console.OpenStandardOutput();
        s_patience = new Timer(_ =>
        {
            if (s_isDone) output.WriteByte((byte)ClickResult.Opened);
            PInvoke.TerminateProcess(PInvoke.GetCurrentProcess(), 1);
        }, null, Patience, Timeout.InfiniteTimeSpan);
        var result = ClickResult.Failed;
        try
        {
            using var reader = new BinaryReader(Console.OpenStandardInput(), Encoding.UTF8);
            var its = new Order(reader.ReadUInt32(), reader.ReadBoolean(), new(reader.ReadInt64(), DateTimeKind.Utc), reader.ReadString(), reader.ReadString(), reader.ReadString(), reader.ReadString(), reader.ReadString(), reader.ReadString(), ReadAll(reader));
            result = Task.Run(() => Open(its)).GetAwaiter().GetResult(); // не в главном потоке: из однопоточной модели COM чужие окна отвечают вдвое медленнее
        }
        catch (Exception e) // чужая программа могла и закрыться; COM отвечает кодами, а CsWin32 превращает их в разные исключения
        {
            Log.Write("щелчок", $"не вышло: {Log.Code(e)}");
            if (s_isDone) result = ClickResult.Opened;
        }
        output.WriteByte((byte)result);
        if (s_rest is null) return;
        s_patience.Change(Timeout.Infinite, Timeout.Infinite);
        try { s_rest(); }
        catch (Exception e) { Log.Write("щелчок", $"доделать не вышло: {Log.Code(e)}"); } // чужая программа
    }

    static string[] ReadAll(BinaryReader reader)
    {
        var all = new string[Math.Clamp(reader.ReadInt32(), 0, 100)];
        for (int i = 0; i < all.Length; i++) all[i] = reader.ReadString();
        return all;
    }

    static ClickResult Open(Order its)
    {
        if (its.CanPress && Press(its.Title, its.Text))
        {
            Log.Write("щелчок", $"нажато окошко Windows");
            return ClickResult.Pressed;
        }
        var (sender, xml) = its.Id != 0 ? ToastBase.Find(its.Id) ?? ("", "") : ("", "");
        var content = xml.Length > 0 ? ToastContent.Read(xml) : null;
        var click = content is null ? null : BrowserToast.Read(content.Launch);
        Log.Write("щелчок", $"{its.App}: в центре уведомлений: {content is not null}, сайт: {its.Link.Length > 0 || click is not null}, чат известен: {ToastChat.IsAddress(its.Chat)}");
        bool isOpen = its.Link.Length > 0 || click is not null ? OpenSite(its, sender, content?.Launch ?? "", click) : OpenProgram(its, sender, content);
        return isOpen ? ClickResult.Opened : ClickResult.Nothing;
    }

    // ---- Окошко Windows ----

    /// <param name="text">Само сообщение; null — годится любое с таким заголовком.</param>
    static unsafe bool Press(string title, string? text)
    {
        if (ToastWindow.Find() is not { IsNull: false } window) return false;
        PInvoke.CoCreateInstance(typeof(CUIAutomation).GUID, null, CLSCTX.CLSCTX_INPROC_SERVER, out IUIAutomation* automation).ThrowOnFailure();
        IUIAutomationElement* view = null;
        var parts = new Dictionary<string, string>(); // что в нём написано
        try
        {
            var all = automation->ElementFromHandle(window)->FindAll(TreeScope.TreeScope_Descendants, automation->CreateTrueCondition());
            // Окошек бывает несколько, одно под другим. Идут они по порядку: само уведомление, а за ним его части.
            for (int i = 0; i <= all->Length; i++)
            {
                var element = i < all->Length ? all->GetElement(i) : null;
                string id = element is null ? "" : Text(element->CurrentAutomationId);
                if (element is not null && !id.EndsWith("ToastView"))
                {
                    parts[id] = NotificationService.OneLine(Text(element->CurrentName));
                    continue;
                }
                if (view is not null && IsIt())
                {
                    var pattern = view->GetCurrentPattern(UIA_PATTERN_ID.UIA_InvokePatternId);
                    if (pattern is null) return false;
                    pattern->QueryInterface(out IUIAutomationInvokePattern* button).ThrowOnFailure();
                    button->Invoke();
                    return true;
                }
                view = element;
                parts.Clear();
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException or InvalidOperationException or TimeoutException) { } // окошко как раз исчезло
        return false;

        bool IsIt() => parts.GetValueOrDefault("Title") == title && (text is null || parts.GetValueOrDefault("MessageText", "") == text);
    }

    static unsafe string Text(BSTR text)
    {
        string its = text.ToString() ?? "";
        Marshal.FreeBSTR((nint)text.Value);
        return its;
    }

    // ---- Сайты ----

    static bool OpenSite(Order its, string sender, string launch, BrowserToast? click)
    {
        // В самой строке сайт и чат названы точно, а в истории это бывает и догадка.
        string site = click?.Site ?? its.Link, chat = click is null ? its.Chat : ToastChat.Of(sender, launch);
        if (!ToastChat.IsAddress(chat)) chat = "";
        // Браузера может не быть в списке, а сайт бывает установлен как программа. Но своё окно они называют тем же именем, что и уведомление.
        string? program = ToastContent.BrowserOf(its.App) ?? BrowserWindow.ProgramOf(its.App) ?? (click is null ? null : ToastContent.BrowserOf(click.App));
        string address = chat.Length > 0 ? chat : site;
        // Там, где на сайт вошли, его и открывать; другой браузер — последнее средство.
        if (program is null)
        {
            // Где лежит такой браузер, знает его ярлык. Через меню «Пуск» он открылся бы пустым: адреса Windows ему не передаёт.
            string? file = ToastContent.IsBrowser(its.App) ? ToastReceiver.TargetOf(its.App) : null;
            return click is not null && ToastReceiver.Click(sender, launch) || file is not null && Start(StartOf(file, its.Profile, address)) || Launch(NotificationService.InStartMenu(its.App)) || Launch(address);
        }

        var browser = new Browser(program, click?.App ?? its.App, its.App, click?.Profile ?? its.Profile, its.Time);
        var target = new BrowserWindow.Target(site, chat, its.Talks);
        try
        {
            var windows = browser.Windows();
            // Vivaldi ни вкладок, ни адреса не показывает: остаётся верить, что щелчок дошёл.
            bool isSilent = windows.Count > 0 && windows.TrueForAll(window => window.IsSilent);
            // Щелчок достанется странице, только если браузер с тех пор не закрывали; служебный поток сайта ответит и так.
            bool canRepeat = click is not null && (!click.IsPage || browser.IsRunning && browser.StartedAt < its.Time);
            // Telegram свои уведомления убирает сам, едва на вкладку взглянут, поэтому к его чату ведёт адрес.
            if (canRepeat && (chat.Length == 0 || isSilent) && Repeat()) return true;
            if (BrowserWindow.Find(windows, target) is { } window)
            {
                // Адреса этого окна не сменить: сайт установлен как программа. Но пока уведомление живо, к чату перейдёт и сама страница.
                if (canRepeat && chat.Length > 0 && window.IsFixed && Repeat()) return true;
                s_isDone = true;
                window.Bring();
                bool isThere = chat.Length > 0 && window.Go(chat);
                Log.Write("щелчок", $"вкладка найдена, переход к чату: {isThere}");
                return true;
            }

            bool Repeat()
            {
                bool wasRunning = browser.IsRunning;
                if (!browser.Run([BrowserToast.Argument + BrowserToast.LineOf(launch)])) return false;
                s_isDone = wasRunning;
                bool isShown = isSilent || (wasRunning ? BrowserWindow.Await(windows, browser.Windows, target, click!.IsPage) : browser.Awaits());
                Log.Write("щелчок", $"щелчок передан браузеру, ответ есть: {isShown}");
                s_isDone = isShown;
                if (!isShown) windows = browser.Windows(); // ответить он мог и чуть позже
                return isShown;
            }
        }
        catch (Exception e) // окно как раз закрыли, браузер завис или запущен от имени администратора
        {
            Log.Write("щелчок", $"вкладки не посмотреть: {Log.Code(e)}");
            if (s_isDone) return true;
        }
        Log.Write("щелчок", $"сайт откроется в новой вкладке");
        return browser.Open(address) || Launch(NotificationService.InStartMenu(its.App)) || Launch(address);
    }

    /// <summary>Браузер, который прислал уведомление. С таким же файлом их может быть запущено и несколько.</summary>
    sealed class Browser
    {
        readonly string _program, _app, _sender, _profile;
        readonly DateTime _sentAt;
        uint[] _owners = [];
        string? _folder; // с профилями, если она не обычная: без неё запустился бы другой браузер, где человек никуда не вошёл
        string _file;    // а если он не запущен, просто имя: где он лежит, знает Windows

        /// <param name="program">Файл браузера.</param>
        /// <param name="app">Имя, под которым он известен Windows.</param>
        /// <param name="sender">Кто прислал уведомление: сам браузер или сайт, установленный из него как программа.</param>
        /// <param name="sentAt">Когда оно пришло.</param>
        public Browser(string program, string app, string sender, string profile, DateTime sentAt)
        {
            (_program, _app, _sender, _profile, _sentAt, _file) = (program, app, sender, profile, sentAt, program);
            Look();
        }

        public bool IsRunning => _owners.Length > 0;
        public DateTime StartedAt { get; private set; }

        /// <returns>Видно ли хоть одно его окно.</returns>
        bool Look()
        {
            var all = new List<(uint Id, bool IsShown, string? Folder, DateTime StartedAt)>();
            foreach (var its in BrowserWindow.Owners(_program))
            {
                if (BrowserToast.IsOther(its.App, _app)) continue;
                string[] words = WindowOwner.ArgumentsOf(its.Id);
                string? folder = FolderOf(words);
                // Невидимый и тот, которым управляет другая программа, — это робот: человек туда не заходит. Но порт с обычным номером открывают и в своём браузере, чтобы к нему подключаться.
                bool isRobot = Array.Exists(words, word => word.StartsWith("--headless")) || folder is not null && (!its.IsShown || Array.Exists(words, word => word.StartsWith("--enable-automation") || word.StartsWith("--remote-debugging-pipe") || word == "--remote-debugging-port=0"));
                if (!isRobot) all.Add((its.Id, its.IsShown, folder, StartOf(its.Id)));
            }
            // Чьё уведомление, из него самого не видно. Windows отдала бы щелчок браузеру с обычной папкой, а запущенный позже уведомления прислать его точно не мог.
            all = [.. all.OrderBy(its => its.Folder is not null).ThenBy(its => its.StartedAt > _sentAt)];
            if (all is [{ Folder: null }, ..]) all.RemoveAll(its => its.Folder is not null && its.StartedAt > _sentAt);
            _owners = [.. all.Select(its => its.Id)];
            if (all is not [var first, ..]) return false;
            (_folder, StartedAt, _file) = (first.Folder, first.StartedAt, WindowOwner.PathOf(first.Id) ?? _program);
            return all.Exists(its => its.IsShown);
        }

        static DateTime StartOf(uint id)
        {
            try
            {
                using var process = Process.GetProcessById((int)id);
                return process.StartTime.ToUniversalTime();
            }
            catch (Exception e) when (e is Win32Exception or ArgumentException or InvalidOperationException) { return DateTime.MaxValue; } // запущен от имени администратора или как раз закрылся
        }

        /// <summary>Его окна, как они есть сейчас.</summary>
        public List<BrowserWindow> Windows()
        {
            Look();
            return BrowserWindow.All(_owners, _program, _sender, _profile);
        }

        /// <summary>
        /// Щелчок передан закрытому браузеру. По такой строке он запускается, но окна сам не открывает: это дело служебного потока сайта, а поток может и промолчать.
        /// Тогда браузер тут же закрывается, а если ему велено жить и без окон, остаётся в фоне. Туда же Edge уходит с последним закрытым окном, и щелчок ему передают уже там.
        /// </summary>
        /// <returns>false, если окна не будет.</returns>
        public bool Awaits()
        {
            s_patience?.Change(Patience + TimeSpan.FromMilliseconds(SlowTime), Timeout.InfiniteTimeSpan);
            long start = Environment.TickCount64;
            for (long? silentAt = null; ; Thread.Sleep(50))
            {
                if (Look()) return true;
                if (s_started is { HasExited: true } && !IsRunning(_program)) return false;
                long now = Environment.TickCount64;
                // Щелчок уже у сайта, и окно он открыл бы вот-вот. Но если до этого места браузер добирался долго, то и дальше спешить не будет.
                if (silentAt is null && HasSites()) silentAt = now + Math.Max(StartTime, 2 * (now - start));
                if (now >= silentAt) return false;
                if (now - start >= SlowTime) return silentAt is not null || s_started is { HasExited: false }; // всё ещё запускается: окно откроет он сам, пусть и нескоро
            }
        }

        /// <summary>Работают ли у браузера сайты. Для них он заводит отдельные процессы, а до того загружает профиль.</summary>
        bool HasSites()
        {
            var all = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(_program));
            bool has = Array.Exists(all, its => WindowOwner.ArgumentsOf((uint)its.Id) is var words && words.Contains("--type=renderer") && FolderOf(words) == _folder);
            foreach (var its in all) its.Dispose();
            return has;
        }

        /// <summary>Параметр, который называет папку с профилями; null, если она обычная.</summary>
        static string? FolderOf(string[] words) => Array.Find(words, word => word.StartsWith("--user-data-dir="));

        /// <summary>Открывает сайт в том профиле, откуда пришло уведомление: там в него уже вошли.</summary>
        public bool Open(string link) => Run(_profile.Length > 0 ? [$"--profile-directory={_profile}", link] : [link]);

        public bool Run(string[] arguments)
        {
            var start = new ProcessStartInfo(_file) { UseShellExecute = true };
            foreach (string argument in _folder is null ? arguments : [_folder, .. arguments]) start.ArgumentList.Add(argument);
            return Start(start, isWatched: true);
        }
    }

    // ---- Программы ----

    static bool OpenProgram(Order its, string sender, ToastContent? content)
    {
        if (ToastChat.IsAddress(its.Chat) && IsOwn(its.Chat, its.App) && Follow(its.Chat) || content is { IsLink: true } && Follow(content.Launch)) return true;
        // Без строки программа не поймёт, о чём был щелчок: так пишут сделанные на Electron, и ответить они могут только самой Windows.
        if (content is not { Launch.Length: > 0 }) return PressSimilar() || Launch(NotificationService.InStartMenu(its.App));
        bool isBrowser = ToastContent.IsBrowser(its.App) || its.App.StartsWith("Firefox"), isAccepted = false;
        string? file = ToastReceiver.FileOf(sender);
        var before = PInvoke.GetForegroundWindow();
        bool isInFront = WindowOwner.IsOf(before, its.App, file), hadWindow = isInFront || !isBrowser && HasWindow(), wasRunning = hadWindow || IsAlive();
        long start = Environment.TickCount64;
        try
        {
            var click = Task.Run(() => ToastReceiver.Click(sender, content.Launch));
            if (!click.Wait(StartTime))
            {
                // Приёмник молчит — значит, Windows программу уже запустила и ждёт, пока та откликнется. Второй раз запускать её нельзя, но и уйти помощнику рано: строка до неё ещё не дошла.
                Log.Write("щелчок", $"программа запускается, помощник её дождётся");
                s_rest = () =>
                {
                    if (click.Wait(LateTime) && !click.Result && Environment.TickCount64 - start < FreshTime && !HasWindow()) Launch(NotificationService.InStartMenu(its.App));
                };
                return true;
            }
            // «Принято» ещё не «открыто»: о чём было вчерашнее уведомление, программа могла и забыть. А вот браузеру лишний запуск — это лишнее окно.
            isAccepted = click.Result;
            if (isAccepted && (isBrowser || Wait(wasRunning ? AnswerTime : ColdTime))) return true;
        }
        catch (AggregateException e) { Log.Write("щелчок", $"приёмник не справился: {Log.Code(e.InnerException ?? e)}"); } // чужая программа
        return !isAccepted && PressSimilar() || Launch(NotificationService.InStartMenu(its.App)) || isAccepted;

        // На экране ещё прошлое сообщение под тем же заголовком. Самого щелчка программе не передать, а окошко откроет хотя бы тот же разговор.
        bool PressSimilar()
        {
            bool isPressed = its.CanPress && Press(its.Title, null);
            if (isPressed) Log.Write("щелчок", $"нажато окошко Windows с прошлым сообщением");
            return isPressed;
        }

        bool HasWindow() => WindowOwner.All().Exists(window => PInvoke.IsWindowVisible(window) && PInvoke.GetWindowTextLength(window) > 0 && ToastWindow.IsShown(window) && WindowOwner.IsOf(window, its.App, file));

        // Работает ли программа, пусть и без окон. Если о ней ничего не известно, остров считает, что работает.
        bool IsAlive() => file is not null ? IsRunning(file) : !its.App.Contains('!') || WindowOwner.IsPackageRunning(its.App);

        // Если программа и так впереди, сообщение она покажет в том же окне. Иначе выйдет вперёд, а только что запущенная хотя бы откроет своё первое окно.
        bool Wait(int time)
        {
            s_patience?.Change(Patience + TimeSpan.FromMilliseconds(ColdTime), Timeout.InfiniteTimeSpan);
            long begin = Environment.TickCount64;
            for (int i = 1; Environment.TickCount64 - begin < time; i++)
            {
                if (isInFront || PInvoke.GetForegroundWindow() != before || !hadWindow && HasWindow()) return true;
                if (i % 8 == 0 && !IsAlive()) return false; // приняла щелчок и закрылась
                Thread.Sleep(50);
            }
            return false;
        }
    }

    static bool IsRunning(string file)
    {
        var all = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(file));
        foreach (var its in all) its.Dispose();
        return all.Length > 0;
    }

    /// <summary>Той ли программе достанется адрес. Discord ставят и в двух видах сразу, обычном и пробном, а «discord://» открывает только один из них.</summary>
    static bool IsOwn(string link, string app) =>
        app.Split('.') is not ["com", "squirrel", var folder, ..] || Registry.GetValue($@"HKEY_CLASSES_ROOT\{link.Split(':')[0]}\shell\open\command", null, null) is not string command || command.Contains($@"\{folder}\", StringComparison.OrdinalIgnoreCase);

    /// <summary>Открывает адрес, как открыла бы и сама Windows. Но файлов и программ по чужой просьбе остров не запускает.</summary>
    /// <returns>false, если открыть его некому: программу уже удалили, а Windows предложила бы поискать другую.</returns>
    static bool Follow(string link) =>
        Uri.TryCreate(link, UriKind.Absolute, out var its) && !its.IsFile && !its.IsUnc && Registry.GetValue(@"HKEY_CLASSES_ROOT\" + its.Scheme, "URL Protocol", null) is not null
            && Launch(link.Replace("\"", "%22")); // кавычка закончила бы адрес, и остальное программа приняла бы за свои параметры

    /// <summary>
    /// Помощник не справился, например потому, что браузер завис. Тогда остров открывает сайт без лишних вопросов: там, где на него вошли, а если это программа — её саму.
    /// </summary>
    /// <returns>false, если открывать нечего.</returns>
    public static bool OpenPlainly(AppNotification its)
    {
        string address = ToastChat.IsAddress(its.Chat) ? its.Chat : its.Link, app = NotificationService.InStartMenu(its.AppId);
        if (its.Link.Length == 0) return address.Length > 0 && IsOwn(address, its.AppId) && Follow(address) || Launch(app);
        // Сайт, установленный как программа, открывать нужно ею же: в обычном браузере на него могли и не входить.
        return ToastContent.BrowserOf(its.AppId) is { } program && Start(StartOf(program, its.Profile, address)) || its.AppId.Contains('!') && !ToastContent.IsBrowser(its.AppId) && Launch(app) || Launch(address) || Launch(app);
    }

    static ProcessStartInfo StartOf(string browser, string profile, string address) => new(browser, profile.Length > 0 ? [$"--profile-directory={profile}", address] : [address]) { UseShellExecute = true };

    static bool Launch(string target)
    {
        s_patience?.Change(Timeout.Infinite, Timeout.Infinite); // программа может просить права администратора, а думать над ответом человек вправе сколько угодно
        return Start(new(target) { UseShellExecute = true });
    }

    /// <summary>Запущенное последним, если за ним ещё следят.</summary>
    static Process? s_started;

    /// <returns>false, если открывать нечего.</returns>
    static bool Start(ProcessStartInfo what, bool isWatched = false)
    {
        try
        {
            var its = Process.Start(what);
            if (isWatched) s_started = its;
            else its?.Dispose();
            return true;
        }
        catch (Win32Exception e) // у программы нет ярлыка в меню «Пуск», или её успели удалить
        {
            Log.Write("щелчок", $"не запустилось: {e.NativeErrorCode}");
            return false;
        }
    }
}
