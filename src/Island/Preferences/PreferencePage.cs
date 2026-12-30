using System.Numerics;
using Island.Interop;
using Island.Rendering;
using Island.Views;
using Windows.UI.Composition;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Island.Preferences;

/// <summary>Страница окна настроек: группы строк одна под другой. То, что не поместилось, прокручивается.</summary>
abstract class PreferencePage : Section
{
    /// <summary>Поле слева и справа от групп.</summary>
    public const float Side = 32;
    protected const float RowHeight = 44, TallRowHeight = 60;
    const float TitleHeight = 18, TitleGap = 8, GroupGap = 26, BottomGap = 28;
    const float ThumbWidth = 3, ThumbSide = 8, WheelStep = 2 * RowHeight;

    readonly ContainerVisual _content;
    readonly SpriteVisual _thumb;
    readonly FocusRing _ring;
    readonly List<Stop> _stops = [];
    readonly List<(Switch Picture, Func<bool> IsOn)> _switches = [];
    readonly List<(Row Row, TextLabel Check, Func<bool> IsChosen)> _choices = [];
    readonly Vector2 _size;
    float _scroll;

    /// <param name="size">Видимое место: во всю ширину окна.</param>
    protected PreferencePage(Painter painter, Vector2 position, Vector2 size) : base(painter, position)
    {
        _size = size;
        var compositor = painter.Compositor;
        var window = compositor.CreateContainerVisual();
        window.Clip = compositor.CreateRectangleClip(0, 0, size.X, size.Y);
        _content = compositor.CreateContainerVisual();
        window.Children.InsertAtTop(_content);
        Add(window);
        _thumb = painter.CreateSprite(compositor.CreateColorBrush(Tones.CapLit), new(size.X - ThumbSide - ThumbWidth, 0), default);
        Add(_thumb);
        _ring = new(painter);
        _content.Children.InsertAtTop(_ring.Visual);
    }

    /// <summary>Ширина групп.</summary>
    protected float Room => _size.X - 2 * Side;
    protected float ViewHeight => _size.Y;
    /// <summary>Где заканчивается содержимое.</summary>
    protected float End { get; set; }

    public IEnumerable<Stop> Stops => _stops.Where(stop => stop.IsShown);

    // ---- Сборка ----

    /// <summary>Рамка фокуса остаётся поверх всего.</summary>
    protected void Put(Visual visual) => _content.Children.InsertBelow(visual, _ring.Visual);

    /// <summary>Элемент, который сам отвечает на мышь. Кнопку в строке нужно добавлять раньше самой строки.</summary>
    protected T Put<T>(T control) where T : Control
    {
        Register(control);
        Put(control.Visual);
        return control;
    }

    /// <summary>Начинает новую группу под прежними.</summary>
    protected RowGroup AddGroup(string title)
    {
        float top = End > 0 ? End + GroupGap : 0;
        if (title.Length > 0)
        {
            var label = new TextLabel(Painter, TextStyle.Caption, new(Side + Row.Inset, top), new(Room - 2 * Row.Inset, TitleHeight));
            label.Set(title, Tones.Quiet);
            Put(label.Visual);
            top += TitleHeight + TitleGap;
        }
        var group = new RowGroup(Painter, new(Side, top), Room);
        Put(group.Visual);
        End = top;
        return group;
    }

    /// <summary>Добавляет строку в конец группы.</summary>
    /// <param name="act">Что делает щелчок; null — строка только показывает.</param>
    /// <param name="reserve">Сколько места справа занято тем, чем настройку меняют.</param>
    protected Row AddRow(RowGroup group, float height, float reserve, Action? act, object? choice = null)
    {
        var row = group.Add(height, reserve, act);
        End = group.Bottom;
        if (act is null) return row;
        Register(row);
        row.Stop = AddStop(new(row.Corner + Vector2.One, new Vector2(Room, height) - new Vector2(2), RowGroup.Radius - 1, act) { Choice = choice });
        return row;
    }

    /// <summary>Строка с переключателем. Выбранное сразу узнаёт и остров.</summary>
    protected Row AddSwitch(RowGroup group, string name, string about, Func<bool> isOn, Action<bool> change)
    {
        var row = AddRow(group, TallRowHeight, Switch.Dimensions.X + 16, () =>
        {
            change(!isOn());
            Desk.Tell();
        });
        row.Set(name, about);
        // Щёлкают по всей строке, поэтому сам переключатель здесь только картинка.
        var picture = new Switch(Painter, new(Room - Row.Inset - Switch.Dimensions.X, (TallRowHeight - Switch.Dimensions.Y) / 2), _ => { });
        row.Put(picture.Visual);
        _switches.Add((picture, isOn));
        return row;
    }

