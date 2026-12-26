using System.Numerics;
using Island.Core;
using Island.Interop;
using Island.Preferences;
using Island.Rendering;
using Island.Views;
using Windows.UI.Composition;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Island.Setup;

/// <summary>
/// Всё содержимое окна установки. Наверху, как у края экрана, висит сам остров: он показывает время, а когда начнут — ход дела и чем оно кончилось.
/// Под ним пара переключателей и одна кнопка.
/// </summary>
sealed class SetupView
{
    public static readonly Vector2 Size = new(440, 420);

    const float Side = 32, TitleTop = 78, TitleHeight = 40, AboutTop = TitleTop + TitleHeight + 4, AboutHeight = 44, RowsTop = AboutTop + AboutHeight + 20, RowHeight = 56, ButtonHeight = 42;
    static readonly TextStyle s_title = TextStyle.Title with { Size = 28 }, s_about = TextStyle.Body with { IsWrapped = true };

    readonly Painter _painter;
    readonly SetupWork _work;
    readonly Stage _stage;
    readonly View _clock, _progress;
    readonly ContainerVisual _controls;
    readonly TextLabel _title, _about, _note;
    readonly List<(Row Row, Switch Switch, SetupOption Option)> _rows = [];
    readonly Button _button;
    readonly List<(Control Control, Stop Stop)> _stops = [];
    readonly FocusRing _ring;
    View? _result;
    Control? _hovered, _pressed;
    int _focus = -1;
    bool _isBusy;

    public SetupView(Painter painter, SetupWork work)
    {
        (_painter, _work) = (painter, work);
        var compositor = painter.Compositor;
        Visual = compositor.CreateContainerVisual();
        Visual.Children.InsertAtTop(painter.CreateSprite(compositor.CreateColorBrush(Palette.Body), default, Size + Vector2.One));

        _title = Label(s_title, Side, TitleTop, Size.X - 2 * Side, TitleHeight, TextAlignment.Center);
        _about = Label(s_about, Side, AboutTop, Size.X - 2 * Side, AboutHeight, TextAlignment.Center);

        _controls = compositor.CreateContainerVisual();
        Visual.Children.InsertAtTop(_controls);
        var group = new RowGroup(painter, new(Side, RowsTop), Size.X - 2 * Side);
        _controls.Children.InsertAtTop(group.Visual);
        foreach (var option in work.Options)
        {
            Action change = () => option.IsOn = !option.IsOn;
            var row = group.Add(RowHeight, Switch.Dimensions.X + 16, change);
            row.Set(option.Name, option.About);
            var picture = new Switch(painter, new(Size.X - 2 * Side - Row.Inset - Switch.Dimensions.X, (RowHeight - Switch.Dimensions.Y) / 2), _ => { });
            row.Put(picture.Visual);
            _rows.Add((row, picture, option));
            _stops.Add((row, new(row.Corner + Vector2.One, new Vector2(Size.X - 2 * Side, RowHeight) - new Vector2(2), RowGroup.Radius - 1, change)));
        }

        var (corner, size) = (new Vector2(Side, group.Bottom + 20), new Vector2(Size.X - 2 * Side, ButtonHeight));
        _button = new(painter, corner, size, TextStyle.Strong, ButtonLook.Main, work.Start);
        _controls.Children.InsertAtTop(_button.Visual);
        _stops.Add((_button, new(corner - new Vector2(4), size + new Vector2(8), ButtonHeight / 2 + 4, work.Start)));
        _note = Label(TextStyle.Caption, Side, corner.Y + ButtonHeight + 12, Size.X - 2 * Side, 20, TextAlignment.Center);
        _ring = new(painter);
        _controls.Children.InsertAtTop(_ring.Visual);

        // Сцена рассчитана на окно острова: ставим её так, чтобы середины совпали.
        var place = compositor.CreateContainerVisual();
        place.Offset = new(painter.Align(new((Size.X - Stage.WindowSize.X) / 2, 10)), 0);
        var root = compositor.CreateContainerVisual();
        place.Children.InsertAtTop(root);
        Visual.Children.InsertAtTop(place);
        _clock = new RestView(painter, null);
        _progress = new JobView(painter, () => (work.IsRemoving ? L("Удаляю", "Removing") : work.Installed is null ? L("Устанавливаю", "Installing") : L("Обновляю", "Updating"), work.Progress));
        _stage = new(painter, root, _clock);

        TextLabel Label(TextStyle style, float x, float y, float width, float height, TextAlignment alignment)
        {
            var label = new TextLabel(painter, style, new(x, y), new(width, height), alignment);
            Visual.Children.InsertAtTop(label.Visual);
            return label;
        }
    }

    public ContainerVisual Visual { get; }

