using System.Numerics;
using Island.Core;
using Island.Interop;
using Island.Rendering;
using Windows.UI;
using Windows.UI.Composition;

namespace Island.Views;

/// <summary>
/// Крупное время, которое ставят самими цифрами: колесом над часами, минутами или секундами, стрелкой над ними или под ними, а то и потянув их вверх или вниз.
/// Ползунком так точно не попасть. Под курсором остаётся яркой та часть, которую сейчас поменяют.
/// У каждой цифры своя надпись: сменившаяся въезжает на место прежней, остальные стоят.
/// </summary>
sealed class TimeDigits : Section
{
    /// <summary>На сколько время меняют за раз: часы, минуты, секунды.</summary>
    static readonly TimeSpan[] s_steps = [TimeSpan.FromHours(1), TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(5)];
    /// <summary>Края букв чуть выходят за их размеры.</summary>
    const float Overhang = 6;
    const float ArrowSize = 16, ArrowGap = 12.5f;

    readonly Painter _painter;
    readonly bool _isFull;
    readonly float _edge, _top, _bottom, _middle, _half; // от чего отсчитано; полоса, в которой время отвечает на мышь; середина цифр и половина их высоты
    readonly float _digit, _colon; // ширина цифры и двоеточия
    readonly Action<TimeSpan> _add;
    readonly Action? _click;
    readonly Column[] _columns;
    readonly Sign[] _digits, _colons; // ЧЧ ММ СС и двоеточия между ними
    int _direction; // куда только что шагнули: в ту сторону цифры и поедут

    /// <param name="parent">Раздел, в котором они стоят.</param>
    /// <param name="edge">Левый край, если время показано целиком, «0:05:00», и правый, если без лишнего, «5:00». Стоят цифры на своих местах, как бы время ни менялось.</param>
    /// <param name="add">Прибавить столько.</param>
    /// <param name="click">Щёлкнули по самим цифрам.</param>
    public TimeDigits(Painter painter, Section parent, TextStyle style, bool isFull, float edge, float top, float middle, float bottom, Action<TimeSpan> add, Action? click = null) : base(painter, default, parent)
    {
        (_painter, _isFull, _edge, _top, _middle, _bottom, _add, _click) = (painter, isFull, edge, top, middle, bottom, add, click);
        (_digit, _colon, _half) = (painter.Measure("0", style), painter.Measure(":", style), style.Size * TextStyle.DigitHeight / 2);
        float height = style.Size + 12;
        _digits = [.. Enumerable.Range(0, 6).Select(_ => new Sign(this, style, _digit, height))];
        _colons = [.. Enumerable.Range(0, 2).Select(_ => new Sign(this, style, _colon, height))];
        _columns = [.. Enumerable.Range(0, 3).Select(i => Add(new Column(this, i)))];
    }

    /// <summary>Место, которое они занимают сейчас.</summary>
    public float Width { get; private set; }

    /// <summary>Часть, на которую навели: 0 — часы, 1 — минуты, 2 — секунды.</summary>
    public int? Part => (Hovered as Column)?.Index;

    /// <summary>Колесо над цифрами.</summary>
    /// <returns>false, если курсор не над ними.</returns>
    public bool Turn(int steps)
    {
        if (Part is not { } part) return false;
        Step(part, steps);
        return true;
    }

    /// <summary>Время вот-вот поменяют не мышью над цифрами: сменившиеся всё равно должны въехать на место, а не прыгнуть.</summary>
    public void Roll(int direction) => _direction = direction;

    void Step(int part, int steps)
    {
        _direction = Math.Sign(steps);
        _add(s_steps[part] * steps);
    }

    /// <returns>Когда обновить их снова: стрелку держат, и время идёт само.</returns>
    public override double Update(double now) => _columns.Min(column => column.Repeat(now));

