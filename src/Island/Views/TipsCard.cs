using System.Numerics;
using Island.Core;
using Island.Core.Calendars;
using Island.Core.Keys;
using Island.Interop;
using Island.Rendering;
using Island.Services;
using Windows.UI;
using Windows.UI.Composition;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Island.Views;

/// <summary>
/// Подсказки, с которых остров начинает при первом запуске: шесть коротких карточек, на каждой одна мысль и картинка, собранная из того же, из чего сам остров.
/// Листают их словом «Дальше», Enter, стрелками и колесом.
/// </summary>
sealed class TipsCard : Card
{
    const float Side = 27, Room = Width - 2 * Side, TitleTop = 22, TitleHeight = 28, TextTop = 53, PictureGap = 18, BarGap = 16, BarHeight = 34, BottomRoom = 13;
    const float DotSize = 6, DotStep = 14;
    static readonly TextStyle s_text = TextStyle.Body with { IsWrapped = true };

    /// <param name="Draw">Собирает картинку; координаты — от левого верхнего угла места под неё.</param>
    sealed record Tip(string Title, string Text, float PictureHeight, Action<ContainerVisual> Draw);

    readonly KeyBindings _keys;
    readonly INotificationService _notifications;
    readonly Action _close;
    readonly Tip[] _tips;
    readonly ContainerVisual?[] _pages;
    readonly float[] _tops; // где на каждой карточке начинается нижняя строка
    readonly ContainerVisual _bar; // «Пропустить», точки и «Дальше»
    readonly GlyphButton _skip, _next, _done;
    readonly Button _enable;
    TextLabel? _enabled;
    const int NotificationsStep = 4;
    readonly CompositionColorBrush[] _dots;
    PictureView? _icon;
    Picture? _iconPicture;
    int _step;
    bool _isOpen;

