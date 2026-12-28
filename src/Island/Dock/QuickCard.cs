using System.Numerics;
using Island.Core;
using Island.Core.Dock;
using Island.Rendering;
using Island.Services;
using Island.Views;

namespace Island.Dock;

/// <summary>Что открывает карточка звука и сети: её страницы встают на её же место, см. <see cref="DockBar"/>.</summary>
readonly record struct QuickPages(Action Wifi, Action Bluetooth, Action Sound, Action Setup);

/// <summary>
/// Wi-Fi, Bluetooth, яркость и громкость на одной карточке: то, ради чего раньше открывали быстрые настройки Windows. Что на ней есть, выбирает сам человек, см. <see cref="QuickSetupCard"/>.
/// Сверху то, что включают и выключают, ниже то, что крутят: ползунки нужны чаще, и до них от панели ближе.
/// </summary>
sealed class QuickCard : QuickSheet
{
    const float BrightnessStep = 0.05f, FootHeight = 34;
    static readonly QuickItem[] s_tiles = [QuickItem.Wifi, QuickItem.Bluetooth, QuickItem.Quiet, QuickItem.Microphone];

    readonly DockHost _host;
    readonly bool _isMain;
    readonly Action<Action> _leave;
    readonly QuickPages _pages;
    /// <summary>Курсор уже подходил к кнопке Wi-Fi.</summary>
    public bool IsNearNetworks { get; private set; }
    LevelStrip? _brightness;
    Word? _battery;

    /// <param name="isMain">Это панель основного экрана: яркость меняется у него, и на другой она сбивала бы с толку.</param>
    /// <param name="leave">Закрывает карточку и делает то, что просили: дальше человек смотрит уже на другое окно.</param>
    public QuickCard(Painter painter, DockHost host, bool isMain, Action<Action> leave, QuickPages pages) : base(painter) => (_host, _isMain, _leave, _pages) = (host, isMain, leave, pages);

    IslandServices Island => _host.Island;
    DockServices Services => _host.Services;

    // ---- Из чего она состоит ----

    /// <summary>Есть ли этому что сказать на этом компьютере.</summary>
    public static bool IsPossible(DockHost host, QuickItem item) => item switch
    {
        QuickItem.Wifi => host.Services.Radios.Has(RadioKind.Wifi),
        QuickItem.Bluetooth => host.Services.Radios.Has(RadioKind.Bluetooth),
        QuickItem.Quiet => host.Services.Quiet.IsOn is not null,
        QuickItem.Microphone => host.Island.Microphone.IsAvailable,
        QuickItem.Brightness => host.Island.Brightness.Level is not null,
        QuickItem.Battery => host.Island.Power.Status is not null,
        _ => true,
    };

    bool Has(QuickItem item) => _host.Choice[item] && IsPossible(_host, item) && (item != QuickItem.Brightness || _isMain);

    public bool ShowsVolume => Has(QuickItem.Volume);
    public bool ShowsBrightness => Has(QuickItem.Brightness);

    string BatteryText => Island.Power.Status is not { } power ? "" : power.IsPluggedIn ? L($"Заряжается, {power.Percent} %", $"Charging, {power.Percent}%") : L($"Заряд {power.Percent} %", $"Battery {power.Percent}%");

    public static string NameOf(QuickItem item) => item switch
    {
        QuickItem.Wifi => "Wi-Fi",
        QuickItem.Bluetooth => "Bluetooth",
        QuickItem.Quiet => L("Не беспокоить", "Do not disturb"),
        QuickItem.Microphone => L("Микрофон", "Microphone"),
        QuickItem.Brightness => L("Яркость", "Brightness"),
        QuickItem.Volume => L("Громкость", "Volume"),
        _ => L("Заряд", "Battery"),
    };