    public void Set(TimeSpan time, Color ink)
    {
        long total = (long)Math.Ceiling(Math.Max(0, time.TotalSeconds));
        string text = $"{total / 3600:00}{total / 60 % 60:00}{total % 60:00}";
        int hours = (int)(total / 3600), minutes = (int)(total / 60 % 60);
        int from = hours >= 10 ? 0 : hours > 0 || _isFull ? 1 : minutes >= 10 ? 2 : 3; // первая из тех, что видны
        int solid = text.AsSpan().IndexOfAnyExcept('0') is >= 0 and var found ? found : text.Length; // до неё одни нули
        Width = (text.Length - from) * _digit + (from < 2 ? 2 : 1) * _colon;
        var over = Part;
        float x = _isFull ? _edge : _edge - Width;
        for (int i = 0; i < text.Length; i++)
        {
            int column = i / 2;
            bool isShown = i >= from;
            if (i % 2 == 0 && column > 0)
            {
                bool hasColon = from < i;
                _colons[column - 1].Set(':', hasColon, x, _isFull && solid >= i ? Palette.Faint : ink, isAside: over is not null, 0);
                if (hasColon) x += _colon;
            }
            _digits[i].Set(text[i], isShown, x, !_isFull || i >= solid ? ink : over == column ? Palette.Soft : Palette.Faint, isAside: over is not null && over != column, _direction);
            if (isShown) x += _digit;
            if (i % 2 == 0) continue;
            float width = (from == i ? 1 : 2) * _digit; // «5» вместо «05»
            _columns[column].Place(x - (column == 0 ? width : 2 * _digit) - _colon / 2, x + _colon / 2, x - width / 2, isShown);
        }
        _direction = 0;
    }

    /// <summary>Цифра или двоеточие.</summary>
    sealed class Sign
    {
        /// <summary>С такого расстояния въезжает новая цифра: время растёт — снизу, убывает — сверху.</summary>
        const float RollPath = 12;

        readonly TimeDigits _owner;
        readonly ContainerVisual _place, _moving; // первый гаснет, когда навели на соседей, второй въезжает
        readonly TextLabel _label;
        char _sign;
        float _x = float.NaN;
        bool _isAside;

        public Sign(TimeDigits owner, TextStyle style, float width, float height)
        {
            _owner = owner;
            var compositor = owner._painter.Compositor;
            (_place, _moving) = (compositor.CreateContainerVisual(), compositor.CreateContainerVisual());
            _label = new(owner._painter, style, default, new(width + 2 * Overhang, height), TextAlignment.Center);
            _moving.Children.InsertAtTop(_label.Visual);
            _place.Children.InsertAtTop(_moving);
            owner.Add(_place);
        }

        public void Set(char sign, bool isShown, float x, Color color, bool isAside, int direction)
        {
            var compositor = _owner._painter.Compositor;
            bool isChanged = isShown && _place.IsVisible && sign != _sign;
            _place.IsVisible = isShown;
            if (isAside != _isAside) compositor.Fade(_place, (_isAside = isAside) ? 0.4f : 1, 140);
            if (!isShown) return;
            _sign = sign;
            if (x != _x) _label.Place(new((_x = x) - Overhang, _owner._middle - _owner._half - (_owner.LineRoom - 2 * _owner._half) / 2));
            _label.Set($"{sign}", color);
            if (!isChanged || direction == 0) return;
            _moving.StopAnimation("Offset");
            _moving.Offset = new(0, RollPath * direction, 0);
            compositor.Ease(_moving, "Offset", default, 200);
            _moving.StopAnimation("Opacity");
            _moving.Opacity = 0.1f;
            compositor.Fade(_moving, 1, 160);
        }
    }

    float LineRoom => _half * 2 / TextStyle.DigitHeight + 12;

