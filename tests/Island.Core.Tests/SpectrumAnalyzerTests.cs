namespace Island.Core.Tests;

public class SpectrumAnalyzerTests
{
    const int Bands = 5;
    const double Frame = 1 / 60.0;

    /// <summary>Подаёт звук так же, как приложение: пакетами по 10 мс, чтение 60 раз в секунду.</summary>
    sealed class Player(int sampleRate = 48000)
    {
        readonly SpectrumAnalyzer _analyzer = new(sampleRate, Bands);
        double _time;
        int _packets;

        public float[] Levels { get; } = new float[Bands];

        public List<float[]> Play(double seconds, Func<double, double> sound)
        {
            var history = new List<float[]>();
            var packet = new float[sampleRate / 100];
            for (double end = _time + seconds; _time < end;)
            {
                _time += Frame;
                for (; _packets < _time * 100; _packets++)
                {
                    for (int i = 0; i < packet.Length; i++) packet[i] = (float)sound(_packets / 100.0 + (double)i / sampleRate);
                    _analyzer.Push(packet);
                }
                history.Add(Read());
            }
            return history;
        }

        /// <summary>Система не присылает пакетов, когда никто не играет.</summary>
        public List<float[]> PlayNothing(double seconds)
        {
            var history = new List<float[]>();
            for (double end = _time + seconds; _time < end; _time += Frame) history.Add(Read());
            _packets = (int)Math.Ceiling(_time * 100);
            return history;
        }

        public void Reset() => _analyzer.Reset();

        float[] Read()
        {
            _analyzer.Read(Levels, Frame);
            return [.. Levels];
        }
    }

    static Func<double, double> Tone(double frequency, double amplitude = 0.3) =>
        t => amplitude * Math.Sin(2 * Math.PI * frequency * t);

    /// <summary>Два удара в секунду: бас и тарелка между ними.</summary>
    static Func<double, double> Beat(double amplitude) => t =>
        amplitude * (Math.Exp(-(t % 0.5) * 12) * Math.Sin(2 * Math.PI * 80 * t)
            + 0.2 * Math.Exp(-((t + 0.25) % 0.5) * 20) * Math.Sin(2 * Math.PI * 7000 * t));

    [Theory]
    [InlineData(48000), InlineData(44100), InlineData(96000), InlineData(192000), InlineData(32000)]
    public void Tone_lands_in_its_band(int sampleRate)
    {
        // Середины пяти полос, на которые логарифмически делится промежуток от 50 Гц до 12 кГц.
        double[] centers = [87, 259, 775, 2320, 6940];
        for (int band = 0; band < Bands; band++)
        {
            var player = new Player(sampleRate);
            player.Play(1, Tone(centers[band]));
            Assert.True(player.Levels[band] > 0.3, $"{centers[band]} Гц: {player.Levels[band]}");
            for (int other = 0; other < Bands; other++)
                if (other != band) Assert.True(player.Levels[other] < 0.05, $"{centers[band]} Гц в полосе {other}: {player.Levels[other]}");
        }
    }

    [Theory]
    [InlineData(true), InlineData(false)]
    public void Levels_fall_smoothly_to_exact_zero_when_sound_stops(bool packetsKeepComing)
    {
        var player = new Player();
        player.Play(2, t => Tone(80)(t) + Tone(1000)(t));
        float before = player.Levels[0];
        Assert.True(before > 0.3);

        var fall = packetsKeepComing ? player.Play(1.5, _ => 0) : player.PlayNothing(1.5);

        foreach (var levels in fall)
        {
            Assert.InRange(levels[0], 0, before + 0.05);
            Assert.True(before - levels[0] < 0.2, "столбик упал рывком");
            before = levels[0];
        }
        Assert.All(player.Levels, level => Assert.Equal(0, level));

        // И через минуту тишины, когда прежняя громкость уже забыта, ничего не появляется.
        Assert.All(player.Play(60, _ => 0), levels => Assert.All(levels, level => Assert.Equal(0, level)));
    }

    [Fact]
    public void Noise_below_the_floor_is_not_shown()
    {
        var random = new Random(1);
        foreach (var levels in new Player().Play(2, _ => (random.NextDouble() - 0.5) / 65536))
            Assert.All(levels, level => Assert.Equal(0, level));
    }