    /// <param name="enable">Согласиться, чтобы остров читал уведомления.</param>
    /// <param name="close">Дочитали или пропустили.</param>
    public TipsCard(Painter painter, KeyBindings keys, INotificationService notifications, Action enable, Action close) : base(painter, 0)
    {
        (_keys, _notifications, _close) = (keys, notifications, close);
        _tips =
        [
            new(L("Это остров", "This is the island"), L("Он живёт у верхнего края экрана и показывает время, музыку, таймер и напоминания. Задержите на нём курсор, и он раскроется.", "It lives at the top of the screen and shows the time, music, a timer and reminders. Rest the pointer on it and it opens."), 32, DrawStates),
            new(L("Всё открывают клавиши", "Keys open everything"), L($"{DescribeKeys()} То же сочетание ещё раз закрывает карточку.", $"{DescribeKeys()} The same shortcut closes the card."), 68, DrawKeys),
            new(L("Календарь понимает слова", "The calendar understands words"), L("Откройте его и просто напечатайте, что и когда. Никаких полей заполнять не нужно.", "Open it and just type what and when. There are no fields to fill in."), EventChip.Height, DrawPhrase),
            new(L("Файлы можно оставить здесь", "Leave your files here"), L("Перетащите их на остров, а потом тяните куда нужно. Лягут они справа: задержите там курсор, и откроются все. Правый щелчок сложит файл в архив или превратит в другой формат.", "Drag them onto the island, then out to wherever you need. They sit on the right: rest the pointer there to see them all. Right-click zips a file or converts it to another format."), 60, DrawFiles),
            new(L("Уведомления тоже здесь", "Notifications are here too"), L("Остров покажет их вместо окошек Windows. Читает он их сам и никуда не отправляет, а историю за неделю хранит зашифрованной.", "The island shows them instead of Windows pop-ups. It never sends them anywhere and keeps a week of history encrypted."), 52, DrawNotification),
            new(L("Настройки у часов", "Settings are by the clock"), L("Щелчок по этому значку открывает их, а правый\u00A0щелчок\u00A0— меню: там же выход и эти подсказки.", "Click this icon to open them, right-click it for the menu: Quit and these tips are there too.")
                + (Setup.Updates.IsPossible ? L(" Новые версии остров ставит сам, в настройках это можно выключить.", " New versions install themselves, you can turn that off in the settings.") : ""), 40, DrawTray),
        ];
        _pages = new ContainerVisual?[_tips.Length];
        _tops = [.. _tips.Select(tip => MathF.Round(TextTop + HeightOf(tip.Text) + PictureGap + tip.PictureHeight + BarGap))];

        _bar = painter.Compositor.CreateContainerVisual();
        Add(_bar);
        _skip = Word(L("Пропустить", "Skip"), isRight: false, close, Palette.Quiet);
        _next = Word(L("Дальше", "Next"), isRight: true, Next);
        _done = Word(L("Готово", "Done"), isRight: true, close);
        _dots = new CompositionColorBrush[_tips.Length];
        for (int i = 0; i < _dots.Length; i++)
        {
            var dot = painter.CreateSprite(_dots[i] = painter.Compositor.CreateColorBrush(Palette.White(0.2)), new((Width - (_dots.Length - 1) * DotStep - DotSize) / 2 + i * DotStep, (BarHeight - DotSize) / 2), new(DotSize));
            dot.Clip = painter.CreateRoundClip(new(DotSize), DotSize / 2);
            _bar.Children.InsertAtTop(dot);
        }
        const float enableWidth = 104, enableHeight = 36;
        _enable = Register(new Button(painter, new(Width - Side - enableWidth, _tops[NotificationsStep] - BarGap - (52 + enableHeight) / 2), new(enableWidth, enableHeight), TextStyle.Strong, ButtonLook.Main, enable));
        _enable.Set(L("Включить", "Turn on"));
        _enable.Show(false);
        Arrange();

        // Нажимать можно и чуть мимо слова, а само оно стоит вровень с текстом.
        GlyphButton Word(string text, bool isRight, Action click, Color? color = null)
        {
            const float reach = 12;
            float length = painter.Measure(text, TextStyle.Strong);
            float middle = isRight ? Width - Side - length / 2 : Side + length / 2;
            var button = Register(new GlyphButton(painter, new(middle, BarHeight / 2), new(length + 2 * reach, BarHeight), TextStyle.Strong, click));
            button.Set(text, color ?? Palette.Soft);
            _bar.Children.InsertAtTop(button.Visual);
            return button;
        }
    }

    public override bool TakesKeyboard => true;
    public override double Patience => 90; // это читают, и рука тем временем лежит спокойно

    float HeightOf(string text)
    {
        using var layout = Painter.Layout(text, s_text, new(Room, 200), TextAlignment.Left);
        return layout.Size.Y;
    }

    /// <summary>Сразу показывает первую карточку.</summary>
    public override void Open(double now)
    {
        LoadIcon();
        foreach (var page in _pages) page?.Opacity = 0;
        _step = 0;
        var first = PageOf(0);
        first.StopAnimation("Opacity");
        first.StopAnimation("Offset");
        (first.Opacity, first.Offset) = (1, default);
        Arrange();
        _isOpen = true;
    }

    public override void Close() => _isOpen = false;

    void Next()
    {
        if (_step == _tips.Length - 1) _close();
        else Turn(_step + 1);
    }

    /// <summary>Прежняя карточка уходит в одну сторону, новая приходит с другой, а остров под неё подрастает или становится ниже.</summary>
    void Turn(int step)
    {
        step = Math.Clamp(step, 0, _tips.Length - 1);
        if (step == _step) return;
        int direction = Math.Sign(step - _step);
        var (before, after) = (PageOf(_step), PageOf(step));
        var compositor = Painter.Compositor;
        compositor.Fade(before, 0, 90);
        compositor.Spring(before, "Offset", new(-26 * direction, 0, 0), new(0.3, 0.95));
        after.StopAnimation("Offset");
        after.Offset = new(30 * direction, 0, 0);
        compositor.Spring(after, "Offset", default, new(0.38, 0.85));
        compositor.Fade(after, 1, 180, delay: 50);
        _step = step;
        Arrange();
    }