    /// <summary>Часы, минуты или секунды: сами цифры и стрелки над ними и под ними, которые видны под курсором.</summary>
    sealed class Column : Control
    {
        /// <summary>Нажатую стрелку держат: через столько секунд время идёт само, и вот с какой частотой.</summary>
        const double RepeatDelay = 0.4, RepeatStep = 0.08;
        /// <summary>Столько пикселей вверх или вниз — один шаг.</summary>
        const float DragStep = 12;

        readonly TimeDigits _owner;
        readonly ContainerVisual _container;
        readonly TextLabel _up, _down;
        int _zone, _held; // над какой стрелкой мышь и какую держат: 1 — вверх, -1 — вниз, 0 — сами цифры
        double _repeatAt = Never;
        float _center;
        float? _from; // откуда тянут цифры
        bool _isDragged;

        public Column(TimeDigits owner, int index) : base(new(0, owner._top), new(1, owner._bottom - owner._top))
        {
            (_owner, Index) = (owner, index);
            var painter = owner._painter;
            _container = painter.Compositor.CreateContainerVisual();
            _container.Opacity = 0;
            var room = new Vector2(24, 20);
            (_up, _down) = (new(painter, TextStyle.Icon(ArrowSize), default, room, TextAlignment.Center), new(painter, TextStyle.Icon(ArrowSize), default, room, TextAlignment.Center));
            _container.Children.InsertAtTop(_up.Visual);
            _container.Children.InsertAtTop(_down.Visual);
        }

        public int Index { get; }
        public override Visual Visual => _container;
        protected override Vector2 Padding => Vector2.Zero;

        /// <param name="middle">Середина самих цифр: минут бывает и одна цифра, а место под мышью у них то же.</param>
        public void Place(float left, float right, float middle, bool isShown)
        {
            Show(isShown, isBeside: true);
            if (left == Position.X && right - left == Size.X && middle == _center) return;
            (Position, Size, _center) = (new(left, Position.Y), new(right - left, Size.Y), middle);
            _up.Place(new(middle - 12, _owner._middle - _owner._half - ArrowGap - 10));
            _down.Place(new(middle - 12, _owner._middle + _owner._half + ArrowGap - 10));
        }

        public override void Hover(bool isOver)
        {
            if (isOver) Paint();
            _owner._painter.Compositor.Fade(_container, isOver ? 1 : 0, 120);
        }

        void Paint()
        {
            _up.Set(Icons.Up, _zone > 0 ? Palette.Ink : Palette.Soft);
            _down.Set(Icons.Down, _zone < 0 ? Palette.Ink : Palette.Soft);
        }

        public override void Move(Vector2 point)
        {
            float away = _owner._middle - point.Y;
            int zone = MathF.Abs(away) <= _owner._half + 1 ? 0 : MathF.Sign(away);
            if (zone == _zone) return;
            _zone = zone;
            Paint();
        }

        public override void Press(Vector2 point)
        {
            Move(point);
            (_held, _isDragged) = (_zone, false);
            if (_held == 0) _from = point.Y;
            else
            {
                _owner.Step(Index, _held);
                _repeatAt = Clock.Now + RepeatDelay;
            }
        }

        public override void Drag(Vector2 point)
        {
            if (_held != 0 && !Contains(point)) _repeatAt = Never; // увели мышь — хватит
            if (_from is not { } from || (int)((from - point.Y) / DragStep) is not (not 0 and var steps)) return;
            (_from, _isDragged) = (from - steps * DragStep, true);
            _owner.Step(Index, steps);
        }

        public override void Release(Vector2? point)
        {
            bool isClick = _from is not null && !_isDragged && point is { } at && Contains(at);
            (_held, _repeatAt, _from) = (0, Never, null);
            if (!isClick || _owner._click is not { } click) return;
            Renew(); // второй щелчок двойного вернул бы всё как было
            click();
        }

        public double Repeat(double now)
        {
            if (now < _repeatAt) return _repeatAt;
            _owner.Step(Index, _held);
            return _repeatAt = now + RepeatStep;
        }
    }
}
