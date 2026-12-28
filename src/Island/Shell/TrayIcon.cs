using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Island.Shell;

readonly record struct MenuItem(string Text, Action Run, bool IsChecked = false)
{
    public static readonly MenuItem Separator = new("", () => { });
}

/// <summary>Значок в области уведомлений: щелчок открывает настройки, правый щелчок — короткое меню.</summary>
sealed unsafe class TrayIcon : IDisposable
{
    const uint Callback = PInvoke.WM_APP + 1;

    static TrayIcon? s_instance;

    readonly HWND _window;
    readonly HICON _icon;
    readonly uint _taskbarCreated = PInvoke.RegisterWindowMessage("TaskbarCreated");
    readonly MessageLoop _loop;
    readonly Func<IEnumerable<MenuItem>> _menu;
    Task _told = Task.CompletedTask;

    public TrayIcon(MessageLoop loop, Func<IEnumerable<MenuItem>> menu)
    {
        s_instance = this;
        (_loop, _menu) = (loop, menu);
        var instance = PInvoke.GetModuleHandle(default(PCWSTR));
        fixed (char* name = Signals.WindowClass)
        {
            var windowClass = new WNDCLASSEXW { cbSize = (uint)sizeof(WNDCLASSEXW), lpfnWndProc = &WindowProcedure, hInstance = instance, lpszClassName = name };
            PInvoke.RegisterClassEx(&windowClass);
            // Обычное скрытое окно, а не «только для сообщений»: иначе не придёт TaskbarCreated.
            _window = PInvoke.CreateWindowEx(WINDOW_EX_STYLE.WS_EX_TOOLWINDOW, name, name, WINDOW_STYLE.WS_POPUP, 0, 0, 0, 0, default, default, instance, null);
        }
        const int applicationIcon = 32512; // под этим номером компилятор C# встраивает значок программы
        _icon = new HICON(PInvoke.LoadImage(instance, new PCWSTR((char*)applicationIcon), GDI_IMAGE_TYPE.IMAGE_ICON, 0, 0, IMAGE_FLAGS.LR_DEFAULTSIZE | IMAGE_FLAGS.LR_SHARED).Value);
        AddIcon();
    }

    public event Action? Clicked;
    public event Action<Signal>? Signaled;
    /// <summary>Проводник запустился заново и всё, что ему сообщали раньше, забыл.</summary>
    public event Action? ExplorerRestarted;

    void AddIcon()
    {
        var data = Data();
        data.uFlags = NOTIFY_ICON_DATA_FLAGS.NIF_MESSAGE | NOTIFY_ICON_DATA_FLAGS.NIF_ICON | NOTIFY_ICON_DATA_FLAGS.NIF_TIP;
        data.uCallbackMessage = Callback;
        data.hIcon = _icon;
        data.szTip = Program.Title;
        Tell(NOTIFY_ICON_MESSAGE.NIM_ADD, data);
    }

    /// <summary>Сменили язык: подсказка у значка называется теперь иначе.</summary>
    public void Rename()
    {
        var data = Data();
        data.uFlags = NOTIFY_ICON_DATA_FLAGS.NIF_TIP;
        data.szTip = Program.Title;
        Tell(NOTIFY_ICON_MESSAGE.NIM_MODIFY, data);
    }

    /// <summary>По очереди и не в потоке интерфейса: пока проводник не отвечает, Windows ждёт его здесь до полуминуты.</summary>
    void Tell(NOTIFY_ICON_MESSAGE message, NOTIFYICONDATAW data) => _told = _told.ContinueWith(_ => PInvoke.Shell_NotifyIcon(message, in data), TaskScheduler.Default);

    NOTIFYICONDATAW Data() => new() { cbSize = (uint)sizeof(NOTIFYICONDATAW), hWnd = _window, uID = 1 };

    /// <summary>Показывает меню у курсора. Возвращается, когда его закроют; остров всё это время живёт.</summary>
    void Show(MenuItem[] items)
    {
        var previous = PInvoke.GetForegroundWindow();
        var menu = PInvoke.CreatePopupMenu();
        for (int i = 0; i < items.Length; i++)
        {
            var flags = items[i] == MenuItem.Separator ? MENU_ITEM_FLAGS.MF_SEPARATOR : MENU_ITEM_FLAGS.MF_STRING;
            if (items[i].IsChecked) flags |= MENU_ITEM_FLAGS.MF_CHECKED;
            fixed (char* text = items[i].Text) PInvoke.AppendMenu(menu, flags, (nuint)(i + 1), text);
        }
        PInvoke.GetCursorPos(out var cursor);
        PInvoke.SetForegroundWindow(_window); // без этого меню не закроется щелчком мимо него
        const TRACK_POPUP_MENU_FLAGS flagsForChoice = TRACK_POPUP_MENU_FLAGS.TPM_RETURNCMD | TRACK_POPUP_MENU_FLAGS.TPM_NONOTIFY | TRACK_POPUP_MENU_FLAGS.TPM_RIGHTBUTTON;
        PInvoke.SetTimer(_window, 1, 10, null); // меню крутит собственный цикл, а остров под ним должен жить
        int choice = PInvoke.TrackPopupMenuEx(menu, (uint)flagsForChoice, cursor.X, cursor.Y, _window, null).Value;
        PInvoke.KillTimer(_window, 1);
        PInvoke.DestroyMenu(menu);
        // Возвращаем фокус туда, где пользователь печатал. Если меню закрыли щелчком в другом окне, фокус уже там.
        if (PInvoke.GetForegroundWindow() == _window && !PInvoke.SetForegroundWindow(previous)) PInvoke.SetForegroundWindow(PInvoke.GetShellWindow());
        if (choice > 0) items[choice - 1].Run();
    }

    public void Dispose()
    {
        Tell(NOTIFY_ICON_MESSAGE.NIM_DELETE, Data());
        _told.Wait(1000); // значок, который зависший проводник не убрал, исчезнет вместе с окном
        PInvoke.DestroyWindow(_window);
        s_instance = null;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(System.Runtime.CompilerServices.CallConvStdcall)])]
    static LRESULT WindowProcedure(HWND window, uint message, WPARAM w, LPARAM l)
    {
        if (s_instance is not { } tray) return PInvoke.DefWindowProc(window, message, w, l);
        if (message == Callback)
        {
            if ((uint)l.Value == PInvoke.WM_LBUTTONUP) tray.Clicked?.Invoke();
            else if ((uint)l.Value == PInvoke.WM_RBUTTONUP) tray.Show([.. tray._menu()]);
        }
        else if (message == PInvoke.WM_TIMER) tray._loop.RunDueAlarms();
        else if (message == PInvoke.WM_CLOSE) tray._loop.Quit(); // Alt+F4 при открытом меню
        else if (message == Signals.Message) tray.Signaled?.Invoke((Signal)w.Value);
        else if (message == tray._taskbarCreated)
        {
            if (Dock.TrayHost.IsAnnouncement(w)) return default; // это своя панель просит программы показать значки заново, а проводник не перезапускался
            tray.AddIcon();
            tray.ExplorerRestarted?.Invoke();
        }
        else return PInvoke.DefWindowProc(window, message, w, l);
        return default;
    }
}
