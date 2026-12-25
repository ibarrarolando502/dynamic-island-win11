using Island.Core;
using Island.Interop;
using Windows.Win32;

namespace Island.Services;

/// <summary>
/// Слушает то, что звучит на основном устройстве вывода. Звук остаётся в памяти на время расчёта и никуда не записывается.
/// Поток открывается первым вызовом <see cref="Read"/> и заново, если устройство сменилось или пропало.
/// </summary>
internal sealed class SpectrumSource(int bands) : ISpectrumSource
{
    const double ReopenInterval = 1;

    readonly SynchronizationContext _ui = SynchronizationContext.Current!;

    LoopbackStream? _stream;
    SpectrumAnalyzer? _analyzer;
    double _lastRead, _lastOpen;
    bool _isRunning, _isOpening;

    public void Start()
    {
        _isRunning = true;
        _lastRead = Clock.Now;
        _lastOpen = double.NegativeInfinity;
    }

    public void Stop()
    {
        _isRunning = false;
        _analyzer?.Reset(); // он остаётся: выделять 32 КБ при каждом запуске дороже, чем хранить
        CloseStream();
    }

    public void Read(Span<float> levels)
    {
        double now = Clock.Now;

        if (_stream is not null && !_stream.Drain(_analyzer!)) CloseStream();
        if (_stream is null && !_isOpening && now - _lastOpen >= ReopenInterval)
        {
            (_isOpening, _lastOpen) = (true, now);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                var stream = LoopbackStream.Open();
                _ui.Post(_ => Opened(stream), null);
            });
        }

        // Пока потока нет, анализатор остаётся прежним, и столбики опускаются плавно.
        if (_analyzer is null) levels.Clear();
        else _analyzer.Read(levels, now - _lastRead);
        _lastRead = now;
    }

    void Opened(LoopbackStream? stream)
    {
        _isOpening = false;
        _stream = stream;
        if (stream is null) return;
        if (!_isRunning) CloseStream();
        else if (_analyzer?.SampleRate != stream.SampleRate) _analyzer = new SpectrumAnalyzer(stream.SampleRate, bands);
    }

    void CloseStream()
    {
        if (_stream is { } stream) ThreadPool.QueueUserWorkItem(_ => stream.Dispose());
        _stream = null;
    }

    /// <summary>Один открытый поток записи. Открывается и закрывается в фоне, читается из потока интерфейса.</summary>
    sealed unsafe class LoopbackStream : IDisposable
    {
        /// <summary>200 мс в единицах по 100 нс: столько интерфейс может не читать без потерь.</summary>
        const long BufferDuration = 2_000_000;

        DefaultDevice? _device;
        IAudioClient? _client;
        IAudioCaptureClient? _capture;
        int _channels, _sampleSize;
        bool _isFloat;
        volatile bool _isStale;

        public int SampleRate { get; private set; }

        /// <returns>null, если устройства нет, оно занято или формат неизвестен.</returns>
        public static LoopbackStream? Open()
        {
            var stream = new LoopbackStream();
            if (stream.TryOpen()) return stream;
            stream.Dispose();
            return null;
        }

        bool TryOpen()
        {
            // Поток прежнего устройства после смены не ломается, а просто молчит, поэтому за сменой нужно следить.
            _device = DefaultDevice.Open(DataFlow.Render, Role.Console, () => _isStale = true);
            _client = _device?.Device?.Activate<IAudioClient>(IAudioClient.Iid);
            if (_client is null || _client.GetMixFormat(out var format) < 0) return false;

            bool isReady = ReadFormat(format)
                && _client.Initialize(IAudioClient.Shared, IAudioClient.Loopback, BufferDuration, 0, format, null) >= 0;
            PInvoke.CoTaskMemFree(format);
            if (!isReady || _client.GetService(new Guid(IAudioCaptureClient.Iid), out nint service) < 0) return false;

            _capture = CoreAudio.Wrap<IAudioCaptureClient>(service);
            return _client.Start() >= 0;
        }

        bool ReadFormat(WaveFormat* format)
        {
            if (format->Channels == 0 || format->SampleRate == 0) return false;
            (SampleRate, _channels) = ((int)format->SampleRate, format->Channels);
            _sampleSize = format->BlockAlign / _channels;

            uint encoding = format->Tag == WaveFormat.Extensible ? format->SubFormat : format->Tag;
            _isFloat = encoding == WaveFormat.Float;
            return _isFloat ? _sampleSize == 4 : encoding == WaveFormat.Pcm && _sampleSize is 2 or 3 or 4;
        }

        /// <summary>Передаёт анализатору всё, что накопилось.</summary>
        /// <returns>false, если поток пора открыть заново.</returns>
        public bool Drain(SpectrumAnalyzer analyzer)
        {
            if (_isStale) return false;
            Span<float> mono = stackalloc float[480];
            while (true)
            {
                if (_capture!.GetNextPacketSize(out uint frames) < 0) return false;
                if (frames == 0) return true;
                if (_capture.GetBuffer(out byte* data, out frames, out uint flags, null, null) < 0) return false;

                bool isSilent = (flags & IAudioCaptureClient.Silent) != 0;
                for (int left = (int)frames; left > 0;)
                {
                    var part = mono[..Math.Min(left, mono.Length)];
                    if (isSilent) part.Clear();
                    else data = Mix(data, part);
                    analyzer.Push(part);
                    left -= part.Length;
                }
                if (_capture.ReleaseBuffer(frames) < 0) return false;
            }
        }

        byte* Mix(byte* data, Span<float> mono)
        {
            foreach (ref float result in mono)
            {
                float sum = 0;
                for (int channel = 0; channel < _channels; channel++, data += _sampleSize)
                    sum += _isFloat ? *(float*)data : _sampleSize switch
                    {
                        2 => *(short*)data / 32768f,
                        3 => (data[0] << 8 | data[1] << 16 | data[2] << 24) / 2147483648f,
                        _ => *(int*)data / 2147483648f,
                    };
                result = sum / _channels;
            }
            return data;
        }

        public void Dispose()
        {
            _client?.Stop();
            CoreAudio.Release(_capture);
            CoreAudio.Release(_client);
            _device?.Dispose();
        }
    }
}
