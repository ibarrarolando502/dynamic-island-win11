namespace Island.Core.Phrases;

public enum EditKind
{
    /// <summary>Остров понял не всё, см. <see cref="EventEdit.Question"/>.</summary>
    Ask,
    Delete,
    Change,
}

/// <summary>Чего не хватает, чтобы выполнить просьбу.</summary>
public enum EditQuestion
{
    None,
    /// <summary>Событие не названо: «удали».</summary>
    What,
    /// <summary>Подходит несколько.</summary>
    Which,
    /// <summary>Такого события нет.</summary>
    Missing,
    /// <summary>Такое есть, но не в этот день.</summary>
    OtherDay,
    /// <summary>Событие из чужого календаря, остров их только читает.</summary>
    Foreign,
    /// <summary>Не сказано, каким событие должно стать: «перенеси стоматолога».</summary>
    How,
}

/// <summary>Просьба изменить уже записанное: «перенеси стоматолога на пятницу», «тренировки завтра не будет».</summary>
/// <param name="Targets">События, о которых речь. У вопроса — на какие она похожа.</param>
/// <param name="IsSeries">Все повторения, а не только это.</param>
/// <param name="After">Каким событие станет; у серии — каким станет её ближайшее повторение.</param>
public sealed record EventEdit(EditKind Kind, IReadOnlyList<CalendarEvent> Targets, bool IsSeries = false, EventPlan? After = null)
{
    public EditQuestion Question { get; init; }

    /// <summary>То же самое, но для всех повторений вместо одного или наоборот; null, если выбирать не из чего.</summary>
    public EventEdit? Other { get; init; }

    /// <summary>О правке прямо не сказано, она только угадана: «стоматолог — на пятницу». Может быть, речь и о новом событии.</summary>
    public bool IsGuess { get; init; }

    /// <summary>Скорее это новое событие, а о правке стоит лишь спросить рядом: «совещание на понедельник на 10», когда одно совещание уже записано.</summary>
    public bool IsUnlikely { get; init; }

    /// <summary>Места фразы, которые остров понял: с какого знака и до какого.</summary>
    public IReadOnlyList<(int From, int To)> Marks { get; init; } = [];
}
