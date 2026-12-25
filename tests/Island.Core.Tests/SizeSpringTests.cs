using System.Numerics;

namespace Island.Core.Tests;

public class SizeSpringTests
{
    const double Latency = SizeSpring.Latency;

    static readonly Vector2 Pill = new(200, 36), Panel = new(420, 190), Hud = new(280, 40);

    static void AssertClose(Vector2 expected, Vector2 actual, float tolerance) =>
        Assert.True(Vector2.Distance(expected, actual) <= tolerance, $"Expected {expected}, got {actual}");

    /// <summary>Метод Рунге — Кутты для x'' = -w²(x - to) - 2·d·w·x'.</summary>
    static (Vector2 Position, Vector2 Velocity) Integrate(Vector2 from, Vector2 velocity, Vector2 to, SpringSettings settings, double time)
    {
        double w = settings.Frequency, d = settings.Damping;
        return (new((float)Axis(from.X, velocity.X, to.X).X, (float)Axis(from.Y, velocity.Y, to.Y).X),
                new((float)Axis(from.X, velocity.X, to.X).V, (float)Axis(from.Y, velocity.Y, to.Y).V));

        (double X, double V) Axis(double x, double v, double target)
        {
            int steps = (int)Math.Ceiling(time / 0.0002);
            double h = time / steps;
            double Force(double x, double v) => -w * w * (x - target) - 2 * d * w * v;
            for (int i = 0; i < steps; i++)
            {
                double k1 = v, a1 = Force(x, v);
                double k2 = v + h / 2 * a1, a2 = Force(x + h / 2 * k1, k2);
                double k3 = v + h / 2 * a2, a3 = Force(x + h / 2 * k2, k3);
                double k4 = v + h * a3, a4 = Force(x + h * k3, k4);
                x += h / 6 * (k1 + 2 * k2 + 2 * k3 + k4);
                v += h / 6 * (a1 + 2 * a2 + 2 * a3 + a4);
            }
            return (x, v);
        }
    }

    [Theory]
    [InlineData(0.42, 0.74)]
    [InlineData(0.36, 0.86)]
    [InlineData(0.5, 0)]
    [InlineData(0.3, 0.99)]
    public void Matches_numerical_integration(double response, double damping)
    {
        var settings = new SpringSettings(response, damping);
        var spring = new SizeSpring(Pill);
        spring.Retarget(0, Panel, settings);

        // Второе движение начинается с ненулевой скоростью.
        const double turn = 0.1;
        var (from, velocity) = Integrate(Pill, default, Panel, settings, turn);
        AssertClose(velocity, spring.Retarget(turn, Hud, settings), 0.5f);

        for (double t = 0.01; t < 1.5; t += 0.05)
        {
            var expected = Integrate(from, velocity, Hud, settings, t);
            var actual = spring.At(turn + Latency + t);
            AssertClose(expected.Position, actual.Position, 0.05f);
            AssertClose(expected.Velocity, actual.Velocity, 0.5f);
        }
    }

    [Fact]
    public void New_spring_stands_still()
    {
        var spring = new SizeSpring(Pill);
        Assert.Equal(Pill, spring.Target);
        Assert.Equal((Pill, Vector2.Zero), spring.At(0));
        Assert.Equal((Pill, Vector2.Zero), spring.At(1e7));
    }

    [Fact]
    public void Movement_begins_only_after_the_latency()
    {
        const double now = 1_234_567.891;
        var spring = new SizeSpring(Pill);
        Assert.Equal(Vector2.Zero, spring.Retarget(now, Panel, SpringSettings.Expand));
        Assert.Equal(Panel, spring.Target);
        Assert.Equal(Pill, spring.At(now).Position);
        Assert.Equal(Pill, spring.At(now + Latency * 0.99).Position);
        Assert.True(spring.At(now + Latency + 0.02).Position.X > Pill.X + 1);
    }

