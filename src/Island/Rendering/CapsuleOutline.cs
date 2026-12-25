using System.Numerics;
using Island.Interop;
using Windows.UI.Composition;

namespace Island.Rendering;

/// <summary>
/// Левый край капсулы (правый — его зеркало, между ними прямоугольник). Углы «непрерывные», как в macOS: кривизна нарастает
/// постепенно, без видимого стыка прямой и дуги. В свёрнутой капсуле для них нет места, там углы круглые.
/// Форма края зависит только от высоты и между узлами <see cref="AddKeyFrames"/> меняется строго линейно,
/// поэтому DWM сам получает верный контур для любой высоты.
/// </summary>
static class CapsuleOutline
{
    /// <summary>Ширина края: сюда помещается самый большой угол целиком.</summary>
    public const float CapWidth = 64;

    /// <summary>Насколько непрерывный угол длиннее круглого того же радиуса.</summary>
    const float Extension = 0.528665f;

    // Угол тремя кривыми Безье: расстояния от вершины угла в долях радиуса, от горизонтальной стороны к вертикальной.
    static readonly Vector2[] s_continuous =
    [
        new(1.528665f, 0), new(1.08849296f, 0), new(0.86840694f, 0), new(0.63149379f, 0.07491139f), new(0.37282383f, 0.16905956f),
        new(0.16905956f, 0.37282383f), new(0.07491139f, 0.63149379f), new(0, 0.86840694f), new(0, 1.08849296f), new(0, 1.528665f),
    ];
    static readonly Vector2[] s_circular = CreateArc();

    /// <summary>Добавляет узлы формы; ход анимации от 0 до 1 соответствует высоте от minHeight до maxHeight.</summary>
    public static void AddKeyFrames(PathKeyFrameAnimation animation, float radius, float minHeight, float maxHeight)
    {
        var linear = animation.Compositor.CreateLinearEasingFunction();
        foreach (float height in (ReadOnlySpan<float>)[minHeight, 2 * radius, 2 * radius * (1 + Extension), maxHeight])
            animation.InsertKeyFrame((height - minHeight) / (maxHeight - minHeight), CreatePath(height, radius), linear);
    }

    public static CompositionPath CreatePath(float height, float maxRadius)
    {
        float radius = MathF.Min(height / 2, maxRadius);
        float smoothness = Math.Clamp((height / 2 - radius) / (Extension * radius), 0, 1);

        Span<Vector2> points = stackalloc Vector2[22];
        points[0] = new(CapWidth, height);
        for (int i = 0; i < 10; i++)
        {
            var corner = Vector2.Lerp(s_circular[i], s_continuous[i], smoothness) * radius;
            points[1 + i] = new(corner.X, height - corner.Y);
            points[20 - i] = corner;
        }
        points[21] = new(CapWidth, 0);
        return GeometrySource.CreatePath(points);
    }

    /// <summary>Обычная дуга, разрезанная на столько же кривых, чтобы её можно было плавно превратить в непрерывный угол.</summary>
    static Vector2[] CreateArc()
    {
        var points = new Vector2[10];
        const float cut = 0.379f;
        ReadOnlySpan<float> angles = [0, cut, MathF.PI / 2 - cut, MathF.PI / 2];
        static Vector2 On(float angle) => new(1 - MathF.Sin(angle), 1 - MathF.Cos(angle));
        static Vector2 Direction(float angle) => new(-MathF.Cos(angle), MathF.Sin(angle));
        for (int i = 0; i < 3; i++)
        {
            float handle = 4f / 3 * MathF.Tan((angles[i + 1] - angles[i]) / 4);
            points[3 * i] = On(angles[i]);
            points[3 * i + 1] = On(angles[i]) + Direction(angles[i]) * handle;
            points[3 * i + 2] = On(angles[i + 1]) - Direction(angles[i + 1]) * handle;
        }
        points[9] = On(angles[3]);
        return points;
    }
}
