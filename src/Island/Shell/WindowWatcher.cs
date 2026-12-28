using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Island.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Island.Shell;

/// <summary>
/// Следит, что под островом или под панелью задач: программа во весь экран или окно, которое они загородили бы. Работает по событиям системы, а в затишье его ещё раз спрашивает App.
/// Создаётся и освобождается в потоке интерфейса: события приходят через его очередь сообщений, поэтому блокировок здесь нет.
/// </summary>
internal sealed unsafe class WindowWatcher : IDisposable
{
    // Перетаскивание окна даёт сотни событий в секунду, а переход в полный экран состоит из нескольких шагов.
    const uint CoalesceMilliseconds = 100;
    /// <summary>Столько секунд место под островом должно пустовать, чтобы считаться свободным: между двумя окнами, которые сменяют друг друга, он не должен мелькать.</summary>
    const double FreeDelay = 0.25;

    // Системные обработчики не принимают свой параметр, поэтому, чьё это событие, узнаётся по самой подписке: у острова и у каждой панели они свои.
    static readonly List<WindowWatcher> s_all = [];

    readonly bool _onlyFilling;
    readonly HWINEVENTHOOK _foregroundHook;
    ThreadHooks _foregroundThread, _fullscreenThread, _coverThread;
    HWND _foreground;
    // Остаётся и после того, как пользователь перешёл к окну на другом мониторе: фильм на экране острова продолжается.
    HWND _fullscreen;
    HWND _cover; // верхнее из окон, которые остров загородил бы
    double _coveredAt = double.NegativeInfinity;
    nuint _timer;
    nint _monitor;
    Rectangle _place;

    /// <param name="onlyFilling">Важны только окна, которые занимают экран целиком или прижаты к его краям. Обычное окно, часть которого оказалась на этом месте, панель не прячет: так ведёт себя и панель Windows.</param>
    public WindowWatcher(bool onlyFilling = false)
    {
        _onlyFilling = onlyFilling;
        s_all.Add(this);
        _foregroundHook = Hook(PInvoke.EVENT_SYSTEM_FOREGROUND, PInvoke.EVENT_SYSTEM_FOREGROUND, 0);
    }

    /// <summary>Экран острова закрыт полноэкранной программой.</summary>
    public bool IsFullscreen { get; private set; }
    /// <summary>Её окно.</summary>
    public nint Fullscreen => _fullscreen;
    /// <summary>На месте острова лежит окно.</summary>
    public bool IsCovered { get; private set; }
    /// <summary>На нём лежит хоть какое-то окно, даже если важны не все.</summary>
    public bool IsTouched { get; private set; }
    public event Action? Changed;
    /// <summary>Окна проверены заново, даже если под самим местом всё по-прежнему.</summary>
    public event Action? Checked;
    /// <summary>Приходит после каждой смены активного окна, когда остальное уже пересчитано.</summary>
    public event Action? ForegroundChanged;

    /// <summary>Вызов пересчитывает состояние, даже если значения прежние.</summary>
    /// <param name="monitor">Монитор острова (HMONITOR).</param>
    /// <param name="place">Место острова на экране; пустое, если обычные окна под ним не важны.</param>
    public void Watch(nint monitor, Rectangle place)
    {
        (_monitor, _place) = (monitor, place);
        Update();
    }

    public void Update()
    {
        var foreground = PInvoke.GetForegroundWindow();
        uint process = 0;
        uint thread = PInvoke.GetWindowThreadProcessId(foreground, &process);
        // Собственные окна (меню, остров) не меняют того, что под ними.
        if (process != Environment.ProcessId)
        {
            _foreground = foreground;
            // Сначала подписка, потом проверка: иначе переход в полный экран между ними остался бы незамеченным.
            _foregroundThread.Watch(thread);
        }
        WatchThreads();

        if (CoversMonitor(_foreground)) _fullscreen = _foreground;
        else if (_fullscreen == _foreground || IsOnMonitor(_foreground) || !CoversMonitor(_fullscreen)) _fullscreen = default;

        var before = _cover;
        _cover = FindCover(out bool isTouched, out bool isFull);
        if (isFull) _fullscreen = _cover; // с ним сейчас не работают, но экран занят им: фильм на соседнем мониторе
        WatchThreads();
        if (!_cover.IsNull || !before.IsNull) _coveredAt = Clock.Now; // и до той проверки, которая впервые застала место пустым
        var (isFullscreen, isCovered) = (!_fullscreen.IsNull, Clock.Now - _coveredAt < FreeDelay);
        // На поток нового окна подписка началась только что, и сдвинуться оно могло мигом раньше; а освободившееся место нужно проверить ещё раз.
        if (_cover != before || (isCovered && _cover.IsNull)) UpdateSoon();

        Checked?.Invoke();
        if (isFullscreen == IsFullscreen && isCovered == IsCovered && isTouched == IsTouched) return;
        (IsFullscreen, IsCovered, IsTouched) = (isFullscreen, isCovered, isTouched);
        Changed?.Invoke();
    }

