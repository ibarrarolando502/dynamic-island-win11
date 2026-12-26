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
/// больше памяти, а под курсором хватает одной, которая переезжает с клетки на клетку, см. <see cref="Lens"/>.
/// </summary>
sealed class MonthView : Control
{
    static readonly Vector2 s_cell = new(31, 22), s_mark = new(21);
    const float Header = 22, DotSize = 20, DotsAt = 19.6f;
    public static readonly Vector2 Dimensions = new(MonthGrid.Columns * s_cell.X, Header + MonthGrid.Rows * s_cell.Y);
    static readonly TextStyle s_day = TextStyle.Figures(14), s_dot = TextStyle.Body with { Size = DotSize };

    /// <summary>Если листают быстрее, месяцы сменяются без движения: иначе видна была бы одна рябь.</summary>
    const double SlideTime = 0.15;
    /// <summary>Точка нарисована буквой; на такую долю размера шрифта её середина ниже середины строки.</summary>
    const float DotLift = 0.16f;

    /// <param name="Chosen">Клетка выбранного дня: число в ней чёрное, под ним белый кружок.</param>
    readonly record struct Look(MonthGrid Grid, DateTime Today, int? Chosen);
    /// <param name="Today">Отметка сегодняшнего дня: она лежит под числами и ездит вместе с ними.</param>
    sealed record Layer(ContainerVisual Visual, SpriteVisual Today, CompositionDrawingSurface Surface);

    readonly Painter _painter;
    readonly Action<DateTime> _pick;
    readonly ContainerVisual _container;
    readonly CompositionDrawingSurface _names;
    readonly SpriteVisual _ring;
    readonly Lens _lens;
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
        _ring = painter.CreateSprite(compositor.CreateColorBrush(Palette.Ink), default, s_mark);
        _ring.Clip = painter.CreateRoundClip(s_mark, s_mark.Y / 2);
        _ring.Opacity = 0;
        _container.Children.InsertAtTop(_ring);
        _shown = CreateLayer();
        _lens = new(painter, s_cell, 17.8f, TextStyle.Figures(18)); // точка под числом остаётся на виду
        _container.Children.InsertAtTop(_lens.Visual);
        Go(WindowsLook.Now, isAnimated: false);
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
        _container.Children.InsertAbove(layer, _ring);
        return new(layer, today, surface);
    }

    /// <param name="selected">Выбранный день, если он есть.</param>
    /// <param name="count">Сколько событий в этот день.</param>
    /// <param name="isHoliday">Официальный ли это выходной.</param>
    public void Update(DateTime today, DateTime? selected, Func<DateTime, int> count, Func<DateTime, bool> isHoliday)
    {
        int? chosen = selected is { } day && Grid.IsOwn(day) ? Grid.CellOf(day) : null;
        var look = new Look(Grid, today.Date, chosen);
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
            Light(_hovered); // под курсором теперь может быть другое число
        }
        if (_paintedNames != WindowsLook.FirstDayOfWeek)
        {
            _paintedNames = WindowsLook.FirstDayOfWeek;
            _painter.Paint(_names, PaintNames);
        }
        PutRing(chosen);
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
        Light(cell);
    }

    /// <summary>Число под курсором подрастает. Отмеченным расти незачем: кружок у них и так свой.</summary>
    void Light(int? cell)
    {
        if (cell is not { } at || !_painted.Grid.IsOwn(_painted.Grid[at]) || at == _painted.Chosen || _painted.Grid[at] == _painted.Today) _lens.Hide();
        else _lens.Show($"{_painted.Grid[at].Day}", ColorOf(at), new Vector2(at % MonthGrid.Columns + 0.5f, at / MonthGrid.Columns + 0.5f) * s_cell + new Vector2(0, Header));
    }

    Color ColorOf(int cell)
    {
        var day = _painted.Grid[cell];
        return cell == _painted.Chosen && day != _painted.Today ? Palette.Body : day == _painted.Today ? Palette.Ink : (_marks[cell] & Holiday) != 0 ? Palette.Red : IsWeekend(day.DayOfWeek) ? Palette.Quiet : Palette.Ink;
    }

    public override void Hover(bool isOver)
    {
        if (isOver) return; // где именно курсор, скажет Move
        _hovered = null;
        _lens.Hide();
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
        var (grid, today, chosen) = _painted;
        for (int cell = 0; cell < MonthGrid.Cells; cell++)
        {
            var day = grid[cell];
            if (!grid.IsOwn(day)) continue;
            var corner = new Vector2(cell % MonthGrid.Columns, cell / MonthGrid.Columns) * s_cell;
            _painter.Write(context, $"{day.Day}", s_day, corner, s_cell, ColorOf(cell));
            // Точки — буквы, а не фигуры: см. CreateLayer. На кружке сегодняшнего и выбранного дня ей нет места, их события и так рядом.
            if ((_marks[cell] & HasEvents) != 0 && day != today && cell != chosen) _painter.Write(context, "·", s_dot, corner + new Vector2(0, DotsAt - s_cell.Y / 2 - DotSize * DotLift), s_cell, Palette.Quiet);
        }
    }
}
