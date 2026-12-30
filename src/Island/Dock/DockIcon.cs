using System.Numerics;
using Island.Core;
using Island.Core.Dock;
using Island.Interop;
using Island.Rendering;
using Island.Services;
using Island.Views;
using Windows.UI;
using Windows.UI.Composition;

namespace Island.Dock;

/// <summary>Что говорит о программе отметка под её значком. Open — это открытое меню «Пуск»: фон за ним есть, а черты нет.</summary>
enum DockMark { None, Running, Active, Calling, Open }

/// <summary>
/// Значок на панели. Программа под курсором вырастает от своего нижнего края и соседних не трогает, а «Пуск», поиск и «…» стоят неподвижно.
/// За программой, с которой работают, лежит серый фон, под ней черта цвета Windows, как и на панели самой Windows. У того, кто просит внимания, они янтарные. Отметка всегда одна, сколько бы окон у программы ни было.
/// Программу можно перенести на другое место: значок идёт за рукой, а куда он встанет, показывает <see cref="DockView"/>.
/// </summary>
sealed class DockIcon : Control
{
    /// <summary>Во сколько раз значок больше под курсором и меньше, пока его нажимают. Выросший, он всё ещё помещается на панели, но прыгать ему уже некуда, см. <see cref="Hop"/>.</summary>
    const float Grown = 1.3f, Shrunk = 0.88f;
    /// <summary>Во столько раз картинка подробнее своего размера: тогда она чёткая и под курсором.</summary>
    const float Detail = 2;
    const float PlateSize = 40, PlateRadius = 9;
    /// <summary>Отметка и просвет между ней и нижним краем панели: стоит она на фоне, у самого его края.</summary>
    const float LineWidth = 16, DotWidth = 6, LineHeight = 3, LineGap = 5;
    /// <summary>Дальше этого нажатый значок не щёлкнули, а понесли: рука при щелчке тоже вздрагивает.</summary>
    const float DragDistance = 6;

    readonly Painter _painter;
    readonly Compositor _compositor;
    readonly ContainerVisual _cell, _holder, _jumper;
    readonly Action _click;
    readonly IDockCarrier? _carrier;
    // Создаются, только когда понадобятся: открыты обычно не все программы.
    SpriteVisual? _plate, _line, _dot;
    CompositionColorBrush? _plateInk, _lineInk;
    SpriteVisual? _picture;
    CompositionDrawingSurface? _surface;
    TextLabel? _glyph;
    Picture? _shown;
    DockMark _state = DockMark.None;
    bool _isOver, _isPressed, _isPlaced, _isCarried;
    Vector2? _pressedAt; // где его нажали: в окне, а не на панели, которая тем временем могла и сдвинуться
    float _grip; // за какое место его держат
    double _landsAt; // до какого времени он прыгает

    /// <param name="own">Значок, который рисует не программа, а сама панель.</param>
    /// <param name="carrier">Кому сказать, что значок понесли; null — он стоит на своём месте всегда.</param>
    public DockIcon(Painter painter, float width, Action click, Visual? own = null, IDockCarrier? carrier = null) : base(default, new(width, DockLayout.Height))
    {
        (_painter, _compositor, _click, _carrier) = (painter, painter.Compositor, click, carrier);
        _cell = _compositor.CreateContainerVisual();
        _holder = _compositor.CreateContainerVisual();
        (_holder.Size, _holder.Offset, _holder.CenterPoint) = (new(DockLayout.IconSize), new(painter.Align((Size - new Vector2(DockLayout.IconSize)) / 2), 0), new(DockLayout.IconSize / 2, own is null ? DockLayout.IconSize : DockLayout.IconSize / 2, 0));
        _jumper = _compositor.CreateContainerVisual(); // прыжок и рост анимируются отдельно и друг другу не мешают
        _holder.Children.InsertAtTop(_jumper);
        if (own is not null) _jumper.Children.InsertAtTop(own);
        _cell.Children.InsertAtTop(_holder);
    }

    /// <summary>Скруглённый прямоугольник под значком. Сначала он не виден.</summary>
    SpriteVisual CreateMark(Vector2 size, float top, float radius, CompositionColorBrush ink)
    {
        var mark = _painter.CreateSprite(ink, new((Size.X - size.X) / 2, top), size);
        (mark.Clip, mark.CenterPoint, mark.Opacity) = (_painter.CreateRoundClip(size, radius), new(size / 2, 0), 0);
        _cell.Children.InsertAtBottom(mark);
        return mark;
    }

