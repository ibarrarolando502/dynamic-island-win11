using Island.Core.Dock;

namespace Island.Core.Tests;

public class DockModelTests
{
    readonly DockModel _model = new();

    DockMode At(double now) => _model.Update(now);

    [Fact]
    public void StaysOnFreeDesktop()
    {
        _model.PointerEnter(1);
        _model.PointerLeave(2);
        Assert.Equal(DockMode.Out, At(100));
        Assert.Equal(double.PositiveInfinity, _model.NextChange);
    }

    [Fact]
    public void TucksUnderMaximizedWindowAndReturnsWhenItIsGone()
    {
        _model.SetCovered(true, 10);
        Assert.Equal(DockMode.Out, At(10.1));
        Assert.Equal(DockMode.Tucked, At(10 + DockModel.CoverDelay));
        _model.SetCovered(false, 20);
        Assert.Equal(DockMode.Out, At(20));
    }

    [Fact]
    public void DoesNotFlickerBetweenWindows()
    {
        _model.SetCovered(true, 10);
        _model.SetCovered(false, 10.05);
        Assert.Equal(DockMode.Out, At(11));
    }

    [Fact]
    public void ComesToPointerAndLeavesAfterIt()
    {
        Tuck();
        _model.PointerEnter(20);
        Assert.Equal(DockMode.Tucked, At(20.05));
        Assert.Equal(DockMode.Out, At(20 + DockModel.RevealDelay));
        Assert.Equal(DockMode.Out, At(60));
        _model.PointerLeave(60);
        Assert.Equal(DockMode.Out, At(60.2));
        Assert.Equal(60 + DockModel.LeaveDelay, _model.NextChange);
        Assert.Equal(DockMode.Tucked, At(60 + DockModel.LeaveDelay));
    }

    [Fact]
    public void IgnoresPointerPassingBy()
    {
        Tuck();
        _model.PointerEnter(20);
        _model.PointerLeave(20.05);
        Assert.Equal(DockMode.Tucked, At(21));
        Assert.Equal(double.PositiveInfinity, _model.NextChange);
    }

    [Fact]
    public void WaitsLongerOverMovie()
    {
        _model.SetCovered(true, 1, isFullscreen: true);
        At(10);
        _model.PointerEnter(20);
        Assert.Equal(DockMode.Tucked, At(20 + DockModel.RevealDelay + 0.1));
        Assert.Equal(DockMode.Out, At(20 + DockModel.FullscreenRevealDelay));
    }

    [Fact]
    public void ReturningPointerKeepsIt()
    {
        Tuck();
        _model.PointerEnter(20);
        At(21);
        _model.PointerLeave(22);
        _model.PointerEnter(22.2);
        Assert.Equal(DockMode.Out, At(30));
    }

    [Fact]
    public void DoesNotRunAwayFromUnderPointer()
    {
        _model.PointerEnter(5); // щёлкнули по значку, и окно развернулось
        _model.SetCovered(true, 6);
        Assert.Equal(DockMode.Out, At(30));
        _model.PointerLeave(31);
        Assert.Equal(DockMode.Tucked, At(32));
    }

    [Fact]
    public void StaysWhileStartMenuIsOpen()
    {
        Tuck();
        _model.SetHeld(true, 20);
        Assert.Equal(DockMode.Out, At(20));
        _model.PointerEnter(21);
        _model.PointerLeave(22);
        Assert.Equal(DockMode.Out, At(40));
        _model.SetHeld(false, 41);
        Assert.Equal(DockMode.Tucked, At(42));
    }

    [Fact]
    public void GameHidesItCompletely()
    {
        _model.SetCovered(true, 10);
        _model.SetHidden(true);
        Assert.Equal(DockMode.Hidden, At(11));
        _model.PointerEnter(12);
        Assert.False(_model.IsPointerOver);
        Assert.Equal(DockMode.Hidden, At(13));
        _model.SetHidden(false);
        Assert.Equal(DockMode.Tucked, At(14));
    }

    [Fact]
    public void CalledByKeyLeavesItself()
    {
        Tuck();
        _model.Reveal(20);
        Assert.Equal(DockMode.Out, At(20));
        Assert.Equal(DockMode.Tucked, At(20 + DockModel.GlanceDuration));
    }

