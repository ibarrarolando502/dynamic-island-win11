using System.Numerics;
using Island.Core;
using Island.Core.Dock;
using Island.Rendering;
using Island.Services;
using Island.Views;
using Windows.UI.Composition;

namespace Island.Dock;

/// <summary>То, что лежит на панели: «Пуск», поиск, программы, черта, состояние компьютера, часы. Порядок и размеры — с образца, см. <see cref="DockLayout"/>.</summary>
sealed class DockView
{
    const float GlyphWidth = 26, LineHeight = 26;

    readonly Painter _painter;
    readonly DockBody _body;
    readonly DockBar _bar;
    readonly float _room;
    readonly DockIcon _start, _search;
    readonly Func<DockIcon> _createRest;
    DockIcon? _rest; // нужен, только если программ больше, чем помещается
    readonly GlyphButton _more, _language, _network, _volume, _battery;
    readonly DockClock _clock;
    readonly List<DockIcon> _apps = []; // слева направо
    readonly List<GlyphButton> _glyphs = []; // те, что сейчас видны
    readonly List<DockIcon> _gone = [];
    bool _isArranged;
    float _side; // ширина правой части, в целых пикселях экрана

    /// <param name="room">Шире этого панель не бывает.</param>
    public DockView(Painter painter, DockBody body, DockBar bar, float room)
    {
        (_painter, _body, _bar, _room) = (painter, body, bar, room);
        var actions = bar.Host.Services.Actions;
        _start = Icon(50, bar.OpenStart, DockIcon.CreateStart(painter.Compositor), L("Пуск", "Start"));
        _search = Icon(DockLayout.Cell, bar.OpenSearch, DockIcon.CreateGlyph(painter, Icons.Search, 20), L("Поиск", "Search"));
        _createRest = () => Icon(DockLayout.NarrowCell, bar.OpenRest, DockIcon.CreateGlyph(painter, Icons.More, 18), L("Ещё программы", "More apps"));
        _start.Place(DockLayout.Start - 25, 50, isAnimated: false);
        _search.Place(DockLayout.Search - DockLayout.Cell / 2, DockLayout.Cell, isAnimated: false);

        body.Right.Children.InsertAtTop(painter.CreateSprite(painter.Compositor.CreateColorBrush(Palette.Line), new(0, (DockLayout.Height - LineHeight) / 2), new(1, LineHeight)));
        _more = Glyph(TextStyle.Icon(12), bar.OpenTray, L("Значки программ", "App icons"));
        var language = bar.Host.Services.Language;
        _language = Glyph(TextStyle.Small, () =>
        {
            actions.NextLanguage();
            language.Refresh();
        }, L("Раскладка", "Keyboard layout"));
        _network = Glyph(TextStyle.Icon(16), () => bar.OpenQuick(_network!));
        _volume = Glyph(TextStyle.Icon(16), () => bar.OpenQuick(_volume!));
        _battery = Glyph(TextStyle.Icon(18), () => bar.OpenQuick(_battery!));
        _clock = new(painter, bar.Host.OpenCalendar);
        body.Right.Children.InsertAtTop(_clock.Visual);
        _more.Set(Icons.Up, Palette.White(0.92));

        DockIcon Icon(float width, Action click, Visual own, string hint)
        {
            var icon = new DockIcon(painter, width, click, own) { Hint = hint };
            body.Left.Children.InsertAtTop(icon.Visual);
            return icon;
        }

        GlyphButton Glyph(TextStyle style, Action click, string hint = "")
        {
            var glyph = new GlyphButton(painter, default, new(GlyphWidth, DockLayout.Height), style, click) { Hint = hint };
            glyph.Show(false);
            body.Right.Children.InsertAtTop(glyph.Visual);
            return glyph;
        }
    }

    /// <summary>Ширина всего ряда.</summary>
    public float Width { get; private set; }

    /// <summary>Открыт ли «Пуск»: тогда за ним такой же фон, как за программой, с которой работают.</summary>
    public bool IsStartOpen { set => _start.Mark(value ? DockMark.Open : DockMark.None); }
    public bool IsSearchOpen { set => _search.Mark(value ? DockMark.Open : DockMark.None); }

