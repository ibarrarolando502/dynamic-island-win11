using System.Numerics;
using Island.Core;
using Island.Interop;
using Island.Rendering;
using Island.Services;
using Windows.UI.Composition;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Island.Views;

/// <summary>
/// Карточка-список: в строке картинка, заголовок, до двух строк текста и пометка справа. Щелчок или Enter открывает запись, крестик или Delete убирает,
/// по списку ходят стрелками и колесом.
/// </summary>
abstract class ListCard<T> : Card where T : class
{
    /// <param name="Side">Пометка справа: когда это было. Под курсором её место занимает крестик.</param>
    /// <param name="Glyph">Значок, если картинки нет.</param>
    /// <param name="Badge">Маленький значок в углу картинки.</param>
    protected readonly record struct Look(string Title, string Text, string Side, Picture? Icon, string Glyph, Picture? Badge = null);

    /// <summary>Что сказать, когда показывать нечего.</summary>
    /// <param name="Button">Чем это исправить; пусто — нечем.</param>
    protected readonly record struct Blank(string Title, string About = "", string Button = "");

    const int Rows = 4;
    const float Side = 27, Reach = 13, Top = 15, RowHeight = 66, IconSize = 36, TextLeft = IconSize + 13, SideWidth = 64, BlankHeight = 128;
    const float LineHeight = 17.3f, FooterHeight = 38, BottomRoom = 15;
    static readonly TextStyle s_lines = TextStyle.Caption with { IsWrapped = true };

    readonly ListArea<T> _list;
    readonly TextLabel _title, _about, _more;
    readonly WordButton _word;
    readonly WordButton? _offer;
    readonly Button _button;
    int _chosen = -1; // выбранное стрелками
    bool _hasFocus; // на какую-то строку навели или выбрали её стрелками
    T? _chosenItem; // оно само: сверху могло прибавиться, а нажатая следом клавиша относится к нему

    /// <param name="word">Слово внизу справа: что сделать со всем списком.</param>
    /// <param name="offer">Слово внизу слева: что в список добавить. Видно оно, только когда есть что, см. <see cref="HasOffer"/>.</param>
    protected ListCard(Painter painter, string word, string offer = "") : base(painter, BlankHeight)
    {
        _list = new(painter, new(Side - Reach, Top), new(Width - 2 * (Side - Reach), Rows * RowHeight), new(0, RowHeight), Rows, position => new Line(painter, position, this), thumbGap: 3, thumbInset: 10);
        Add(_list.Visual);
        foreach (var cell in _list.VisibleCells) cell.Controls.ForEach(control => Register(control));
        _title = Label(TextStyle.Strong, Side, 0, Width - 2 * Side, 22, TextAlignment.Center);
        _about = Label(TextStyle.Caption, Side, 0, Width - 2 * Side, 20, TextAlignment.Center);
        _more = Label(TextStyle.Caption, Side, 0, 160, 20);
        float length = painter.Measure(word, TextStyle.Small);
        _word = Add(new WordButton(painter, new(Width - Side - length, 0), new(length, 20), new(8, 6), TextStyle.Small, word, DoWithAll));
        _word.Set(Palette.Soft);
        if (offer.Length > 0)
        {
            _offer = Add(new WordButton(painter, default, new(painter.Measure(offer, TextStyle.Small), 20), new(8, 6), TextStyle.Small, offer, Fix));
            _offer.Set(Palette.Soft);
        }
        _button = Add(new Button(painter, new((Width - 160) / 2, 88), new(160, 36), TextStyle.Strong, ButtonLook.Main, Fix));
    }

    protected abstract IReadOnlyList<T> Items { get; }
    protected abstract Look Describe(T item);
    protected abstract bool IsSame(T a, T b);
    protected abstract Blank WhenBlank { get; }

    /// <param name="isByKey">Клавишей, а не мышью.</param>
    protected abstract void Choose(T item, bool isByKey);
    protected abstract void Remove(T item);
    protected abstract void DoWithAll();
    /// <summary>Нажали кнопку на пустой карточке или слово внизу слева.</summary>
    protected virtual void Fix() { }
    /// <summary>Есть ли что добавить в список.</summary>
    protected virtual bool HasOffer => false;

