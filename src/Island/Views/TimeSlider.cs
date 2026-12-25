using System.Numerics;
using Island.Core;
using Island.Rendering;
using Windows.UI;
using Windows.UI.Composition;

namespace Island.Views;

/// <summary>
/// Ползунок времени, как на острове айфона. Будущий таймер встаёт туда, где нажали, а у идущего край сдвигают: случайный щелчок его не собьёт.
/// Край идёт точно за рукой, а время меняется по шагам. Если задержать мышь на месте, шаг становится мелким, а стоит увести её подальше — снова обычным.
/// </summary>
sealed class TimeSlider : GaugeControl
{
    const float GripWidth = 3.5f, GripHeight = 15, GripInset = 7;
    /// <summary>Рука дрожит: ближе этого мышь стоит на месте.</summary>
    const float Tremble = 3;
    /// <summary>Столько пикселей занимает один мелкий шаг, и столько таких шагов доступно в каждую сторону.</summary>
    const float FineStep = 9, FineSteps = 16;
    /// <summary>Столько секунд мышь держат на месте, чтобы шаг стал мелким.</summary>
    const double HoldTime = 0.6;
    /// <summary>Столько секунд край едет до места, если время поменяли не рукой.</summary>
    const double GlideTime = 0.4;
    /// <summary>На сколько частей мелкие чёрточки делят каждый промежуток между отметками: сначала это минуты, в конце часы.</summary>
    static readonly int[] s_parts = [5, 5, 5, 3, 3, 3, 3, 3, 4, 4, 3, 4];

    readonly Action<TimeSpan> _changed;
    readonly List<(float X, SpriteVisual Visual)> _ticks = [];
    readonly List<TickLook> _looks = [];
    readonly CompositionColorBrush _onTrack, _onLevel;
    TimeSpan _time, _base; // что на экране и от чего отсчитан сдвиг
    float _from, _x, _restedX; // откуда отсчитан сдвиг, где мышь сейчас и где она остановилась
    double? _place; // место края на шкале, пока он идёт за рукой
    double _restedAt, _glidedAt = double.NegativeInfinity;
    bool _isRunning;

    enum TickLook { OnTrack, OnLevel, Hidden }

    /// <param name="changed">Пользователь выбирает время; зовётся на каждое движение и ещё раз, когда ползунок отпустили.</param>
    public TimeSlider(Painter painter, Vector2 position, Vector2 size, Action<TimeSpan> changed) : base(painter, position, size)
    {
        _changed = changed;
        (_onTrack, _onLevel) = (painter.Compositor.CreateColorBrush(Palette.White(0.3)), painter.Compositor.CreateColorBrush(Color.FromArgb(90, 0, 0, 0)));
        var marks = TimerScale.Marks;
        for (int i = 0; i < s_parts.Length; i++)
            for (int part = 1; part <= s_parts[i]; part++)
            {
                bool isMark = part == s_parts[i];
                if (isMark && i == s_parts.Length - 1) break; // правый край виден и так
                float x = XOf(TimeSpan.FromMinutes(marks[i] + (marks[i + 1] - marks[i]) * part / (double)s_parts[i])) - Position.X;
                var tickSize = new Vector2(isMark ? 1.5f : 1, isMark ? 12 : 5);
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

    /// <summary>Отсчёт уже идёт. Начался он или кончился под рукой, нажатие пропадает: иначе оно поменяло бы уже другой таймер.</summary>
    public bool IsRunning
    {
        set
        {
            if (_isRunning == value) return;
            _isRunning = value;
            Drop();
        }
    }

    public bool IsHeld { get; private set; }
    /// <summary>Шаг стал мелким.</summary>
    public bool IsFine { get; private set; }
    /// <summary>Какое время выбирают прямо сейчас; null, пока ползунок не сдвинули.</summary>
    public TimeSpan? Dragged { get; private set; }

    /// <summary>Где на странице стоит это время.</summary>
    public float XOf(TimeSpan time) => Position.X + Inset + (float)TimerScale.PlaceOf(time) * Travel;

    /// <summary>Время вот-вот поменяют не рукой: край должен до него доехать, а не прыгнуть.</summary>
    public void Glide() => _glidedAt = Clock.Now;

    /// <returns>Когда обновить ползунок снова.</returns>
    public double Update(double now, TimeSpan time, Color color)
    {
        _time = time;
        if (_isRunning && Dragged is null) _base = time; // пока рука стоит, время идёт, и сдвиг нужен от того числа, которое сейчас на экране
        double again = double.PositiveInfinity;
        if (IsHeld && !IsFine)
        {
            if (now >= _restedAt + HoldTime)
            {
                (IsFine, _base, _from, _place) = (true, time, _x, null);
                Glide();
            }
            else again = _restedAt + HoldTime;
        }
        float edge = Inset + (float)(_place ?? TimerScale.PlaceOf(time)) * Travel;
        Gauge.SetColor(color);
        Gauge.Set(MathF.Min(edge / Size.X, 0.9999f), animate: _place is null && now - _glidedAt < GlideTime); // совсем полная шкала ушла бы за край вместе с ручкой
        for (int i = 0; i < _ticks.Count; i++)
        {
            var (x, tick) = _ticks[i];
            var look = x > edge + 2 ? TickLook.OnTrack : x < edge - GripInset - GripWidth - 7 ? TickLook.OnLevel : TickLook.Hidden; // рядом с ручкой чёрточка только мешала бы
            if (look == _looks[i]) continue;
            _looks[i] = look;
            tick.IsVisible = look != TickLook.Hidden;
            tick.Brush = look == TickLook.OnTrack ? _onTrack : _onLevel;
        }
        return again;
    }

    public override void Press(Vector2 point)
    {
        (IsHeld, _base, _from, _x, _restedX, _restedAt) = (true, _time, point.X, point.X, point.X, Clock.Now);
        if (!_isRunning) Follow(PlaceAt(_x));
    }

    public override void Drag(Vector2 point)
    {
        if (!IsHeld) return;
        _x = point.X;
        if (MathF.Abs(_x - _restedX) >= Tremble) (_restedX, _restedAt) = (_x, Clock.Now);
        if (IsFine)
        {
            int steps = (int)MathF.Round((_x - _from) / FineStep);
            if (Math.Abs(steps) <= FineSteps)
            {
                if (steps != 0 || Dragged is not null) Change(TimerScale.Move(_base, steps, isFine: true));
                Glide();
                return;
            }
            IsFine = false;
        }
        if (!_isRunning) Follow(PlaceAt(_x));
        else if (Dragged is not null || MathF.Abs(_x - _from) >= Tremble) Follow(TimerScale.PlaceOf(_base) + (_x - _from) / Travel);
    }

    public override void Release(Vector2? point)
    {
        if (Dragged is { } time) _changed(time); // отсчёт пойдёт ровно с того числа, на котором ползунок отпустили
        Drop();
    }

    void Drop()
    {
        (IsHeld, IsFine, Dragged, _place) = (false, false, null, null);
        Glide(); // до ближайшего целого шага
    }

    double PlaceAt(float x) => (x - Position.X - Inset) / Travel;

    void Follow(double place)
    {
        var time = TimerScale.At(place);
        if (_isRunning && (MathF.Abs(_x - _from) < Tremble || (_x > _from ? time < _base : time > _base))) time = _base; // округление не должно спорить с рукой
        _place = Math.Clamp(place, 0, 1);
        Change(time);
    }

    void Change(TimeSpan time)
    {
        if (time == Dragged) return;
        Dragged = time;
        _changed(time);
    }
}