    [Fact]
    public void Quiet_and_loud_music_give_similar_heights()
    {
        var loud = new Player().Play(6, Beat(0.8));
        var quiet = new Player().Play(6, Beat(0.8 / 50));
        for (int band = 0; band < Bands; band++)
        {
            Assert.Equal(loud.Average(l => l[band]), quiet.Average(l => l[band]), 0.05);
            Assert.Equal(loud.Max(l => l[band]), quiet.Max(l => l[band]), 0.05);
        }
    }

    [Fact]
    public void Height_recovers_after_the_music_gets_much_quieter()
    {
        var player = new Player();
        player.Play(5, Beat(0.8));
        player.Play(4, Beat(0.8 / 30));
        var later = player.Play(2, Beat(0.8 / 30));
        Assert.True(later.Max(l => l[0]) > 0.6);
    }

    [Fact]
    public void Bars_follow_the_beat_independently()
    {
        var player = new Player();
        player.Play(4, Beat(0.5));
        var history = player.Play(2, Beat(0.5));

        // Удары баса в 0, 0,5, 1… с, тарелки посередине: смотрим через 60 мс после каждого.
        float At(double time, int band) => history[(int)(time / Frame)][band];
        for (double beat = 0.5; beat < 2; beat += 0.5)
        {
            Assert.True(At(beat + 0.06, 0) > At(beat - 0.04, 0) + 0.3, "бас не поднялся на ударе");
            Assert.True(At(beat - 0.19, 4) > At(beat - 0.29, 4) + 0.3, "верхние частоты не поднялись на тарелке");
            Assert.True(At(beat - 0.04, 4) < At(beat - 0.19, 4), "верхние частоты не опускаются");
            Assert.True(At(beat - 0.19, 2) < 0.05, "тарелка задела середину");
        }
    }

    [Fact]
    public void Steady_sound_does_not_flicker()
    {
        var player = new Player();
        player.Play(3, Tone(1000));
        var history = player.Play(2, Tone(1000));
        Assert.True(history.Max(l => l[2]) - history.Min(l => l[2]) < 0.05);
    }

    [Fact]
    public void Levels_stay_within_range_for_any_input()
    {
        float[] nasty = [float.NaN, float.PositiveInfinity, float.NegativeInfinity, float.MaxValue, float.MinValue, float.Epsilon, 0, 1, -1, 1000];
        double[] intervals = [Frame, 0, -1, 5, 1e9, double.NaN, double.PositiveInfinity, 1e-9];
        var random = new Random(2);
        foreach (int sampleRate in (int[])[1, 8000, 16000, 48000, 384000])
            foreach (int bands in (int[])[1, 5, 64])
            {
                var analyzer = new SpectrumAnalyzer(sampleRate, bands);
                var levels = new float[bands];
                for (int i = 0; i < 300; i++)
                {
                    var packet = new float[random.Next(3000)];
                    for (int s = 0; s < packet.Length; s++)
                        packet[s] = random.Next(4) == 0 ? nasty[random.Next(nasty.Length)] : (float)(random.NextDouble() * 2 - 1);
                    analyzer.Push(packet);
                    analyzer.Read(levels, i < 100 ? Frame : intervals[random.Next(intervals.Length)]);
                    Assert.All(levels, level => Assert.InRange(level, 0f, 1f)); // NaN сюда тоже не проходит
                }
            }
    }

    [Fact]
    public void Long_frame_does_not_drop_the_bars()
    {
        var analyzer = new SpectrumAnalyzer(48000, Bands);
        var levels = new float[Bands];
        var packet = new float[9600];
        for (int i = 0; i < packet.Length; i++) packet[i] = (float)Tone(100)(i / 48000.0);
        for (int i = 0; i < 10; i++)
        {
            analyzer.Push(packet);
            analyzer.Read(levels, 0.2);
        }
        Assert.True(levels[0] > 0.3);
    }

    [Fact]
    public void Reset_clears_everything()
    {
        var player = new Player();
        player.Play(1, Tone(80));
        player.Reset();
        Assert.All(player.PlayNothing(0.1), levels => Assert.All(levels, level => Assert.Equal(0, level)));
    }

    [Fact]
    public void Frame_allocates_nothing()
    {
        var analyzer = new SpectrumAnalyzer(48000, Bands);
        var packet = new float[800];
        var levels = new float[Bands];
        packet[5] = 1;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            analyzer.Push(packet);
            analyzer.Read(levels, Frame);
        }
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }
}
