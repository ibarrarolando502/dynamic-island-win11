namespace Island.Core;

public readonly record struct Rgb(byte R, byte G, byte B);

/// <summary>Квадратная картинка <paramref name="Size"/>×<paramref name="Size"/> в формате BGRA с умноженной альфой.</summary>
public record Picture(byte[] Pixels, int Size)
{
    /// <summary>Занимает весь квадрат, как фотография. У значков углы прозрачные.</summary>
    public bool IsFull => IsOpaque(0) && IsOpaque(Size - 1) && IsOpaque(Size * (Size - 1)) && IsOpaque(Size * Size - 1);

    bool IsOpaque(int pixel) => Pixels[4 * pixel + 3] == 255;
}

/// <summary>Обложка и цвет, подобранный под неё.</summary>
public sealed record Cover(byte[] Pixels, int Size, Rgb Accent) : Picture(Pixels, Size);

/// <summary>Место в треке, как его сообщил плеер.</summary>
public readonly record struct MediaTimeline(TimeSpan Start, TimeSpan End, TimeSpan Position, DateTimeOffset Updated)
{
    public static readonly TimeSpan LongestTrack = TimeSpan.FromDays(1);

    /// <summary>У прямых эфиров длительность бывает и нулевой, и почти бесконечной; в обоих случаях здесь ноль.</summary>
    public TimeSpan Duration => End - Start is var duration && duration > TimeSpan.Zero && duration < LongestTrack ? duration : TimeSpan.Zero;

    /// <summary>
    /// Сколько секунд назад плеер сообщил место. Время бывает и нулевым (1601 год), и из будущего, а если верить ему,
    /// трек уже должен был кончиться: тогда считается, что место сообщено только что.
    /// </summary>
    public double Age(double rate, DateTimeOffset now)
    {
        var age = now - Updated;
        if (age < TimeSpan.Zero || age > LongestTrack) return 0;
        var end = Duration is { Ticks: > 0 } duration ? Start + duration + TimeSpan.FromSeconds(5) : TimeSpan.MaxValue;
        return Position + age * rate > end ? 0 : age.TotalSeconds;
    }
}

/// <summary>Что играет прямо сейчас. Любое изменение (трек, пауза, перемотка) — новый снимок.</summary>
public sealed record MediaSnapshot
{
    public required string Title { get; init; }
    public required string Artist { get; init; }
    public Cover? Cover { get; init; }

    public bool IsPlaying { get; init; }
    public bool CanPlayPause { get; init; }
    public bool CanNext { get; init; }
    public bool CanPrevious { get; init; }
    public bool CanSeek { get; init; }

    /// <summary>Ноль, если плеер не сообщает длительность (например, прямой эфир).</summary>
    public TimeSpan Duration { get; init; }

    /// <summary>Позиция в момент <see cref="PositionTime"/> по <see cref="Clock"/>. Плееры сообщают её редко, между сообщениями она вычисляется.</summary>
    public TimeSpan Position { get; init; }
    public double PositionTime { get; init; }
    public double Rate { get; init; } = 1;

    public TimeSpan PositionAt(double now)
    {
        var position = IsPlaying ? Position + TimeSpan.FromSeconds(Math.Max(0, now - PositionTime) * Rate) : Position;
        if (position < TimeSpan.Zero) return TimeSpan.Zero;
        return Duration > TimeSpan.Zero && position > Duration ? Duration : position;
    }
}
