using System.Numerics;
using Island.Core;
using Island.Interop;
using Island.Rendering;
using Island.Services;
using Windows.UI;
using Windows.UI.Composition;

namespace Island.Views;

/// <summary>
/// Месяц, как на образце concept/calendar.png: его листают и в нём выбирают день. Дней соседних месяцев в нём нет, и последняя неделя бывает лишней:
/// сколько места занято, говорит <see cref="Bottom"/>. Все числа нарисованы одной картинкой: сорок две отдельные надписи заняли бы
/// больше памяти, а под курсором хватает одного кружка, который переезжает с клетки на клетку.
/// </summary>
sealed class MonthView : Control
{
    static readonly Vector2 s_cell = new(24), s_mark = new(23);
    const float Header = 22, DotSize = 20, DotsAt = 21.5f;
    public static readonly Vector2 Dimensions = new(MonthGrid.Columns * s_cell.X, Header + MonthGrid.Rows * s_cell.Y);
    static readonly TextStyle s_day = TextStyle.Figures(14), s_dot = TextStyle.Body with { Size = DotSize };

    /// <summary>Если листают быстрее, месяцы сменяются без движения: иначе видна была бы одна рябь.</summary>
    const double SlideTime = 0.15;
    /// <summary>Точка нарисована буквой; на такую долю размера шрифта её середина ниже середины строки.</summary>
    const float DotLift = 0.16f;

    readonly record struct Look(MonthGrid Grid, DateTime Today);
    /// <param name="Today">Отметка сегодняшнего дня: она лежит под числами и ездит вместе с ними.</param>
    sealed record Layer(ContainerVisual Visual, SpriteVisual Today, CompositionDrawingSurface Surface);

    readonly Painter _painter;
    readonly Action<DateTime> _pick;
    readonly ContainerVisual _container;
    readonly CompositionDrawingSurface _names;
    readonly SpriteVisual _hover, _ring;
    /// <summary>Что отмечено у дня: события точкой под числом, праздник красным.</summary>
    const byte HasEvents = 1, Holiday = 2;

    readonly byte[] _marks = new byte[MonthGrid.Cells];
    Layer _shown;
    Layer? _spare; // понадобится, только если месяцы станут листать
    Look _painted;
    DayOfWeek? _paintedNames;
    DateTime _month;
    int? _pressed, _ringed, _hovered;
    double _flippedAt = double.NegativeInfinity;
    (int Cell, double At) _clicked = (-1, double.NegativeInfinity);

    /// <param name="pick">Пользователь щёлкнул по дню.</param>
    public MonthView(Painter painter, Vector2 position, Action<DateTime> pick) : base(position, Dimensions)
    {
        (_painter, _pick) = (painter, pick);
        var compositor = painter.Compositor;
        _container = compositor.CreateContainerVisual();
        _container.Offset = new(painter.Align(position), 0);

        _names = painter.CreateSurface(new(Dimensions.X, Header));
        _container.Children.InsertAtTop(painter.CreateSprite(_names, default));
        _ring = Circle(Palette.White(0.2));
        _ring.Opacity = 0;
        _hover = Circle(Palette.Hover);
        _hover.IsVisible = false;
        _shown = CreateLayer();
        Go(WindowsLook.Now, isAnimated: false);

        SpriteVisual Circle(Color color)
        {
            var circle = painter.CreateSprite(compositor.CreateColorBrush(color), default, s_mark);
            circle.Clip = painter.CreateRoundClip(s_mark, s_mark.Y / 2);
            _container.Children.InsertAtTop(circle);
            return circle;
        }
    }

    /// <summary>Где под последней неделей месяца кончается занятое место, от верха самого месяца.</summary>
    public float Bottom => Header + (Grid.CellOf(_month.AddMonths(1).AddDays(-1))!.Value / MonthGrid.Columns + 1) * s_cell.Y;

    public override Visual Visual => _container;
    /// <summary>Только дни этого месяца: под короткими месяцами на том же месте стоят строка и слово «Вернуть».</summary>
    public override bool Contains(Vector2 point) => IsVisible && !IsAway && CellAt(point) is not null;

    /// <summary>На месте дней сейчас выбирают месяц: они растворились и на мышь не отвечают.</summary>
    public bool IsAway { get; set; }

