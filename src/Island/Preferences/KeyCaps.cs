using System.Numerics;
using Island.Interop;
using Island.Rendering;
using Windows.UI.Composition;

namespace Island.Preferences;

/// <summary>Сочетание, показанное клавишами, или слова на его месте. Прижато к правому краю отведённого места.</summary>
sealed class KeyCaps
{
    const float CapHeight = 26, MinWidth = 26, Side = 8, Gap = 5, Radius = 7;

    readonly Painter _painter;
    readonly Vector2 _corner; // правый верхний угол
    readonly TextLabel _words;
    readonly SpriteVisual _caps;
    CompositionDrawingSurface? _surface;
    IReadOnlyList<string> _labels = [];
    bool _isLit, _isPainted;

    /// <param name="right">Правый край в координатах строки.</param>
    /// <param name="middle">Середина строки по высоте.</param>
    public KeyCaps(Painter painter, float right, float middle, float width)
    {
        _painter = painter;
        _corner = new(right, middle - CapHeight / 2);
        _words = new(painter, TextStyle.Body, new(right - width, middle - 10), new(width, 20), TextAlignment.Right);
        _caps = painter.CreateSprite(null, default, default);
        _caps.IsVisible = false;
    }

    public IEnumerable<Visual> Visuals => [_words.Visual, _caps];

    public bool IsLit
    {
        set
        {
            if (_isLit == value) return;
            _isLit = value;
            _isPainted = false;
            Paint();
        }
    }

    public void Say(string words, bool isQuiet)
    {
        _labels = [];
        _isPainted = _caps.IsVisible = false;
        _words.Set(words, isQuiet ? Tones.Quiet : Palette.Ink);
    }

    public void Set(IReadOnlyList<string> labels)
    {
        _words.Set("", Tones.Quiet);
        if (_isPainted && labels.SequenceEqual(_labels)) return;
        (_labels, _isPainted) = (labels, false);
        Paint();
    }

    void Paint()
    {
        if (_isPainted || _labels.Count == 0) return;
        _isPainted = true;
        // Клавиши стоят по целым пикселям, иначе их края размылись бы.
        float[] widths = [.. _labels.Select(label => _painter.Align(new(MathF.Max(MinWidth, _painter.Measure(label, TextStyle.Caption) + 2 * Side), 0)).X)];
        float gap = _painter.Align(new(Gap, 0)).X;
        var size = new Vector2(widths.Sum() + gap * (widths.Length - 1), CapHeight);
        var pixels = new Vector2(MathF.Round(size.X * _painter.Scale), MathF.Ceiling(size.Y * _painter.Scale));
        if (_surface is null) _painter.SetSurface(_caps, _surface = _painter.CreateSurface(pixels, scale: 1));
        else _painter.Resize(_caps, _surface, pixels);
        _caps.Offset = new(_painter.Align(new(_corner.X - size.X, _corner.Y)), 0);
        _caps.IsVisible = true;
        _painter.Paint(_surface, context =>
        {
            float left = 0;
            for (int i = 0; i < widths.Length; i++)
            {
                var (corner, cap) = (new Vector2(left, 0), new Vector2(widths[i], CapHeight));
                context.FillRoundedRectangle(corner, cap, Radius, (_isLit ? Tones.CapLit : Tones.Cap).ToVector());
                _painter.Write(context, _labels[i], TextStyle.Caption, corner, cap, Palette.Ink);
                left += widths[i] + gap;
            }
        });
    }
}
