using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Island.Interop;

// Direct2D и DirectWrite: только то, чем рисует Painter. Полные объявления из CsWin32 заняли бы около мегабайта кода
// ради десятка вызовов, поэтому методы вызываются по номеру в таблице интерфейса (номера сверены с метаданными Windows).

/// <summary>DWRITE_TEXT_ALIGNMENT.</summary>
enum TextAlignment { Left = 0, Right = 1, Center = 2 }

/// <summary>
/// ID2D1Device на программном устройстве (WARP). Рисовать приходится редко и мелко, а аппаратное устройство загрузило бы
/// в процесс видеодрайвер: на NVIDIA это плюс 9 МБ в диспетчере задач и 48 МБ выделенной памяти. Экран всё равно собирает видеокарта.
/// </summary>
sealed unsafe partial class DrawingDevice
{
    static readonly Guid IidDxgiDevice = new("6007896c-3244-4afd-bf18-a6d3beda5023");

    readonly nint _dxgi;

    [LibraryImport("d3d11.dll")]
    private static partial int D3D11CreateDevice(nint adapter, int driverType, nint software, uint flags, nint levels, uint levelCount, uint sdkVersion, out nint device, out int level, out nint context);

    [LibraryImport("d2d1.dll")]
    private static partial int D2D1CreateDevice(nint dxgiDevice, nint properties, out nint device);

    public DrawingDevice()
    {
        const int warp = 5;
        const uint singleThreaded = 0x1, noInternalThreads = 0x8, bgraSupport = 0x20, sdkVersion = 7;
        RawCom.Check(D3D11CreateDevice(0, warp, 0, singleThreaded | noInternalThreads | bgraSupport, 0, 0, sdkVersion, out nint d3d, out _, out nint context));
        RawCom.Release(ref context);
        _dxgi = RawCom.Query(d3d, IidDxgiDevice);
        RawCom.Release(ref d3d);
        RawCom.Check(D2D1CreateDevice(_dxgi, 0, out nint handle));
        Handle = handle;
    }

    public nint Handle { get; }

