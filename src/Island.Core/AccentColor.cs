namespace Island.Core;

/// <summary>
/// Цвет полосок визуализатора под обложку. Считается в OKLCh: там яркость и насыщенность соответствуют тому,
/// как их видит глаз, поэтому синий и жёлтый одной «яркости» читаются на чёрном одинаково хорошо.
/// </summary>
public static class AccentColor
{
    const int Bins = 24;
    /// <summary>Ниже этой насыщенности цвет выглядит серым; шум JPEG в серых местах тоже остаётся ниже.</summary>
    const float MinChroma = 0.04f;
    /// <summary>Яркость, при которой любой оттенок имеет на фоне #0B0B0D контраст больше 7:1.</summary>
    const float MinLightness = 0.74f, MaxLightness = 0.92f;
    const float MaxChroma = 0.19f;

    static readonly Rgb Neutral = new(214, 214, 214);

    /// <param name="bgra">Пиксели BGRA с умноженной альфой.</param>
    public static Rgb From(ReadOnlySpan<byte> bgra)
    {
        Span<(float Weight, float L, float A, float B)> hues = stackalloc (float, float, float, float)[Bins];
        hues.Clear();
        int visible = 0, colourful = 0;

        for (int i = 0; i + 3 < bgra.Length; i += 4)
        {
            int alpha = bgra[i + 3];
            if (alpha < 128) continue;
            visible++;

            float scale = 1f / alpha;
            var (l, a, b) = ToOklab(bgra[i + 2] * scale, bgra[i + 1] * scale, bgra[i] * scale);
            float chroma = MathF.Sqrt(a * a + b * b);
            if (chroma < MinChroma) continue;
            colourful++;

            // Квадрат: небольшое яркое пятно характернее большого блёклого фона.
            float weight = chroma * chroma;
            ref var hue = ref hues[(int)((MathF.Atan2(b, a) / MathF.Tau + 1) * Bins) % Bins];
            hue = (hue.Weight + weight, hue.L + l * weight, hue.A + a * weight, hue.B + b * weight);
        }

        if (colourful * 100 <= visible) return Neutral;

        // Оттенок часто попадает на границу секторов, поэтому сравниваются тройки соседних.
        (float Weight, float L, float A, float B) best = default;
        for (int i = 0; i < Bins; i++)
        {
            var (left, middle, right) = (hues[(i + Bins - 1) % Bins], hues[i], hues[(i + 1) % Bins]);
            float weight = left.Weight + middle.Weight + right.Weight;
            if (weight > best.Weight)
                best = (weight, left.L + middle.L + right.L, left.A + middle.A + right.A, left.B + middle.B + right.B);
        }

        var (lightness, meanA, meanB) = (best.L / best.Weight, best.A / best.Weight, best.B / best.Weight);
        float mean = MathF.Sqrt(meanA * meanA + meanB * meanB);
        float target = Math.Clamp(lightness, MinLightness, MaxLightness);
        // Осветлённый тёмный цвет без добавки насыщенности превращается в пастель.
        float wanted = Math.Min(mean * Math.Max(1, target / lightness), MaxChroma);
        return ToRgb(target, meanA / mean, meanB / mean, wanted);
    }

    static (float L, float A, float B) ToOklab(float red, float green, float blue)
    {
        var (r, g, b) = (ToLinear(red), ToLinear(green), ToLinear(blue));
        float l = MathF.Cbrt(0.4122214708f * r + 0.5363325363f * g + 0.0514459929f * b);
        float m = MathF.Cbrt(0.2119034982f * r + 0.6806995451f * g + 0.1073969566f * b);
        float s = MathF.Cbrt(0.0883024619f * r + 0.2817188376f * g + 0.6299787005f * b);
        return (0.2104542553f * l + 0.7936177850f * m - 0.0040720468f * s,
                1.9779984951f * l - 2.4285922050f * m + 0.4505937099f * s,
                0.0259040371f * l + 0.7827717662f * m - 0.8086757660f * s);
    }

    /// <summary>Не каждый цвет OKLCh есть на экране: насыщенность снижается, пока он не поместится в sRGB. Яркость не страдает.</summary>
    static Rgb ToRgb(float lightness, float cos, float sin, float chroma)
    {
        while (true)
        {
            var (a, b) = (cos * chroma, sin * chroma);
            float l = Cube(lightness + 0.3963377774f * a + 0.2158037573f * b);
            float m = Cube(lightness - 0.1055613458f * a - 0.0638541728f * b);
            float s = Cube(lightness - 0.0894841775f * a - 1.2914855480f * b);
            float red = 4.0767416621f * l - 3.3077115913f * m + 0.2309699292f * s;
            float green = -1.2684380046f * l + 2.6097574011f * m - 0.3413193965f * s;
            float blue = -0.0041960863f * l - 0.7034186147f * m + 1.7076147010f * s;

            bool fits = Math.Min(red, Math.Min(green, blue)) >= -0.001f && Math.Max(red, Math.Max(green, blue)) <= 1.001f;
            if (fits || chroma < 0.005f) return new(ToByte(red), ToByte(green), ToByte(blue));
            chroma -= 0.004f;
        }
    }

    static float Cube(float value) => value * value * value;

    static float ToLinear(float value) => value <= 0.04045f ? value / 12.92f : MathF.Pow((value + 0.055f) / 1.055f, 2.4f);

    static byte ToByte(float linear)
    {
        float value = linear <= 0.0031308f ? linear * 12.92f : 1.055f * MathF.Pow(linear, 1 / 2.4f) - 0.055f;
        return (byte)(Math.Clamp(value, 0, 1) * 255 + 0.5f);
    }
}