    SpriteVisual CreateLine(float width, CompositionColorBrush ink) => CreateMark(new(width, LineHeight), Size.Y - LineGap - LineHeight, LineHeight / 2, ink);

    public override Visual Visual => _cell;
    protected override Vector2 Padding => Vector2.Zero;

    /// <summary>Программа, которой принадлежит место; у «Пуска» её нет.</summary>
    public DockApp? App { get; private set; }

    public void Set(DockApp app)
    {
        App = app;
        Hint = app.Info.Name;
        Show(app.Info.Icon);
        Mark(app.IsCalling && !app.IsActive ? DockMark.Calling : app.IsActive ? DockMark.Active : app.IsRunning ? DockMark.Running : DockMark.None);
    }

    void Show(Picture? picture)
    {
        if (picture is not null && ReferenceEquals(picture, _shown)) return;
        _shown = picture;
        if (_glyph is not null) _glyph.Visual.IsVisible = picture is null;
        if (_picture is not null) _picture.IsVisible = picture is not null;
        if (picture is null)
        {
            if (_glyph is null) _jumper.Children.InsertAtTop((_glyph = new(_painter, TextStyle.Icon(22), default, new(DockLayout.IconSize), TextAlignment.Center)).Visual);
            _glyph.Set(Icons.App, Glass.Soft);
            return;
        }
        int side = (int)MathF.Ceiling(Detail * DockLayout.IconSize * _painter.Scale);
        if (_picture is null)
        {
            _surface = _painter.CreateSurface(new(side), scale: 1);
            _jumper.Children.InsertAtTop(_picture = _painter.CreateSprite(_painter.CreateBrush(_surface), default, new(DockLayout.IconSize)));
        }
        // Мелкий значок не растягивается: посередине он виден таким, каким его нарисовали.
        float size = picture.Size >= DockLayout.IconSize * _painter.Scale ? side : Detail * picture.Size;
        CompositionInterop.Draw(_surface!, 1, context => context.DrawPixels(picture.Pixels, picture.Size, picture.Size, new((side - size) / 2), new(size)));
    }

    public void Mark(DockMark mark)
    {
        if (mark == _state)
        {
            // Цвет Windows могли сменить. Сверяется он прежде, чем меняется: значок обновляют часто, а каждая запись будит DWM.
            if (mark == DockMark.Active && !_lineInk!.Color.Equals(WindowsLook.Accent)) _lineInk.Color = WindowsLook.Accent;
            return;
        }
        bool isNewCall = mark == DockMark.Calling && _state != DockMark.Calling, hasPlate = mark is not (DockMark.None or DockMark.Running), hasLine = hasPlate && mark != DockMark.Open;
        _state = mark;
        const int time = 160;
        if (hasLine)
        {
            _line ??= CreateLine(LineWidth, _lineInk = _compositor.CreateColorBrush());
            _lineInk!.Color = mark == DockMark.Calling ? Palette.Amber : WindowsLook.Accent;
        }
        if (_line is not null)
        {
            _compositor.Fade(_line, hasLine ? 1 : 0, time);
            _compositor.Ease(_line, "Scale", new(hasLine ? 1 : DotWidth / LineWidth, 1, 1), 220); // точка вытягивается в черту и сжимается обратно
        }
        if (mark == DockMark.Running) _dot ??= CreateLine(DotWidth, _compositor.CreateColorBrush(Palette.White(0.5)));
        if (_dot is not null) _compositor.Fade(_dot, mark == DockMark.Running ? 1 : 0, time);
        if (hasPlate)
        {
            _plate ??= CreateMark(new(PlateSize), (Size.Y - PlateSize) / 2, PlateRadius, _plateInk = _compositor.CreateColorBrush());
            _plateInk!.Color = mark == DockMark.Calling ? Color.FromArgb(46, Palette.Amber.R, Palette.Amber.G, Palette.Amber.B) : Palette.White(0.11);
        }
        if (_plate is not null) _compositor.Fade(_plate, hasPlate ? 1 : 0, time);
        if (isNewCall) Hop(8);
    }