    /// <summary>Подгоняет высоту и нижнюю строку под показанную карточку.</summary>
    void Arrange()
    {
        float top = _tops[_step];
        if (top + BarHeight + BottomRoom == Height) return;
        Height = top + BarHeight + BottomRoom;
        var place = new Vector3(0, top, 0);
        if (_isOpen) Painter.Compositor.Spring(_bar, "Offset", place, SpringSettings.Expand);
        else
        {
            _bar.StopAnimation("Offset");
            _bar.Offset = place;
        }
        foreach (var word in (ReadOnlySpan<GlyphButton>)[_skip, _next, _done]) word.Follow(new(word.Middle, top + BarHeight / 2));
    }

    public override double Update(double now)
    {
        bool isLast = _step == _tips.Length - 1;
        _skip.Show(!isLast);
        _next.Show(!isLast);
        _done.Show(isLast);
        bool isOn = _notifications.Access == NotificationAccess.Granted;
        _enable.Show(_step == NotificationsStep && !isOn);
        _enabled?.Set(isOn ? L("Включены", "On") : "", Palette.Quiet);
        for (int i = 0; i < _dots.Length; i++)
        {
            var color = i == _step ? Palette.Ink : Palette.White(0.2);
            if (!_dots[i].Color.Equals(color)) _dots[i].Color = color;
        }
        return Never;
    }

    public override void Scroll(int steps) => Turn(_step + Math.Sign(steps));

    public override bool Press(VIRTUAL_KEY key)
    {
        switch (key)
        {
            case VIRTUAL_KEY.VK_RETURN or VIRTUAL_KEY.VK_SPACE: Next(); return true;
            case VIRTUAL_KEY.VK_RIGHT or VIRTUAL_KEY.VK_DOWN: Turn(_step + 1); return true;
            case VIRTUAL_KEY.VK_LEFT or VIRTUAL_KEY.VK_UP or VIRTUAL_KEY.VK_BACK: Turn(_step - 1); return true;
            default: return false; // Esc закрывает остров
        }
    }

    // ---- Картинки ----

    /// <summary>Собирается, когда до неё дошли.</summary>
    ContainerVisual PageOf(int step)
    {
        if (_pages[step] is { } ready) return ready;
        var tip = _tips[step];
        var page = _pages[step] = Painter.Compositor.CreateContainerVisual();
        page.Opacity = 0;
        Put(page, TextStyle.Title, tip.Title, Palette.Ink, new(Side, TitleTop), new(Room, TitleHeight));
        Put(page, s_text, tip.Text, Palette.Quiet, new(Side, TextTop), new(Room, _tops[step] - TextTop));
        var picture = Painter.Compositor.CreateContainerVisual();
        picture.Offset = new(Painter.Align(new(Side, _tops[step] - BarGap - tip.PictureHeight)), 0);
        tip.Draw(picture);
        page.Children.InsertAtTop(picture);
        if (step == NotificationsStep) page.Children.InsertAtTop(_enable.Visual);
        Add(page);
        return page;
    }

    TextLabel Put(ContainerVisual parent, TextStyle style, string text, Color color, Vector2 position, Vector2 size, TextAlignment alignment = TextAlignment.Left)
    {
        var label = new TextLabel(Painter, style, position, size, alignment);
        label.Set(text, color);
        parent.Children.InsertAtTop(label.Visual);
        return label;
    }

    void Plate(ContainerVisual parent, Vector2 position, Vector2 size, float radius, CompositionBrush brush)
    {
        var plate = Painter.CreateSprite(brush, position, size);
        plate.Clip = Painter.CreateRoundClip(size, radius);
        parent.Children.InsertAtTop(plate);
    }

    CompositionBrush Paint(Color color) => Painter.Compositor.CreateColorBrush(color);

