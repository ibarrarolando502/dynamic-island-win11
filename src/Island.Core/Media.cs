namespace Island.Core;

public readonly record struct Rgb(byte R, byte G, byte B);

/// <summary>Квадратная картинка <paramref name="Size"/>×<paramref name="Size"/> в формате BGRA с умноженной альфой.</summary>
public record Picture(byte[] Pixels, int Size)
{
    /// <summary>Занимает весь квадрат, как фотография. У значков углы прозрачные.</summary>
    public bool IsFull => IsOpaque(0) && IsOpaque(Size - 1) && IsOpaque(Size * (Size - 1)) && IsOpaque(Size * Size - 1);

    bool IsOpaque(int pixel) => Pixels[4 * pixel + 3] == 255;

    /// <summary>Она же, обрезанная по кругу; край сглажен.</summary>
    public Picture ToCircle()
    {
        var pixels = (byte[])Pixels.Clone();
        float middle = (Size - 1) / 2f;
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                float cover = Math.Clamp(Size / 2f - MathF.Sqrt((x - middle) * (x - middle) + (y - middle) * (y - middle)) + 0.5f, 0, 1);
                if (cover < 1) for (int i = 4 * (y * Size + x), end = i + 4; i < end; i++) pixels[i] = (byte)(pixels[i] * cover);
            }
        return new(pixels, Size);
    }

    /// <summary>Точка в точку та же.</summary>
    public bool IsSame(Picture other) => ReferenceEquals(this, other) || Size == other.Size && Pixels.AsSpan().SequenceEqual(other.Pixels);

    /// <summary>
    /// На взгляд это одно и то же: например, программа прислала вместо фотографии собственный значок. Сравнивается крупная сетка и только внутри круга:
    /// размеры и поля у картинок бывают разные, а фотографии уже обрезаны.
    /// </summary>
    public bool LooksLike(Picture other)
    {
        const int cells = 12, allowed = 14; // среднее отличие клетки из 255
        int difference = 0, count = 0;
        for (int y = 0; y < cells; y++)
            for (int x = 0; x < cells; x++)
            {
                float left = x + 0.5f - cells / 2f, top = y + 0.5f - cells / 2f;
                if (left * left + top * top > 25) continue;
                for (int channel = 0; channel < 4; channel++, count++) difference += Math.Abs(Average(x, y, cells, channel) - other.Average(x, y, cells, channel));
            }
        return difference <= allowed * count;
    }

    int Average(int x, int y, int cells, int channel)
    {
        int left = x * Size / cells, right = Math.Max(left + 1, (x + 1) * Size / cells), top = y * Size / cells, bottom = Math.Max(top + 1, (y + 1) * Size / cells), sum = 0;
        for (int row = top; row < bottom; row++)
            for (int column = left; column < right; column++) sum += Pixels[4 * (row * Size + column) + channel];
        return sum / ((right - left) * (bottom - top));
    }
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

public enum MediaRepeat { None, Track, /// <summary>Повторяется весь список. Включают это только в самом плеере.</summary>
    List }

/// <summary>
/// Повтор трека силами острова. Браузеры повторять по чужой просьбе не умеют, но перемотать их можно, поэтому перед самым концом трек отправляется в начало.
/// Относится повтор к одному треку: оставленный включённым, он крутил бы потом и фильм.
/// </summary>
public sealed class TrackLoop
{
    /// <summary>За столько секунд до конца трек пора перемотать: чуть позже плеер уже включил бы следующий.</summary>
    public const double Lead = 0.7;
    /// <summary>Чаще перематывать нельзя: плеер мог и не послушаться.</summary>
    public const double Pause = 3;
    /// <summary>Опоздать на столько можно только во сне: часы острова в нём идут, а трек стоял. Где он теперь на самом деле, неизвестно, и перематывать его нельзя.</summary>
    public const double TooLate = 3;
    /// <summary>
    /// Такой длины бывает и реклама перед роликом, а зовётся она его именем. Возвращать её в начало нельзя: ролик тогда не начался бы никогда. Минутная тянется и чуть дольше минуты.
    /// </summary>
    public const double LongestAd = 62;

    TimeSpan _duration; // ноль — повтор выключен
    double _jumpedAt = double.NegativeInfinity;

    /// <summary>Можно ли повторять трек такой длины.</summary>
    public static bool Fits(TimeSpan duration) => duration.TotalSeconds > LongestAd;

    /// <summary>Повтор включён, даже если прямо сейчас играет не то, к чему он относится: посреди ролика идёт реклама.</summary>
    public bool IsOn => _duration > TimeSpan.Zero;

    public void Start(TimeSpan duration) => (_duration, _jumpedAt) = (duration, double.NegativeInfinity);
    public void Stop() => _duration = default;

    /// <summary>
    /// У того же трека другая длительность. Если больше, значит, раньше шла реклама, а это сам ролик: повторять нужно его. Но реклама играет один раз, и то, что уже возвращали в начало,
    /// было не ею. Тогда это другой ролик на странице, где все они зовутся одинаково, и повтор кончается.
    /// </summary>
    public void Follow(TimeSpan duration)
    {
        if (!IsOn || duration <= _duration) return;
        if (IsFor(duration) || double.IsNegativeInfinity(_jumpedAt)) _duration = duration; // длительность плееры уточняют и на ходу
        else Stop();
    }

    /// <summary>Повторяется ли то, что играет. Посреди ролика браузер сообщает длительность рекламы, и её крутить не нужно.</summary>
    public bool IsFor(TimeSpan duration) => IsOn && (duration - _duration).Duration() < TimeSpan.FromSeconds(1);

    /// <summary>Когда перемотать.</summary>
    /// <param name="position">Место в треке в момент <paramref name="time"/>.</param>
    /// <returns>Бесконечность, если повторять нечего.</returns>
    public double JumpAt(TimeSpan duration, TimeSpan position, double time, double rate) =>
        IsFor(duration) ? Math.Max(time + ((duration - position).TotalSeconds - Lead) / rate, _jumpedAt + Pause) : double.PositiveInfinity;

    public void Jumped(double now) => _jumpedAt = now;
}

/// <summary>Что играет прямо сейчас. Любое изменение (трек, пауза, перемотка) — новый снимок.</summary>
public sealed record MediaSnapshot
{
    public required string Title { get; init; }
    public required string Artist { get; init; }
    public Cover? Cover { get; init; }
    /// <summary>Имя программы, из которой идёт музыка, для Windows (AUMID).</summary>
    public string App { get; init; } = "";

    public bool IsPlaying { get; init; }
    public bool CanPlayPause { get; init; }
    public bool CanNext { get; init; }
    public bool CanPrevious { get; init; }
    public bool CanSeek { get; init; }
    public bool CanRepeat { get; init; }
    public MediaRepeat Repeat { get; init; }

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
