using System.Numerics;
using Island.Core;
using Windows.UI;

namespace Island.Rendering;

static class Palette
{
    // Цвета сняты с образцов в папке concept.
    /// <summary>Настоящий чёрный: остров — это кусочек края экрана, а не серая карточка поверх него.</summary>
    public static readonly Color Body = Rgb(0x000000);

    // Кромка у всего, что лежит поверх чужих окон, одна: у острова, у карточек, у панели задач. Рамкой она выглядеть не должна, а нужна, только чтобы чёрное не терялось на чёрном.
    public static readonly Color Edge = Rgb(0x161616);
    /// <summary>Она же на стекле, за которым виден рабочий стол.</summary>
    public static readonly Color GlassEdge = White(0.07);
    /// <summary>Черта между частями одной и той же вещи.</summary>
    public static readonly Color Line = White(0.09);

    // Чернил четыре: главное, слова, которые нажимают, подробности и то, чего сейчас нельзя. Под курсором белеет само слово: подложек у элементов нет.
    public static readonly Color Ink = Rgb(0xFFFFFF), Soft = Rgb(0xB0B0B5), Quiet = Rgb(0x828284), Faint = Rgb(0x4C4C4E);
    /// <summary>Квадрат под значком, у которого нет картинки.</summary>
    public static readonly Color Plate = White(0.09);
    /// <summary>Пустая часть шкалы, она же поярче и заполненная часть.</summary>
    public static readonly Color Fill = White(0.13), FillLit = White(0.2), Level = Rgb(0x77777B);

    /// <summary>Насколько видно соседей того, что под курсором: они притихают.</summary>
    public const float Aside = 0.45f;

    /// <summary>Лист в стопке файлов, у которого нет картинки: сквозь него не должен просвечивать нижний.</summary>
    public static readonly Color Paper = Rgb(0x3E3E41);

    // Цвет всегда что-то значит: красный — даты и события, янтарный — отсчёт, зелёный — готово и зарядка.
    public static readonly Color Red = Rgb(0xFF3352), Amber = Rgb(0xFF9F0A), Green = Rgb(0x30D158);

    static Color Rgb(int code) => Color.FromArgb(255, (byte)(code >> 16), (byte)(code >> 8), (byte)code);

    public static Color White(double opacity = 1) => Color.FromArgb((byte)Math.Round(255 * opacity), 255, 255, 255);

    /// <summary>Тот же цвет, но слабее: подложка события, его часы.</summary>
    public static Color Dim(this Color color, double part) => Color.FromArgb(255, (byte)(color.R * part), (byte)(color.G * part), (byte)(color.B * part));

    /// <summary>Тот же цвет, но светлее: цветная надпись, на которую навели.</summary>
    public static Color Lit(this Color color) => Color.FromArgb(255, Lift(color.R), Lift(color.G), Lift(color.B));
    static byte Lift(byte channel) => (byte)(channel + (255 - channel) * 0.45);

    /// <summary>Таймер янтарный, как на вокзальном табло, а на паузе серый.</summary>
    public static Color ForTimer(Countdown timer) => timer.IsPaused ? Quiet : Amber;

    /// <summary>Чёрный или белый значок для этого фона.</summary>
    public static Color On(Color background) =>
        0.299 * background.R + 0.587 * background.G + 0.114 * background.B > 130 ? Color.FromArgb(255, 0, 0, 0) : White();

    public static Vector4 ToVector(this Color color) => new Vector4(color.R, color.G, color.B, color.A) / 255;
}

/// <summary>Значки шрифта Segoe Fluent Icons.</summary>
static class Icons
{
    public const string Play = "\uF5B0", Pause = "\uF8AE", Music = "\uEC4F", Repeat = "\uE8EE", RepeatOne = "\uE8ED";
    public const string Laptop = "\uE7F8", Speakers = "\uE7F5", Headphones = "\uE7F6", Monitor = "\uE7F4";
    public const string Microphone = "\uE720", MicrophoneOff = "\uF781";
    public const string Timer = "\uE916", Bell = "\uEA8F", Close = "\uE711", Left = "\uE76B", Right = "\uE76C", Up = "\uE70E", Down = "\uE70D", Chat = "\uE8BD", Search = "\uE721";
    public const string Calendar = "\uE787", Link = "\uE71B", Shelf = "\uE7B8", Check = "\uE73E", Failed = "\uE783", Charging = "\uE945";
    public const string File = "\uE8A5", Folder = "\uE8B7", Files = "\uF571";
    public const string Brightness = "\uE706";
    public const string TaskView = "\uE7C4", Widgets = "\uF246";
    public const string Airplane = "\uE709", NightLight = "\uE793", Hotspot = "\uE88A", Cast = "\uEC15", Project = "\uEBC6", Captions = "\uE7F0", Cut = "\uE8C6", Add = "\uE710";
    public const string App = "\uECAA", More = "\uE712", Cable = "\uE839", NoNetwork = "\uF384";
    public const string VolumeOff = "\uE74F", Bluetooth = "\uE702", Quiet = "\uE708", Back = "\uE72B", Computer = "\uE770";
    public const string Settings = "\uE713", Picture = "\uEB9F", Video = "\uE714", Web = "\uE774", Open = "\uE8A7", Admin = "\uE7EF", OpenFolder = "\uE838", Copy = "\uE8C8", Pin = "\uE718", Unpin = "\uE77A", Person = "\uE77B", Power = "\uE7E8", Restart = "\uE777", Frost = "\uEA38", SignOut = "\uF3B1", Bin = "\uE74D", Taskbar = "\uE90E", Enter = "\uE751", MoveTo = "\uE8DE", NewFolder = "\uE8F4", Rename = "\uE8AC";
    public const string Lock = "\uE72E", Eye = "\uE7B3", EyeOff = "\uED1A", Spatial = "\uF61F";
    public const string Mouse = "\uE962", Keyboard = "\uE92E", Phone = "\uE8EA", Gamepad = "\uE7FC", Watch = "\uE916";

    public static string For(SoundDeviceKind device) => device switch { SoundDeviceKind.Headphones => Headphones, SoundDeviceKind.Monitor => Monitor, SoundDeviceKind.Laptop => Laptop, _ => Speakers };

    static readonly string[] WirelessSteps = ["\uE872", "\uE873", "\uE874", "\uE701"];

    /// <param name="bars">Уровень сигнала, 0..4.</param>
    public static string Wireless(int bars) => WirelessSteps[Math.Clamp(bars - 1, 0, 3)];

    static readonly string[] MobileSteps = ["\uE86D", "\uE86E", "\uE86F", "\uE870"];

    /// <param name="bars">Уровень сигнала, 0..4.</param>
    public static string Mobile(int bars) => MobileSteps[Math.Clamp(bars - 1, 0, 3)];

    /// <summary>Лежачая батарейка, которую заряд заполняет десятыми долями.</summary>
    public static string Battery(int percent, bool isCharging)
    {
        int step = Math.Clamp((percent + 5) / 10, 0, 10);
        return isCharging ? step switch { 10 => "\uEA93", 9 => "\uE83E", _ => $"{(char)(0xE85A + step)}" } : step == 10 ? "\uE83F" : $"{(char)(0xE850 + step)}";
    }

    static readonly string[] VolumeSteps = ["\uE992", "\uE993", "\uE994", "\uE995"];

    public static string Volume(float level, bool muted) =>
        muted ? VolumeOff : VolumeSteps[level <= 0 ? 0 : level < 0.34f ? 1 : level < 0.67f ? 2 : 3];
}
