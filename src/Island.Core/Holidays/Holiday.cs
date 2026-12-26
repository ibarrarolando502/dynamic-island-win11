namespace Island.Core.Holidays;

[Flags]
public enum HolidayKind
{
    National = 0,
    /// <summary>Выходной не во всей стране.</summary>
    Regional = 1,
    /// <summary>Работают, но меньше обычного.</summary>
    Short = 2,
    /// <summary>Дата ещё может измениться: так бывает с праздниками по лунному календарю.</summary>
    Tentative = 4,
}

/// <summary>Официальный праздник или перенесённый выходной.</summary>
public sealed record Holiday(DateTime Day, string Name, HolidayKind Kind)
{
    /// <summary>Выходной во всей стране: такие дни в календаре красные.</summary>
    public bool IsDayOff => (Kind & (HolidayKind.Regional | HolidayKind.Short)) == 0;

    /// <summary>Что о нём стоит знать, кроме названия.</summary>
    public string Note =>
        (Kind.HasFlag(HolidayKind.Regional) ? L("Праздник, выходной не во всей стране", "Holiday, not a day off everywhere") : Kind.HasFlag(HolidayKind.Short) ? L("Праздник, сокращённый день", "Holiday, shorter working day") : L("Официальный праздник", "Public holiday"))
        + (Kind.HasFlag(HolidayKind.Tentative) ? L(", дата может измениться", ", the date may change") : "");
}