    /// <summary>Вариант, один из нескольких в своей группе: у выбранного галочка.</summary>
    protected void AddChoice(RowGroup group, string name, string about, Func<bool> isChosen, Action choose)
    {
        float height = about.Length > 0 ? TallRowHeight : RowHeight;
        var row = AddRow(group, height, 40, () =>
        {
            choose();
            Desk.Tell();
        }, choice: group);
        row.Set(name, about);
        var check = new TextLabel(Painter, TextStyle.Icon(15), new(Room - Row.Inset - 24, 0), new(24, height), TextAlignment.Right);
        row.Put(check.Visual);
        _choices.Add((row, check, isChosen));
    }

    /// <summary>Переключатели и галочки показывают то, что выбрано сейчас.</summary>
    protected void ShowChosen()
    {
        foreach (var (picture, isOn) in _switches) picture.Set(isOn());
        foreach (var (row, check, isChosen) in _choices)
        {
            row.Stop!.IsChosen = isChosen();
            check.Set(row.Stop.IsChosen ? Icons.Check : "", Palette.Ink);
        }
    }

    protected Stop AddStop(Stop stop)
    {
        _stops.Add(stop);
        return stop;
    }

    // ---- Прокрутка ----

    /// <summary>Из координат окна в координаты содержимого.</summary>
    public Vector2 ToContent(Vector2 point) => point - Position + new Vector2(0, _scroll);

    public override Control? Find(Vector2 point) => point.Y >= Position.Y ? base.Find(point + new Vector2(0, _scroll)) : null;

    float MaxScroll => MathF.Max(0, End + BottomGap - _size.Y);

    public virtual void Scroll(int steps) => ScrollTo(_scroll + steps * WheelStep, isSmooth: true);

    void ScrollTo(float scroll, bool isSmooth)
    {
        _scroll = Painter.Align(new(0, Math.Clamp(scroll, 0, MaxScroll))).Y;
        bool isLong = MaxScroll > 0;
        _thumb.IsVisible = isLong;
        if (isLong)
        {
            float full = End + BottomGap;
            var size = new Vector2(ThumbWidth, _size.Y * _size.Y / full);
            if (size != _thumb.Size)
            {
                _thumb.Size = size;
                _thumb.Clip = Painter.CreateRoundClip(size, ThumbWidth / 2);
            }
            Move(_thumb, new(_size.X - ThumbSide - ThumbWidth, _scroll * _size.Y / full));
        }
        Move(_content, new(0, -_scroll));

        void Move(Visual visual, Vector2 to)
        {
            if (isSmooth) Painter.Compositor.Glide(visual, to);
            else
            {
                visual.StopAnimation("Offset");
                visual.Offset = new(to, 0);
            }
        }
    }

    /// <summary>Рамка вокруг этого места; само оно оказывается на виду.</summary>
    public void ShowRing(Stop? stop)
    {
        _ring.Show(stop);
        if (stop is null) return;
        const float gap = 12;
        // Над первой строкой группы видно и её название.
        float top = stop.Corner.Y - gap - TitleHeight - TitleGap, bottom = stop.Corner.Y + stop.Size.Y + gap;
        if (top < _scroll) ScrollTo(top, isSmooth: true);
        else if (bottom > _scroll + _size.Y) ScrollTo(bottom - _size.Y, isSmooth: true);
    }

    // ---- События ----

    /// <summary>Страница появилась на экране.</summary>
    public virtual void Open() => ScrollTo(0, isSmooth: false);

    /// <summary>Страница ушла с экрана, или окно закрывается.</summary>
    public virtual void Close() { }

    /// <summary>Клавиатура теперь в этом месте; null — нигде.</summary>
    public virtual void Focus(Stop? stop) { }

    /// <summary>К окну вернулись из другой программы.</summary>
    public virtual void Activate() { }

    /// <summary>Клавиатуру забрала другая программа.</summary>
    public virtual void Deactivate() { }

    /// <returns>true, если клавиша нужна самой странице: в ней печатают или она закрывает своё.</returns>
    public virtual bool Press(VIRTUAL_KEY key) => false;
    public virtual void Type(char letter) { }
}