    public override bool TakesKeyboard => true;

    public override void Open(double now)
    {
        (_chosen, _chosenItem) = (-1, null);
        _list.Rewind();
    }

    public override void Scroll(int steps) => _list.Scroll(steps, Hovered);

    public override bool Press(VIRTUAL_KEY key)
    {
        var chosen = Items.ElementAtOrDefault(_chosen);
        switch (key)
        {
            case VIRTUAL_KEY.VK_RETURN or VIRTUAL_KEY.VK_SPACE when _button.IsVisible: Fix(); return true;
            case VIRTUAL_KEY.VK_DOWN: Go(_chosen + 1); return true;
            case VIRTUAL_KEY.VK_UP: Go(_chosen - 1); return true;
            case VIRTUAL_KEY.VK_HOME: Go(0); return true;
            case VIRTUAL_KEY.VK_END: Go(int.MaxValue); return true;
            case VIRTUAL_KEY.VK_RETURN or VIRTUAL_KEY.VK_SPACE when chosen is not null: Choose(chosen, isByKey: true); return true;
            case VIRTUAL_KEY.VK_DELETE when chosen is not null: Remove(chosen); return true;
            default: return false;
        }

        void Go(int index)
        {
            _chosen = Math.Clamp(index, 0, Math.Max(0, Items.Count - 1));
            _chosenItem = Items.ElementAtOrDefault(_chosen);
            _list.Reveal(_chosen);
        }
    }

    public override double Update(double now)
    {
        var items = Items;
        bool wasVisible = _chosen >= 0 && _list.IsVisible(_chosen);
        for (int i = 0; _chosenItem is not null && i < items.Count; i++)
            if (IsSame(items[i], _chosenItem)) _chosen = i;
        _chosen = Math.Min(_chosen, items.Count - 1); // выбранное убрали: очередь за следующим
        _chosenItem = items.ElementAtOrDefault(_chosen);
        if (wasVisible && _chosen >= 0) _list.Keep(_chosen);
        _hasFocus = _chosen >= 0 || Hovered is { } over && _list.VisibleCells.Any(cell => cell.Controls.Contains(over));
        _list.Update(items, Hovered);

        var blank = items.Count == 0 ? WhenBlank : default;
        bool hasButton = blank.Button is { Length: > 0 }, hasAbout = blank.About is { Length: > 0 };
        _title.Set(blank.Title ?? "", Palette.Ink);
        _about.Set(blank.About ?? "", Palette.Quiet);
        float titleTop = hasButton ? 28 : (BlankHeight - (hasAbout ? 46 : 22)) / 2;
        _title.Place(new(Side, titleTop));
        _about.Place(new(Side, titleTop + 24));
        _button.Show(hasButton);
        if (hasButton) _button.Set(blank.Button!);

        int shown = Math.Min(items.Count, Rows);
        bool hasOffer = _offer is not null && items.Count > 0 && HasOffer, hasFooter = items.Count > 1 || hasOffer;
        float footer = Top + shown * RowHeight + 10;
        _offer?.Show(hasOffer);
        _offer?.Place(new(Side, footer));
        _word.Show(hasFooter);
        _word.Place(new(Width - Side - _word.Width, footer));
        _more.Set(items.Count > Rows && !hasOffer ? L($"и ещё {items.Count - Rows}", $"{items.Count - Rows} more") : "", Palette.Quiet);
        _more.Place(new(Side, footer));
        Height = items.Count > 0 ? Top + shown * RowHeight + (hasFooter ? FooterHeight : 0) + BottomRoom : BlankHeight + (hasButton ? 20 : 0);
        return TimeText.NextMinute(now, WindowsLook.Now); // «вчера» наступает в полночь
    }

