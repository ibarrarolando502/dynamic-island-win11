using System.Drawing;
using System.Numerics;
using Island.Core;
using Island.Core.Dock;
using Island.Rendering;
using Island.Views;
using Windows.UI.Composition;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Island.Dock;

/// <summary>Содержимое карточки над панелью.</summary>
abstract class DockCard(Painter painter) : Section(painter, default)
{
    public Vector2 Size { get; private set; }

    /// <summary>Карточка стоит посередине над значком, поэтому ширина у неё чётная в пикселях экрана: иначе оба её края попали бы между ними.</summary>
    protected void Fit(Vector2 size) => Size = Painter.Align(new(MathF.Ceiling(size.X * Painter.Scale / 2) * 2 / Painter.Scale, size.Y));

    public override double Update(double now) => Never;

    /// <summary>Щёлкнули по элементу; левую кнопку он замечает и сам.</summary>
    /// <param name="point">Где на экране, в физических пикселях.</param>
    public virtual void Click(Control control, MouseButton button, Point point) { }

    /// <summary>Где щёлкнули, в единицах самой карточки.</summary>
    public Vector2 ClickedAt { get; set; }

    /// <summary>Что-то на карточке сейчас нажато: пока держат, строки под пальцем не меняются.</summary>
    public bool IsPressed { get; set; }

    /// <summary>Клавишу держат: то, чего не вернуть, от этого повторяться не должно.</summary>
    public bool IsRepeated { get; set; }

    /// <summary>Тело карточки: к его размеру привязывают то, что растёт вместе с ним. null, пока карточка не открыта.</summary>
    public CardBody? Frame { get; set; }
    /// <summary>Весь экран, каким он виден от её угла: то, что стоит рядом с ней, не должно уйти за его край.</summary>
    public RectangleF Space { get; set; }
    /// <summary>Карточка перестроилась сама: стала выше или ниже, а под курсором оказалось другое.</summary>
    public bool HasMoved { get; set; }

    /// <summary>Карточка ждёт, даже если курсор ушёл: в ней печатают или отвечают на вопрос.</summary>
    public virtual bool KeepsOpen => false;
    /// <summary>Набрали букву.</summary>
    public virtual void Type(char letter) { }
    /// <returns>false, если клавиша карточке ни к чему.</returns>
    public virtual bool Press(VIRTUAL_KEY key) => false;
    /// <summary>Клавиатуру забрало другое окно.</summary>
    public virtual void LoseKeyboard() { }

    /// <summary>Колесо повернули над карточкой.</summary>
    /// <param name="point">В каком её месте.</param>
    /// <returns>false, если ей оно ни к чему и меняет громкость, как и над самой панелью.</returns>
    public virtual bool Scroll(int steps, Vector2 point) => false;

    /// <summary>Карточка закрывается.</summary>
    public virtual void Close() { }
}

/// <summary>
/// Карточка над панелью: название программы, её окна, значки у часов. Это такое же стекло, как сама панель, и растёт оно вверх, от значка, к которому относится.
/// Она одна: когда курсор переходит к соседнему значку, карточка переезжает к нему и меняет размер, а не появляется заново.
/// </summary>
sealed class DockPopup(Painter painter, ContainerVisual layer, Vector2 window)
{
    const double Never = double.PositiveInfinity;
    /// <summary>Просвет между карточкой и панелью и самый малый отступ от края экрана.</summary>
    const float Gap = 4, Side = 8;
    const int Radius = 24;
    const double LeaveTime = 0.25;
    /// <summary>Столько секунд карточка, которую открыли щелчком по прежней, на нажатия не отвечает: второй щелчок двойного предназначался той.</summary>
    const double SwapTime = 0.25;
    /// <summary>Выше этого страниц не бывает.</summary>
    public const float MaxHeight = 500;

    readonly Compositor _compositor = painter.Compositor;
    readonly float _foot = window.Y - DockLayout.Gap - DockLayout.Height - Gap;
    readonly List<DockCard> _gone = [];
    ContainerVisual? _place;
    CardBody? _body;
    bool _isTransparent;
    SizeSpring _size = new(default);
    DockCard? _card;
    float _center;
    double _goneAt = Never, _swappedAt = double.NegativeInfinity;
    Control? _hovered, _pressed;
    bool _isScrolled; // строки сдвинет колесо, а не они сами
    bool _isInside; // курсор на карточке
    Vector2 _point; // где он
    RectangleF _before; // место прежней карточки, которое эта ещё держит за собой, см. Place
    MouseButton _button; // какой его нажали: под пальцем сжимается только нажатое левой

