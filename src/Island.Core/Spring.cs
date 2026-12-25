using System.Numerics;

namespace Island.Core;

/// <param name="Response">Длительность движения в секундах, как в SwiftUI.</param>
/// <param name="Damping">1 — без отскока, меньше — с отскоком. Допустимо от 0 до 1, не включая 1.</param>
public readonly record struct SpringSettings(double Response, double Damping)
{
    public static readonly SpringSettings Expand = new(0.42, 0.74);
    public static readonly SpringSettings Collapse = new(0.36, 0.86);
    /// <summary>Остров подаётся навстречу курсору. Медленно, чтобы раскрытие подхватило это движение, а не начиналось после остановки.</summary>
    public static readonly SpringSettings Hover = new(0.7, 0.9);

    public double Frequency => 2 * Math.PI / Response;
}

/// <summary>
/// Формула той же пружины, которую считает DWM. Кадры рисует он, а приложению формула нужна, чтобы передать скорость,
/// когда цель меняется на лету: сам DWM её обнуляет, и каждое новое движение трогалось бы с места.
/// </summary>
public sealed class SizeSpring(Vector2 initial)
{
    /// <summary>Через столько секунд после команды DWM показывает новое движение на экране.</summary>
    public const double Latency = 0.012;

    readonly record struct Leg(double Start, Vector2 From, Vector2 Velocity, Vector2 To, SpringSettings Settings);

    // Новое движение доходит до экрана не сразу; до тех пор на нём продолжается прежнее, поэтому помнить нужно несколько последних.
    readonly List<Leg> _legs = [new(double.NegativeInfinity, initial, default, initial, SpringSettings.Expand)];

    public Vector2 Target => _legs[^1].To;

    /// <summary>Меняет цель и возвращает скорость, с которой должно начаться новое движение.</summary>
    public Vector2 Retarget(double now, Vector2 target, SpringSettings settings)
    {
        double start = now + Latency;
        var (position, velocity) = At(start);
        _legs.RemoveRange(0, LegAt(now));
        _legs.Add(new(start, position, velocity, target, settings));
        return velocity;
    }

    int LegAt(double time)
    {
        int index = _legs.Count - 1;
        while (index > 0 && _legs[index].Start > time) index--;
        return index;
    }

    public (Vector2 Position, Vector2 Velocity) At(double time)
    {
        var leg = _legs[LegAt(time)];
        double t = Math.Max(0, time - leg.Start);
        if (double.IsPositiveInfinity(t)) return (leg.To, default);

        double damping = leg.Settings.Damping * leg.Settings.Frequency;
        double frequency = leg.Settings.Frequency * Math.Sqrt(1 - leg.Settings.Damping * leg.Settings.Damping);
        double decay = Math.Exp(-damping * t);
        var (sin, cos) = Math.SinCos(frequency * t);

        (float, float) Axis(double from, double velocity, double to)
        {
            double a = from - to, b = (velocity + damping * a) / frequency;
            return ((float)(to + decay * (a * cos + b * sin)),
                    (float)(decay * ((b * frequency - damping * a) * cos - (a * frequency + damping * b) * sin)));
        }

        var (x, vx) = Axis(leg.From.X, leg.Velocity.X, leg.To.X);
        var (y, vy) = Axis(leg.From.Y, leg.Velocity.Y, leg.To.Y);
        return (new(x, y), new(vx, vy));
    }
}
