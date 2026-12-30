using System.Numerics;
using Island.Core;
using Island.Core.Dock;
using Island.Rendering;
using Island.Services;
using Island.Views;

namespace Island.Dock;

/// <summary>Что открывает карточка звука и сети: её страницы встают на её же место, см. <see cref="DockBar"/>.</summary>
readonly record struct QuickPages(Action Wifi, Action Bluetooth, Action Sound, Action Catalog);

/// <summary>
/// Wi-Fi, Bluetooth, яркость и громкость на одной карточке: то, ради чего раньше открывали быстрые настройки Windows. Что на ней есть и где стоит, решает сам человек.
/// Сверху плитки, то, что включают и выключают, ниже то, что крутят: ползунки нужны чаще, и до них от панели ближе.
/// Правят её прямо на месте: плитки носят мышью, крестик убирает, а убранное ждёт в каталоге, см. <see cref="QuickCatalogCard"/>. Записывается всё это сразу.
/// </summary>
sealed class QuickCard : QuickSheet
{
    const float BrightnessStep = 0.05f, FootHeight = 34;

    readonly DockHost _host;
    readonly IBrightnessService _screen;
    readonly Action<Action> _leave;
    readonly QuickPages _pages;
    /// <summary>Курсор уже подходил к кнопке Wi-Fi.</summary>
    public bool IsNearNetworks { get; private set; }
    LevelStrip? _brightness;
    Word? _battery;
    bool _isEditing;

    /// <param name="screen">Яркость экрана, на котором карточку открыли: ползунок меняет её, а не соседнюю.</param>
    /// <param name="room">Выше этого карточке быть нельзя.</param>
    /// <param name="leave">Закрывает карточку и делает то, что просили: дальше человек смотрит уже на другое окно.</param>
    /// <param name="isEditing">Вернулись из каталога: правка ещё не кончилась.</param>
    public QuickCard(Painter painter, DockHost host, IBrightnessService screen, float room, Action<Action> leave, QuickPages pages, bool isEditing = false) : base(painter) => (_host, _screen, Limit, _leave, _pages, _isEditing) = (host, screen, room, leave, pages, isEditing);

    IslandServices Island => _host.Island;
    DockServices Services => _host.Services;

    // ---- Из чего она состоит ----

    /// <summary>Есть ли этому что сказать на этом компьютере и на этом экране.</summary>
    public static bool IsPossible(DockHost host, IBrightnessService screen, QuickItem item) => item switch
    {
        QuickItem.Wifi => host.Services.Radios.Has(RadioKind.Wifi),
        QuickItem.Bluetooth => host.Services.Radios.Has(RadioKind.Bluetooth),
        QuickItem.Quiet => host.Services.Quiet.IsOn is not null,
        QuickItem.Microphone => host.Island.Microphone.IsAvailable,
        QuickItem.Airplane or QuickItem.NightLight or QuickItem.Hotspot => host.Services.Switches[item] is not null,
        QuickItem.Brightness => screen.Level is not null,
        QuickItem.Battery => host.Island.Power.Status is not null,
        _ => true,
    };

    bool Has(QuickItem item) => _host.Choice[item] && IsPossible(_host, _screen, item);

    public bool ShowsVolume => !_isEditing && Has(QuickItem.Volume);
    /// <summary>Видна ли на ней яркость основного экрана: её показывает и остров, а о соседнем он молчит.</summary>
    public bool ShowsBrightness => !_isEditing && _screen == Island.Brightness && Has(QuickItem.Brightness);

    string BatteryText => Island.Power.Status is not { } power ? "" : power.IsPluggedIn ? L($"Заряжается, {power.Percent} %", $"Charging, {power.Percent}%") : L($"Заряд {power.Percent} %", $"Battery {power.Percent}%");