    public bool IsOpen => _card is not null;
    public DockCard? Card => _card;
    public bool IsPressed => _pressed is not null;
    /// <summary>Есть что убрать в затишье.</summary>
    public bool HasLitter => _gone.Count > 0;

    /// <summary>
    /// Где карточка получает мышь: вместе с просветом до панели, чтобы по дороге к ней курсор её не терял. Названию мышь не нужна, и щелчки над ним достаются окну под ним.
    /// Страница бывает и выше той, что встала на её место. Курсор тогда остался бы снаружи, и карточка закрылась бы сама, поэтому прежнее место ещё считается её, пока курсор на неё не придёт или не уйдёт совсем.
    /// </summary>
    public RectangleF Place => _before.IsEmpty ? Own : RectangleF.Union(Own, _before);
    RectangleF Own => _card is null or NameCard ? default : new(_center - _card.Size.X / 2, _foot - _card.Size.Y, _card.Size.X, _card.Size.Y + Gap);

    public void SetTransparent(bool isTransparent)
    {
        _isTransparent = isTransparent;
        _body?.SetTransparent(isTransparent);
    }

    /// <summary>Под карточкой окно, а не обои.</summary>
    public void SetOverWindow(bool isOverWindow, bool isAtOnce) => _body?.SetOverWindow(isOverWindow, isAtOnce);

    /// <summary>Где сама карточка.</summary>
    public RectangleF Shape => _card is null ? default : new(_center - _card.Size.X / 2, _foot - _card.Size.Y, _card.Size.X, _card.Size.Y);

    /// <summary>Сколько места от панели до верха экрана.</summary>
    public float Room => _foot - Side;

    /// <summary>Середина карточки: у края экрана она прижата к нему.</summary>
    float Fit(float center) => painter.Align(new(Math.Clamp(center, _card!.Size.X / 2 + Side, MathF.Max(_card.Size.X / 2 + Side, window.X - _card.Size.X / 2 - Side)), 0)).X; // края капсулы должны попадать на целые пиксели

    /// <param name="center">Середина значка, над которым карточка встаёт.</param>
    /// <param name="isAnswer">Её открыли щелчком по той, что стоит здесь сейчас.</param>
    public void Show(DockCard card, float center, bool isAnswer, double now)
    {
        bool isNew = _card is null;
        var before = !isNew && _isInside ? Place : default;
        if (_place is null || _body is null)
        {
            _place = _compositor.CreateContainerVisual();
            _body = new(painter, card.Size, Radius, _isTransparent);
            _place.Children.InsertAtTop(_body.Visual);
            layer.Children.InsertAtTop(_place);
        }
        Drop();
        _card = card;
        card.Frame = _body;
        _swappedAt = isAnswer ? now : double.NegativeInfinity;
        _center = Fit(center);
        card.Space = new(card.Size.X / 2 - _center, card.Size.Y - _foot, window.X, window.Y);
        (_before, _isInside) = (before, !before.IsEmpty);
        var place = new Vector3(_center, painter.Align(new(0, _foot)).Y, 0);
        if (isNew)
        {
            Forget(); // прежняя карточка погасла вместе со всем местом, а сама осталась бы видна под новой
            _compositor.Ease(_place, "Offset", place, 1); // сразу, но поверх прежнего движения, см. Capsule.Set
            (_place.IsVisible, _goneAt) = (true, Never);
            _body.Set(card.Size);
            _size = new(card.Size);
            _place.StopAnimation("Scale");
            _place.Scale = new(0.82f);
            _compositor.Ease(_place, "Scale", new(1), 220);
            _body.Fade(1, 130);
        }
        else
        {
            _compositor.Ease(_place, "Offset", place, 220);
            if (card.Size != _size.Target) _body.Animate(card.Size, _size.Retarget(now, card.Size, SpringSettings.Expand), SpringSettings.Expand);
        }
        Bind(card);
        _body.Content.Children.InsertAtTop(card.Visual);
        if (isNew) return;
        card.Visual.Opacity = 0;
        _compositor.Fade(card.Visual, 1, 150, delay: 30);
    }

    /// <summary>Содержимое стоит у нижнего края, посередине: растёт карточка вверх и в стороны.</summary>
    void Bind(DockCard card) => _body!.Bind(card.Visual, "Offset", $"Vector3((s.Size.X - {card.Size.X}) / 2, s.Size.Y - {card.Size.Y}, 0)");

