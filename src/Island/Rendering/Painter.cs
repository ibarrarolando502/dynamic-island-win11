using System.Numerics;
using Island.Interop;
using Windows.Foundation;
using Windows.Graphics.DirectX;
using Windows.UI.Composition;

namespace Island.Rendering;

/// <summary>
/// Остров набран одним шрифтом, Segoe UI Variable: он есть в каждой Windows 11 и ближе прочих к тому, которым набраны образцы в папке concept.
/// Мельче 13 пикселей на острове ничего нет.
/// </summary>
/// <param name="IsWrapped">Текст в несколько строк, от верхнего края; иначе одна строка посередине высоты.</param>
/// <param name="Unit">Размер единиц, которые стоят после числа: «13,3 ГБ», «42 %»; 0 — как у самого числа.</param>
/// <param name="IsFigures">Это число: посередине высоты стоят сами цифры, а не строка с местом под хвосты букв.</param>
/// <param name="IsTabular">Все цифры одной ширины: бегущий отсчёт не дрожит, а время в столбце стоит ровно.</param>
readonly record struct TextStyle(string Font, int Weight, float Size, bool IsWrapped = false, float Unit = 0, bool IsFigures = false, bool IsTabular = false)
{
    const string LargeFont = "Segoe UI Variable Display", TextFont = "Segoe UI Variable Text";

    public static readonly TextStyle Title = new(LargeFont, 600, 19);
    public static readonly TextStyle Subtitle = new(LargeFont, 400, 18);
    public static readonly TextStyle Strong = new(TextFont, 600, 14);
    public static readonly TextStyle Body = new(TextFont, 400, 14);
    public static readonly TextStyle Caption = new(TextFont, 400, 13);
    public static readonly TextStyle Small = Caption with { Weight = 600 };

    /// <summary>Число, которое меняется редко: часы, дни месяца.</summary>
    public static TextStyle Figures(float size, int weight = 600, float unit = 0) => new(size < 20 ? TextFont : LargeFont, weight, size, Unit: unit, IsFigures: true);
    /// <summary>Число, которое бежит или стоит в столбце с другими.</summary>
    public static TextStyle Counter(float size, int weight = 600, float unit = 0) => Figures(size, weight, unit) with { IsTabular = true };

    public static TextStyle Icon(float size) => new("Segoe Fluent Icons", 400, size);

    /// <summary>Высота цифр в долях размера.</summary>
    public const float DigitHeight = 0.7f;
    /// <summary>Под строкой есть место для хвостов букв, а у цифр их не бывает: на столько цифры оказываются ниже середины.</summary>
    public float Lift => IsFigures ? Size * 0.064f : 0;
}

/// <summary>Рисует текст и картинки в поверхности композиции. Всё движение поверх них — дело DWM.</summary>
sealed class Painter
{
    readonly DrawingDevice _drawing;
    readonly CompositionGraphicsDevice _device;
    readonly TextFactory _text;
    readonly Dictionary<TextStyle, nint> _formats;
    nint _tabular, _proportional; // свойства шрифта для чисел

    public Painter(Compositor compositor, float scale)
    {
        Compositor = compositor;
        Scale = scale;
        (_drawing, _text, _formats) = (new(), new(), []);
        _device = CompositionInterop.CreateGraphicsDevice(compositor, _drawing.Handle);
    }

    /// <summary>То же самое для экрана с другим масштабом: устройство и шрифты общие.</summary>
    Painter(Painter other, float scale)
    {
        (Compositor, Scale) = (other.Compositor, scale);
        (_drawing, _device, _text, _formats) = (other._drawing, other._device, other._text, other._formats);
    }

    public Painter For(float scale) => new(this, scale);

    public Compositor Compositor { get; }

    /// <summary>Масштаб экрана. Меняется вместе с пересозданием всех поверхностей.</summary>
    public float Scale { get; set; }

    /// <summary>Поверхность в физических пикселях под размер в логических.</summary>
    public CompositionDrawingSurface CreateSurface(Vector2 size) => CreateSurface(size, Scale);

    public CompositionDrawingSurface CreateSurface(Vector2 size, float scale) => _device.CreateDrawingSurface(
        new Size(MathF.Ceiling(size.X * scale), MathF.Ceiling(size.Y * scale)),
        DirectXPixelFormat.B8G8R8A8UIntNormalized, DirectXAlphaMode.Premultiplied);

    public void Paint(CompositionDrawingSurface surface, Action<DrawingContext> paint) => CompositionInterop.Draw(surface, Scale, paint);

    /// <summary>
    /// Ближайшая точка, с которой картинка ложится на экран пиксель в пиксель. DWM умеет притягивать картинки к пикселям и сам (SnapToPixels),
    /// но делает это и на ходу: каждая надпись прыгает по целому пикселю, и движение кажется рваным при любой частоте кадров.
    /// </summary>
    public Vector2 Align(Vector2 position) => Vector2.Round(position * Scale) / Scale;