    /// <summary>Первое число показанного месяца.</summary>
    public DateTime Month => _month;

    public MonthGrid Grid => MonthGrid.For(_month, WindowsLook.FirstDayOfWeek);

    /// <summary>Показывает месяц, в котором лежит этот день.</summary>
    /// <param name="isAnimated">false, пока месяца ещё не видно.</param>
    public void Go(DateTime day, bool isAnimated)
    {
        var month = new DateTime(day.Year, day.Month, 1);
        if (month == _month || month.Year is < 1900 or > 2200) return; // дальше Windows не знает, как назвать дату
        double now = Clock.Now;
        if (isAnimated && now - _flippedAt > SlideTime) Slide(month > _month ? 1 : -1);
        if (isAnimated) _flippedAt = now;
        _month = month;
        // День, видный в обоих месяцах, стоит в них на разных местах, и кольцо полетело бы через все числа.
        _ringed = null;
        _ring.StopAnimation("Opacity");
        _ring.Opacity = 0;
    }

    /// <summary>Прежний месяц уходит, новый въезжает с той стороны, в которую листали.</summary>
    void Slide(int direction)
    {
        var compositor = _painter.Compositor;
        (_shown, _spare) = (_spare ?? CreateLayer(), _shown);
        _painted = default; // на этой поверхности пусто или лежит другой месяц
        var home = new Vector3(0, _painter.Align(new(0, Header)).Y, 0);
        compositor.Fade(_spare.Visual, 0, 80);
        compositor.Spring(_spare.Visual, "Offset", home + new Vector3(-20 * direction, 0, 0), new(0.3, 0.95));
        _shown.Visual.StopAnimation("Opacity");
        _shown.Visual.Opacity = 0;
        _shown.Visual.StopAnimation("Offset");
        _shown.Visual.Offset = home + new Vector3(24 * direction, 0, 0);
        compositor.Spring(_shown.Visual, "Offset", home, new(0.35, 0.85));
        compositor.Fade(_shown.Visual, 1, 160, delay: 40); // числа двух месяцев не должны накладываться друг на друга
    }

    Layer CreateLayer()
    {
        // Кружок сегодняшнего дня рисует DWM, а не Direct2D: тот разбивает каждую сглаженную фигуру на треугольники, и до мегабайта памяти на это потом не возвращалось.
        var today = _painter.CreateSprite(_painter.Compositor.CreateColorBrush(Palette.Red), default, s_mark);
        today.Clip = _painter.CreateRoundClip(s_mark, s_mark.Y / 2);
        var surface = _painter.CreateSurface(new(Dimensions.X, MonthGrid.Rows * s_cell.Y));
        var layer = _painter.Compositor.CreateContainerVisual();
        layer.Offset = new(_painter.Align(new(0, Header)), 0);
        layer.Children.InsertAtTop(today);
        layer.Children.InsertAtTop(_painter.CreateSprite(surface, default));
        _container.Children.InsertAtTop(layer);
        return new(layer, today, surface);
    }

    /// <param name="selected">Выбранный день, если он есть.</param>
    /// <param name="count">Сколько событий в этот день.</param>
    /// <param name="isHoliday">Официальный ли это выходной.</param>
    public void Update(DateTime today, DateTime? selected, Func<DateTime, int> count, Func<DateTime, bool> isHoliday)
    {
        var look = new Look(Grid, today.Date);
        bool isChanged = look != _painted;
        for (int cell = 0; cell < MonthGrid.Cells; cell++)
        {
            byte marks = (byte)((count(look.Grid[cell]) > 0 ? HasEvents : 0) | (isHoliday(look.Grid[cell]) ? Holiday : 0));
            isChanged |= marks != _marks[cell];
            _marks[cell] = marks;
        }
        if (isChanged)
        {
            _painted = look;
            _shown.Today.IsVisible = look.Grid.IsOwn(look.Today);
            if (look.Grid.CellOf(look.Today) is { } its) _shown.Today.Offset = new(PlaceOf(its) - new Vector2(0, _painter.Align(new(0, Header)).Y), 0);
            _painter.Paint(_shown.Surface, PaintDays);
        }
        if (_paintedNames != WindowsLook.FirstDayOfWeek)
        {
            _paintedNames = WindowsLook.FirstDayOfWeek;
            _painter.Paint(_names, PaintNames);
        }
        PutRing(selected is { } day && look.Grid.IsOwn(day) ? look.Grid.CellOf(day) : null);
    }