    sealed class Line : Cell<T>
    {
        readonly Painter _painter;
        readonly ListCard<T> _card;
        readonly Vector2 _corner;
        readonly ClickArea _area;
        readonly Cross _remove;
        readonly PictureView _icon;
        readonly TextLabel _title, _text, _side;
        bool _isAside;

        public Line(Painter painter, Vector2 position, ListCard<T> card) : base(painter)
        {
            (_painter, _card, _corner) = (painter, card, position + new Vector2(Reach, 0));
            _area = new(painter, position, new(Width - 2 * (Side - Reach), RowHeight), () => { if (Item is { } item) card.Choose(item, isByKey: false); });
            _icon = new(painter, _corner + new Vector2(0, (RowHeight - IconSize) / 2), IconSize, 9);
            float room = Width - 2 * Side - TextLeft;
            _title = new(painter, TextStyle.Strong, default, new(room, 20));
            _text = new(painter, s_lines, default, new(room, 2 * LineHeight + 2));
            _side = new(painter, TextStyle.Caption, default, new(SideWidth, 20), TextAlignment.Right);
            _remove = new(painter, _corner + new Vector2(Width - 2 * Side - 9, 18), Palette.Paper, hasBelt: false, () => { if (Item is { } item) card.Remove(item); });
            _remove.Reveal(false);
            foreach (var visual in (ReadOnlySpan<Visual>)[_area.Visual, _icon.Visual, _title.Visual, _text.Visual, _side.Visual, _remove.Visual]) Add(visual);
            Controls.AddRange([_remove, _area]);
        }

        protected override bool IsSame(T a, T b) => _card.IsSame(a, b);

        protected override void Paint(T item, bool isHovered)
        {
            var look = _card.Describe(item);
            _icon.Set(look.Icon, look.Glyph, Palette.Fill, look.Badge);
            int lines = look.Text.Length == 0 ? 0 : Count(look.Text);
            float top = _corner.Y + (RowHeight - 20 - lines * LineHeight) / 2 - 1, left = _corner.X + TextLeft;
            _title.Place(new(left, top));
            _title.Set(_painter.Shorten(look.Title, TextStyle.Strong, Width - 2 * Side - TextLeft - (look.Side.Length > 0 ? SideWidth + 8 : 28)), Palette.Ink); // справа пометка или крестик
            _text.Place(new(left, top + 20));
            _text.Set(look.Text, Palette.Quiet);
            _side.Place(new(_corner.X + Width - 2 * Side - SideWidth, top));
            _side.Set(isHovered ? "" : look.Side, Palette.Quiet);
            _remove.Reveal(isHovered);

            // Строку под курсором и выбранную стрелками видно по тому, что остальные притихли.
            bool isAside = _card._hasFocus && !isHovered && !(_card.Items.ElementAtOrDefault(_card._chosen) is { } chosen && _card.IsSame(chosen, item));
            if (isAside == _isAside) return;
            _isAside = isAside;
            _painter.Compositor.Fade(Visual, isAside ? Palette.Aside : 1, 160);
        }

        int Count(string text)
        {
            using var layout = _painter.Layout(text, s_lines, new(Width - 2 * Side - TextLeft, 400), TextAlignment.Left);
            return Math.Clamp(layout.Lines, 1, 2);
        }
    }
}

/// <summary>История уведомлений, новые сверху: и те, что лежат в центре уведомлений Windows, и уже прочитанные. Убранное здесь исчезает и там.</summary>
/// <param name="enable">Согласиться, чтобы остров читал уведомления.</param>
/// <param name="close">Уведомление открыли, и карточка больше не нужна.</param>
sealed class NotificationsCard(Painter painter, INotificationService notifications, Action enable, Action close) : ListCard<AppNotification>(painter, L("Убрать все", "Clear all"))
{
    protected override IReadOnlyList<AppNotification> Items => notifications.Access == NotificationAccess.Granted ? notifications.History : [];

    public override void Open(double now)
    {
        base.Open(now);
        notifications.Refresh();
    }

