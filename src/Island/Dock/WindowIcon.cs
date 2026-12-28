using Island.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Island.Dock;

/// <summary>Значок, который окно показывает в своём заголовке и на панели задач.</summary>
static unsafe class WindowIcon
{
    /// <param name="size">Крупнее значок не нужен. Мельче бывает, и растягивать его здесь незачем: сторону говорит сама картинка.</param>
    /// <param name="patience">Сколько миллисекунд ждать ответа окна.</param>
    /// <returns>null, если значка у окна нет.</returns>
    public static Picture? Take(HWND window, int size, uint patience)
    {
        // Мелкий — последним: на вопрос о нём Windows отвечает и сама, если окно его не назначало, и крупный значок класса остался бы незамеченным.
        nint icon = Ask(window, PInvoke.ICON_BIG, patience);
        if (icon == 0) icon = (nint)PInvoke.GetClassLongPtr(window, GET_CLASS_LONG_INDEX.GCLP_HICON);
        if (icon == 0) icon = Ask(window, PInvoke.ICON_SMALL2, patience);
        return icon == 0 ? null : Read(new((void*)icon), size);
    }

    static nint Ask(HWND window, uint kind, uint patience)
    {
        nuint icon = 0;
        PInvoke.SendMessageTimeout(window, PInvoke.WM_GETICON, kind, 0, SEND_MESSAGE_TIMEOUT_FLAGS.SMTO_ABORTIFHUNG, patience, &icon);
        return (nint)icon;
    }

    static Picture? Read(HICON icon, int size)
    {
        ICONINFO info;
        if (!PInvoke.GetIconInfo(icon, &info)) return null; // окно закрылось вместе со своим значком
        var (mask, width, height) = Read(info.hbmMask);
        byte[] pixels;
        if (info.hbmColor.IsNull)
        {
            // Чёрно-белый: в одной картинке друг под другом лежат маска и рисунок.
            height /= 2;
            pixels = mask[(width * height * 4)..];
        }
        else (pixels, width, height) = Read(info.hbmColor);
        PInvoke.DeleteObject(info.hbmMask);
        PInvoke.DeleteObject(info.hbmColor);
        if (width == 0 || height == 0 || mask.Length < pixels.Length) return null;

        // У старых значков прозрачности в самой картинке нет, её заменяет маска: белое в ней — пустота.
        bool hasAlpha = false;
        for (int i = 3; i < pixels.Length && !hasAlpha; i += 4) hasAlpha = pixels[i] != 0;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int alpha = hasAlpha && !info.hbmColor.IsNull ? pixels[i + 3] : mask[i] == 0 ? 255 : 0;
            for (int channel = 0; channel < 3; channel++) pixels[i + channel] = (byte)(pixels[i + channel] * alpha / 255);
            pixels[i + 3] = (byte)alpha;
        }
        int side = Math.Max(width, height);
        if (width != height)
        {
            var square = new byte[side * side * 4];
            for (int y = 0; y < height; y++) pixels.AsSpan(4 * y * width, 4 * width).CopyTo(square.AsSpan(4 * ((y + (side - height) / 2) * side + (side - width) / 2)));
            pixels = square;
        }
        return side > size ? new(Shrink(pixels, side, size), size) : new(pixels, side);
    }

    /// <summary>Каждая точка — среднее того, что она накрывает.</summary>
    static byte[] Shrink(byte[] pixels, int from, int to)
    {
        var result = new byte[to * to * 4];
        float scale = (float)from / to;
        Span<float> sum = stackalloc float[4];
        for (int y = 0; y < to; y++)
            for (int x = 0; x < to; x++)
            {
                sum.Clear();
                float left = x * scale, right = left + scale, top = y * scale, bottom = top + scale;
                for (int row = (int)top; row < Math.Min(from, bottom); row++)
                    for (int column = (int)left; column < Math.Min(from, right); column++)
                    {
                        float cover = (Math.Min(right, column + 1) - Math.Max(left, column)) * (Math.Min(bottom, row + 1) - Math.Max(top, row));
                        for (int channel = 0; channel < 4; channel++) sum[channel] += cover * pixels[4 * (row * from + column) + channel];
                    }
                for (int channel = 0; channel < 4; channel++) result[4 * (y * to + x) + channel] = (byte)(sum[channel] / (scale * scale) + 0.5f);
            }
        return result;
    }

    static (byte[] Pixels, int Width, int Height) Read(HBITMAP bitmap)
    {
        BITMAP shape;
        if (bitmap.IsNull || PInvoke.GetObject(bitmap, sizeof(BITMAP), &shape) == 0) return ([], 0, 0);
        var pixels = new byte[shape.bmWidth * shape.bmHeight * 4];
        var info = new BITMAPINFO();
        info.bmiHeader.biSize = (uint)sizeof(BITMAPINFOHEADER);
        (info.bmiHeader.biWidth, info.bmiHeader.biHeight) = (shape.bmWidth, -shape.bmHeight); // минус: строки сверху вниз
        (info.bmiHeader.biPlanes, info.bmiHeader.biBitCount) = (1, 32);
        fixed (byte* bits = pixels) PInvoke.GetDIBits(PInvoke.GetDC(default), bitmap, 0, (uint)shape.bmHeight, bits, &info, DIB_USAGE.DIB_RGB_COLORS);
        return (pixels, shape.bmWidth, shape.bmHeight);
    }
}
