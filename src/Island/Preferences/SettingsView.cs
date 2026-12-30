using System.Numerics;
using Island.Core.Keys;
using Island.Rendering;
using Island.Views;
using Windows.UI.Composition;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Island.Preferences;

/// <summary>Страницы окна. Названия наверху есть у всех, кроме последней: список стран открывают из календаря.</summary>
enum SettingsTab { Keys, Island, Taskbar, Dates, System, Countries }

/// <summary>Всё содержимое окна: переключатель страниц и страница под ним. Раздаёт мышь и клавиши и помнит, где сейчас клавиатура.</summary>
sealed class SettingsView
{
    const float SegmentsTop = 14, PageTop = SegmentsTop + Segments.Height + 22;
    readonly string[] _names = [L("Клавиши", "Keys"), L("Остров", "Island"), L("Панель", "Taskbar"), L("Календарь", "Calendar"), L("Система", "System")];

    readonly Painter _painter;
    readonly Vector2 _size;
    readonly Desk _desk;
    readonly Segments _segments;
    readonly Stop _segmentsStop;
    readonly FocusRing _ring;
    readonly PreferencePage?[] _pages = new PreferencePage?[Enum.GetValues<SettingsTab>().Length];
    PreferencePage _page;
    Control? _hovered, _pressed;
    Vector2? _pointer;
    Stop? _focus;
    bool _isRingShown; // мышью рамка не нужна
    bool _ignoresSpace; // этот пробел уже нажал кнопку, и печатать его не надо

    public SettingsView(Painter painter, Vector2 size, SettingsTab tab, Desk desk)
    {
        (_painter, _size, _desk) = (painter, size, desk);
        Visual = painter.Compositor.CreateContainerVisual();
        Visual.Children.InsertAtTop(painter.CreateSprite(painter.Compositor.CreateColorBrush(Palette.Body), default, size + Vector2.One));
        var room = Segments.SizeOf(_names);
        var corner = new Vector2(MathF.Round((size.X - room.X) / 2), SegmentsTop);
        _segments = new(painter, corner, _names, index => Turn((SettingsTab)index));
        Visual.Children.InsertAtTop(_segments.Visual);
        const float gap = 4;
        _segmentsStop = new(corner - new Vector2(gap), room + new Vector2(2 * gap), Segments.Radius + gap, () => { });
        _ring = new(painter);
        Visual.Children.InsertAtTop(_ring.Visual);
        _page = PageOf(tab);
        Turn(tab);
    }

    public ContainerVisual Visual { get; }
    public SettingsTab Current { get; private set; }
    /// <summary>Какое из названий наверху выбрано.</summary>
    int Segment => (int)(Current == SettingsTab.Countries ? SettingsTab.Dates : Current);
    public bool IsOverText => _hovered is TextField;

    PreferencePage PageOf(SettingsTab tab)
    {
        if (_pages[(int)tab] is { } ready) return ready;
        var (position, size) = (new Vector2(0, PageTop), new Vector2(_size.X, _size.Y - PageTop));
        PreferencePage page = tab switch
        {
            SettingsTab.Keys => new KeysPage(_painter, position, size, _desk),
            SettingsTab.Island => new IslandPage(_painter, position, size, _desk),
            SettingsTab.Taskbar => new TaskbarPage(_painter, position, size, _desk),
            SettingsTab.System => new SystemPage(_painter, position, size, _desk),
            SettingsTab.Dates => new DatesPage(_painter, position, size, _desk, () => Turn(SettingsTab.Countries)),
            _ => new CountriesPage(_painter, position, size, _desk, () => Turn(SettingsTab.Dates)),
        };
        page.Visual.IsVisible = false;
        Visual.Children.InsertBelow(page.Visual, _ring.Visual);
        return _pages[(int)tab] = page;
    }

    public void Turn(SettingsTab tab)
    {
        var page = PageOf(tab);
        if (_page.Visual.IsVisible)
        {
            if (page == _page) return;
            if (_focus != _segmentsStop) Focus(null);
            _page.Close();
            _page.Visual.IsVisible = false;
        }
        var before = Current;
        (_page, Current) = (page, tab);
        page.Visual.IsVisible = true;
        page.Open();
        _segments.Set(Segment);
        // В списке стран сразу печатают, а после него клавиатура возвращается к строке, которая его открыла.
        if (tab == SettingsTab.Countries) Focus(page.Stops.Last());
        else if (before == SettingsTab.Countries && tab == SettingsTab.Dates) Focus(page.Stops.ElementAt(1));
    }

    public double Update(double now)
    {
        double next = _page.Update(now);
        // Место, где была клавиатура, могло исчезнуть вместе со строкой ввода.
        if (_focus is { IsShown: false }) Focus(null);
        _ring.Show(_isRingShown && _focus == _segmentsStop ? _focus : null);
        if (_pressed is null && _pointer is { } at) SetHovered(Find(at));
        return next;
    }

    /// <summary>Окно закрывается или картинку собирают заново под другой масштаб.</summary>
    public void Close() => _page.Close();

