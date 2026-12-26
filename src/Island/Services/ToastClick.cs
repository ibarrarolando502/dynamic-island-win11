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
    /// <summary>А за столько откликается закрытая: Windows сначала её запускает.</summary>
    const int StartTime = 4000;

    /// <summary>Обрывает помощника, если тот завис.</summary>
    static Timer? s_patience;

    /// <summary>Щелчок уже передан или вкладка уже на виду. Что бы ни случилось после, открывать то же ещё раз нельзя.</summary>
    static volatile bool s_isDone;

    /// <param name="Id">Номер в центре уведомлений; 0, если его там уже нет.</param>
    /// <param name="CanPress">Окошко на экране, скорее всего, его.</param>
    /// <param name="Talks">С кем на этом сайте переписываются.</param>
    sealed record Order(uint Id, bool CanPress, DateTime Time, string Title, string App, string Link, string Chat, string Profile, string[] Talks);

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
            foreach (string text in (ReadOnlySpan<string>)[notification.Title, notification.AppId, notification.Link, notification.Chat, notification.Profile]) writer.Write(text);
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
            var its = new Order(reader.ReadUInt32(), reader.ReadBoolean(), new(reader.ReadInt64(), DateTimeKind.Utc), reader.ReadString(), reader.ReadString(), reader.ReadString(), reader.ReadString(), reader.ReadString(), ReadAll(reader));
            result = Task.Run(() => Open(its)).GetAwaiter().GetResult(); // не в главном потоке: из однопоточной модели COM чужие окна отвечают вдвое медленнее
        }
        catch (Exception e) // чужая программа могла и закрыться; COM отвечает кодами, а CsWin32 превращает их в разные исключения
        {
            Log.Write("щелчок", $"не вышло: {Log.Code(e)}");
            if (s_isDone) result = ClickResult.Opened;
        }
        output.WriteByte((byte)result);
    }

    static string[] ReadAll(BinaryReader reader)
    {
        var all = new string[Math.Clamp(reader.ReadInt32(), 0, 100)];
        for (int i = 0; i < all.Length; i++) all[i] = reader.ReadString();
        return all;
    }

    static ClickResult Open(Order its)
    {
        if (its.CanPress && Press(its.Title))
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

    static unsafe bool Press(string title)
    {
        if (ToastWindow.Find() is not { IsNull: false } window) return false;
        PInvoke.CoCreateInstance(typeof(CUIAutomation).GUID, null, CLSCTX.CLSCTX_INPROC_SERVER, out IUIAutomation* automation).ThrowOnFailure();
        IUIAutomationElement* view = null;
        try
        {
            var all = automation->ElementFromHandle(window)->FindAll(TreeScope.TreeScope_Descendants, automation->CreateTrueCondition());
            // Окошек бывает несколько, одно под другим. Идут они по порядку: само уведомление, а за ним его части.
            for (int i = 0; i < all->Length; i++)
            {
                var element = all->GetElement(i);
                string id = Text(element->CurrentAutomationId);
                if (id.EndsWith("ToastView")) view = element;
                else if (view is not null && id == "Title" && string.Join(' ', Text(element->CurrentName).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)) == title)
                {
                    var pattern = view->GetCurrentPattern(UIA_PATTERN_ID.UIA_InvokePatternId);
                    if (pattern is null) return false;
                    pattern->QueryInterface(out IUIAutomationInvokePattern* button).ThrowOnFailure();
                    button->Invoke();
                    return true;
                }
            }
        }
        catch (Exception e) when (e is COMException or InvalidCastException or InvalidOperationException or TimeoutException) { } // окошко как раз исчезло
        return false;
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
        string site = its.Link.Length > 0 ? its.Link : click!.Site, chat = ToastChat.IsAddress(its.Chat) ? its.Chat : "";
        // Браузера может не быть в списке, а сайт бывает установлен как программа. Но своё окно они называют тем же именем, что и уведомление.
        string? program = ToastContent.BrowserOf(its.App) ?? BrowserWindow.ProgramOf(its.App) ?? (click is null ? null : ToastContent.BrowserOf(click.App));
        string address = chat.Length > 0 ? chat : site;
        // Там, где на сайт вошли, его и открывать; другой браузер — последнее средство.
        if (program is null) return click is not null && ToastReceiver.Click(sender, launch) || Launch(NotificationService.InStartMenu(its.App)) || Launch(address);

        string profile = click?.Profile ?? its.Profile;
        var browser = Browser.Find(program, profile);
        var target = new BrowserWindow.Target(site, chat, its.Talks);
        try
        {
            var windows = BrowserWindow.All(program, profile);
            // Vivaldi ни вкладок, ни адреса не показывает: остаётся верить, что щелчок дошёл.
            bool isSilent = windows.Count > 0 && windows.TrueForAll(window => window.IsSilent);
            // Щелчок достанется странице, только если браузер с тех пор не закрывали; служебный поток сайта ответит и так.
            // А Telegram свои уведомления убирает сам, едва на вкладку взглянут, поэтому к его чату ведёт адрес.
            if ((chat.Length == 0 || isSilent) && click is not null && (!click.IsPage || browser.IsRunning && browser.StartedAt < its.Time))
            {
                s_isDone = browser.Run([BrowserToast.Argument + BrowserToast.LineOf(launch)]);
                if (s_isDone && (isSilent || !browser.IsRunning)) return true;
                bool isShown = BrowserWindow.Await(windows, program, profile, target, click.IsPage);
                Log.Write("щелчок", $"щелчок передан браузеру, ответ есть: {isShown}");
                if (isShown) return true;
                s_isDone = false;
            }
            if (BrowserWindow.Show(windows, target) is { } window)
            {
                s_isDone = true;
                bool isThere = chat.Length > 0 && window.Go(chat);
                Log.Write("щелчок", $"вкладка найдена, переход к чату: {isThere}");
                return true;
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

    /// <param name="File">Файл запущенного браузера, а если он не запущен, просто имя: где он лежит, знает Windows.</param>
    /// <param name="Folder">Папка с профилями, если она не обычная: без неё запустился бы другой браузер, где человек никуда не вошёл.</param>
    sealed record Browser(string File, bool IsRunning, string Profile, string? Folder, DateTime StartedAt)
    {
        public static Browser Find(string program, string profile)
        {
            const string folder = "--user-data-dir=";
            uint id = BrowserWindow.ProcessOf(program);
            if (id == 0) return new(program, false, profile, null, default);
            var startedAt = DateTime.MaxValue;
            try
            {
                using var process = Process.GetProcessById((int)id);
                startedAt = process.StartTime.ToUniversalTime();
            }
            catch (Exception e) when (e is Win32Exception or ArgumentException or InvalidOperationException) { } // запущен от имени администратора или как раз закрылся
            return new(WindowOwner.PathOf(id) ?? program, true, profile, Array.Find(WindowOwner.ArgumentsOf(id), word => word.StartsWith(folder)), startedAt);
        }

        /// <summary>Открывает сайт в том профиле, откуда пришло уведомление: там в него уже вошли.</summary>
        public bool Open(string link) => Run(Profile.Length > 0 ? [$"--profile-directory={Profile}", link] : [link]);

        public bool Run(string[] arguments)
        {
            var start = new ProcessStartInfo(File) { UseShellExecute = true };
            foreach (string argument in Folder is null ? arguments : [Folder, .. arguments]) start.ArgumentList.Add(argument);
            return Start(start);
        }
    }

    // ---- Программы ----

    static bool OpenProgram(Order its, string sender, ToastContent? content)
    {
        if (ToastChat.IsAddress(its.Chat) && Follow(its.Chat) || content is { IsLink: true } && Follow(content.Launch)) return true;
        // Без строки программа не поймёт, о чём был щелчок: так пишут сделанные на Electron, и ответить они могут только самой Windows.
        if (content is not { Launch.Length: > 0 }) return Launch(NotificationService.InStartMenu(its.App));
        var before = PInvoke.GetForegroundWindow();
        try
        {
            var click = Task.Run(() => ToastReceiver.Click(sender, content.Launch));
            // Приёмник молчит — значит, Windows программу уже запустила и ждёт, пока та откликнется. Второй раз запускать её нельзя.
            if (!click.Wait(StartTime)) return true;
            // «Принято» ещё не «открыто»: о чём было вчерашнее уведомление, программа могла и забыть. А вот браузеру лишний запуск — это лишнее окно.
            if (click.Result && (IsBrowser(its.App) || Wait(() => PInvoke.GetForegroundWindow() != before))) return true;
        }
        catch (AggregateException e) { Log.Write("щелчок", $"приёмник не справился: {Log.Code(e.InnerException ?? e)}"); } // чужая программа
        return Launch(NotificationService.InStartMenu(its.App));

        static bool IsBrowser(string app) => ToastContent.IsBrowser(app) || app.StartsWith("Firefox");

        static bool Wait(Func<bool> isDone)
        {
            for (long end = Environment.TickCount64 + AnswerTime; Environment.TickCount64 < end; Thread.Sleep(40))
                if (isDone()) return true;
            return false;
        }
    }

    /// <summary>Открывает адрес, как открыла бы и сама Windows. Но файлов и программ по чужой просьбе остров не запускает.</summary>
    /// <returns>false, если открыть его некому: программу уже удалили, а Windows предложила бы поискать другую.</returns>
    static bool Follow(string link) =>
        Uri.TryCreate(link, UriKind.Absolute, out var its) && !its.IsFile && !its.IsUnc && Registry.GetValue(@"HKEY_CLASSES_ROOT\" + its.Scheme, "URL Protocol", null) is not null && Launch(link);

    static bool Launch(string target)
    {
        s_patience?.Change(Timeout.Infinite, Timeout.Infinite); // программа может просить права администратора, а думать над ответом человек вправе сколько угодно
        return Start(new(target) { UseShellExecute = true });
    }

    /// <returns>false, если открывать нечего.</returns>
    static bool Start(ProcessStartInfo what)
    {
        try
        {
            Process.Start(what)?.Dispose();
            return true;
        }
        catch (Win32Exception e) // у программы нет ярлыка в меню «Пуск», или её успели удалить
        {
            Log.Write("щелчок", $"не запустилось: {e.NativeErrorCode}");
            return false;
        }
    }
}
