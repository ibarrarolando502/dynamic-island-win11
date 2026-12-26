using System.Numerics;
using Island.Core;
using Windows.UI;
using Windows.UI.Composition;

namespace Island.Rendering;

/// <summary>
/// Короткие анимации элементов. Их целиком выполняет DWM. После запуска пружины её предмет должен прожить хотя бы кадр: если пружину за это время ещё и
/// заменили другой, DWM берёт начальное значение у исчезнувшего предмета, падает сам, и на секунду гаснет весь экран (ошибка Windows 11 26100).
/// </summary>
static class Animations
{
    /// <summary>Period у пружины композиции — это 1/ω, а не длительность колебания, как можно понять из документации.</summary>
    public static TimeSpan SpringPeriod(double response) => TimeSpan.FromSeconds(response / (2 * Math.PI));

    extension(Compositor compositor)
    {
        public void Spring(CompositionObject target, string property, Vector3 to, SpringSettings settings, Vector3 velocity = default)
        {
            var spring = compositor.CreateSpringVector3Animation();
            spring.FinalValue = to;
            spring.InitialVelocity = velocity;
            spring.Period = SpringPeriod(settings.Response);
            spring.DampingRatio = (float)settings.Damping;
            target.StartAnimation(property, spring);
        }

        /// <summary>Отклик на курсор: он пробегает по элементам и по нескольку раз за кадр, и пружине здесь не место, см. выше.</summary>
        public void Ease(CompositionObject target, string property, Vector3 to, int milliseconds)
        {
            var move = compositor.CreateVector3KeyFrameAnimation();
            move.InsertKeyFrame(1, to, compositor.CreateCubicBezierEasingFunction(new(0.2f, 0.8f), new(0.2f, 1)));
            move.Duration = TimeSpan.FromMilliseconds(milliseconds);
            target.StartAnimation(property, move);
        }

        public void Fade(Visual target, float to, int milliseconds, int delay = 0)
        {
            var fade = compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(1, to, compositor.CreateCubicBezierEasingFunction(new(0, 0), new(0.2f, 1))); // главное происходит в начале, пока внимание ещё там
            fade.Duration = TimeSpan.FromMilliseconds(milliseconds);
            fade.DelayTime = TimeSpan.FromMilliseconds(delay);
            target.StartAnimation("Opacity", fade);
        }

        public void Recolor(CompositionColorBrush target, Color to, int milliseconds)
        {
            var change = compositor.CreateColorKeyFrameAnimation();
            change.InsertKeyFrame(1, to, compositor.CreateLinearEasingFunction());
            change.Duration = TimeSpan.FromMilliseconds(milliseconds);
            target.StartAnimation("Color", change);
        }
    }
}