    public static string NameOf(QuickItem item) => item switch
    {
        QuickItem.Wifi => "Wi-Fi",
        QuickItem.Bluetooth => "Bluetooth",
        QuickItem.Airplane => L("Режим полёта", "Airplane mode"),
        QuickItem.Quiet => L("Не беспокоить", "Do not disturb"),
        QuickItem.NightLight => L("Ночной свет", "Night light"),
        QuickItem.Hotspot => L("Хот-спот", "Mobile hotspot"),
        QuickItem.Microphone => L("Микрофон", "Microphone"),
        QuickItem.Cast => L("Трансляция", "Cast"),
        QuickItem.Project => L("Второй экран", "Project"),
        QuickItem.Captions => L("Субтитры", "Live captions"),
        QuickItem.Screenshot => L("Снимок экрана", "Screenshot"),
        QuickItem.Brightness => L("Яркость", "Brightness"),
        QuickItem.Volume => L("Громкость", "Volume"),
        _ => L("Заряд", "Battery"),
    };

    /// <summary>Значок того, что включать не нужно; у остального он говорит ещё и о состоянии.</summary>
    public static string IconOf(QuickItem item) => item switch
    {
        QuickItem.Wifi => Icons.Wireless(4),
        QuickItem.Bluetooth => Icons.Bluetooth,
        QuickItem.Airplane => Icons.Airplane,
        QuickItem.Quiet => Icons.Quiet,
        QuickItem.NightLight => Icons.NightLight,
        QuickItem.Hotspot => Icons.Hotspot,
        QuickItem.Microphone => Icons.Microphone,
        QuickItem.Cast => Icons.Cast,
        QuickItem.Project => Icons.Project,
        QuickItem.Captions => Icons.Captions,
        QuickItem.Screenshot => Icons.Cut,
        QuickItem.Brightness => Icons.Brightness,
        QuickItem.Volume => Icons.Volume(1, muted: false),
        _ => Icons.Battery(100, isCharging: false),
    };

    protected override double Compose(double now)
    {
        QuickItem[] tiles = [.. _host.Choice.Tiles.Where(Has)];
        if (tiles.Length > 0)
        {
            var grid = Put("tiles", () => new TileGrid(Painter, DeedOf, _host.Move, item => _host.Choose(item, false), _host.Refresh, control => Register(control), Unregister));
            HasMoved |= grid.Set(tiles, Tell, _isEditing, isHeld: IsPressed); // второй щелчок двойного по крестику не должен убрать соседнюю
            IsNearNetworks |= grid[QuickItem.Wifi]?.WasHovered == true;
        }
        return _isEditing ? ComposeEditing() : ComposeStrips(now);
    }

    double ComposeStrips(double now)
    {
        double next = Never;
        _brightness = null;
        if (Has(QuickItem.Brightness))
        {
            _brightness = Put("brightness", () => new LevelStrip(Painter, _screen.SetLevel, press: null));
            next = Math.Min(next, _brightness.Set(Icons.Brightness, _screen.Level ?? 0, false, now));
        }
        if (Has(QuickItem.Volume))
        {
            var (volume, strip) = (Island.Volume, Put("volume", () => new LevelStrip(Painter, Island.Volume.SetLevel, Island.Volume.ToggleMute, _pages.Sound)));
            next = Math.Min(next, strip.Set(Icons.Volume(strip.IsHeld ? strip.Shown : volume.Level, volume.IsMuted), volume.Level, volume.IsMuted, now));
        }

        var foot = PutWords("foot", FootHeight, (L("Настроить", "Customize"), () => Edit(true)));
        if (Has(QuickItem.Battery)) _battery ??= foot.AddLeft(() => _leave(() => Services.Actions.OpenWindowsSettings("powersleep")));
        _battery?.Set(Has(QuickItem.Battery) ? BatteryText : "", Glass.Quiet);
        return next;
    }

    // ---- Правка ----

    /// <summary>Полосы, пока карточку правят, просто названы: крутить их сейчас незачем, а убрать можно, как и плитку.</summary>
    double ComposeEditing()
    {
        _brightness = null;
        foreach (var item in (ReadOnlySpan<QuickItem>)[QuickItem.Brightness, QuickItem.Volume, QuickItem.Battery])
            if (Has(item)) PutRow($"{item}", () => _host.Choose(item, false)).Set(new(IconOf(item), NameOf(item), IsLit: true, Mark: RowMark.Remove));

        bool canAdd = QuickCatalogCard.Missing(_host, _screen).Any(), canReset = _host.Choice.IsChanged;
        List<(string, Action)> words = [];
        if (canAdd) words.Add((L("Добавить", "Add"), _pages.Catalog));
        if (canReset) words.Add((L("Как было", "Reset"), _host.ResetChoice));
        words.Add((L("Готово", "Done"), () => Edit(false)));
        PutWords($"edit {canAdd} {canReset}", FootHeight, [.. words]);
        return Never;
    }