    /// <summary>Строк стало больше или меньше: тело подрастает или опускается, а наведённым становится то, что под курсором теперь.</summary>
    void Follow(DockCard card, double now)
    {
        card.HasMoved = false;
        if (card.Size != _size.Target)
        {
            var before = _place is not null && _isInside ? RectangleF.Union(Place, new(_center - _size.Target.X / 2, _foot - _size.Target.Y, _size.Target.X, _size.Target.Y + Gap)) : default;
            _body!.Animate(card.Size, _size.Retarget(now, card.Size, SpringSettings.Expand), SpringSettings.Expand);
            Bind(card);
            if (!before.IsEmpty && !Own.Contains(_point.X, _point.Y)) _before = before;
        }
        if (_isInside && _pressed is null && SetHovered(card.Find(ToCard(_point))) && !_isScrolled) _swappedAt = now; // щелчок, который уже начали, метил не в то, что здесь теперь
    }

    void Drop()
    {
        if (_card is not { } card) return;
        PointerLeft();
        if (_card != card) return; // см. Close
        card.Close();
        _compositor.Fade(card.Visual, 0, 80);
        _gone.Add(card);
        _card = null;
    }

    public void Close(double now)
    {
        if (_card is not { } card) return;
        PointerLeft();
        if (_card != card) return; // то, что держали в руке, отпустило и само обновило панель, а она карточку уже закрыла
        card.Close();
        _gone.Add(card);
        _card = null;
        _goneAt = now + LeaveTime;
        _body!.Fade(0, 120);
        _compositor.Ease(_place!, "Scale", new(0.9f), 160);
    }

    public double Update(double now)
    {
        if (now >= _goneAt)
        {
            _goneAt = Never;
            _place!.IsVisible = false;
            Forget();
        }
        double next = Math.Min(_goneAt, _card?.Update(now) ?? Never);
        if (_card is { HasMoved: true } card) Follow(card, now);
        _isScrolled = false;
        return next;
    }

    /// <summary>Прежнее содержимое уже растаяло.</summary>
    public void Forget()
    {
        foreach (var card in _gone) _body?.Content.Children.Remove(card.Visual);
        if (_card is null) _body?.Over.Children.RemoveAll();
        _gone.Clear();
    }

    Vector2 ToCard(Vector2 point) => point - new Vector2(_center - _card!.Size.X / 2, _foot - _card.Size.Y);

    /// <returns>true, если под курсором теперь другое.</returns>
    public bool PointerMoved(Vector2 point)
    {
        if (_card is null) return false;
        (_isInside, _point) = (true, point);
        if (_pressed is null)
        {
            bool isNew = SetHovered(_card.Find(ToCard(point)));
            if (!_before.IsEmpty && Own.Contains(point.X, point.Y)) (_before, isNew) = (default, true);
            _hovered?.Move(ToCard(point));
            return isNew;
        }
        if (_button == MouseButton.Left) _pressed.Drag(ToCard(point));
        return _pressed is TextField; // выделенное в строке видно сразу
    }

    public bool PointerLeft()
    {
        var pressed = _pressed;
        SetPressed(null); // раньше, чем отпустить: от этого карточка может перестроиться
        pressed?.Release(null);
        (_isInside, _before) = (false, default);
        return SetHovered(null);
    }

    public void Press(Vector2 point, MouseButton button)
    {
        if (Clock.Now - _swappedAt < SwapTime) return;
        _button = button;
        SetPressed(_card?.Find(ToCard(point)));
        if (button == MouseButton.Left) _pressed?.Press(ToCard(point));
    }

    /// <param name="screen">То же место на экране.</param>
    public void Release(Vector2 point, MouseButton button, Point screen)
    {
        if (_pressed is not { } control || _card is not { } card) return;
        SetPressed(null);
        var at = ToCard(point);
        bool isClick = card.Find(at) == control;
        if (button == MouseButton.Left) control.Release(at);
        card.ClickedAt = at;
        if (isClick) card.Click(control, button, screen);
    }

    void SetPressed(Control? control)
    {
        _pressed = control;
        if (_card is not null) _card.IsPressed = control is not null;
    }

    /// <returns>false, если карточке колесо ни к чему.</returns>
    public bool Scroll(Vector2 point, int steps) => _isScrolled = _card?.Scroll(steps, ToCard(point)) == true;

    bool SetHovered(Control? control)
    {
        if (control == _hovered) return false;
        _hovered?.Hover(false);
        _hovered = control;
        control?.Hover(true);
        if (_card is not null) _card.Hovered = control;
        return true;
    }
}