    /// <summary>Без заголовка приходят уведомления самих программ: тогда назвать программу — уже полдела.</summary>
    protected override Look Describe(AppNotification item)
    {
        var (time, today) = (WindowsLook.ToLocal(item.Time), WindowsLook.Now.Date);
        string when = time.Date == today ? WindowsLook.Time(time) : time.Date == today.AddDays(-1) ? L("вчера", "yesterday") : WindowsLook.Day(time) is var day && IsEnglish ? day : day.ToLowerInvariant();
        var (main, badge) = item.Pictures;
        return new(item.Title.Length > 0 ? item.Title : item.App, item.Text, when, main, Icons.Bell, badge);
    }

    protected override bool IsSame(AppNotification a, AppNotification b) => NotificationHistory.IsSame(a, b);

    protected override Blank WhenBlank => notifications.Access switch
    {
        NotificationAccess.Granted => new(L("Уведомлений пока нет", "No notifications yet"), L("Мессенджер молчит? Включите в нём уведомления Windows", "Messenger silent? Turn on Windows notifications in it")),
        NotificationAccess.NeedsSetup => new(L("Уведомления может показывать остров", "The island can show notifications"), L("Никуда не отправляет, историю хранит зашифрованной", "Sends nothing anywhere, keeps the history encrypted"), L("Включить", "Turn on")),
        NotificationAccess.NeedsPermission => new(L("Нужно разрешение Windows", "Windows permission needed"), L("Она спросит, можно ли острову читать уведомления", "It will ask if the island may read notifications"), L("Разрешить", "Allow")),
        _ => new(L("Windows закрыла острову доступ", "Windows has closed access"), L("Открыть его можно в параметрах", "You can open it in Windows Settings"), L("Открыть параметры", "Open Settings")),
    };

    protected override void Choose(AppNotification item, bool isByKey)
    {
        notifications.Open(item, isByKey);
        close();
    }

    protected override void Remove(AppNotification item) => notifications.Dismiss(item);
    protected override void DoWithAll() => notifications.DismissAll();
    protected override void Fix() => enable();
}

/// <summary>Сохранённые треки, новые сверху. То, что играет сейчас, сохраняют здесь же. Щелчок ищет трек на YouTube: включить его в самом плеере Windows не даёт.</summary>
/// <param name="find">Открыть поиск трека.</param>
sealed class FavoritesCard(Painter painter, IFavorites favorites, IMediaService media, Action<Favorite> find) : ListCard<Favorite>(painter, L("Открыть файлом", "Open as a file"), offer: L("Сохранить этот трек", "Save this track"))
{
    protected override IReadOnlyList<Favorite> Items => favorites.Items;

    public override void Open(double now)
    {
        base.Open(now);
        favorites.Reload();
    }

    protected override Look Describe(Favorite item) => new(item.Title, item.Artist, "", null, Icons.Music);
    protected override bool IsSame(Favorite a, Favorite b) => a == b;
    protected override Blank WhenBlank => HasOffer ? new(L("Любимых треков пока нет", "No favorite tracks yet"), L("Сейчас играет «", "Now playing “") + Painter.Shorten(media.Current!.Title, TextStyle.Caption, 230) + L("»", "”"), L("Сохранить", "Save")) : new(L("Любимых треков пока нет", "No favorite tracks yet"), L("Включите музыку, и трек можно будет сохранить", "Play some music and you can save the track"));

    protected override bool HasOffer => media.Current is { } current && !favorites.Items.Contains(Favorite.Of(current));

    /// <summary>Короткий ответ у нижнего края карточки.</summary>
    public required Action<string, string> Say { get; init; }

    protected override void Fix()
    {
        if (HasOffer && favorites.Toggle(Favorite.Of(media.Current!)) is null) Say(Icons.Music, L("Не сохранено: список открыт в другой программе", "Not saved: the list is open in another app"));
    }

    protected override void Choose(Favorite item, bool isByKey) => find(item);
    protected override void Remove(Favorite item) => favorites.Remove(item);
    protected override void DoWithAll() => favorites.OpenFile();
}