    void Tuck()
    {
        _model.SetCovered(true, 1);
        Assert.Equal(DockMode.Tucked, At(10));
    }
}

public class DockRowTests
{
    readonly DockRow _row = new();
    static readonly AppInfo Edge = App("MSEdge"), Files = App("Microsoft.Windows.Explorer"), Game = App("game"), Notes = App("notes");
    static AppInfo App(string id) => new(id, id, "", null);
    static (AppInfo, AppWindow) Window(AppInfo app, nint handle) => (app, new(handle, $"окно {handle}"));

    IReadOnlyList<DockApp> Arrange(AppInfo[] pins, (AppInfo, AppWindow)[] windows, nint active = 0, params nint[] calling) => _row.Arrange(pins, windows, active, calling.ToHashSet());

    static void AssertRow(string expected, IReadOnlyList<DockApp> row) => Assert.Equal(expected, string.Join(' ', row.Select(app => $"{app.Id}{(app.IsPinned ? "*" : "")}{app.Windows.Count}")));

    [Fact]
    public void PinsComeFirstEvenWhenClosed() =>
        AssertRow("MSEdge*0 Microsoft.Windows.Explorer*2 game1", Arrange([Edge, Files], [Window(Game, 1), Window(Files, 2), Window(Files, 3)]));

    [Fact]
    public void RunningKeepTheirPlaces()
    {
        AssertRow("notes1 game1", Arrange([], [Window(Game, 1), Window(Notes, 2)])); // с нижним работали раньше, и открыли его, скорее всего, тоже
        AssertRow("notes1 game1", Arrange([], [Window(Notes, 2), Window(Game, 1)]));
        AssertRow("notes1 game1 MSEdge1", Arrange([], [Window(Edge, 3), Window(Notes, 2), Window(Game, 1)]));
        AssertRow("game1 MSEdge1", Arrange([], [Window(Edge, 3), Window(Game, 1)]));
        AssertRow("game1 MSEdge1 notes1", Arrange([], [Window(Notes, 4), Window(Edge, 3), Window(Game, 1)])); // закрыли и открыли снова: теперь последняя
    }

    [Fact]
    public void UnpinnedStaysWhileRunning()
    {
        Arrange([Edge], [Window(Edge, 1), Window(Game, 2)]);
        AssertRow("game1 MSEdge1", Arrange([], [Window(Edge, 1), Window(Game, 2)]));
    }

    [Fact]
    public void MarksActiveAndCalling()
    {
        var row = Arrange([Edge], [Window(Edge, 1), Window(Game, 2)], active: 1, calling: 2);
        Assert.True(row[0] is { IsActive: true, IsCalling: false });
        Assert.True(row[1] is { IsActive: false, IsCalling: true });
    }

    [Fact]
    public void SameAppUnderDifferentCase() => AssertRow("MSEdge*1", Arrange([Edge, App("msedge")], [Window(App("MSEDGE"), 1)]));
}

public class DockLayoutTests
{
    /// <summary>На образце четыре программы и пять значков справа; от края до края 513 пикселей, черта на 306-м.</summary>
    [Fact]
    public void MatchesSample()
    {
        float line = DockLayout.LineAt(4, DockLayout.Cell), side = DockLayout.SideWidth(4, 49);
        Assert.InRange(line, 305, 309);
        Assert.InRange(line + side, 508, 518);
        Assert.InRange(line + DockLayout.GlyphAt(0), 341, 345);
        Assert.InRange(line + DockLayout.ClockAt(4), 446, 452);
    }

    [Fact]
    public void ShrinksOnNarrowScreen()
    {
        float side = DockLayout.SideWidth(4, 60);
        Assert.Equal(DockLayout.Cell, DockLayout.CellFor(10, side, 1060));
        float cell = DockLayout.CellFor(20, side, 1060);
        Assert.InRange(cell, DockLayout.NarrowCell, DockLayout.Cell - 1);
        Assert.True(DockLayout.LineAt(20, cell) + side <= 1060);
        Assert.Equal(DockLayout.NarrowCell, DockLayout.CellFor(60, side, 1060));
        Assert.True(DockLayout.LineAt(DockLayout.Capacity(side, 1060), DockLayout.NarrowCell) + side <= 1060);
    }
}