    /// <summary>Ставит значок на его место; остальные при этом расступаются на глазах.</summary>
    /// <param name="width">Ширина места: когда программ много, места уже.</param>
    public void Place(float left, float width, bool isAnimated)
    {
        var offset = new Vector3(_painter.Align(new(left - (Size.X - width) / 2, 0)), 0);
        if (_isPlaced && offset.X == Position.X) return;
        Position = new(offset.X, 0);
        if (_isPlaced && isAnimated) _compositor.Ease(_cell, "Offset", offset, 260);
        else
        {
            _cell.StopAnimation("Offset");
            _cell.Offset = offset;
        }
        if (!_isPlaced && isAnimated)
        {
            (_cell.Opacity, _holder.Scale) = (0, new(0.5f));
            _compositor.Fade(_cell, 1, 200, delay: 60);
            Settle(280);
        }
        _isPlaced = true;
    }

    /// <summary>Держит значок под рукой. На место он вернётся, когда его поставят, см. <see cref="Place"/>.</summary>
    /// <param name="left">Левый край его места.</param>
    public void Follow(float left)
    {
        Position = new(_painter.Align(new(left, 0)).X, 0);
        _cell.StopAnimation("Offset");
        _cell.Offset = new(Position, 0);
    }

    /// <summary>Программа закрылась: значок тает, а убирают его потом.</summary>
    public void Leave()
    {
        _compositor.Fade(_cell, 0, 140);
        _compositor.Ease(_holder, "Scale", new(0.6f), 180);
    }

    /// <summary>Программу запустили, а окна у неё ещё нет.</summary>
    public void Jump() => Hop(9);

    /// <summary>Подпрыгивает. Выросший под курсором, значок выпрыгнул бы за край панели, поэтому на это время он становится обычным, а вырастает снова, когда приземлится.</summary>
    void Hop(float height)
    {
        _landsAt = Clock.Now + Animations.HopTime / 1000.0;
        _compositor.Hop(_jumper, height);
        if (_isOver) Settle(150);
    }

    /// <summary>Ведёт значок к размеру, который ему положен.</summary>
    void Settle(int milliseconds)
    {
        int wait = (int)(1000 * (_landsAt - Clock.Now));
        if (_isOver && wait > 0) _compositor.Ease(_holder, "Scale", new(1), new(Grown), wait, milliseconds);
        else _compositor.Ease(_holder, "Scale", new(_isOver ? Grown : 1), milliseconds);
    }

    public override void Hover(bool isOver)
    {
        if (App is null || _isOver == isOver) return;
        _isOver = isOver;
        Settle(150);
    }

    Vector2 ToWindow(Vector2 point) => point + new Vector2(_carrier?.Edge ?? 0, 0);

    public override void Press(Vector2 point)
    {
        (_pressedAt, _grip) = (ToWindow(point), point.X - Position.X);
        SetPressed(true);
    }

    public override void Drag(Vector2 point)
    {
        if (_carrier is not null && !_isCarried && _pressedAt is { } start && MathF.Abs(ToWindow(point).X - start.X) > DragDistance)
        {
            _isCarried = true;
            SetPressed(false);
            _carrier.Lift(this);
        }
        if (_isCarried) _carrier!.Carry(this, point.X - _grip);
        else SetPressed(IsAimed(point));
    }

    /// <summary>На нём ли ещё курсор. Если рука не двигалась, то на нём, даже когда панель стала шире и уехала из-под неё.</summary>
    bool IsAimed(Vector2 point) => Contains(point) || _pressedAt is { } start && Vector2.Distance(ToWindow(point), start) <= DragDistance;

    public override void Release(Vector2? point)
    {
        bool wasCarried = _isCarried, isClick = !wasCarried && point is { } at && IsAimed(at);
        (_pressedAt, _isCarried) = (null, false);
        SetPressed(false);
        if (wasCarried) _carrier!.Drop(this, isKept: point is not null); // это уже не щелчок
        else if (isClick) _click();
    }

    void SetPressed(bool isPressed)
    {
        if (_isPressed == isPressed) return;
        _isPressed = isPressed;
        if (isPressed) _compositor.Ease(_holder, "Scale", new((_isOver && Clock.Now >= _landsAt ? Grown : 1) * Shrunk), 90);
        else Settle(200);
    }

