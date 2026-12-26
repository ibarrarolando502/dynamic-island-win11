using System.Numerics;
using Island.Core;
using Island.Rendering;
using Island.Services;
using Windows.UI;
using Windows.UI.Composition;

namespace Island.Views;

/// <summary>
/// Выбор месяца и года на том же месте, где стояли дни. Сверху три года: посередине показанный, по краям соседние, и за них идут дальше;
/// под ними в тех же трёх столбцах двенадцать месяцев. Отмечены они, как дни: красным — нынешний, белым — показанный, а под курсором подрастают.
/// </summary>
sealed class MonthPicker : Control
{
    const int Columns = 3, Rows = 4;
    const float YearHeight = 20, MonthsTop = 28;
    static readonly Vector2 s_cell = new(MathF.Floor(MonthView.Dimensions.X / Columns), 31), s_pill = new(58, 27), s_yearCell = new(s_cell.X, YearHeight);
    static readonly Vector2 s_size = new(Columns * s_cell.X, MonthsTop + Rows * s_cell.Y);

    readonly Painter _painter;
    readonly Action<DateTime> _go;
    readonly Action _close;
    readonly ContainerVisual _container;
    CompositionDrawingSurface? _yearsPicture;
    CompositionDrawingSurface _monthsPicture = null!;
    SpriteVisual _years = null!, _chosen = null!, _current = null!;
    Lens _month = null!, _year = null!; // то, на что навели
    (int Chosen, int Current) _painted; // какие месяцы отмечены на картинке
    DateTime _shown;
    int _paintedYear;
    int? _hovered, _pressed, _marked;

    /// <param name="go">Показать этот месяц.</param>
    /// <param name="close">Месяц выбран, пора вернуть дни.</param>
    public MonthPicker(Painter painter, Vector2 position, Action<DateTime> go, Action close) : base(position, s_size)
    {
        (_painter, _go, _close) = (painter, go, close);
        _container = painter.Compositor.CreateContainerVisual();
        (_container.Offset, _container.CenterPoint, _container.Opacity) = (new(painter.Align(position), 0), new(s_size / 2, 0), 0);
    }

    public override Visual Visual => _container;

    /// <summary>Сколько места он занимает по высоте.</summary>
    public static float Height => s_size.Y;

    /// <summary>Закрытый, он не отвечает на мышь, хотя и лежит поверх дней.</summary>
    public bool IsOpen { get; private set; }

    protected override Vector2 Padding => new(0, 4);
    public override bool Contains(Vector2 point) => IsOpen && base.Contains(point);

    public void Open(bool isOpen)
    {
        if (IsOpen == isOpen) return;
        IsOpen = isOpen;
        if (isOpen)
        {
            Renew(); // второй щелчок двойного по названию месяца пришёлся бы на год
            (_paintedYear, _marked) = (0, null);
            if (_yearsPicture is null) Create();
        }
        else Light(null);
        _painter.Compositor.Fade(_container, isOpen ? 1 : 0, isOpen ? 160 : 90, delay: isOpen ? 40 : 0);
    }

    /// <summary>Рисуется, только когда впервые понадобился: в календарь чаще заходят взглянуть на день.</summary>
    void Create()
    {
        var compositor = _painter.Compositor;
        _chosen = Pill(Palette.Ink);
        _current = Pill(Palette.Red);
        _monthsPicture = _painter.CreateSurface(new(s_size.X, Rows * s_cell.Y));
        _container.Children.InsertAtTop(_painter.CreateSprite(_monthsPicture, new(0, MonthsTop)));

        _yearsPicture = _painter.CreateSurface(new(s_size.X, YearHeight));
        _years = _painter.CreateSprite(_yearsPicture, default);
        var window = compositor.CreateContainerVisual();
        window.Clip = compositor.CreateRectangleClip(0, 0, s_size.X, YearHeight);
        window.Children.InsertAtTop(_years);
        _container.Children.InsertAtTop(window);
        (_month, _year) = (new(_painter, s_cell, s_cell.Y, TextStyle.Strong with { Size = 17 }), new(_painter, s_yearCell, YearHeight, TextStyle.Small with { Size = 15.5f }));
        foreach (var lens in (ReadOnlySpan<Lens>)[_month, _year]) _container.Children.InsertAtTop(lens.Visual);

        SpriteVisual Pill(Color color)
        {
            var pill = _painter.CreateSprite(compositor.CreateColorBrush(color), default, s_pill);
            pill.Clip = _painter.CreateRoundClip(s_pill, s_pill.Y / 2);
            pill.IsVisible = false;
            _container.Children.InsertAtTop(pill);
            return pill;
        }
    }