    /// <summary>Отдаёт память, которую устройство держит про запас между рисованиями. Следующее рисование возьмёт её снова.</summary>
    public void Trim()
    {
        ((delegate* unmanaged<nint, uint, void>)RawCom.Table(Handle)[8])(Handle, 0); // ID2D1Device.ClearResources
        ((delegate* unmanaged<nint, void>)RawCom.Table(_dxgi)[17])(_dxgi); // IDXGIDevice3.Trim
    }
}
/// <summary>ID2D1DeviceContext на время рисования одной поверхности.</summary>
readonly unsafe struct DrawingContext(nint context)
{
    public void Begin(Matrix3x2 transform)
    {
        ((delegate* unmanaged<nint, float, float, void>)RawCom.Table(context)[51])(context, 96, 96); // SetDpi: масштаб задаёт transform
        ((delegate* unmanaged<nint, Matrix3x2*, void>)RawCom.Table(context)[30])(context, &transform);
        Vector4 transparent = default;
        ((delegate* unmanaged<nint, Vector4*, void>)RawCom.Table(context)[47])(context, &transparent); // Clear
        // ClearType на прозрачной поверхности даёт цветную кайму, поэтому сглаживание серым.
        ((delegate* unmanaged<nint, int, void>)RawCom.Table(context)[34])(context, 2);
    }

    public void DrawText(TextLayout layout, Vector2 origin, Vector4 color)
    {
        nint brush = CreateBrush(color);
        const int clip = 2, enableColorFont = 4;
        ((delegate* unmanaged<nint, long, nint, nint, int, void>)RawCom.Table(context)[28])(context, Unsafe.BitCast<Vector2, long>(origin), layout.Handle, brush, clip | enableColorFont);
        RawCom.Release(ref brush);
    }

    public void FillRoundedRectangle(Vector2 position, Vector2 size, float radius, Vector4 color)
    {
        nint brush = CreateBrush(color);
        var shape = new RoundedRectangle(position, position + size, radius, radius);
        ((delegate* unmanaged<nint, RoundedRectangle*, nint, void>)RawCom.Table(context)[19])(context, &shape, brush);
        RawCom.Release(ref brush);
    }

    /// <summary>Вырезает круг: под ним снова прозрачно. Край сглажен.</summary>
    public void Erase(Vector2 center, float radius)
    {
        const int copy = 1, over = 0; // D2D1_PRIMITIVE_BLEND
        ((delegate* unmanaged<nint, int, void>)RawCom.Table(context)[78])(context, copy); // SetPrimitiveBlend
        FillRoundedRectangle(center - new Vector2(radius), new(2 * radius), radius, default);
        ((delegate* unmanaged<nint, int, void>)RawCom.Table(context)[78])(context, over);
    }

    /// <summary>Растягивает BGRA с умноженной альфой на прямоугольник.</summary>
    public void DrawPixels(ReadOnlySpan<byte> pixels, int width, int height, Vector2 position, Vector2 size)
    {
        if (pixels.Length < width * height * 4) throw new ArgumentException("Мало пикселей для такого размера.", nameof(pixels));
        var properties = new BitmapProperties { Format = 87 /* B8G8R8A8_UNORM */, AlphaMode = 1 /* PREMULTIPLIED */, DpiX = 96, DpiY = 96 };
        nint bitmap;
        fixed (byte* data = pixels)
            RawCom.Check(((delegate* unmanaged<nint, long, byte*, int, BitmapProperties*, nint*, int>)RawCom.Table(context)[4])(context, (uint)width | (long)height << 32, data, width * 4, &properties, &bitmap));
        var target = new Vector4(position, position.X + size.X, position.Y + size.Y);
        // Не HIGH_QUALITY_CUBIC: ради него Direct2D загружает в процесс компилятор шейдеров, а это полтора-два мегабайта навсегда. Разница видна разве что на обложке из частых тонких линий.
        const int linear = 1, multiSampleLinear = 3;
        ((delegate* unmanaged<nint, nint, Vector4*, float, int, Vector4*, nint, void>)RawCom.Table(context)[85])(context, bitmap, &target, 1, size == new Vector2(width, height) ? linear : multiSampleLinear, null, 0);
        RawCom.Release(ref bitmap);
    }

    nint CreateBrush(Vector4 color)
    {
        nint brush;
        RawCom.Check(((delegate* unmanaged<nint, Vector4*, nint, nint*, int>)RawCom.Table(context)[8])(context, &color, 0, &brush));
        return brush;
    }

    struct RoundedRectangle(Vector2 topLeft, Vector2 bottomRight, float radiusX, float radiusY)
    {
        public Vector2 TopLeft = topLeft, BottomRight = bottomRight;
        public float RadiusX = radiusX, RadiusY = radiusY;
    }

    struct BitmapProperties { public int Format, AlphaMode; public float DpiX, DpiY; }
}

/// <summary>IDWriteFactory: форматы текста и раскладка строк.</summary>
sealed unsafe partial class TextFactory
{
    static readonly Guid IidWriteFactory = new("b859ee5a-d838-4b5b-a2e8-1adc7d93db48");

    readonly nint _factory;

    [LibraryImport("dwrite.dll")]
    private static partial int DWriteCreateFactory(int type, in Guid iid, out nint factory);

    public TextFactory() => RawCom.Check(DWriteCreateFactory(0, IidWriteFactory, out _factory));

    /// <summary>Одна строка по центру высоты или, если <paramref name="isWrapped"/>, несколько от верхнего края. То, что не поместилось, заменяется многоточием.</summary>
    public nint CreateFormat(string font, int weight, float size, bool isWrapped)
    {
        nint format, ellipsis;
        fixed (char* name = font, locale = "ru-ru")
            RawCom.Check(((delegate* unmanaged<nint, char*, nint, int, int, int, float, char*, nint*, int>)RawCom.Table(_factory)[15])(_factory, name, 0, weight, 0, 5, size, locale, &format));
        RawCom.Check(((delegate* unmanaged<nint, int, int>)RawCom.Table(format)[4])(format, isWrapped ? 0 : 2)); // SetParagraphAlignment: NEAR или CENTER
        RawCom.Check(((delegate* unmanaged<nint, int, int>)RawCom.Table(format)[5])(format, isWrapped ? 0 : 1)); // SetWordWrapping: WRAP или NO_WRAP
        RawCom.Check(((delegate* unmanaged<nint, nint, nint*, int>)RawCom.Table(_factory)[20])(_factory, format, &ellipsis)); // CreateEllipsisTrimmingSign
        var trimming = stackalloc int[3] { 1 /* CHARACTER */, 0, 0 };
        RawCom.Check(((delegate* unmanaged<nint, int*, nint, int>)RawCom.Table(format)[9])(format, trimming, ellipsis)); // SetTrimming
        RawCom.Release(ref ellipsis);
        return format;
    }