    protected override double Compose(double now)
    {
        double next = Never;
        foreach (var pair in s_tiles.Where(Has).Chunk(2))
        {
            var strip = Put($"tiles {string.Join(' ', pair)}", () => new TilesStrip(Painter, [.. pair.Select(item => ((Action)(() => Turn(item)), LeadOf(item)))]));
            for (int i = 0; i < pair.Length; i++)
            {
                strip[i].Set(Tell(pair[i]));
                IsNearNetworks |= pair[i] == QuickItem.Wifi && strip[i].WasHovered;
            }
        }

        _brightness = null;
        if (Has(QuickItem.Brightness))
        {
            _brightness = Put("brightness", () => new LevelStrip(Painter, Island.Brightness.SetLevel, press: null));
            next = Math.Min(next, _brightness.Set(Icons.Brightness, Island.Brightness.Level ?? 0, false, now));
        }
        if (Has(QuickItem.Volume))
        {
            var (volume, strip) = (Island.Volume, Put("volume", () => new LevelStrip(Painter, Island.Volume.SetLevel, Island.Volume.ToggleMute, _pages.Sound)));
            next = Math.Min(next, strip.Set(Icons.Volume(strip.IsHeld ? strip.Shown : volume.Level, volume.IsMuted), volume.Level, volume.IsMuted, now));
        }

        var foot = PutWords("foot", FootHeight, (L("Настроить", "Customize"), _pages.Setup));
        if (Has(QuickItem.Battery)) _battery ??= foot.AddLeft(() => _leave(() => Services.Actions.OpenWindowsSettings("powersleep")));
        _battery?.Set(Has(QuickItem.Battery) ? BatteryText : "", Glass.Quiet);
        return next;
    }

    Action? LeadOf(QuickItem item) => item switch { QuickItem.Wifi => _pages.Wifi, QuickItem.Bluetooth => _pages.Bluetooth, _ => null };

    // ---- Что на ней видно ----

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
        }
        bool isWifi = item == QuickItem.Wifi;
        var radio = Services.Radios.StatusOf(isWifi ? RadioKind.Wifi : RadioKind.Bluetooth);
        string state = radio switch
        {
            { IsBusy: true, IsOn: true } => L("включается…", "turning on…"),
            { IsBusy: true } => L("выключается…", "turning off…"),
            { IsOn: false } => L("выключен", "off"),
            _ => isWifi ? WifiText : BluetoothText,
        };
        var network = Services.Network.State;
        return new(isWifi ? Icons.Wireless(network.Kind == NetworkKind.Wireless ? network.Bars : 4) : Icons.Bluetooth, NameOf(item), state, radio.IsOn, radio.IsBusy);
    }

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
            default: Services.Radios.Toggle(item == QuickItem.Wifi ? RadioKind.Wifi : RadioKind.Bluetooth); break;
        }
    }

    /// <summary>Колесо в строке яркости меняет её, а в любом другом месте карточки — громкость, как и над самой панелью.</summary>
    /// <returns>false, если громкость.</returns>
    public override bool Scroll(int steps, Vector2 point)
    {
        if (_brightness is null || StripAt(point) != _brightness) return false;
        Island.Brightness.SetLevel(Math.Clamp(MathF.Round(((Island.Brightness.Level ?? 0) - steps * BrightnessStep) * 20) / 20, 0, 1));
        return true;
    }
}

/// <summary>Что на карточке оставить: белое с галочкой на ней есть, серого нет. Записывается это сразу.</summary>
/// <param name="isMain">Это панель основного экрана.</param>
/// <param name="back">Возвращает саму карточку.</param>
sealed class QuickSetupCard(Painter painter, DockHost host, bool isMain, Action back) : QuickSheet(painter)
{
    protected override double Compose(double now)
    {
        PutHead(L("Что показывать", "What to show"), back, host.ResetChoice).Set(host.Choice.IsChanged ? L("Как было", "Reset") : "");
        foreach (var item in Enum.GetValues<QuickItem>().Where(item => QuickCard.IsPossible(host, item)))
        {
            bool isShown = host.Choice[item];
            // Яркость показывают только на основном экране, и на панели другого это нужно сказать.
            string detail = isShown && item == QuickItem.Brightness && !isMain ? L("на основном экране", "on the main screen") : "";
            PutRow($"{item}", () => host.Choose(item, !host.Choice[item])).Set(new(IconOf(item), QuickCard.NameOf(item), detail, isShown, isShown ? RowMark.Check : RowMark.None));
        }
        return Never;
    }

    string IconOf(QuickItem item) => item switch
    {
        QuickItem.Wifi => Icons.Wireless(4),
        QuickItem.Bluetooth => Icons.Bluetooth,
        QuickItem.Quiet => Icons.Quiet,
        QuickItem.Microphone => Icons.Microphone,
        QuickItem.Brightness => Icons.Brightness,
        QuickItem.Volume => Icons.Volume(1, muted: false),
        _ => Icons.Battery(host.Island.Power.Status?.Percent ?? 100, isCharging: false),
    };
}
