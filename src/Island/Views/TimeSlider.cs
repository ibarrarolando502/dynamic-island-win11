using System.Numerics;
using Island.Core;
using Island.Rendering;
using Windows.UI;
using Windows.UI.Composition;

namespace Island.Views;

/// <summary>
/// Ползунок времени, как на острове айфона. Будущий таймер встаёт туда, где нажали, а у идущего край сдвигают: случайный щелчок его не собьёт.
/// Край идёт точно за рукой, а время меняется по шагам шкалы, и чёрточка на ней стоит у каждого. Точнее время ставят цифрами, см. <see cref="TimeDigits"/>.
/// </summary>
sealed class TimeSlider : GaugeControl
{
    const float GripWidth = 3.5f, GripHeight = 15, GripInset = 7;
    /// <summary>Рука дрожит: ближе этого мышь стоит на месте.</summary>
    const float Tremble = 3;
    /// <summary>Столько секунд край едет до места, если время поменяли не рукой.</summary>
    const double GlideTime = 0.4;

    readonly bool _isRunning;
    readonly Action<TimeSpan> _changed;
    readonly List<(float X, SpriteVisual Visual)> _ticks = [];
    readonly List<TickLook> _looks = [];
    readonly CompositionColorBrush _onTrack, _onLevel;
    TimeSpan _time, _base; // что на экране и от чего отсчитан сдвиг
    float _from; // и откуда
    double? _place; // место края на шкале, пока он идёт за рукой
    double _glidedAt = double.NegativeInfinity;

    enum TickLook { OnTrack, OnLevel, Hidden }

    /// <param name="isRunning">Отсчёт уже идёт.</param>
    /// <param name="changed">Пользователь выбирает время; зовётся на каждое движение и ещё раз, когда ползунок отпустили.</param>
    public TimeSlider(Painter painter, Vector2 position, Vector2 size, bool isRunning, Action<TimeSpan> changed) : base(painter, position, size)
    {
        (_isRunning, _changed) = (isRunning, changed);
        (_onTrack, _onLevel) = (painter.Compositor.CreateColorBrush(Palette.White(0.3)), painter.Compositor.CreateColorBrush(Color.FromArgb(90, 0, 0, 0)));
        for (int step = 1; step < TimerScale.Steps; step++) // правый край виден и так
        {
            var time = TimerScale.AtStep(step);
            float x = XOf(time) - Position.X;
            var tickSize = TimerScale.Marks.Contains((int)time.TotalMinutes) ? new Vector2(1.5f, 12) : new(1, 5);
            var tick = painter.CreateSprite(_onTrack, new(x - 1, (size.Y - tickSize.Y) / 2), tickSize);
            _ticks.Add((x, tick));
            _looks.Add(TickLook.OnTrack);
            Add(tick);
        }
        var grip = painter.CreateSprite(painter.Compositor.CreateColorBrush(Color.FromArgb(150, 0, 0, 0)), new(Gauge.Visual.Size.X - GripInset - GripWidth, (size.Y - GripHeight) / 2), new(GripWidth, GripHeight));
        grip.Clip = painter.CreateRoundClip(new(GripWidth, GripHeight), GripWidth / 2);
        Gauge.Visual.Children.InsertAtTop(grip); // ездит вместе с краем
    }

    /// <summary>Конец капсулы круглый, поэтому шкала начинается чуть дальше от него: и у нуля видно, за что тянуть. А полная она заполняет всю капсулу.</summary>
    float Inset => Size.Y / 2;
    float Travel => Size.X - Inset;

    public bool IsHeld { get; private set; }
    /// <summary>Какое время выбирают прямо сейчас; null, пока ползунок не сдвинули.</summary>
    public TimeSpan? Dragged { get; private set; }

    /// <summary>Где на странице стоит это время.</summary>
    public float XOf(TimeSpan time) => Position.X + Inset + (float)TimerScale.PlaceOf(time) * Travel;

    /// <summary>Время вот-вот поменяют не рукой: край должен до него доехать, а не прыгнуть.</summary>
    public void Glide() => _glidedAt = Clock.Now;

    public void Update(double now, TimeSpan time, Color color)
    {
        _time = time;
        if (_isRunning && Dragged is null) _base = time; // пока рука стоит, время идёт, и сдвиг нужен от того числа, которое сейчас на экране
        float edge = Inset + (float)(_place ?? TimerScale.PlaceOf(time)) * Travel;
        Gauge.SetColor(color);
        Gauge.Set(MathF.Min(edge / Size.X, 0.9999f), animate: _place is null && now - _glidedAt < GlideTime); // совсем полная шкала ушла бы за край вместе с ручкой
        for (int i = 0; i < _ticks.Count; i++)
        {
            var (x, tick) = _ticks[i];
            var look = x > edge + 2 ? TickLook.OnTrack : x < edge - GripInset - GripWidth - 5 ? TickLook.OnLevel : TickLook.Hidden; // рядом с ручкой чёрточка только мешала бы
            if (look == _looks[i]) continue;
            _looks[i] = look;
            tick.IsVisible = look != TickLook.Hidden;
            tick.Brush = look == TickLook.OnTrack ? _onTrack : _onLevel;
        }
    }

    public override void Press(Vector2 point)
    {
        (IsHeld, _base, _from) = (true, _time, point.X);
        if (!_isRunning) Follow((point.X - Position.X - Inset) / Travel);
    }

    public override void Drag(Vector2 point)
    {
        if (!IsHeld) return;
        if (!_isRunning) Follow((point.X - Position.X - Inset) / Travel);
        else if (Dragged is not null || MathF.Abs(point.X - _from) >= Tremble) Follow(TimerScale.PlaceOf(_base) + (point.X - _from) / Travel);
    }

    public override void Release(Vector2? point)
    {
        if (Dragged is { } time) _changed(time); // отсчёт пойдёт ровно с того числа, на котором ползунок отпустили
        (IsHeld, Dragged, _place) = (false, null, null);
        Glide(); // до ближайшего целого шага
    }

    void Follow(double place)
    {
        _place = Math.Clamp(place, 0, 1);
        var time = TimerScale.At(place);
        if (_isRunning && Math.Abs(place - TimerScale.PlaceOf(_base)) * TimerScale.Steps < 0.5) time = _base; // сдвинули меньше чем на полшага: пусть идёт как шёл
        if (time == Dragged) return;
        Dragged = time;
        _changed(time);
    }
}