    void Edit(bool isEditing)
    {
        _isEditing = isEditing;
        _battery = null; // её слово лежит внизу, а низ теперь другой
        if (isEditing) _host.PrepareCatalog();
        _host.Refresh();
    }

    // ---- Что на ней видно ----

    TileDeed DeedOf(QuickItem item) => new(() => Turn(item), item switch { QuickItem.Wifi => _pages.Wifi, QuickItem.Bluetooth => _pages.Bluetooth, _ => null });

    TileLook Tell(QuickItem item)
    {
        switch (item)
        {
            case QuickItem.Quiet:
                bool isQuiet = Services.Quiet.IsOn == true;
                return new(Icons.Quiet, NameOf(item), isQuiet ? L("включено", "on") : L("выключено", "off"), isQuiet);
            case QuickItem.Microphone:
                bool isHeard = !Island.Microphone.IsMuted;
                return new(isHeard ? Icons.Microphone : Icons.MicrophoneOff, NameOf(item), isHeard ? L("включён", "on") : L("выключен", "off"), isHeard);
            case QuickItem.Airplane or QuickItem.NightLight or QuickItem.Hotspot:
                var state = Services.Switches[item] ?? default;
                return new(IconOf(item), NameOf(item), WordOf(state.IsOn, state.IsBusy), state.IsOn, state.IsBusy);
            case QuickItem.Cast: return new(IconOf(item), NameOf(item), L("на телевизор", "to a TV"), false);
            case QuickItem.Project: return new(IconOf(item), NameOf(item), L("выбрать режим", "duplicate, extend"), false);
            case QuickItem.Captions: return new(IconOf(item), NameOf(item), L("к любому звуку", "for any sound"), false);
            case QuickItem.Screenshot: return new(IconOf(item), NameOf(item), L("часть экрана", "select an area"), false);
        }
        bool isWifi = item == QuickItem.Wifi;
        var radio = Services.Radios.StatusOf(isWifi ? RadioKind.Wifi : RadioKind.Bluetooth);
        string word = radio is { IsOn: true, IsBusy: false } ? isWifi ? WifiText : BluetoothText : WordOf(radio.IsOn, radio.IsBusy);
        var network = Services.Network.State;
        return new(isWifi ? Icons.Wireless(network.Kind == NetworkKind.Wireless ? network.Bars : 4) : Icons.Bluetooth, NameOf(item), word, radio.IsOn, radio.IsBusy);
    }

    static string WordOf(bool isOn, bool isBusy) => (isOn, isBusy) switch
    {
        (true, true) => L("включается…", "turning on…"),
        (false, true) => L("выключается…", "turning off…"),
        (true, false) => L("включён", "on"),
        _ => L("выключен", "off"),
    };

    /// <summary>К чему подключён: именно это и хотят узнать, взглянув на кнопку.</summary>
    string WifiText => Services.Network.State is not { HasWifi: true } network ? L("не подключён", "not connected") : network.Wifi.Length > 0 ? network.Wifi : L("подключён", "connected");

    string BluetoothText => Services.Bluetooth.Items.Where(its => its.IsConnected).ToArray() switch
    {
        [] => L("включён", "on"),
        [var only] => only.Name,
        var some => DayText.Count(some.Length, "устройство", "устройства", "устройств", "device", "devices"),
    };

    void Turn(QuickItem item)
    {
        switch (item)
        {
            case QuickItem.Quiet: Services.Quiet.Set(Services.Quiet.IsOn != true); break;
            case QuickItem.Microphone: Island.Microphone.ToggleMute(); break;
            case QuickItem.Wifi or QuickItem.Bluetooth: Services.Radios.Toggle(item == QuickItem.Wifi ? RadioKind.Wifi : RadioKind.Bluetooth); break;
            case QuickItem.Airplane or QuickItem.NightLight or QuickItem.Hotspot:
                if (Services.Switches[item] is { IsBusy: false } state) Services.Switches.Set(item, !state.IsOn);
                break;
            default: _leave(() => Services.Actions.Open(item)); break; // дальше человек смотрит уже на окошко Windows
        }
    }