    [Theory]
    [InlineData(0.03)]
    [InlineData(0.1)]
    [InlineData(0.25)]
    [InlineData(0.6)]
    public void Retarget_keeps_position_and_velocity(double turn)
    {
        var spring = new SizeSpring(Pill);
        spring.Retarget(0, Panel, SpringSettings.Expand);

        double[] visible = [turn, turn + Latency / 2, turn + Latency * 0.999];
        var before = Array.ConvertAll(visible, spring.At);
        var velocity = spring.Retarget(turn, Pill, SpringSettings.Collapse);

        // Пока команда идёт до экрана, на нём продолжается прежнее движение.
        Assert.Equal(before, Array.ConvertAll(visible, spring.At));

        double start = turn + Latency;
        var (position, speed) = spring.At(start + 1e-6);
        AssertClose(velocity, speed, 0.5f);
        AssertClose(spring.At(start - 1e-6).Position, position, 0.05f);
        AssertClose(spring.At(start - 1e-6).Velocity, speed, 0.5f);
    }

    // Две смены цели за время меньше задержки: например, громкость и конец таймера в одном такте.
    [Theory]
    [InlineData(0)]
    [InlineData(0.004)]
    [InlineData(0.011)]
    public void Second_retarget_within_the_latency_does_not_rewrite_what_is_on_screen(double gap)
    {
        var spring = new SizeSpring(Pill);
        spring.Retarget(0, Panel, SpringSettings.Expand);
        double[] visible = [gap, (gap + Latency) / 2, Latency * 0.999];
        var before = Array.ConvertAll(visible, spring.At);

        spring.Retarget(gap, Hud, SpringSettings.Expand);

        for (int i = 0; i < visible.Length; i++)
            AssertClose(before[i].Position, spring.At(visible[i]).Position, 0.05f);
        double start = gap + Latency;
        AssertClose(spring.At(start - 1e-6).Position, spring.At(start + 1e-6).Position, 0.05f);
    }

    [Theory]
    [InlineData(0.016)]
    [InlineData(0.05)]
    [InlineData(0.13)]
    public void Repeated_retargeting_stays_smooth_and_ends_at_the_last_target(double interval)
    {
        var spring = new SizeSpring(Pill);
        Vector2[] targets = [Panel, Pill, Hud];
        double now = 0;
        for (int i = 0; i < 200; i++, now += interval)
        {
            spring.Retarget(now, targets[i % 3], i % 2 == 0 ? SpringSettings.Expand : SpringSettings.Collapse);
            double start = now + Latency;
            AssertClose(spring.At(start - 1e-6).Position, spring.At(start + 1e-6).Position, 0.05f);
            var position = spring.At(now).Position;
            Assert.InRange(position.X, 100, 520);
            Assert.InRange(position.Y, -40, 270);
        }
        spring.Retarget(now, Panel, SpringSettings.Expand);
        Assert.Equal(Panel, spring.Target);
        AssertClose(Panel, spring.At(now + 1.5).Position, 0.25f);
    }

    public static TheoryData<SpringSettings> AllSettings => [SpringSettings.Expand, SpringSettings.Collapse, SpringSettings.Hover];

    [Theory]
    [MemberData(nameof(AllSettings))]
    public void Comes_to_rest_within_a_second(SpringSettings settings)
    {
        var spring = new SizeSpring(Pill);
        spring.Retarget(0, Panel, settings);
        for (double t = 1; t < 3; t += 0.001) AssertClose(Panel, spring.At(t).Position, 0.5f);
    }

    [Fact]
    public void Opening_picks_up_the_hover_movement_before_it_stops()
    {
        Vector2 hovered = Pill + new Vector2(8, 2);
        var spring = new SizeSpring(Pill);
        spring.Retarget(0, hovered, SpringSettings.Hover);
        Assert.True(spring.Retarget(IslandModel.HoverDelay, Panel, SpringSettings.Expand).X > 10); // пикселей в секунду
    }

    [Fact]
    public void Stays_at_the_target_for_weeks()
    {
        var spring = new SizeSpring(Pill);
        spring.Retarget(1000, Panel, SpringSettings.Expand);
        Assert.Equal((Panel, Vector2.Zero), spring.At(1000 + 60 * 24 * 3600.0));
    }
}
