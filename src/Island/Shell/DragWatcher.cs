using System.Drawing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Island.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Island.Shell;

/// <summary>Откуда тащат: по этому видно, файлы ли это, раньше, чем их поднесли к острову.</summary>
enum DragSource
{
    /// <summary>Из проводника: наверняка файлы.</summary>
    Explorer,
    /// <summary>Из браузера: чаще всего ссылка, картинка или вкладка.</summary>
    Browser,
    Other,
}

/// <summary>
/// Замечает, что в какой-то программе начали что-то тащить: острову пора выйти из-за края, иначе положить будет некуда. Прямо Windows об этом не говорит,
/// но на время перетаскивания OLE забирает мышь в своё скрытое окно, а о захвате мыши система сообщает. Пока тащат, за курсором смотрит таймер,
/// в остальное время не делается ничего.
/// </summary>
sealed unsafe class DragWatcher : IDisposable
{
    const string OleWindow = "CLIPBRDWNDCLASS";
    const uint Period = 30; // мс
    /// <summary>Столько секунд ещё не ясно, потащили файл или задели, когда щёлкали: остров не должен от этого выскакивать.</summary>
    const double Settle = 0.15;
    /// <summary>Столько секунд кнопка мыши отпущена, а о конце никто не сказал: программа, из которой тащили, упала.</summary>
    const double Lost = 1;

    static readonly string[] s_browsers = ["chrome", "msedge", "firefox", "opera", "browser", "brave", "vivaldi"]; // «browser» — Яндекс

    // Системные обработчики не принимают свой параметр, поэтому экземпляр один на приложение.
    static DragWatcher? s_instance;

    readonly HWINEVENTHOOK _hook;
    HWND _source;
    nuint _timer;
    double _startedAt, _heldAt;

    public DragWatcher()
    {
        s_instance = this;
        _hook = PInvoke.SetWinEventHook(PInvoke.EVENT_SYSTEM_CAPTURESTART, PInvoke.EVENT_SYSTEM_CAPTUREEND, default(HMODULE), &OnWinEvent, 0, 0, PInvoke.WINEVENT_OUTOFCONTEXT | PInvoke.WINEVENT_SKIPOWNPROCESS);
    }

    /// <summary>Из какой программы тащат. Что именно, станет известно только над самим островом.</summary>
    public DragSource Source { get; private set; }

    public bool IsDragging => _timer != 0;

    /// <summary>Что-то тащат; приходит место курсора в пикселях экрана.</summary>
    public event Action<Point>? Moved;
    /// <summary>Отпустили или передумали.</summary>
    public event Action? Ended;

    void Begin(HWND source)
    {
        End();
        (_source, Source) = (source, SourceOf(source));
        _startedAt = _heldAt = Clock.Now;
        _timer = PInvoke.SetTimer(default, 0, Period, &OnTimer);
    }

    void Look()
    {
        double now = Clock.Now;
        if (PInvoke.GetAsyncKeyState((int)VIRTUAL_KEY.VK_LBUTTON) < 0 || PInvoke.GetAsyncKeyState((int)VIRTUAL_KEY.VK_RBUTTON) < 0) _heldAt = now;
        if (now - _heldAt > Lost) End();
        else if (now - _startedAt >= Settle && PInvoke.GetCursorPos(out var cursor)) Moved?.Invoke(cursor);
    }

    void End()
    {
        if (_timer == 0) return;
        PInvoke.KillTimer(default, _timer);
        (_timer, _source) = (0, default);
        Ended?.Invoke();
    }

    static DragSource SourceOf(HWND window)
    {
        uint id;
        PInvoke.GetWindowThreadProcessId(window, &id);
        var process = PInvoke.OpenProcess(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, id);
        if (process.IsNull) return DragSource.Other;
        const int length = 1024;
        char* path = stackalloc char[length];
        uint size = length;
        bool isKnown = PInvoke.QueryFullProcessImageName(process, PROCESS_NAME_FORMAT.PROCESS_NAME_WIN32, path, &size);
        PInvoke.CloseHandle(process);
        if (!isKnown) return DragSource.Other;
        string name = Path.GetFileNameWithoutExtension(new string(path, 0, (int)size));
        return name.Equals("explorer", StringComparison.OrdinalIgnoreCase) ? DragSource.Explorer
            : s_browsers.Contains(name, StringComparer.OrdinalIgnoreCase) ? DragSource.Browser : DragSource.Other;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static void OnWinEvent(HWINEVENTHOOK hook, uint type, HWND window, int objectId, int childId, uint thread, uint time)
    {
        if (s_instance is not { } self) return;
        if (type == PInvoke.EVENT_SYSTEM_CAPTUREEND)
        {
            if (window == self._source) self.End();
            return;
        }
        const int length = 32;
        char* name = stackalloc char[length];
        if (new ReadOnlySpan<char>(name, PInvoke.GetClassName(window, name, length)) is OleWindow) self.Begin(window);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static void OnTimer(HWND window, uint message, nuint id, uint time)
    {
        if (s_instance is { } self && self._timer == id) self.Look();
    }

    public void Dispose()
    {
        Moved = null;
        Ended = null;
        if (_timer != 0) PInvoke.KillTimer(default, _timer);
        PInvoke.UnhookWinEvent(_hook);
        if (s_instance == this) s_instance = null;
    }
}
