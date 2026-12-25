using System.Drawing;

namespace Island.Core.Tests;

public class FullscreenRuleTests
{
    const uint Caption = 0x00C00000, ThickFrame = 0x00040000, SysMenu = 0x00080000, MinMaxBoxes = 0x00030000;
    const uint Popup = 0x80000000, Visible = 0x10000000, Maximize = 0x01000000;
    const uint Overlapped = Visible | Caption | ThickFrame | SysMenu | MinMaxBoxes;
    const uint Topmost = 0x00000008, Transparent = 0x00000020, ToolWindow = 0x00000080, AppWindow = 0x00040000, NoActivate = 0x08000000;

    static readonly Rectangle Monitor = new(0, 0, 2560, 1440);
    static readonly Rectangle Second = new(-1920, 200, 1920, 1080);

    // Развёрнутое окно выступает за монитор на толщину невидимой рамки.
    static Rectangle Maximized(Rectangle monitor) => Rectangle.Inflate(monitor, 8, 8);

    static bool Check(Rectangle window, uint style, bool maximized = false, string className = "App", uint exStyle = 0, Rectangle? monitor = null) =>
        FullscreenRule.IsFullscreen(window, monitor ?? Monitor, style, exStyle, maximized, className);

    [Theory]
    [InlineData(Overlapped, "Notepad")]
    [InlineData(Overlapped, "Chrome_WidgetWin_1")] // Chrome, VS Code, Electron: заголовок не рисуется, но стиль остаётся
    [InlineData(Popup | Visible | ThickFrame | MinMaxBoxes, "SDL_app")] // собственный заголовок без WS_CAPTION
    public void Maximized_window_is_ordinary(uint style, string className)
    {
        Assert.False(Check(Maximized(Monitor), style | Maximize, maximized: true, className));
        Assert.False(Check(Monitor, style | Maximize, maximized: true, className));
        Assert.False(Check(Maximized(Second), style | Maximize, maximized: true, className, monitor: Second));
    }

    [Theory]
    [InlineData(Visible | SysMenu | MinMaxBoxes, false)] // F11 в браузере из обычного окна
    [InlineData(Visible | SysMenu | MinMaxBoxes | Maximize, true)] // F11 из развёрнутого: признак развёрнутости остаётся
    [InlineData(Popup | Visible, false)] // игра без рамки или в исключительном режиме, видеоплеер
    [InlineData(Popup | Visible | Maximize, true)] // WPF: WindowStyle=None, развёрнуто
    public void Window_without_frame_is_fullscreen(uint style, bool maximized)
    {
        Assert.True(Check(Monitor, style, maximized));
        Assert.True(Check(Second, style, maximized, monitor: Second));
    }

    [Fact]
    public void Window_must_cover_the_whole_monitor()
    {
        Assert.False(Check(new(0, 0, 2560, 1439), Popup | Visible));
        Assert.False(Check(new(1, 0, 2560, 1440), Popup | Visible));
        Assert.False(Check(new(200, 100, 800, 600), Popup | Visible));
        Assert.True(Check(Rectangle.Inflate(Monitor, 1, 1), Popup | Visible));
    }

    [Fact]
    public void Another_monitor_does_not_count()
    {
        Assert.False(Check(Second, Popup | Visible));
        Assert.True(Check(Rectangle.Union(Monitor, Second), Popup | Visible)); // растянуто на оба
    }

    [Fact]
    public void Ordinary_window_stretched_by_hand_is_not_fullscreen() =>
        Assert.False(Check(Maximized(Monitor), Overlapped));

    [Theory]
    [InlineData("Progman")]
    [InlineData("WorkerW")]
    [InlineData("Shell_TrayWnd")]
    [InlineData("Shell_SecondaryTrayWnd")]
    [InlineData("XamlExplorerHostIslandWindow")]
    [InlineData("MultitaskingViewFrame")]
    [InlineData("Windows.UI.Core.CoreWindow")]
    public void Shell_never_counts(string className) => Assert.False(Check(Monitor, Popup | Visible, className: className));

    [Fact]
    public void Tool_overlay_does_not_count() => Assert.False(Check(Monitor, Popup | Visible, exStyle: ToolWindow));

    [Fact]
    public void Unknown_monitor_means_no() => Assert.False(Check(Monitor, Popup | Visible, monitor: Rectangle.Empty));

    [Theory]
    [InlineData(0, "Chrome_WidgetWin_1", true)]
    [InlineData(Topmost, "ApplicationFrameWindow", true)]
    [InlineData(Transparent, "App", false)] // счётчик кадров поверх игры
    [InlineData(ToolWindow, "App", false)]
    [InlineData(ToolWindow | AppWindow, "App", true)] // такое окно есть на панели задач
    [InlineData(NoActivate, "App", false)] // экранная клавиатура
    [InlineData(0, "WorkerW", false)]
    [InlineData(0, "Windows.UI.Core.CoreWindow", false)]
    public void Island_makes_room_for_programs_only(uint exStyle, string className, bool expected) =>
        Assert.Equal(expected, FullscreenRule.IsWorkWindow(exStyle, className));
}
