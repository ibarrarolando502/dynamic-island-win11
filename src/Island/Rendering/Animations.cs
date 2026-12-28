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
    public const int HopTime = 720;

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

        /// <summary>Сразу к одному размеру, а через столько миллисекунд к другому.</summary>
        public void Ease(CompositionObject target, string property, Vector3 first, Vector3 then, int wait, int milliseconds)
        {
            var move = compositor.CreateVector3KeyFrameAnimation();
            var easing = compositor.CreateCubicBezierEasingFunction(new(0.2f, 0.8f), new(0.2f, 1));
            float whole = wait + milliseconds;
            if (wait > milliseconds) move.InsertKeyFrame(milliseconds / whole, first, easing);
            move.InsertKeyFrame(wait / whole, first, easing);
            move.InsertKeyFrame(1, then, easing);
            move.Duration = TimeSpan.FromMilliseconds(whole);
            target.StartAnimation(property, move);
        }

        /// <summary>Программу запустили: значок подпрыгивает, пока её окна ещё нет. Длится это <see cref="HopTime"/>.</summary>
        public void Hop(Visual target, float height)
        {
            var hop = compositor.CreateScalarKeyFrameAnimation();
            var (up, down) = (compositor.CreateCubicBezierEasingFunction(new(0.2f, 0.6f), new(0.4f, 1)), compositor.CreateCubicBezierEasingFunction(new(0.6f, 0), new(0.8f, 0.4f)));
            foreach (var (at, lift, easing) in (ReadOnlySpan<(float, float, CompositionEasingFunction)>)[(0.25f, height, up), (0.5f, 0, down), (0.68f, height * 0.4f, up), (0.86f, 0, down), (1, 0, down)]) hop.InsertKeyFrame(at, -lift, easing);
            hop.Duration = TimeSpan.FromMilliseconds(HopTime);
            target.StartAnimation("Offset.Y", hop);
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