    public void Activate() => _page.Activate();
    public void Deactivate() => _page.Deactivate();

    public void Record(int key, KeyModifiers modifiers) => (_page as KeysPage)?.Record(key, modifiers);

    // ---- Мышь ----

    Control? Find(Vector2 point) => _segments.Contains(point) ? _segments : _page.Find(point);

    Vector2 ToOwner(Control control, Vector2 point) => control == _segments ? point : _page.ToContent(point);

    public void PointerMoved(Vector2 point)
    {
        _pointer = point;
        if (_pressed is { } held) held.Drag(ToOwner(held, point));
        else
        {
            SetHovered(Find(point));
            _hovered?.Move(ToOwner(_hovered, point));
        }
    }

    public void PointerPressed(Vector2 point)
    {
        PointerMoved(point);
        // Второй щелчок двойного: на месте нажатой кнопки только что появилась другая, и метили не в неё.
        if (_hovered is { } fresh && Core.Clock.Now - fresh.ShownAt < PanelView.DoubleClickTime) return;
        _isRingShown = false;
        _pressed = _hovered;
        var inside = _page.ToContent(point);
        Focus(_pressed == _segments ? _segmentsStop : point.Y < PageTop ? null : _page.Stops.LastOrDefault(stop => stop.Contains(inside)));
        _pressed?.Press(ToOwner(_pressed, point));
    }

    public void PointerReleased(Vector2 point)
    {
        if (_pressed is not { } control) return;
        _pressed = null; // раньше щелчка: он может открыть другую страницу
        control.Release(ToOwner(control, point));
        _pointer = point;
    }

    public void PointerLeft()
    {
        _pressed?.Release(null);
        (_pressed, _pointer) = (null, null);
        SetHovered(null);
    }

    void SetHovered(Control? control)
    {
        if (control == _hovered) return;
        _hovered?.Hover(false);
        _hovered = control;
        control?.Hover(true);
    }

    public void Scroll(int steps) => _page.Scroll(steps);

    // ---- Клавиши ----

    /// <returns>false, если окно просят закрыть.</returns>
    public bool Press(VIRTUAL_KEY key, bool isRepeat)
    {
        _ignoresSpace = false;
        if (key == VIRTUAL_KEY.VK_TAB)
        {
            Step(Shell.Keyboard.IsDown(VIRTUAL_KEY.VK_SHIFT) ? -1 : 1, isTab: true);
            return true;
        }
        if (isRepeat && key is (VIRTUAL_KEY.VK_RETURN or VIRTUAL_KEY.VK_ESCAPE)) return true; // держат ту клавишу, которая открыла эту страницу или закрыла прежнюю
        if (_page.Press(key)) return true;
        switch (key)
        {
            case VIRTUAL_KEY.VK_ESCAPE: return false;
            case VIRTUAL_KEY.VK_RETURN or VIRTUAL_KEY.VK_SPACE when !isRepeat:
                _ignoresSpace = key == VIRTUAL_KEY.VK_SPACE;
                _focus?.Act();
                break;
            case VIRTUAL_KEY.VK_LEFT or VIRTUAL_KEY.VK_RIGHT when _focus == _segmentsStop:
                int index = Segment + (key == VIRTUAL_KEY.VK_LEFT ? -1 : 1);
                if (index >= 0 && index < _names.Length) Turn((SettingsTab)index);
                break;
            case VIRTUAL_KEY.VK_UP: Step(-1, isTab: false); break;
            case VIRTUAL_KEY.VK_DOWN: Step(1, isTab: false); break;
            case VIRTUAL_KEY.VK_PRIOR: Scroll(-5); break;
            case VIRTUAL_KEY.VK_NEXT: Scroll(5); break;
        }
        return true;
    }

    public void Type(char letter)
    {
        if (!_ignoresSpace || letter != ' ') _page.Type(letter);
        _ignoresSpace = false;
    }

    /// <param name="isTab">Tab проходит варианты одного выбора разом, а стрелки — по одному и по кругу не ходят.</param>
    void Step(int direction, bool isTab)
    {
        Stop[] stops = [_segmentsStop, .. _page.Stops];
        int at = Array.IndexOf(stops, _focus), next = at;
        do next = at < 0 && next < 0 && direction < 0 ? stops.Length - 1 : (next + direction + stops.Length) % stops.Length;
        while (isTab && next != at && stops[next].Choice is { } choice && choice == _focus?.Choice);
        if (!isTab && at >= 0 && next != at + direction) next = at;
        var stop = stops[next];
        if (isTab && stop.Choice is { } its) stop = stops.FirstOrDefault(other => other.Choice == its && other.IsChosen) ?? stop;
        _isRingShown = true;
        Focus(stop);
    }

    void Focus(Stop? stop)
    {
        if (stop != _focus)
        {
            var before = _focus;
            _focus = stop;
            before?.Focused?.Invoke(false);
            stop?.Focused?.Invoke(true);
            _page.Focus(stop);
        }
        _page.ShowRing(_isRingShown && stop != _segmentsStop ? stop : null);
    }
}