    /// <param name="month">Показанный месяц.</param>
    public void Update(DateTime today, DateTime month)
    {
        _shown = month;
        if (!IsOpen) return;
        if (_paintedYear != month.Year)
        {
            int before = _paintedYear;
            _paintedYear = month.Year;
            _painter.Paint(_yearsPicture!, context =>
            {
                for (int i = 0; i < Columns; i++)
                    _painter.Write(context, $"{month.Year + i - 1}", TextStyle.Small, new(i * s_cell.X, 0), new(s_cell.X, YearHeight), i == 1 ? Palette.Red : Palette.Quiet);
            });
            // Годы уже новые, поэтому ряд ставится туда, где они стояли, и едет на своё место.
            _years.StopAnimation("Offset");
            _years.Offset = new(before == 0 ? 0 : Math.Sign(month.Year - before) * s_cell.X, 0, 0);
            if (before != 0) _painter.Compositor.Spring(_years, "Offset", default, new(0.3, 0.9));
        }
        _current.IsVisible = today.Year == month.Year;
        _current.Offset = PlaceOf(Columns + today.Month - 1, s_pill);

        var marks = (month.Month, today.Year == month.Year ? today.Month : 0);
        if (marks != _painted)
        {
            _painted = marks;
            _painter.Paint(_monthsPicture, context =>
            {
                for (int i = 0; i < Rows * Columns; i++)
                    _painter.Write(context, NameOf(i + 1), TextStyle.Strong, new Vector2(i % Columns, i / Columns) * s_cell - new Vector2(0, 1), s_cell, i + 1 == marks.Item1 && i + 1 != marks.Item2 ? Palette.Body : Palette.Ink);
            });
        }
        int cell = Columns + month.Month - 1;
        if (cell == _marked) return;
        var place = PlaceOf(cell, s_pill);
        if (_marked is not null) _painter.Compositor.Spring(_chosen, "Offset", place, new(0.3, 0.85));
        else
        {
            _chosen.StopAnimation("Offset");
            (_chosen.Offset, _chosen.IsVisible) = (place, true);
        }
        _marked = cell;
    }

    static string NameOf(int month) => WindowsLook.ShortMonth(new(2000, month, 1));

    // Клетки: сначала три года, потом двенадцать месяцев.
    static Vector2 MiddleOf(int cell) => new((cell % Columns + 0.5f) * s_cell.X, cell < Columns ? YearHeight / 2 : MonthsTop + (cell / Columns - 0.5f) * s_cell.Y);
    Vector3 PlaceOf(int cell, Vector2 size) => new(_painter.Align(MiddleOf(cell) - size / 2), 0);

    int? CellAt(Vector2 point)
    {
        var at = point - Position;
        if (at.X < 0 || at.X >= s_size.X || at.Y < -4 || at.Y >= s_size.Y) return null;
        int column = Math.Min((int)(at.X / s_cell.X), Columns - 1);
        return at.Y < YearHeight + 4 ? column : at.Y < MonthsTop ? null : (1 + (int)((at.Y - MonthsTop) / s_cell.Y)) * Columns + column;
    }

    void Light(int? cell)
    {
        if (cell == _hovered) return;
        _hovered = cell;
        if (cell is not { } at || at >= Columns && (at - Columns + 1 == _painted.Chosen || at - Columns + 1 == _painted.Current)) // отмеченным расти незачем
        {
            _month?.Hide();
            _year?.Hide();
        }
        else if (at < Columns)
        {
            _month.Hide();
            _year.Show($"{_shown.Year + at - 1}", at == 1 ? Palette.Red : Palette.Ink, MiddleOf(at));
        }
        else
        {
            _year.Hide();
            _month.Show(NameOf(at - Columns + 1), Palette.Ink, MiddleOf(at) - new Vector2(0, 1));
        }
    }

    public override void Move(Vector2 point) => Light(CellAt(point));

    public override void Hover(bool isOver)
    {
        if (!isOver) Light(null); // а где именно курсор, скажет Move
    }

    public override void Press(Vector2 point) => _pressed = CellAt(point);

    public override void Release(Vector2? point)
    {
        var pressed = _pressed;
        _pressed = null;
        if (pressed is not { } cell || point is not { } at || CellAt(at) != cell) return;
        if (cell is 0 or 2)
        {
            Light(null); // год на этом месте сейчас станет другим
            _go(_shown.AddYears(cell - 1));
        }
        else
        {
            if (cell >= Columns) _go(new(_shown.Year, cell - Columns + 1, 1));
            _close(); // и по самому году: он уже выбран
        }
    }
}