    /// <summary>Значок из шрифта.</summary>
    public static Visual CreateGlyph(Painter painter, string glyph, float size)
    {
        var label = new TextLabel(painter, TextStyle.Icon(size), default, new(DockLayout.IconSize), TextAlignment.Center);
        label.Set(glyph, Palette.White(0.92));
        return label.Visual;
    }

    /// <summary>Четыре окна «Пуска»: через все проходит один переливающийся свет.</summary>
    public static Visual CreateStart(Compositor compositor)
    {
        const float size = DockLayout.IconSize, pane = 11.4f;
        var light = compositor.CreateLinearGradientBrush();
        (light.MappingMode, light.StartPoint, light.EndPoint) = (CompositionMappingMode.Absolute, default, new(size));
        foreach (var (at, color) in (ReadOnlySpan<(float, uint)>)[(0, 0xDDFAFF), (0.5f, 0x8FE2FB), (1, 0x4FC8F8)])
            light.ColorStops.Add(compositor.CreateColorGradientStop(at, Color.FromArgb(255, (byte)(color >> 16), (byte)(color >> 8), (byte)color)));
        var logo = compositor.CreateShapeVisual();
        logo.Size = new(size);
        foreach (var corner in (ReadOnlySpan<Vector2>)[default, new(size - pane, 0), new(0, size - pane), new(size - pane)])
        {
            var shape = compositor.CreateRoundedRectangleGeometry();
            (shape.Offset, shape.Size, shape.CornerRadius) = (corner, new(pane), new(1.6f));
            var window = compositor.CreateSpriteShape(shape);
            window.FillBrush = light;
            logo.Shapes.Add(window);
        }
        return logo;
    }
}

/// <summary>Тот, на ком значки лежат и кто их переставляет.</summary>
interface IDockCarrier
{
    /// <summary>Где в окне левый край панели: стоит она посередине и, став шире, сдвигается.</summary>
    float Edge { get; }
    /// <summary>Значок взяли и понесли.</summary>
    void Lift(DockIcon icon);
    /// <param name="left">Где сейчас левый край его места.</param>
    void Carry(DockIcon icon, float left);
    /// <param name="isKept">false — передумали или мышь отняли: он возвращается, где стоял.</param>
    void Drop(DockIcon icon, bool isKept);
}

/// <summary>Часы: время, а под ним день, как на образце. Под курсором белеет и день.</summary>
sealed class DockClock : Control
{
    const float Room = 120, LineHeight = 18, Top = 7;
    static readonly TextStyle s_time = TextStyle.Counter(14, 500);

    readonly Painter _painter;
    readonly ContainerVisual _container;
    readonly TextLabel _time, _day;
    readonly Action _click;
    string _shown = "", _date = "";
    bool _isOver;

    public DockClock(Painter painter, Action click) : base(default, new(0, DockLayout.Height))
    {
        (_painter, _click) = (painter, click);
        _container = painter.Compositor.CreateContainerVisual();
        _time = new(painter, s_time, new(0, Top), new(Room, LineHeight), TextAlignment.Center);
        _day = new(painter, TextStyle.Caption, new(0, Top + LineHeight - 1), new(Room, LineHeight), TextAlignment.Center);
        _container.Children.InsertAtTop(_time.Visual);
        _container.Children.InsertAtTop(_day.Visual);
    }

    public override Visual Visual => _container;
    protected override Vector2 Padding => new(10, 0);

    /// <summary>Ширина обеих строк. От минуты к минуте она не меняется, иначе вздрагивала бы вся панель.</summary>
    public float Width => Size.X;

    public void Set(DateTime now)
    {
        string time = WindowsLook.Time(now), date = WindowsLook.Date(now, isShort: true);
        if (time == _shown && date == _date) return;
        (_shown, _date) = (time, date);
        Size = new(MathF.Max(_painter.MeasureDigits(time, s_time), _painter.Measure(_date, TextStyle.Caption)), DockLayout.Height);
        _time.Set(time, Palette.Ink);
        Paint();
    }

    void Paint() => _day.Set(_date, _isOver ? Palette.Ink : Palette.White(0.8));

    public void Place(float left)
    {
        Position = new(left, 0);
        _container.Offset = new(_painter.Align(new(left + (Size.X - Room) / 2, 0)), 0);
    }

    public override void Hover(bool isOver)
    {
        _isOver = isOver;
        Paint();
    }

    public override void Release(Vector2? point)
    {
        if (point is { } at && Contains(at)) _click();
    }
}