    /// <summary>Стрелка, за которой лежат значки программ.</summary>
    public Control More => _more;
    /// <summary>Место для программ, которые на панели не поместились, и сами они.</summary>
    public Control RestButton => _rest!;
    public IReadOnlyList<DockApp> Rest { get; private set; } = [];
    public bool IsStart(Control? control) => control == _start;
    public Control Start => _start;
    public Control Search => _search;
    /// <summary>Сеть, звук или батарея: карточка у них общая.</summary>
    public bool IsLanguage(Control? control) => control == _language;
    public bool IsQuick(Control? control) => control is not null && (control == _network || control == _volume || control == _battery);
    /// <summary>Над этим местом колесо меняет громкость.</summary>
    public bool IsOnSide(Control control) => control == _clock || control is GlyphButton glyph && _glyphs.Contains(glyph);

    /// <summary>Страница «Параметров» Windows, которая относится к этому значку, и как она названа; null, если такой нет.</summary>
    public (string Page, string Name)? SettingsOf(Control? control) =>
        control == _volume ? ("sound", L("Параметры звука", "Sound settings"))
        : control == _network ? ("network-status", L("Параметры сети", "Network settings"))
        : control == _battery ? ("powersleep", L("Питание и батарея", "Power and battery"))
        : control == _language ? ("keyboard", L("Язык и раскладка", "Language and keyboard"))
        : control == _clock ? ("dateandtime", L("Дата и время", "Date and time")) : null;

    public double Update(double now, bool isAnimated)
    {
        var time = WindowsLook.Now;
        _clock.Set(time);
        SetState();
        float side = _side = _painter.Align(new(DockLayout.SideWidth(_glyphs.Count, _clock.Width), 0)).X;
        for (int i = 0; i < _glyphs.Count; i++) Put(_glyphs[i], DockLayout.GlyphAt(i));
        _clock.Place(DockLayout.ClockAt(_glyphs.Count));

        var items = _bar.Host.Services.Apps.Items;
        int places = Math.Min(items.Count, DockLayout.Capacity(side, _room)), count = places < items.Count ? places - 1 : places; // последнее место отдано остальным
        float cell = DockLayout.CellFor(places, side, _room);
        Rest = [.. items.Skip(count)];
        _rest?.Show(count < places);
        if (count < places) (_rest ??= _createRest()).Place(DockLayout.Apps + count * cell, cell, isAnimated);
        isAnimated &= _isArranged;
        _isArranged = true;
        foreach (var icon in _apps.Where(icon => !items.Take(count).Any(app => app.Id == icon.App!.Id)).ToArray())
        {
            icon.Leave();
            _apps.Remove(icon);
            _gone.Add(icon);
        }
        for (int i = 0; i < count; i++)
        {
            int at = _apps.FindIndex(icon => icon.App!.Id == items[i].Id);
            var icon = at >= 0 ? _apps[at] : Create();
            if (at >= 0) _apps.RemoveAt(at);
            _apps.Insert(i, icon);
            icon.Set(items[i]);
            icon.Place(DockLayout.Apps + i * cell, cell, isAnimated);
        }

        _body.Side = side;
        float width = DockLayout.LineAt(places, cell) + side;
        Width = _painter.Align(new(MathF.Ceiling(width * _painter.Scale / 2) * 2 / _painter.Scale, 0)).X; // чётная в пикселях, см. View.Resize
        return TimeText.NextMinute(now, time);

        DockIcon Create()
        {
            DockIcon? icon = null;
            icon = new(_painter, DockLayout.Cell, () => _bar.Open(icon!));
            _body.Left.Children.InsertAtTop(icon.Visual);
            return icon;
        }
    }