    /// <summary>Возвращает системе память, оставшуюся от рисования.</summary>
    public void Trim() => _drawing.Trim();

    public TextLayout Layout(string text, TextStyle style, Vector2 box, TextAlignment alignment)
    {
        var layout = _text.CreateLayout(text, Format(style), box, alignment);
        if (!style.IsFigures) return layout;
        if (_tabular == 0) (_tabular, _proportional) = (_text.CreateTypography("tnum", "case"), _text.CreateTypography("case"));
        layout.SetTypography(style.IsTabular ? _tabular : _proportional, text.Length);
        if (style.Unit > 0 && UnitAt(text) is var at && at < text.Length) layout.Resize(at, text.Length - at, style.Unit);
        return layout;
    }

    /// <summary>Где в «13,3 ГБ» кончается число и начинаются единицы.</summary>
    static int UnitAt(string text)
    {
        int at = 0;
        while (at < text.Length && !char.IsLetter(text[at]) && text[at] is not (' ' or '%' or '°')) at++;
        return at;
    }

    /// <summary>Рисует одну надпись в прямоугольнике с этим углом.</summary>
    public void Write(DrawingContext context, string text, TextStyle style, Vector2 corner, Vector2 box, Windows.UI.Color color, TextAlignment alignment = TextAlignment.Center)
    {
        using var layout = Layout(text, style, box, alignment);
        context.DrawText(layout, corner - new Vector2(0, style.Lift), color.ToVector());
    }

    public float Measure(string text, TextStyle style)
    {
        using var layout = Layout(text, style, new(4096, 64), TextAlignment.Left);
        return MathF.Ceiling(layout.Width);
    }

    /// <summary>Укорачивает строку до этой ширины. DirectWrite умеет и сам, но тогда неизвестно, где она кончилась, а рядом стоит что-то ещё.</summary>
    public string Shorten(string text, TextStyle style, float width)
    {
        if (Measure(text, style) <= width) return text;
        int fits = 0;
        for (int from = 1, to = text.Length - 1; from <= to;)
        {
            int middle = (from + to) / 2;
            if (Measure(text[..middle].TrimEnd() + "…", style) <= width) (fits, from) = (middle, middle + 1);
            else to = middle - 1;
        }
        return text[..fits].TrimEnd() + "…";
    }

    /// <summary>
    /// Место под текст с бегущими цифрами. В шрифте они разной ширины, и чтобы капсула не вздрагивала на каждой смене, считается самая широкая.
    /// </summary>
    public float MeasureDigits(string text, TextStyle style) => Measure(string.Concat(text.Select(c => char.IsAsciiDigit(c) ? '4' : c)), style);

    nint Format(TextStyle style)
    {
        style = style with { Unit = 0, IsFigures = false, IsTabular = false }; // это свойства отдельной строки
        if (!_formats.TryGetValue(style, out nint format))
            _formats[style] = format = _text.CreateFormat(style.Font, style.Weight, style.Size, style.IsWrapped);
        return format;
    }

    public SpriteVisual CreateSprite(CompositionBrush? brush, Vector2 position, Vector2 size)
    {
        var sprite = Compositor.CreateSpriteVisual();
        sprite.Brush = brush;
        sprite.Offset = new(Align(position), 0);
        sprite.Size = size;
        return sprite;
    }

    public SpriteVisual CreateSprite(CompositionDrawingSurface surface, Vector2 position)
    {
        var sprite = CreateSprite(null, position, default);
        SetSurface(sprite, surface);
        return sprite;
    }

    /// <summary>Меняет величину поверхности. То, что на ней было, пропадает: её нужно нарисовать заново.</summary>
    /// <param name="pixels">Новая величина в пикселях экрана.</param>
    public void Resize(SpriteVisual sprite, CompositionDrawingSurface surface, Vector2 pixels)
    {
        surface.Resize(new((int)pixels.X, (int)pixels.Y));
        sprite.Size = pixels / Scale;
    }

    /// <summary>Картинка пиксель в пиксель. В поверхности их целое число, и при масштабе 125 % её размер чуть больше того, что просили.</summary>
    public void SetSurface(SpriteVisual sprite, CompositionDrawingSurface surface)
    {
        sprite.Brush = CreateBrush(surface);
        sprite.Size = new Vector2((float)surface.Size.Width, (float)surface.Size.Height) / Scale;
    }

    public CompositionSurfaceBrush CreateBrush(ICompositionSurface surface)
    {
        var brush = Compositor.CreateSurfaceBrush(surface);
        brush.Stretch = CompositionStretch.Fill;
        return brush;
    }

    /// <summary>Обрезка со скруглением. Для DWM она дешевле, чем маска.</summary>
    public CompositionClip CreateRoundClip(Vector2 size, float radius) =>
        Compositor.CreateRectangleClip(0, 0, size.X, size.Y, new(radius), new(radius), new(radius), new(radius));
}