    /// <summary>Каким остров бывает: часы, музыка, отсчёт.</summary>
    void DrawStates(ContainerVisual picture)
    {
        float left = 0;
        Capsule("", WindowsLook.Time(WindowsLook.Now), Palette.Ink);
        Capsule(Icons.Music, "Midnight City", Palette.Ink);
        Capsule(Icons.Timer, "24:59", Palette.Amber);

        void Capsule(string icon, string text, Color color)
        {
            const float height = 32, side = 14, iconRoom = 23;
            float textLeft = side + (icon.Length > 0 ? iconRoom : 0), width = MathF.Ceiling(textLeft + Painter.Measure(text, TextStyle.Strong) + side);
            Plate(picture, new(left, 0), new(width, height), height / 2, Paint(Palette.Fill));
            if (icon.Length > 0) Put(picture, TextStyle.Icon(14), icon, color, new(left + side, 0), new(18, height));
            Put(picture, TextStyle.Strong, text, color, new(left + textLeft, -1), new(width - textLeft, height));
            left += width + 10;
        }
    }

    readonly (IslandAction Action, string Name)[] _cards = [(IslandAction.Player, L("Плеер", "Player")), (IslandAction.Calendar, L("Календарь", "Calendar")), (IslandAction.Timer, L("Таймер", "Timer")), (IslandAction.Files, L("Файлы", "Files")), (IslandAction.Notifications, L("Уведомления", "Notifications"))];

    /// <summary>«Ctrl + Alt и буква». Клавиши могли и поменять, тогда общего у них может не быть.</summary>
    string DescribeKeys()
    {
        var combos = _cards.Select(card => _keys[card.Action]).ToArray();
        return combos.All(combo => combo is { } its && its.Modifiers == combos[0]!.Value.Modifiers)
            ? $"{string.Join(" + ", combos[0]!.Value.Labels.SkipLast(1))} {L("и буква", "and a letter")}."
            : L("У каждой карточки своё сочетание, все они есть в настройках.", "Each card has its own shortcut, they are all in the settings.");
    }

    /// <summary>Пять клавиш. Крайние подписи не заходят на поля.</summary>
    void DrawKeys(ContainerVisual picture)
    {
        const float cap = 44, edge = 42, step = (Room - 2 * edge) / 4;
        for (int i = 0; i < _cards.Length; i++)
        {
            float middle = edge + i * step;
            string label = _keys[_cards[i].Action]?.Labels[^1] ?? "—";
            Plate(picture, new(middle - cap / 2, 0), new(cap), 11, Paint(Palette.Fill));
            Put(picture, label.Length == 1 ? TextStyle.Title : TextStyle.Small, label, Palette.Ink, new(middle - cap / 2, -1), new(cap), TextAlignment.Center);
            Put(picture, TextStyle.Caption, _cards[i].Name, Palette.Quiet, new(middle - 46, cap + 6), new(92, 18), TextAlignment.Center);
        }
    }

    /// <summary>Слева то, что печатают, справа то, что из этого выходит.</summary>
    void DrawPhrase(ContainerVisual picture)
    {
        string when = L("завтра в 10", "tomorrow at 10"), what = L(" к врачу", " doctor");
        const float height = EventChip.Height, markHeight = 24, chipWidth = 184;
        float length = Painter.Measure(when, TextStyle.Body);
        Plate(picture, new(-4, (height - markHeight) / 2), new(length + 8, markHeight), 7, Paint(Palette.Red.Dim(0.3)));
        Put(picture, TextStyle.Body, when + what, Palette.Ink, new(0, 0), new(170, height));
        Put(picture, TextStyle.Icon(11), Icons.Right, Palette.Quiet, new((Painter.Measure(when + what, TextStyle.Body) + Room - chipWidth - 16) / 2, 0), new(16, height), TextAlignment.Center);
        var chip = new EventChip(Painter, new(Room - chipWidth, 0), chipWidth, _ => { }, _ => { });
        var start = new DateTime(2000, 1, 1, 10, 0, 0);
        chip.Set(new CalendarEvent(L("К врачу", "Doctor"), "", start, start.AddHours(1), IsAllDay: false), $"{L("Завтра", "Tomorrow")}, {WindowsLook.Time(start)}–{WindowsLook.Time(start.AddHours(1))}", ChipLook.Usual, isHovered: false);
        picture.Children.InsertAtTop(chip.Visual);
    }

