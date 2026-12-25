namespace Island.Core;

/// <summary>Обратный отсчёт. Время передаётся снаружи (<see cref="Clock"/>), поэтому логика проверяется без ожидания.</summary>
public sealed class Countdown
{
    double _finishAt;   // когда идёт
    double _left;       // секунд осталось, когда на паузе

    public TimeSpan Duration { get; private set; }
    public bool IsActive { get; private set; }
    public bool IsPaused { get; private set; }

    /// <summary>Момент окончания или бесконечность, если отсчёт не идёт.</summary>
    public double FinishAt => IsActive && !IsPaused ? _finishAt : double.PositiveInfinity;

    public void Start(TimeSpan duration, double now)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);
        Duration = duration;
        _finishAt = now + duration.TotalSeconds;
        (IsActive, IsPaused) = (true, false);
    }

    public void TogglePause(double now)
    {
        if (!IsActive) return;
        if (IsPaused) _finishAt = now + _left;
        else _left = Math.Max(0, _finishAt - now);
        IsPaused = !IsPaused;
    }

    public void Cancel() => (IsActive, IsPaused) = (false, false);

    /// <summary>Ставит другое время, не останавливая отсчёта и не снимая паузы. Доля оставшегося считается уже от него.</summary>
    public void Change(TimeSpan left, double now)
    {
        if (!IsActive || left <= TimeSpan.Zero) return;
        Duration = left;
        if (IsPaused) _left = left.TotalSeconds;
        else _finishAt = now + left.TotalSeconds;
    }

    public TimeSpan Remaining(double now) =>
        !IsActive ? TimeSpan.Zero : TimeSpan.FromSeconds(Math.Clamp(IsPaused ? _left : _finishAt - now, 0, Duration.TotalSeconds)); // now бывает и чуть раньше запуска

    /// <summary>Какая доля времени ещё осталась: 1 в начале, 0 в конце.</summary>
    public double Left(double now) => IsActive ? Remaining(now) / Duration : 0;

    /// <summary>Когда сменится показанный остаток, округлённый вверх до секунды (<see cref="TimeText.Remaining"/>).</summary>
    public double NextTick(double now) =>
        double.IsPositiveInfinity(FinishAt) ? FinishAt : _finishAt - Math.Max(0, Math.Ceiling(_finishAt - now) - 1);

    /// <summary>true ровно один раз, когда время вышло; после этого отсчёт выключен.</summary>
    public bool TryFinish(double now)
    {
        if (now < FinishAt) return false;
        Cancel();
        return true;
    }
}