    void SetState()
    {
        var (services, island) = (_bar.Host.Services, _bar.Host.Island);
        var ink = Palette.White(0.92);
        _glyphs.Clear();
        Add(_more, true);
        string? language = services.Language.Name;
        if (Add(_language, language is not null)) _language.Set(language!, ink);

        var network = services.Network.State;
        Add(_network, true);
        _network.Set(network.Kind switch { NetworkKind.Cable => Icons.Cable, NetworkKind.Wireless => Icons.Wireless(network.Bars), NetworkKind.Mobile => Icons.Mobile(network.Bars), _ => Icons.NoNetwork }, network.Kind == NetworkKind.None ? Glass.Quiet : ink);
        _network.Hint = network.Kind switch { NetworkKind.Cable => L("Сеть по кабелю", "Wired network"), NetworkKind.Wireless => L("Беспроводная сеть", "Wireless network"), NetworkKind.Mobile => L("Мобильная сеть", "Mobile network"), _ => L("Сети нет", "No network") };

        var (level, isMuted) = (island.Volume.Level, island.Volume.IsMuted);
        Add(_volume, true);
        _volume.Set(Icons.Volume(level, isMuted), isMuted ? Glass.Quiet : ink);
        _volume.Hint = isMuted ? L("Звук выключен", "Sound is off") : L($"Громкость {MathF.Round(level * 100)} %", $"Volume {MathF.Round(level * 100)}%");

        if (!Add(_battery, island.Power.Status is not null) || island.Power.Status is not { } power) return; // у настольного компьютера батареи нет, и значка тоже
        _battery.Set(Icons.Battery(power.Percent, power.IsPluggedIn), power.IsPluggedIn ? Palette.Green : power.Percent <= BatteryNotice.Low ? Palette.Red : ink);
        _battery.Hint = power.IsPluggedIn ? L($"Зарядка, {power.Percent} %", $"Charging, {power.Percent}%") : L($"Заряд {power.Percent} %", $"Battery {power.Percent}%");

        bool Add(GlyphButton glyph, bool isShown)
        {
            glyph.Show(isShown);
            if (isShown) _glyphs.Add(glyph);
            return isShown;
        }
    }

    void Put(GlyphButton glyph, float center)
    {
        var middle = new Vector2(center, DockLayout.Height / 2);
        if (glyph.Middle == center) return;
        glyph.Follow(middle);
        glyph.Visual.Offset = new(_painter.Align(middle - new Vector2(GlyphWidth, DockLayout.Height) / 2), 0);
    }

    /// <summary>Есть что убрать в затишье.</summary>
    public bool HasLitter => _gone.Count > 0;

    /// <summary>Значки закрытых программ уже растаяли.</summary>
    public void Forget()
    {
        foreach (var icon in _gone) _body.Left.Children.Remove(icon.Visual);
        _gone.Clear();
    }

    /// <summary>Где проходит черта, за которой уже не программы.</summary>
    float SideLeft => Width - _side;

    /// <summary>Внутри ли панели эта точка, вместе с просветом под ней.</summary>
    public bool Contains(Vector2 point) => point.X >= 0 && point.X <= Width && point.Y >= 0;

    /// <summary>Что под курсором. Промахнуться по вертикали нельзя: место каждого значка тянется до самого края экрана, куда курсор прилетает с размаху.</summary>
    /// <param name="point">Точка от левого верхнего угла панели.</param>
    public Control? Find(Vector2 point)
    {
        if (!Contains(point)) return null;
        point.Y = DockLayout.Height / 2;
        if (point.X < SideLeft) return _start.Contains(point) ? _start : _search.Contains(point) ? _search : _rest?.Contains(point) == true ? _rest : _apps.Where(icon => icon.Contains(point)).MinBy(icon => MathF.Abs(icon.Middle - point.X)); // в тесном ряду места заходят друг на друга
        point.X -= SideLeft;
        return _clock.Contains(point) ? _clock : _glyphs.Find(glyph => glyph.Contains(point));
    }

    /// <summary>Та же точка в координатах той половины ряда, где лежит этот элемент.</summary>
    public Vector2 ToLocal(Control control, Vector2 point) => new(point.X - (IsOnSide(control) ? SideLeft : 0), Contains(point) ? DockLayout.Height / 2 : -1);

    /// <summary>Середина элемента от левого края панели.</summary>
    public float MiddleOf(Control control) => control.Middle + (IsOnSide(control) ? SideLeft : 0);

    /// <summary>Есть ли ещё такое место: программа могла закрыться, а батарею могли вынуть.</summary>
    public bool Has(Control control) => control.IsVisible && (control is not DockIcon { App: not null } icon || _apps.Contains(icon));
}