    /// <summary>Кружок переезжает к выбранному дню, а если среди клеток его нет, исчезает.</summary>
    void PutRing(int? cell)
    {
        if (cell == _ringed) return;
        if (cell is { } at)
        {
            var place = new Vector3(PlaceOf(at), 0);
            if (_ringed is not null) _painter.Compositor.Spring(_ring, "Offset", place, new(0.3, 0.85));
            else
            {
                _ring.StopAnimation("Offset");
                _ring.Offset = place;
            }
        }
        if (cell is null != _ringed is null) _painter.Compositor.Fade(_ring, cell is null ? 0 : 1, 120);
        _ringed = cell;
    }

    /// <summary>Угол отметки в этой клетке.</summary>
    Vector2 PlaceOf(int cell) => _painter.Align(new Vector2(cell % MonthGrid.Columns, cell / MonthGrid.Columns) * s_cell + new Vector2(0, Header) + (s_cell - s_mark) / 2);

    int? CellAt(Vector2 point)
    {
        var place = (point - Position - new Vector2(0, Header)) / s_cell;
        int column = (int)MathF.Floor(place.X), row = (int)MathF.Floor(place.Y);
        if (column is < 0 or >= MonthGrid.Columns || row is < 0 or >= MonthGrid.Rows) return null;
        int cell = row * MonthGrid.Columns + column;
        return Grid.IsOwn(Grid[cell]) ? cell : null;
    }

    public override void Move(Vector2 point)
    {
        var cell = CellAt(point);
        if (cell == _hovered) return;
        _hovered = cell;
        _hover.IsVisible = cell is not null;
        if (cell is { } at) _hover.Offset = new(PlaceOf(at), 0);
    }

    public override void Hover(bool isOver)
    {
        if (isOver) return; // где именно курсор, скажет Move
        _hovered = null;
        _hover.IsVisible = false;
    }

    public override void Press(Vector2 point) => _pressed = CellAt(point);

    public override void Release(Vector2? point)
    {
        var pressed = _pressed;
        _pressed = null;
        if (pressed is not { } cell || point is not { } at || CellAt(at) != cell) return;
        // Второй щелчок двойного снял бы выбор, а если первый перелистнул месяц, попал бы уже в другой день.
        double now = Clock.Now;
        bool isDouble = _clicked.Cell == cell && now - _clicked.At < PanelView.DoubleClickTime;
        _clicked = (cell, now);
        if (!isDouble) _pick(_painted.Grid[cell]);
    }

    static bool IsWeekend(DayOfWeek day) => day is DayOfWeek.Saturday or DayOfWeek.Sunday;

    void PaintNames(DrawingContext context)
    {
        for (int column = 0; column < MonthGrid.Columns; column++)
        {
            var day = (DayOfWeek)(((int)_paintedNames!.Value + column) % MonthGrid.Columns);
            _painter.Write(context, WindowsLook.DayName(day)[..1].ToUpperInvariant(), s_day, new(column * s_cell.X, 0), new(s_cell.X, Header), IsWeekend(day) ? Palette.Quiet : Palette.Ink);
        }
    }

    void PaintDays(DrawingContext context)
    {
        var (grid, today) = _painted;
        for (int cell = 0; cell < MonthGrid.Cells; cell++)
        {
            var day = grid[cell];
            if (!grid.IsOwn(day)) continue;
            var corner = new Vector2(cell % MonthGrid.Columns, cell / MonthGrid.Columns) * s_cell;
            var color = day == today ? Palette.Ink : (_marks[cell] & Holiday) != 0 ? Palette.Red : IsWeekend(day.DayOfWeek) ? Palette.Quiet : Palette.Ink;
            _painter.Write(context, $"{day.Day}", s_day, corner, s_cell, color);
            // Точки — буквы, а не фигуры: см. CreateLayer. На красном кружке сегодняшнего дня ей нет места, его события и так рядом.
            if ((_marks[cell] & HasEvents) != 0 && day != today) _painter.Write(context, "·", s_dot, corner + new Vector2(0, DotsAt - s_cell.Y / 2 - DotSize * DotLift), s_cell, Palette.Quiet);
        }
    }
}