    /// <summary>Что угодно: снимок, документ, песня, папка.</summary>
    void DrawFiles(ContainerVisual picture)
    {
        const float size = 60, step = size + 17; // как на карточке файлов, только мельче
        var sky = Painter.Compositor.CreateLinearGradientBrush();
        (sky.StartPoint, sky.EndPoint) = (new(0, 0), new(0.4f, 1));
        sky.ColorStops.Add(Painter.Compositor.CreateColorGradientStop(0, Color.FromArgb(255, 0x2F, 0x6F, 0xB8)));
        sky.ColorStops.Add(Painter.Compositor.CreateColorGradientStop(1, Color.FromArgb(255, 0xF0, 0xB4, 0x8C)));
        Plate(picture, default, new(size), 12, sky);
        Plate(picture, new(34, 14), new(12), 6, Paint(Color.FromArgb(255, 0xFF, 0xF1, 0xD6)));
        string[] icons = [Icons.File, Icons.Music, Icons.Folder];
        for (int i = 0; i < icons.Length; i++)
        {
            Plate(picture, new((i + 1) * step, 0), new(size), 12, Paint(Palette.Fill));
            Put(picture, TextStyle.Icon(28), icons[i], Palette.Quiet, new((i + 1) * step, 0), new(size), TextAlignment.Center);
        }
    }

    /// <summary>Сообщение, каким его покажет остров, и кнопка, которой соглашаются.</summary>
    void DrawNotification(ContainerVisual picture)
    {
        const float height = 52, width = 246, icon = 32;
        Plate(picture, default, new(width, height), 20, Paint(Palette.Fill));
        Plate(picture, new(10, 10), new(icon), 8, Paint(Color.FromArgb(255, 0x2B, 0x9B, 0xF0)));
        Put(picture, TextStyle.Icon(15), Icons.Chat, Palette.Ink, new(10, 10), new(icon), TextAlignment.Center);
        Put(picture, TextStyle.Strong, L("Анна", "Anna"), Palette.Ink, new(10 + icon + 11, 7), new(180, 20));
        Put(picture, TextStyle.Caption, L("Буду через десять минут", "I'll be there in ten minutes"), Palette.Quiet, new(10 + icon + 11, 25), new(190, 18));
        _enabled = new(Painter, TextStyle.Body, new(Room - 110, (height - 20) / 2), new(110, 20), TextAlignment.Right);
        picture.Children.InsertAtTop(_enabled.Visual);
    }

    /// <summary>Угол панели задач со значком острова.</summary>
    void DrawTray(ContainerVisual picture)
    {
        const float height = 40, cell = 34;
        string time = WindowsLook.Time(WindowsLook.Now);
        float width = 8 + 3 * cell + 10 + Painter.Measure(time, TextStyle.Body) + 16;
        Plate(picture, default, new(width, height), 12, Paint(Palette.Plate));
        Plate(picture, new(8 + cell, 4), new(cell, height - 8), 8, Paint(Palette.FillLit)); // будто на значке курсор
        Put(picture, TextStyle.Icon(12), Icons.Up, Palette.Quiet, new(8, 0), new(cell, height), TextAlignment.Center);
        _icon = new(Painter, new(8 + cell + (cell - 24) / 2, (height - 24) / 2), 24, 0);
        ShowIcon();
        picture.Children.InsertAtTop(_icon.Visual);
        Put(picture, TextStyle.Icon(15), Icons.Volume(0.8f, false), Palette.Quiet, new(8 + 2 * cell, 0), new(cell, height), TextAlignment.Center);
        Put(picture, TextStyle.Body, time, Palette.Quiet, new(8 + 3 * cell + 10, -1), new(80, height));
    }

    /// <summary>Настоящий значок программы: его и предстоит искать.</summary>
    async void LoadIcon()
    {
        if (_iconPicture is not null) return;
        await foreach (var picture in ShellPicture.LoadAsync([Environment.ProcessPath!], 48)) _iconPicture = picture;
        ShowIcon();
    }

    void ShowIcon() => _icon?.Set(_iconPicture, "", Palette.White(0));
}