    /// <summary>Свойства шрифта OpenType: «tnum» — цифры одной ширины, «case» — двоеточие по середине цифр. Свойство, которого в шрифте нет, ничего не меняет.</summary>
    public nint CreateTypography(params ReadOnlySpan<string> features)
    {
        nint typography;
        RawCom.Check(((delegate* unmanaged<nint, nint*, int>)RawCom.Table(_factory)[16])(_factory, &typography));
        foreach (string tag in features) // DWRITE_FONT_FEATURE: имя и значение 1 — «включено»
            RawCom.Check(((delegate* unmanaged<nint, long, int>)RawCom.Table(typography)[3])(typography, (uint)(tag[0] | tag[1] << 8 | tag[2] << 16 | tag[3] << 24) | 1L << 32));
        return typography;
    }

    public TextLayout CreateLayout(string text, nint format, Vector2 box, TextAlignment alignment)
    {
        nint layout;
        fixed (char* characters = text)
            RawCom.Check(((delegate* unmanaged<nint, char*, int, nint, float, float, nint*, int>)RawCom.Table(_factory)[18])(_factory, characters, text.Length, format, box.X, box.Y, &layout));
        RawCom.Check(((delegate* unmanaged<nint, TextAlignment, int>)RawCom.Table(layout)[3])(layout, alignment));
        return new(layout);
    }
}

/// <summary>IDWriteTextLayout. Живёт в пределах одного using.</summary>
readonly unsafe struct TextLayout(nint handle) : IDisposable
{
    public nint Handle => handle;

    public float Width => Measure().Size.X;
    public int Lines => Measure().Lines;
    /// <summary>Сколько места занял сам текст.</summary>
    public Vector2 Size => Measure().Size;

    (Vector2 Size, int Lines) Measure()
    {
        var metrics = stackalloc float[9]; // DWRITE_TEXT_METRICS: left, top, width, ширина с пробелами в конце, height, ..., а последним целым числом сколько строк
        RawCom.Check(((delegate* unmanaged<nint, float*, int>)RawCom.Table(handle)[60])(handle, metrics));
        return (new(metrics[2], metrics[4]), ((int*)metrics)[8]);
    }

    /// <summary>Меняет размер знаков, начиная с этого и до конца строки.</summary>
    public void Resize(int from, int length, float size) =>
        RawCom.Check(((delegate* unmanaged<nint, float, long, int>)RawCom.Table(handle)[35])(handle, size, (uint)from | (long)length << 32));

    public void SetTypography(nint typography, int length) =>
        RawCom.Check(((delegate* unmanaged<nint, nint, long, int>)RawCom.Table(handle)[40])(handle, typography, (long)length << 32));

    /// <summary>Сколько от начала строки до знака с этим номером.</summary>
    public float XOf(int position)
    {
        float x, y;
        var metrics = stackalloc int[9]; // DWRITE_HIT_TEST_METRICS
        RawCom.Check(((delegate* unmanaged<nint, int, int, float*, float*, int*, int>)RawCom.Table(handle)[65])(handle, position, 0, &x, &y, metrics)); // HitTestTextPosition
        return x;
    }

    /// <summary>Перед каким знаком окажется курсор, если щёлкнуть в этом месте строки.</summary>
    public int PositionAt(float x)
    {
        int isTrailing, isInside;
        var metrics = stackalloc int[9]; // первые два — номер знака и сколько char он занимает
        RawCom.Check(((delegate* unmanaged<nint, float, float, int*, int*, int*, int>)RawCom.Table(handle)[64])(handle, x, 0, &isTrailing, &isInside, metrics)); // HitTestPoint
        return metrics[0] + (isTrailing != 0 ? metrics[1] : 0);
    }

    public void Dispose() => Marshal.Release(handle);
}