    /// <summary>На один поток хватает одной подписки, а окна чаще всего принадлежат одному.</summary>
    void WatchThreads()
    {
        uint foreground = _foregroundThread.Id;
        uint fullscreen = PInvoke.GetWindowThreadProcessId(_fullscreen, null), cover = PInvoke.GetWindowThreadProcessId(_cover, null);
        _fullscreenThread.Watch(fullscreen == foreground ? 0 : fullscreen);
        _coverThread.Watch(cover == foreground || cover == fullscreen ? 0 : cover);
    }

    bool IsOnMonitor(HWND window) =>
        !window.IsNull && (nint)PInvoke.MonitorFromWindow(window, MONITOR_FROM_FLAGS.MONITOR_DEFAULTTONULL).Value == _monitor;

    bool CoversMonitor(HWND window)
    {
        if (window.IsNull || !PInvoke.IsWindowVisible(window) || PInvoke.IsIconic(window)) return false;

        var monitor = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        RECT rect;
        if (!PInvoke.GetMonitorInfo((HMONITOR)_monitor, &monitor) || !PInvoke.GetWindowRect(window, &rect)) return false;
        uint style = (uint)PInvoke.GetWindowLong(window, WINDOW_LONG_PTR_INDEX.GWL_STYLE);
        return FullscreenRule.IsFullscreen(ToRectangle(rect), ToRectangle(monitor.rcMonitor), style, ExStyle(window), PInvoke.IsZoomed(window), ClassName(window))
            && !IsCloaked(window);
    }

    struct Search
    {
        public Rectangle Place;
        public Rectangle Monitor;
        public bool OnlyFilling, IsTouched, IsFull;
        public HWND Found;
    }

    HWND FindCover(out bool isTouched, out bool isFull)
    {
        var search = new Search { Place = _place, OnlyFilling = _onlyFilling };
        var monitor = new MONITORINFO { cbSize = (uint)sizeof(MONITORINFO) };
        if (_onlyFilling && PInvoke.GetMonitorInfo((HMONITOR)_monitor, &monitor)) search.Monitor = ToRectangle(monitor.rcMonitor);
        if (!_place.IsEmpty) PInvoke.EnumWindows(&OnWindow, (nint)(&search));
        (isTouched, isFull) = (search.IsTouched, search.IsFull);
        return search.Found;
    }

    /// <summary>Лежит ли на этом месте экрана чьё-нибудь окно, а не одни обои.</summary>
    public static bool IsWindowUnder(Rectangle place)
    {
        var search = new Search { Place = place };
        PInvoke.EnumWindows(&OnWindow, (nint)(&search));
        return search.IsTouched;
    }

    /// <summary>Окна идут сверху вниз; false останавливает поиск.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static BOOL OnWindow(HWND window, LPARAM parameter)
    {
        var search = (Search*)parameter.Value;
        RECT rect;
        if (!PInvoke.IsWindowVisible(window) || PInvoke.IsIconic(window)
            || !PInvoke.GetWindowRect(window, &rect) || !ToRectangle(rect).IntersectsWith(search->Place)) return true;
        string className = ClassName(window);
        if (FullscreenRule.IsDesktop(className)) return false;
        if (!FullscreenRule.IsWorkWindow(ExStyle(window), className) || IsCloaked(window) || IsOverlay(window)) return true;
        bool isFull = search->OnlyFilling && FullscreenRule.IsFullscreen(ToRectangle(rect), search->Monitor, (uint)PInvoke.GetWindowLong(window, WINDOW_LONG_PTR_INDEX.GWL_STYLE), ExStyle(window), PInvoke.IsZoomed(window), className);
        // У развёрнутого окна есть невидимая рамка: она на 8 пикселей залезает на то, с чем окно только граничит.
        if (PInvoke.DwmGetWindowAttribute(window, DWMWINDOWATTRIBUTE.DWMWA_EXTENDED_FRAME_BOUNDS, &rect, (uint)sizeof(RECT)).Succeeded
            && !ToRectangle(rect).IntersectsWith(search->Place)) return true;
        search->IsTouched = true;
        if (search->OnlyFilling && !isFull && !PInvoke.IsZoomed(window) && !PInvoke.IsWindowArranged(window)) return true;
        (search->Found, search->IsFull) = (window, isFull);
        return false;
    }

