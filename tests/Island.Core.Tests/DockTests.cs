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
    public void WinInAGameBringsTheBarWithTheMenu()
    {
        Play();
        _model.Call(20);
        Assert.True(_model.IsCalled);
        _model.SetHeld(true, 20);
        _model.SetHidden(true); // об игре панель напоминает себе при каждом обновлении
        Assert.Equal(DockMode.Out, At(20));
        Assert.Equal(DockMode.Out, At(500)); // «Пуск» открыт
        _model.SetHeld(false, 500);
        _model.SetHidden(true);
        Assert.Equal(DockMode.Out, At(500 + DockModel.LeaveDelay / 2));
        Assert.Equal(DockMode.Hidden, At(500 + DockModel.LeaveDelay));
        Assert.False(_model.IsCalled);
        _model.PointerEnter(502); // а курсору в игре она по-прежнему не отвечает
        Assert.Equal(DockMode.Hidden, At(600));
    }

    /// <summary>Меню закрыли, а щёлкают по значку на самой панели.</summary>
    [Fact]
    public void CalledBarWaitsForThePointer()
    {
        Play();
        _model.Call(20);
        _model.SetHeld(true, 20);
        _model.PointerEnter(21);
        _model.SetHeld(false, 22);
        _model.SetHidden(true);
        Assert.True(_model.IsPointerOver);
        Assert.Equal(DockMode.Out, At(60));
        _model.PointerLeave(60);
        Assert.Equal(DockMode.Hidden, At(60 + DockModel.LeaveDelay));
    }

    /// <summary>Меню не открылось: одна панель поверх игры висеть не должна.</summary>
    [Fact]
    public void CalledBarWithoutTheMenuLeavesItself()
    {
        Play();
        _model.Call(20);
        Assert.Equal(DockMode.Out, At(20));
        Assert.Equal(DockMode.Hidden, At(20 + DockModel.GlanceDuration));
    }

    /// <summary>В игру вернулись по Alt+Tab, а курсор остался под открытым меню.</summary>
    [Fact]
    public void GameInFrontAgainDismissesTheBarAtOnce()
    {
        Play();
        _model.Call(20);
        _model.SetHeld(true, 20);
        _model.PointerEnter(21);
        _model.Dismiss();
        _model.SetHidden(true);
        Assert.Equal(DockMode.Hidden, At(22));
        Assert.False(_model.IsPointerOver);
        _model.SetHeld(false, 22);
        Assert.Equal(DockMode.Hidden, At(40));
        _model.Call(40); // и зовётся снова как ни в чём не бывало
        Assert.Equal(DockMode.Out, At(40));
    }

    [Fact]
    public void NextGameDoesNotSeeTheCalledBar()
    {
        Play();
        _model.Call(20);
        _model.SetHeld(true, 20);
        _model.SetHidden(false);
        Assert.Equal(DockMode.Out, At(21));
        _model.SetHidden(true);
        Assert.Equal(DockMode.Hidden, At(22));
        _model.SetHidden(false);
        _model.Call(23); // без игры звать незачем
        Assert.False(_model.IsCalled);
    }

    void Play()
    {
        _model.SetCovered(true, 10, isFullscreen: true);
        _model.SetHidden(true);
        Assert.Equal(DockMode.Hidden, At(11));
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

    IReadOnlyList<DockApp> Arrange(AppInfo[]? pins, (AppInfo, AppWindow)[] windows, nint active = 0, params nint[] calling) => _row.Arrange(pins, windows, active, calling.ToHashSet());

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
        Arrange([Edge, Files], [Window(Edge, 1), Window(Game, 2)]);
        AssertRow("MSEdge1 Microsoft.Windows.Explorer*0 game1", Arrange([Files], [Window(Edge, 1), Window(Game, 2)])); // и место у неё прежнее
        AssertRow("Microsoft.Windows.Explorer*0 game1", Arrange([Files], [Window(Game, 2)]));
    }

    [Fact]
    public void PinnedWhileRunningKeepsItsPlace()
    {
        Arrange([Edge], [Window(Notes, 3), Window(Game, 2)]);
        AssertRow("MSEdge*0 game1 notes*1", Arrange([Edge, Notes], [Window(Notes, 3), Window(Game, 2)]));
        AssertRow("MSEdge*0 game1 notes*0", Arrange([Edge, Notes], [Window(Game, 2)])); // закрыли последнее окно, а место осталось
        AssertRow("MSEdge*0 notes*0", Arrange([Edge, Notes], []));
    }

    [Fact]
    public void WindowsOfOneAppShareOnePlace()
    {
        var row = Arrange([Files], [Window(Files, 3), Window(Game, 2), Window(Files, 1)], active: 1);
        AssertRow("Microsoft.Windows.Explorer*2 game1", row);
        Assert.True(row[0].IsActive);
        Assert.Equal([3, 1], row[0].Windows.Select(window => window.Handle));
    }

    [Fact]
    public void PinsThatCameLaterStandFirst()
    {
        AssertRow("game1 MSEdge1", Arrange(null, [Window(Edge, 2), Window(Game, 1)])); // закреплённых ещё читают
        Assert.False(_row.KnowsPins); // и записывать порядок по такому ряду нельзя
        AssertRow("Microsoft.Windows.Explorer*0 MSEdge*1 game1", Arrange([Files, Edge], [Window(Edge, 2), Window(Game, 1)]));
        Assert.True(_row.KnowsPins);
    }

    [Fact]
    public void MovedStayWhereTheyWerePut()
    {
        (AppInfo, AppWindow)[] open = [Window(Notes, 3), Window(Game, 2)];
        Arrange([Edge, Files], open);
        Assert.True(_row.Move("GAME", 0));
        Assert.False(_row.Move("game", 0));
        Assert.False(_row.Move("нет такой", 1));
        AssertRow("game1 MSEdge*0 Microsoft.Windows.Explorer*0 notes1", Arrange([Edge, Files], open));
        Assert.True(_row.Move("MSEdge", 99)); // дальше конца не бывает
        Assert.Equal(["game", "Microsoft.Windows.Explorer", "notes", "MSEdge"], _row.Order);
        AssertRow("game1 Microsoft.Windows.Explorer*0 notes1 MSEdge*0", Arrange([Files, Edge], open)); // закреплённые переставлены и в своём списке
        AssertRow("game1 Microsoft.Windows.Explorer*0 notes1 MSEdge*0 paint*0", Arrange([Files, Edge, App("paint")], open)); // новая — за последней закреплённой
        AssertRow("Microsoft.Windows.Explorer*0 notes1 MSEdge*0", Arrange([Files, Edge], [Window(Notes, 3)]));
    }

    [Fact]
    public void OwnOrderOfPinsWins()
    {
        Arrange([Edge, Files], [Window(Game, 1)]);
        _row.Move("game", 1);
        AssertRow("Microsoft.Windows.Explorer*0 game1 MSEdge*0", Arrange([Files, Edge], [Window(Game, 1)])); // порядок пришёл из настроек, а чужое место среди них осталось
    }

    [Fact]
    public void RecognizedPinStaysAmongItsNeighbours()
    {
        const string byPath = "{GUID}\\steam.exe", own = "Valve.Steam.Client";
        Arrange([Edge, App(byPath)], [Window(Game, 1)]);
        _row.Move("game", 1);
        _row.Rename(byPath, own); // узнали по окну, как она себя зовёт
        AssertRow($"MSEdge*0 game1 {own}*1", Arrange([Edge, App(own)], [Window(App(own), 2), Window(Game, 1)]));
        _row.Rename("нет такой", "другая");
        _row.Rename("game", own); // под новым именем уже стоит: второго места не бывает
        Assert.Equal(["MSEdge", own], _row.Order);
    }

    [Fact]
    public void PinRecognizedLateKeepsItsPlace()
    {
        const string byPath = "{GUID}\\steam.exe", own = "Valve.Steam.Client";
        AssertRow($"MSEdge*0 {byPath}*0 Microsoft.Windows.Explorer*0 {own}1", Arrange([Edge, App(byPath), Files], [Window(App(own), 1)])); // окно уже есть, а чьё оно, узнают чуть позже
        _row.Rename(byPath, own);
        AssertRow($"MSEdge*0 {own}*1 Microsoft.Windows.Explorer*0", Arrange([Edge, App(own), Files], [Window(App(own), 1)]));
    }

    [Fact]
    public void RenamedPinKeepsItsPlace()
    {
        Arrange([Edge, App("{GUID}\\steam.exe"), Files], [Window(Game, 1)]);
        _row.Move("game", 2);
        AssertRow("MSEdge*0 Valve.Steam.Client*1 game1 Microsoft.Windows.Explorer*0", Arrange([Edge, App("Valve.Steam.Client"), Files], [Window(Game, 1), Window(App("Valve.Steam.Client"), 2)])); // окна зовут программу иначе, чем ярлык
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
        float line = DockLayout.LineAt(4, DockLayout.AppsAt(1), DockLayout.Cell), side = DockLayout.SideWidth(4, 49);
        Assert.InRange(line, 305, 309);
        Assert.InRange(line + side, 508, 518);
        Assert.InRange(line + DockLayout.GlyphAt(0), 341, 345);
        Assert.InRange(line + DockLayout.ClockAt(4), 446, 452);
    }

    [Fact]
    public void ShrinksOnNarrowScreen()
    {
        float side = DockLayout.SideWidth(4, 60), left = DockLayout.AppsAt(3);
        Assert.Equal(DockLayout.Cell, DockLayout.CellFor(10, left, side, 1060));
        float cell = DockLayout.CellFor(18, left, side, 1060);
        Assert.InRange(cell, DockLayout.NarrowCell, DockLayout.Cell - 1);
        Assert.True(DockLayout.LineAt(18, left, cell) + side <= 1060);
        Assert.Equal(DockLayout.NarrowCell, DockLayout.CellFor(60, left, side, 1060));
        Assert.True(DockLayout.LineAt(DockLayout.Capacity(left, side, 1060), left, DockLayout.NarrowCell) + side <= 1060);
        Assert.True(DockLayout.Capacity(DockLayout.AppsAt(0), side, 1060) > DockLayout.Capacity(left, side, 1060)); // без кнопок программ помещается больше
    }

    [Fact]
    public void AppsStandRightAfterTheButtons()
    {
        Assert.Equal(DockLayout.ButtonAt(0), DockLayout.AppsAt(0) + DockLayout.Cell / 2); // кнопок нет: первая программа на их месте
        for (int buttons = 1; buttons <= 3; buttons++) Assert.InRange(DockLayout.AppsAt(buttons) + DockLayout.Cell / 2 - DockLayout.ButtonAt(buttons - 1), DockLayout.Cell, DockLayout.Cell + 1);
    }

    [Theory]
    [InlineData(-500, 0)]
    [InlineData(100, 0)]
    [InlineData(145.9f, 0)]
    [InlineData(146.1f, 1)]
    [InlineData(230, 2)]
    [InlineData(9000, 3)]
    public void CarriedIconStandsOverThePlaceUnderIt(float middle, int place) => Assert.Equal(place, DockLayout.PlaceAt(middle, 100, DockLayout.Cell, 4));
}