    /// <returns>Когда обновить снова.</returns>
    public double Update(double now)
    {
        bool isUpdate = _work.Installed is not null, isDone = _work.Stage == SetupStage.Done, isFailed = _work.Stage == SetupStage.Failed;
        _title.Set(_work.IsRemoving ? isDone ? L("Острова больше нет", "The island is gone") : L("Удалить остров?", "Remove the island?") : isDone ? isUpdate ? L("Остров обновлён", "The island is updated") : L("Остров установлен", "The island is installed") : Program.Title, Palette.Ink);
        _about.Set((_work.IsRemoving, isDone) switch
        {
            _ when isFailed => _work.Problem,
            (true, true) => L("Вернуть его можно тем же установщиком", "The same installer brings it back"),
            (true, false) => L("Файлы, которые на нём лежали, останутся там, где и были", "The files that lay on it stay where they were"),
            (false, true) => L("Он сейчас появится у верхнего края экрана", "It is about to appear at the top of the screen"),
            _ when isUpdate => L("Новая версия встанет на место прежней. События, файлы на острове и настройки сохранятся", "The new version replaces the old one. Events, files on the island and settings are kept"),
            _ => L("Музыка, календарь, таймер и файлы\nу верхнего края экрана", "Music, a calendar, a timer and files\nat the top of the screen"),
        }, isFailed ? Palette.Ink : Palette.Quiet);
        foreach (var (_, picture, option) in _rows) picture.Set(option.IsOn);
        _button.Set(isFailed ? L("Попробовать ещё раз", "Try again") : _work.IsRemoving ? L("Удалить", "Remove") : isUpdate ? L("Обновить", "Update") : L("Установить", "Install"));
        _note.Set(_work.IsRemoving || _work.IsBusy ? "" : L($"Права администратора не нужны, места займёт {Installer.Megabytes} МБ", $"No administrator rights needed, takes {Installer.Megabytes} MB"), Palette.Quiet);
        if (_isBusy != _work.IsBusy)
        {
            _isBusy = _work.IsBusy;
            _painter.Compositor.Fade(_controls, _isBusy ? 0 : 1, 200); // выбирать больше нечего, остаётся остров
            Point(null);
        }

        var view = _work.Stage switch
        {
            SetupStage.Asking => _clock,
            SetupStage.Working => _progress,
            _ => _result ??= isDone ? new SetupResult(_painter, Icons.Check, L("Готово", "Done")) : new SetupResult(_painter, Icons.Failed, L("Не получилось", "It didn't work")),
        };
        if (_work.Stage is SetupStage.Working) _result = null; // в прошлый раз могло и не выйти
        double next = view.Update(now);
        _stage.Show(view, isHovered: false, now);
        return next;
    }

    // ---- Мышь и клавиши ----

    Control? Find(Vector2 point) => _isBusy ? null : _stops.Select(stop => stop.Control).FirstOrDefault(control => control.Contains(point));

    void Point(Control? control)
    {
        if (control == _hovered) return;
        _hovered?.Hover(false);
        _hovered = control;
        control?.Hover(true);
    }

    public void PointerMoved(Vector2 point)
    {
        if (_pressed is { } held) held.Drag(point);
        else Point(Find(point));
    }

    public void PointerPressed(Vector2 point)
    {
        PointerMoved(point);
        Focus(-1);
        _pressed = _hovered;
        _pressed?.Press(point);
    }

    public void PointerReleased(Vector2 point)
    {
        var control = _pressed;
        _pressed = null;
        if (!_isBusy) control?.Release(point);
    }

    public void PointerLeft()
    {
        _pressed?.Release(null);
        _pressed = null;
        Point(null);
    }

    /// <returns>false, если окно просят закрыть.</returns>
    public bool Press(VIRTUAL_KEY key, bool isRepeat)
    {
        if (_isBusy) return true;
        switch (key)
        {
            case VIRTUAL_KEY.VK_ESCAPE: return isRepeat;
            case VIRTUAL_KEY.VK_TAB: Focus((_focus + (Shell.Keyboard.IsDown(VIRTUAL_KEY.VK_SHIFT) ? _stops.Count - (_focus < 0 ? 0 : 1) : 1)) % _stops.Count); break;
            case VIRTUAL_KEY.VK_DOWN: Focus(Math.Min(_focus + 1, _stops.Count - 1)); break;
            case VIRTUAL_KEY.VK_UP: Focus(Math.Max(_focus - 1, 0)); break;
            case VIRTUAL_KEY.VK_SPACE when !isRepeat && _focus >= 0: _stops[_focus].Stop.Act(); break;
            case VIRTUAL_KEY.VK_RETURN when !isRepeat: (_focus >= 0 ? _stops[_focus] : _stops[^1]).Stop.Act(); break; // Enter сразу делает главное
        }
        return true;
    }

    void Focus(int index)
    {
        _focus = index;
        _ring.Show(index < 0 ? null : _stops[index].Stop);
    }

    sealed class SetupResult(Painter painter, string icon, string text) : NoteView(painter, icon, Palette.Ink, text, Capsule.CompactHeight);
}