    /// <summary>Окно, которое ничего не закрывает: такие, прозрачные и во весь экран, держат наготове видеокарта и программы записи.</summary>
    static bool IsOverlay(HWND window)
    {
        if ((ExStyle(window) & (uint)WINDOW_EX_STYLE.WS_EX_LAYERED) == 0) return false;
        byte alpha;
        LAYERED_WINDOW_ATTRIBUTES_FLAGS flags;
        return !PInvoke.GetLayeredWindowAttributes(window, null, &alpha, &flags) || (flags.HasFlag(LAYERED_WINDOW_ATTRIBUTES_FLAGS.LWA_ALPHA) && alpha == 0);
    }

    static uint ExStyle(HWND window) => (uint)PInvoke.GetWindowLong(window, WINDOW_LONG_PTR_INDEX.GWL_EXSTYLE);

    static string ClassName(HWND window)
    {
        const int length = 64;
        char* name = stackalloc char[length];
        return new(name, 0, PInvoke.GetClassName(window, name, length));
    }

    /// <summary>Окно на другом рабочем столе или усыплённое приложение UWP числится видимым, хотя на экране его нет.</summary>
    static bool IsCloaked(HWND window)
    {
        uint cloaked = 0;
        return PInvoke.DwmGetWindowAttribute(window, DWMWINDOWATTRIBUTE.DWMWA_CLOAKED, &cloaked, sizeof(uint)).Succeeded && cloaked != 0;
    }

    static Rectangle ToRectangle(RECT r) => Rectangle.FromLTRB(r.left, r.top, r.right, r.bottom);

    void UpdateSoon()
    {
        if (_timer == 0) _timer = PInvoke.SetTimer(default, 0, CoalesceMilliseconds, &OnTimer);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static void OnTimer(HWND window, uint message, nuint id, uint time)
    {
        PInvoke.KillTimer(default, id);
        if (s_all.Find(its => its._timer == id) is not { } self) return;
        self._timer = 0;
        self.Update();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static void OnWinEvent(HWINEVENTHOOK hook, uint type, HWND window, int objectId, int childId, uint thread, uint time)
    {
        if (s_all.Find(its => its.Owns(hook)) is not { } self) return;
        if (type == PInvoke.EVENT_SYSTEM_FOREGROUND)
        {
            self.Update();
            // Вторая проверка — для окон, которые меняются сразу после того, как стали активными.
            self.UpdateSoon();
            self.ForegroundChanged?.Invoke();
        }
        else if (objectId == (int)OBJECT_IDENTIFIER.OBJID_WINDOW && childId == 0 && (window == self._foreground || window == self._fullscreen || window == self._cover))
            self.UpdateSoon();
    }

    bool Owns(HWINEVENTHOOK hook) => hook == _foregroundHook || _foregroundThread.Owns(hook) || _fullscreenThread.Owns(hook) || _coverThread.Owns(hook);

    static HWINEVENTHOOK Hook(uint first, uint last, uint thread) =>
        PInvoke.SetWinEventHook(first, last, default(HMODULE), &OnWinEvent, 0, thread, PInvoke.WINEVENT_OUTOFCONTEXT | PInvoke.WINEVENT_SKIPOWNPROCESS);

    public void Dispose()
    {
        Changed = Checked = ForegroundChanged = null;
        s_all.Remove(this);
        if (_timer != 0) PInvoke.KillTimer(default, _timer);
        PInvoke.UnhookWinEvent(_foregroundHook);
        _foregroundThread.Watch(0);
        _fullscreenThread.Watch(0);
        _coverThread.Watch(0);
    }

    /// <summary>Подписка на события окон одного потока. На всю систему подписываться нельзя: там тысячи событий.</summary>
    struct ThreadHooks
    {
        public uint Id { get; private set; }
        HWINEVENTHOOK _location, _destroy, _cloak;

        public readonly bool Owns(HWINEVENTHOOK hook) => Id != 0 && (hook == _location || hook == _destroy || hook == _cloak);

        /// <summary>0 снимает подписку.</summary>
        public void Watch(uint thread)
        {
            if (thread == Id) return;
            if (Id != 0)
            {
                PInvoke.UnhookWinEvent(_location);
                PInvoke.UnhookWinEvent(_destroy);
                PInvoke.UnhookWinEvent(_cloak);
            }
            Id = thread;
            if (thread == 0) return;
            _location = Hook(PInvoke.EVENT_OBJECT_LOCATIONCHANGE, PInvoke.EVENT_OBJECT_LOCATIONCHANGE, thread);
            _destroy = Hook(PInvoke.EVENT_OBJECT_DESTROY, PInvoke.EVENT_OBJECT_DESTROY, thread);
            _cloak = Hook(PInvoke.EVENT_OBJECT_CLOAKED, PInvoke.EVENT_OBJECT_UNCLOAKED, thread);
        }
    }
}
