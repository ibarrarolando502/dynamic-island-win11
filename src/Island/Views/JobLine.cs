using System.Numerics;
using Island.Core.Files;
using Island.Rendering;

namespace Island.Views;

/// <summary>Ход дела на карточке файлов, похожий на перемотку в плеере: что делается, полоса и слово, которым дело останавливают. А когда оно кончилось — чем.</summary>
sealed class JobLine : Section
{
    const float LineHeight = 20, SpaceBetween = 14;

    readonly float _left, _right, _middle;
    readonly TextLabel _title, _text;
    readonly Bar _bar;
    readonly WordButton _stop;

    /// <param name="middle">Середина строки по высоте.</param>
    public JobLine(Painter painter, float left, float right, float middle, Action stop) : base(painter, default)
    {
        (_left, _right, _middle) = (left, right, middle);
        _title = new(painter, TextStyle.Strong, new(left, middle - LineHeight / 2), new(right - left, LineHeight));
        _text = new(painter, TextStyle.Body, default, new(right - left, LineHeight));
        Add(_title.Visual);
        Add(_text.Visual);
        _bar = Add(new Bar(painter));
        const string word = "Остановить";
        float length = painter.Measure(word, TextStyle.Strong);
        _stop = Add(new WordButton(painter, new(right - length, middle - LineHeight / 2), new(length, LineHeight), new(9, 5), new(9, 7), TextStyle.Strong, word, stop));
    }

    public override double Update(double now) => Never;

    public void Set(FileJob job)
    {
        string title = Painter.Shorten(job.Title, TextStyle.Strong, (_right - _left) * 0.7f); // причине неудачи тоже нужно место
        _title.Set(title, Palette.Ink);
        float left = _left + Painter.Measure(title, TextStyle.Strong) + SpaceBetween;
        _stop.Show(job.IsBusy);
        _stop.Set(isChosen: false);
        _bar.Show(job is { IsBusy: true, Progress: not null });
        if (_bar.IsVisible)
        {
            _bar.Place(new(left, _middle - Bar.Height / 2), _right - _stop.Width - SpaceBetween - 4 - left);
            _bar.Set((float)job.Progress!.Value);
        }
        _text.Place(new(left, _middle - LineHeight / 2));
        _text.Set(job.IsBusy ? "" : Painter.Shorten(job.Text, TextStyle.Body, _right - left), Palette.Quiet);
    }

    /// <summary>Просто полоса: потянуть за неё нельзя.</summary>
    sealed class Bar(Painter painter) : GaugeControl(painter, default, new(1, Height))
    {
        public const float Height = 8;

        public void Set(float part)
        {
            IsEnabled = false;
            Gauge.SetColor(Palette.Ink);
            Gauge.Set(part, animate: true);
        }
    }
}
