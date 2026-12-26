namespace Island.Core;

/// <summary>
/// Шкала громкости, ровная на слух. Громкость программы Windows хранит простым множителем: между 1 и 0,9 разницы почти не слышно, а у самого нуля каждый шаг — обрыв. Общую громкость она ведёт по кривой,
/// и остров ведёт по той же: иначе одно и то же движение колеса и клавиш значило бы разное. Кривая снята с настоящего устройства: 0,41 шкалы — минус 13,5 дБ, 0,28 — минус 18,8.
/// </summary>
public static class LoudnessScale
{
    const float Curve = 1.75f;

    /// <param name="level">Место на шкале, 0..1.</param>
    /// <returns>Во сколько раз тише становится звук, 0..1.</returns>
    public static float ToFactor(float level) => MathF.Pow(Math.Clamp(level, 0, 1), Curve);

    public static float FromFactor(float factor) => MathF.Pow(Math.Clamp(factor, 0, 1), 1 / Curve);

    /// <summary>Новый множитель после поворота колеса.</summary>
    /// <param name="by">Доля шкалы: плюс — громче.</param>
    public static float Step(float factor, float by) => ToFactor(MathF.Round((FromFactor(factor) + by) * 100) / 100);
}