    /// <summary>Колесо в строке яркости меняет её, а в любом другом месте карточки — громкость, как и над самой панелью. Но если карточка на экран не поместилась, оно её листает.</summary>
    /// <returns>false, если громкость.</returns>
    public override bool Scroll(int steps, Vector2 point)
    {
        if (_isEditing || _brightness is null || StripAt(point) != _brightness) return Roll(steps) || _isEditing; // пока правят, ползунков не видно, и колесо крутят по ошибке
        _screen.SetLevel(Math.Clamp(MathF.Round(((_screen.Level ?? 0) - steps * BrightnessStep) * 20) / 20, 0, 1));
        return true;
    }
}

/// <summary>Всё, чего на карточке сейчас нет. Щелчок добавляет, ещё один убирает снова; строки при этом стоят на месте, пока каталог открыт.</summary>
sealed class QuickCatalogCard : QuickSheet
{
    readonly DockHost _host;
    readonly IBrightnessService _screen;
    readonly float _room;
    readonly Action _back;
    readonly Thumb _thumb;
    readonly List<QuickItem> _items = []; // то, чего не было, когда его открыли
    int _first, _rows;

    /// <param name="screen">Яркость экрана, на котором каталог открыли.</param>
    /// <param name="room">Выше этого карточке быть нельзя.</param>
    /// <param name="back">Возвращает саму карточку.</param>
    public QuickCatalogCard(Painter painter, DockHost host, IBrightnessService screen, float room, Action back) : base(painter)
    {
        (_host, _screen, _room, _back) = (host, screen, room, back);
        Add((_thumb = new(painter)).Visual);
    }

    /// <summary>Чего на карточке нет, хотя могло бы быть.</summary>
    public static IEnumerable<QuickItem> Missing(DockHost host, IBrightnessService screen) => Enum.GetValues<QuickItem>().Where(item => !host.Choice[item] && QuickCard.IsPossible(host, screen, item));

    static string AboutOf(QuickItem item) => item switch
    {
        QuickItem.Airplane => L("Wi-Fi и Bluetooth разом", "Wi-Fi and Bluetooth at once"),
        QuickItem.Quiet => L("уведомления молчат", "mutes notifications"),
        QuickItem.NightLight => L("экран теплее", "warmer screen"),
        QuickItem.Hotspot => L("раздать интернет", "share the internet"),
        QuickItem.Microphone => L("выключить для всех", "mute it for every app"),
        QuickItem.Cast => L("на телевизор без провода", "to a TV without a cable"),
        QuickItem.Project => L("повторить, расширить", "duplicate, extend"),
        QuickItem.Captions => L("к любому звуку", "for any sound"),
        QuickItem.Screenshot => L("выделить область", "select an area"),
        _ => "",
    };

    protected override double Compose(double now)
    {
        PutHead(L("Добавить", "Add"), _back);
        _items.AddRange(Missing(_host, _screen).Except(_items).ToArray());
        _items.Sort();
        _rows = Math.Min(_items.Count, Math.Max(2, (int)(RoomLeft(_room) / RowHeight)));
        ScrollTo(_first);
        float top = RoomTaken;
        foreach (var item in _items.Skip(_first).Take(_rows))
        {
            bool isShown = _host.Choice[item];
            PutRow($"{item}", () => _host.Choose(item, !_host.Choice[item])).Set(new(QuickCard.IconOf(item), QuickCard.NameOf(item), AboutOf(item), isShown, isShown ? RowMark.Check : RowMark.Add));
        }
        _thumb.Show(_items.Count > _rows ? top : null, RoomTaken - top, _first, _rows, _items.Count);
        return Never;
    }

    public override bool Scroll(int steps, Vector2 point)
    {
        if (_items.Count > _rows && !IsPressed) ScrollTo(_first + steps);
        return true;
    }

    void ScrollTo(int first) => _first = Math.Clamp(first, 0, Math.Max(0, _items.Count - _rows));
}
