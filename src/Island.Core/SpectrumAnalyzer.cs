using System.Numerics;

namespace Island.Core;

/// <summary>
/// Превращает звук в высоту столбиков визуализатора. Меряет громкость полос в децибелах и показывает не её саму,
/// а насколько она выше или ниже обычной для этой полосы за последние секунды. Поэтому столбики одинаково подвижны
/// и на тихой, и на громкой, и на сильно сжатой музыке, а верхние частоты, которые всегда тише, не лежат на дне.
/// </summary>
public sealed class SpectrumAnalyzer
{
    const double LowestFrequency = 50, HighestFrequency = 12000;

    /// <summary>Тише этого — тишина, дБ от полной шкалы.</summary>
    const double Silence = -85;
    /// <summary>Полоса, которая настолько дБ тише самой громкой, считается пустой.</summary>
    const double Range = 34;
    /// <summary>На стольких дБ над порогом столбик набирает полную высоту.</summary>
    const double Softness = 10;
    /// <summary>Музыка теряет к верхним частотам примерно столько дБ на октаву; без поправки они не прошли бы порог.</summary>
    const double Tilt = 2;

    const double Middle = 0.42, Contrast = 0.24, MinDeviation = 2.5;
    const double AdaptTime = 2.5, AttackTime = 0.022, ReleaseTime = 0.13, PeakFall = 6;

    /// <summary>Пакеты звука приходят каждые 10 мс. Если их нет дольше, значит, никто не играет.</summary>
    const double Gap = 0.06;

    struct Band
    {
        public int First, End;
        public double Tilt, Loudness, Mean, Deviation, Level;
    }

    readonly Band[] _bands;
    readonly int _decimation;
    readonly float[] _samples, _window, _re, _im, _cos, _sin;
    readonly double _scale;

    int _position, _pending;
    float _sum;
    double _sinceSound, _peak;
    bool _hasNewSound, _adapted;

    public int SampleRate { get; }

    public SpectrumAnalyzer(int sampleRate, int bands)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(bands);
        SampleRate = sampleRate;

        // Выше 12 кГц ничего не нужно, поэтому 96 и 192 кГц прореживаются.
        _decimation = Math.Max(1, sampleRate / 44100);
        double rate = (double)sampleRate / _decimation;

        // Окно около 40 мс: различает басовые полосы и ещё не отстаёт от ритма.
        int size = Math.Max(64, (int)BitOperations.RoundUpToPowerOf2((uint)(rate * 0.03)));
        int half = size / 2;
        _samples = new float[size];
        _window = new float[size];
        (_re, _im) = (new float[half], new float[half]);
        (_cos, _sin) = (new float[half], new float[half]);
        for (int i = 0; i < size; i++) _window[i] = 0.5f - 0.5f * MathF.Cos(2 * MathF.PI * i / size);
        for (int i = 0; i < half; i++) (_sin[i], _cos[i]) = MathF.SinCos(-2 * MathF.PI * i / size);

        // Синус полной шкалы с окном Ханна даёт в сумме по полосе 0 дБ.
        _scale = 32.0 / 3 / ((double)size * size);

