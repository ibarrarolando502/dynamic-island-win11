using System.Numerics;
using System.Runtime.InteropServices;
using Windows.UI.Composition;

namespace Island.Rendering;

/// <summary>
/// Мягкая тень: две заранее размытые картинки, одна точна для свёрнутой капсулы, другая для раскрытой, между ними плавный переход по высоте.
/// Картинки растягиваются за середину, поэтому размытие считается один раз. Живая тень композиции выглядит так же, но дороже для DWM.
/// </summary>
static class Shadow
{
    public const int Reach = 36; // насколько тень выступает за капсулу
    const float Sigma = 12;     // размытие «24 px» в терминах CSS
    const float Opacity = 0.45f;
    const int Drop = 6;         // сдвиг вниз
    /// <summary>Во столько раз картинки меньше самой тени. Размытому подробности не нужны, а памяти в покое они занимали больше всего остального вместе.</summary>
    const int Shrink = 2;

    public static ContainerVisual Create(Painter painter, Capsule capsule)
    {
        var container = painter.Compositor.CreateContainerVisual();
        const int pill = Capsule.CompactHeight / 2, open = (int)Capsule.MaxRadius;
        string progress = $"Clamp((s.Size.Y - {Capsule.CompactHeight}) / {2 * (open - pill) + 36}, 0, 1)";
        container.Children.InsertAtTop(CreateLayer(painter, capsule, 2 * (pill + Reach) + 1, 2 * pill, pill, $"1 - {progress}"));
        container.Children.InsertAtTop(CreateLayer(painter, capsule, 2 * (open + 14) + 1, 2 * (open + 14) + 1, open, progress));
        return container;
    }

    /// <summary>Тень под фигурой, которая бывает и такого размера, и больше: картинка растягивается за середину.</summary>
    /// <param name="opacity">Выражение: насколько тень видна.</param>
    public static SpriteVisual CreateLayer(Painter painter, IShape shape, int width, int height, int radius, string opacity)
    {
        const int reach = Reach / Shrink;
        (width, height, radius) = (width / Shrink | 1, height % 2 == 0 ? height / Shrink : height / Shrink | 1, radius / Shrink); // посередине должен остаться пиксель, который растянется
        int fullWidth = width + 2 * reach, fullHeight = height + 2 * reach;
        var size = new Vector2(fullWidth, fullHeight);
        var surface = painter.CreateSurface(size, scale: 1);
        var pixels = Blur(width, height, radius, reach, Sigma / Shrink);
        Interop.CompositionInterop.Draw(surface, 1, context => context.DrawPixels(MemoryMarshal.AsBytes(pixels.AsSpan()), fullWidth, fullHeight, default, size));

        var nineGrid = painter.Compositor.CreateNineGridBrush();
        nineGrid.Source = painter.CreateBrush(surface);
        nineGrid.LeftInset = nineGrid.RightInset = (fullWidth - 1) / 2;
        nineGrid.TopInset = fullHeight / 2;
        nineGrid.BottomInset = (fullHeight - 1) / 2;
        nineGrid.SetInsetScales(Shrink);

        var layer = painter.CreateSprite(nineGrid, default, default);
        shape.Bind(layer, "Offset", $"Vector3(-{Reach}, {Drop - Reach}, 0)");
        shape.Bind(layer, "Size", $"s.Size + Vector2({2 * Reach}, {2 * Reach})");
        shape.Bind(layer, "Opacity", opacity);
        return layer;
    }

    /// <summary>Чёрный скруглённый прямоугольник, размытый по Гауссу; BGRA с умноженной альфой.</summary>
    static uint[] Blur(int width, int height, int radius, int reach, float sigma)
    {
        int fullWidth = width + 2 * reach, fullHeight = height + 2 * reach;
        var kernel = new float[2 * reach + 1];
        float sum = 0;
        for (int i = -reach; i <= reach; i++) sum += kernel[i + reach] = MathF.Exp(-i * i / (2 * sigma * sigma));

        var source = new float[fullWidth * fullHeight];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                source[(y + reach) * fullWidth + x + reach] = Coverage(x + 0.5f, y + 0.5f, width, height, radius);

        var horizontal = new float[source.Length];
        for (int y = 0; y < fullHeight; y++)
            for (int x = 0; x < fullWidth; x++)
            {
                float value = 0;
                for (int i = Math.Max(-reach, -x); i <= Math.Min(reach, fullWidth - 1 - x); i++) value += kernel[i + reach] * source[y * fullWidth + x + i];
                horizontal[y * fullWidth + x] = value / sum;
            }

        var pixels = new uint[source.Length];
        for (int y = 0; y < fullHeight; y++)
            for (int x = 0; x < fullWidth; x++)
            {
                float value = 0;
                for (int i = Math.Max(-reach, -y); i <= Math.Min(reach, fullHeight - 1 - y); i++) value += kernel[i + reach] * horizontal[(y + i) * fullWidth + x];
                pixels[y * fullWidth + x] = (uint)(value / sum * Opacity * 255 + 0.5f) << 24;
            }
        return pixels;
    }

    /// <summary>Доля пикселя, закрытая скруглённым прямоугольником.</summary>
    static float Coverage(float x, float y, float width, float height, float radius)
    {
        float dx = MathF.Max(MathF.Abs(x - width / 2) - width / 2 + radius, 0), dy = MathF.Max(MathF.Abs(y - height / 2) - height / 2 + radius, 0);
        return Math.Clamp(radius - MathF.Sqrt(dx * dx + dy * dy) + 0.5f, 0, 1);
    }
}
