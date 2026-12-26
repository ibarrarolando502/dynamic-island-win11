using System.Numerics;
using Island.Core;
using Island.Rendering;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Island.Views;

/// <summary>Раскрытый остров: одна карточка и ничего больше. Карточка создаётся перед первым показом.</summary>
sealed class PanelView : View
{
    /// <summary>За столько секунд успевает второй щелчок двойного.</summary>
    public const double DoubleClickTime = 0.4;

    readonly Func<CardKind, Card> _create;
    readonly Dictionary<CardKind, Card> _cards = [];
    Card? _card;
    double _turnedAt, _pressedAt;
    Vector2? _pointer;
    Control? _hovered, _pressed;
    LevelLine? _level;
    double _levelUntil = double.NegativeInfinity;

    /// <summary>Номер строки у нижнего края: меняется, когда её место заняла другая или сменилась сама карточка.</summary>
    public int Line { get; private set; }

    public PanelView(Painter painter, Func<CardKind, Card> create) : base(painter, new(Card.Width, Capsule.CompactHeight)) => _create = create;

    public CardKind Current { get; private set; }
    public Card Card => _card!;

    public override Equalizer? Equalizer => _card?.Equalizer;

    /// <summary>Собирает карточку, пока остров ещё закрыт: в миг раскрытия останется одно движение.</summary>
    public void Prepare(CardKind kind, double now)
    {
        Turn(kind);
        KeepVisible(_card!, _card!);
        Update(now);
    }

    /// <summary>Остров начинает раскрываться.</summary>
    public void Open(CardKind kind, double now)
    {
        // Острова ещё не видно, поэтому карточка сразу стоит на месте.
        Turn(kind);
        _turnedAt = now;
        PointerLeft(); // где мышь была в прошлый раз, уже не важно
        KeepVisible(_card!, _card!);
        _card!.Visual.StopAnimation("Opacity");
        _card.Visual.Opacity = 1;
        _card.Open(now);
    }

    public void Close() => _card!.Close();

    /// <summary>Карточка только что появилась под курсором, и щелчок, скорее всего, метил в то, что было на её месте.</summary>
    public bool IsFresh(double now) => now - _turnedAt < DoubleClickTime;

    /// <summary>Сменяет карточку на глазах у пользователя: одна растворяется, другая проявляется, а остров тем временем меняет высоту.</summary>
    public void Show(CardKind kind, double now)
    {
        if (kind == Current) return;
        var (from, to) = (_card!, CardOf(kind));
        from.Close();
        if (!to.Visual.IsVisible)
        {
            to.Visual.StopAnimation("Opacity");
            to.Visual.Opacity = 0; // в прошлый раз она могла уйти с экрана вместе с островом, не растворяясь
        }
        KeepVisible(from, to);
        Painter.Compositor.Fade(from.Visual, 0, 90);
        Painter.Compositor.Fade(to.Visual, 1, 180, delay: 60);
        Turn(kind);
        _turnedAt = now;
        if (_levelUntil > now) _levelUntil = now; // ответ относился к прежней карточке
        Line++;
        to.Open(now);
    }

    /// <summary>Громкость или яркость поменяли, пока раскрыта карточка: уровень пару секунд виден у её нижнего края.</summary>
    public void ShowLevel(string icon, float level, bool isOff, double until) => ShowLine(until).Set(icon, level, isOff);

    /// <summary>То же место занимает короткий ответ на клавишу: «Микрофон выключен».</summary>
    public void ShowNote(string icon, string text, double until) => ShowLine(until).Set(icon, text);

    LevelLine ShowLine(double until)
    {
        if (_level is null) Visual.Children.InsertAtTop((_level = new(Painter)).Visual);
        if (_levelUntil == double.NegativeInfinity) Painter.Compositor.Fade(_level.Visual, 1, 120);
        _levelUntil = until;
        Line++;
        return _level;
    }

    void Turn(CardKind kind)
    {
        (_card, Current) = (CardOf(kind), kind);
        Resize(new(Card.Width, _card.Height));
    }

    /// <summary>Остальные карточки не должны стоить DWM ничего.</summary>
    void KeepVisible(Card first, Card second)
    {
        foreach (var card in _cards.Values) card.Visual.IsVisible = card == first || card == second;
    }

    Card CardOf(CardKind kind)
    {
        if (_cards.TryGetValue(kind, out var existing)) return existing;
        var created = _create(kind);
        created.Visual.Opacity = 0;
        Add(created.Visual);
        return _cards[kind] = created;
    }

    public override double Update(double now)
    {
        double next = UpdateCard();
        if (_level is not null) _level.Place(Size.Y);
        if (now < _levelUntil) next = Math.Min(next, _levelUntil);
        else if (_levelUntil != double.NegativeInfinity)
        {
            _levelUntil = double.NegativeInfinity;
            Painter.Compositor.Fade(_level!.Visual, 0, 200);
        }
        // Начатое нажатие относилось к тому, чего уже нет: спряталась кнопка, сдвинулись строки списка.
        if (_pressed is { } held && (!held.IsVisible || !held.Owner.IsShown || held.ShownAt > _pressedAt)) Release(null);
        // Кнопка под неподвижным курсором могла смениться другой, например когда вышло время таймера.
        return _pressed is null && _pointer is { } at && SetHovered(_card!.Find(at)) ? UpdateCard() : next;

        double UpdateCard()
        {
            double next = _card!.Update(now);
            if (_card.Height != Size.Y) Resize(new(Card.Width, _card.Height));
            return next;
        }
    }

    // Координаты мыши — от левого верхнего угла содержимого.
    /// <returns>true, если содержимое пора обновить: сменилась подпись или пользователь тянет ползунок.</returns>
    public bool PointerMoved(Vector2 position)
    {
        _pointer = position;
        if (_pressed is null)
        {
            bool isNew = SetHovered(_card!.Find(position));
            _hovered?.Move(position);
            return isNew;
        }
        _pressed.Drag(position);
        return true;
    }

    public void PointerPressed(Vector2 position)
    {
        double now = Clock.Now;
        // Щелчок по тому, что появилось под курсором только что: нацеленный ещё в капсулу или второй из двойного.
        if (_card!.Find(position) is not { } control || IsFresh(now) || now - Math.Max(control.ShownAt, control.Owner.ShownAt) < DoubleClickTime) return;
        (_pressed, _pressedAt) = (control, now);
        control.Press(position);
    }

    public void PointerReleased(Vector2 position) => Release(position);

    public void PointerLeft()
    {
        _pointer = null;
        Release(null);
        SetHovered(null);
    }

    public void Scroll(int steps) => _card?.Scroll(steps);
    public void Type(char letter) => _card?.Type(letter);
    public bool Press(VIRTUAL_KEY key) => _card?.Press(key) == true;
    public void RightClicked(Vector2 position) => _card!.RightClick(_card.Find(position));

    void Release(Vector2? position)
    {
        if (_pressed is not { } control) return;
        _pressed = null; // раньше щелчка: он может перестроить карточку
        control.Release(position);
        if (position is { } at) SetHovered(_card!.Find(at));
    }

    bool SetHovered(Control? control)
    {
        if (control == _hovered) return false;
        if (_hovered is { } old)
        {
            old.Hover(false);
            old.Owner.Hovered = null;
        }
        _hovered = control;
        if (control is not null)
        {
            control.Hover(true);
            control.Owner.Hovered = control;
        }
        return true;
    }
}