        double highest = Math.Min(HighestFrequency, rate * 0.45);
        _bands = new Band[bands];
        for (int i = 0; i < bands; i++)
        {
            int Bin(int edge) => (int)Math.Round(LowestFrequency * Math.Pow(highest / LowestFrequency, (double)edge / bands) * size / rate);
            ref var band = ref _bands[i];
            band.First = Math.Clamp(Bin(i), 1, half - 1);
            band.End = Math.Clamp(Bin(i + 1), band.First + 1, half);
            band.Tilt = Tilt * Math.Log2(highest / LowestFrequency) * i / bands;
        }
        Reset();
    }

    public void Reset()
    {
        Array.Clear(_samples);
        (_position, _pending, _sum) = (0, 0, 0);
        (_sinceSound, _peak, _hasNewSound, _adapted) = (Gap, Silence, false, false);
        foreach (ref var band in _bands.AsSpan()) band.Level = 0;
    }

    public void Push(ReadOnlySpan<float> mono)
    {
        if (mono.IsEmpty) return;
        // После перерыва в окне лежит старый звук, его нельзя смешивать с новым.
        if (_sinceSound >= Gap) Array.Clear(_samples);
        _sinceSound = 0;
        _hasNewSound = true;

        foreach (float sample in mono)
        {
            _sum += float.IsFinite(sample) ? Math.Clamp(sample, -4, 4) : 0;
            if (++_pending < _decimation) continue;
            _samples[_position] = _sum / _decimation;
            _position = (_position + 1) & (_samples.Length - 1);
            (_pending, _sum) = (0, 0);
        }
    }

    /// <param name="levels">Уровни полос от низких частот к высоким, 0..1.</param>
    /// <param name="elapsedSeconds">Время с прошлого вызова.</param>
    public void Read(Span<float> levels, double elapsedSeconds)
    {
        double elapsed = elapsedSeconds > 0 ? Math.Min(elapsedSeconds, 1) : 0;

        if (_hasNewSound) Transform();
        else _sinceSound += elapsed;

        double loudest = Silence;
        foreach (ref var band in _bands.AsSpan())
        {
            if (_hasNewSound) band.Loudness = Math.Max(Silence, Measure(band.First, band.End) + band.Tilt);
            else if (_sinceSound >= Gap) band.Loudness = Silence;
            loudest = Math.Max(loudest, band.Loudness);
        }
        _hasNewSound = false;
        _peak = Math.Max(loudest, _peak - PeakFall * elapsed);

        double floor = Math.Max(Silence, _peak - Range);
        double adapt = 1 - Math.Exp(-elapsed / AdaptTime);
        double attack = 1 - Math.Exp(-elapsed / AttackTime), release = 1 - Math.Exp(-elapsed / ReleaseTime);
        bool isSilent = loudest <= Silence;

        foreach (ref var band in _bands.AsSpan())
        {
            double target = 0;
            // В тишине привычная громкость не забывается: после паузы столбики сразу двигаются как раньше.
            if (!isSilent)
            {
                double loudness = Math.Max(floor, band.Loudness);
                if (!_adapted) (band.Mean, band.Deviation) = (loudness, 2 * MinDeviation);
                double difference = loudness - band.Mean;
                band.Mean += difference * adapt;
                band.Deviation += (Math.Abs(difference) - band.Deviation) * adapt;

                double gate = Math.Clamp((loudness - floor) / Softness, 0, 1);
                target = gate * Math.Clamp(Middle + Contrast * difference / Math.Max(MinDeviation, band.Deviation), 0, 1);
            }
            band.Level += (target - band.Level) * (target > band.Level ? attack : release);
            if (target == 0 && band.Level < 0.002) band.Level = 0; // меньше двадцатой доли пикселя
        }
        _adapted |= !isSilent;

        for (int i = 0; i < levels.Length; i++) levels[i] = i < _bands.Length ? (float)_bands[i].Level : 0;
    }

    /// <summary>Громкость частот от first до end (не включая) в дБ.</summary>
    double Measure(int first, int end)
    {
        double power = 0;
        int half = _re.Length;
        for (int k = first; k < end; k++)
        {
            // Разделение спектров чётных и нечётных отсчётов, см. Transform.
            int m = half - k;
            float evenRe = _re[k] + _re[m], evenIm = _im[k] - _im[m];
            float oddRe = _im[k] + _im[m], oddIm = _re[m] - _re[k];
            float re = evenRe + oddRe * _cos[k] - oddIm * _sin[k];
            float im = evenIm + oddRe * _sin[k] + oddIm * _cos[k];
            power += re * re + im * im;
        }
        return 10 * Math.Log10(power / 4 * _scale + 1e-12);
    }

    /// <summary>
    /// Быстрое преобразование Фурье. Звук вещественный, поэтому чётные отсчёты идут в действительную часть, нечётные — в мнимую:
    /// так преобразование вдвое короче.
    /// </summary>
    void Transform()
    {
        int half = _re.Length, mask = _samples.Length - 1;
        for (int i = 0, to = 0; i < half; i++)
        {
            _re[to] = _samples[(_position + 2 * i) & mask] * _window[2 * i];
            _im[to] = _samples[(_position + 2 * i + 1) & mask] * _window[2 * i + 1];

            // to — это i с обратным порядком битов: прибавление единицы идёт со старшего бита.
            int bit = half / 2;
            while ((to & bit) != 0) (to, bit) = (to ^ bit, bit / 2);
            to |= bit;
        }

        for (int length = 1; length < half; length *= 2)
        {
            int step = half / length;
            for (int j = 0; j < length; j++)
            {
                float cos = _cos[j * step], sin = _sin[j * step];
                for (int a = j; a < half; a += 2 * length)
                {
                    int b = a + length;
                    float re = _re[b] * cos - _im[b] * sin, im = _re[b] * sin + _im[b] * cos;
                    (_re[b], _im[b]) = (_re[a] - re, _im[a] - im);
                    (_re[a], _im[a]) = (_re[a] + re, _im[a] + im);
                }
            }
        }
    }
}
