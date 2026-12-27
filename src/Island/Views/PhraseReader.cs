using Island.Core;
using Island.Core.Phrases;
using Island.Services;

namespace Island.Views;

/// <summary>
/// Что остров понял из набранного и что сделает по Enter: запишет новое событие или поправит прежнее. Если понять можно двояко,
/// вариантов два, и Tab меняет их местами.
/// </summary>
sealed class PhraseReader(ICalendarService calendar, TextEditor phrase)
{
    /// <param name="Verb">«записать», «удалить только это»: что сделает Enter.</param>
    /// <param name="Other">То же для Tab, когда рядом уже сказано о первом варианте: «все повторения».</param>
    public sealed record Option(string Verb, string Other, EventPlan? Plan, EventEdit? Edit)
    {
        /// <summary>День, о котором пишут.</summary>
        public DateTime? Day => Plan?.Start.Date ?? Edit?.After?.Start.Date ?? Edit?.Targets[0].Start.Date;
        public IReadOnlyList<(int From, int To)> Marks => Plan?.Marks ?? Edit?.Marks ?? [];
    }

    IReadOnlyList<Option?> _options = [];
    int _chosen;
    (CalendarEvent Event, string Text)? _picked; // событие, которое выбрали из предложенных, и что тогда было набрано
    (string Text, DateTime Minute, DateTime? Day, CalendarEvent? Shown, CalendarEvent? Picked, object? Source) _read;

    public bool IsEmpty => phrase.Text.AsSpan().Trim().Length == 0;

    /// <summary>Что случится по Enter; null — пока ничего.</summary>
    public Option? Current => _options.Count > 0 ? _options[Math.Min(_chosen, _options.Count - 1)] : null;
    /// <summary>Что предложит Tab.</summary>
    public Option? Alternative => _options.Count > 1 ? _options[(_chosen + 1) % _options.Count] : null;
    /// <summary>О чём остров переспрашивает.</summary>
    public EventEdit? Question { get; private set; }

    public void Switch()
    {
        if (_options.Count > 1) _chosen = (_chosen + 1) % _options.Count;
    }

    public void Pick(CalendarEvent item) => (_picked, _chosen) = ((item, phrase.Text), 0);

    public void Forget()
    {
        phrase.Clear();
        (_picked, _chosen) = (null, 0);
    }

    /// <summary>Разбирает набранное заново, если что-то изменилось: сами слова, событие, о котором речь, или минута, от которой отсчитано «через час».</summary>
    public void Read(DateTime time, DateTime? day, CalendarEvent? shown)
    {
        // Выбранное событие остаётся, пока фразу только дописывают: «перенеси» — «Стоматолог» — «перенеси на завтра».
        if (_picked is var (_, text) && !phrase.Text.StartsWith(text, StringComparison.Ordinal)) _picked = null;
        var read = (phrase.Text, time.AddTicks(-(time.Ticks % TimeSpan.TicksPerMinute)), day, shown, _picked?.Event, (object?)calendar.Events);
        if (read == _read) return;
        if (read.Text != _read.Text) _chosen = 0;
        _read = read;
        _options = Parse(read.Item2, day, shown);
    }

    /// <summary>То же для самого нажатия: на экране разбор с точностью до минуты, а «через пять минут» отсчитывается от Enter.</summary>
    public Option? Accept(DateTime time, DateTime? day, CalendarEvent? shown)
    {
        _options = Parse(time, day, shown);
        return Current;
    }

    List<Option?> Parse(DateTime now, DateTime? day, CalendarEvent? shown)
    {
        Question = null;
        if (IsEmpty) return [];
        var edit = EventPhrase.ParseEdit(phrase.Text, now, day, _picked?.Event ?? shown, _picked is not null, calendar.Own, [.. calendar.Events, .. calendar.Overdue]);
        var plan = edit is null or { IsGuess: true } or { Question: EditQuestion.Missing or EditQuestion.OtherDay } ? EventPhrase.Parse(phrase.Text, now, day, WindowsLook.ToLocal) : null;
        Option? created = plan is null ? null : new(L("записать", "save"), L("записать новым", "save as new"), plan, null);
        if (edit is null) return created is null ? [] : [created];
        if (edit.Kind == EditKind.Ask)
        {
            // «Удали экзамен»: такого нет, но вдруг это всё-таки новое дело. Само собой по Enter оно не запишется.
            Question = edit;
            return created is not null && edit.Targets.Count == 0 ? [null, created] : [null];
        }
        // «Совещание на понедельник на 10», а одно совещание уже записано: скорее это новое, а правка — второй вариант.
        if (created is not null && edit.IsUnlikely) return [created, Describe(edit)];
        List<Option?> options = [Describe(edit)];
        if (edit.IsGuess && created is not null) options.Add(created with { Verb = L("записать новым", "save as new"), Other = L("записать новым", "save as new") });
        if (edit.Other is { } other) options.Add(Describe(other, isChoice: true));
        return options;
    }

    /// <param name="isChoice">Речь о повторяющемся событии, и правка касается либо всех повторений, либо одного.</param>
    static Option Describe(EventEdit edit, bool isChoice = false)
    {
        string verb = edit.Kind == EditKind.Delete ? L("удалить", "delete") : L("изменить", "change"), which = edit.IsSeries ? L("все повторения", "all repeats") : L("только это", "only this one");
        return isChoice || edit.Other is not null ? new($"{verb} {which}", which, null, edit) : new(verb, L($"{verb} прежнее", $"{verb} the existing one"), null, edit);
    }
}
