namespace Island.Core.Dock;

/// <summary>Кнопки самой панели между «Пуском» и программами, слева направо. Какие из них видны, выбирают в настройках.</summary>
public enum DockButton { Search, TaskView, Widgets }

/// <summary>Размеры панели в логических пикселях. Сняты с образца, на котором она нарисована один к одному.</summary>
public static class DockLayout
{
    public const float Height = 48;
    /// <summary>Просвет между панелью и краем экрана. «Пуск» встаёт над панелью Windows той же высоты, и с этим просветом наша кончается как раз под ним.</summary>
    public const float Gap = 8;
    public const float IconSize = 24;
    /// <summary>Место одной программы и насколько его можно сжать, когда их слишком много.</summary>
    public const float Cell = 46, NarrowCell = 32;
    /// <summary>Середины «Пуска» и первой кнопки за ним; остальные стоят дальше тем же шагом, что и программы.</summary>
    public const float Start = 33;
    const float FirstButton = 82, AfterButton = 24;
    /// <summary>Просветы по обе стороны от черты между программами и часами.</summary>
    const float BeforeLine = 17, AfterLine = 36;
    /// <summary>Шаг значков состояния, от них до часов и от часов до края.</summary>
    const float Step = 27, ToClock = 26, Side = 16;

    /// <summary>Середина кнопки панели.</summary>
    /// <param name="index">Которая она из видимых.</param>
    public static float ButtonAt(int index) => FirstButton + index * Cell;

    /// <summary>Где начинаются программы. Без кнопок первая из них встаёт туда, где стояла бы кнопка.</summary>
    /// <param name="buttons">Сколько кнопок видно.</param>
    public static float AppsAt(int buttons) => buttons == 0 ? FirstButton - Cell / 2 : ButtonAt(buttons - 1) + AfterButton;

    /// <summary>Ширина правой части, от черты до края панели.</summary>
    /// <param name="glyphs">Сколько в ней значков.</param>
    /// <param name="clock">Ширина часов.</param>
    public static float SideWidth(int glyphs, float clock) => AfterLine + Step * (glyphs - 1) + ToClock + clock + Side;

    /// <summary>Середина значка состояния, считая от черты.</summary>
    public static float GlyphAt(int index) => AfterLine + Step * index;

    /// <summary>Где начинаются часы, считая от черты.</summary>
    public static float ClockAt(int glyphs) => AfterLine + Step * (glyphs - 1) + ToClock;

    /// <summary>Сколько места достаётся каждой программе. Если экран узкий, а программ много, они встают плотнее.</summary>
    /// <param name="left">Где программы начинаются, см. <see cref="AppsAt"/>.</param>
    /// <param name="room">Самая большая ширина панели.</param>
    public static float CellFor(int apps, float left, float side, float room) => apps == 0 ? Cell : Math.Clamp(MathF.Floor((room - left - BeforeLine - side) / apps), NarrowCell, Cell);

    /// <summary>Сколько программ помещается, даже если сжать их до предела.</summary>
    public static int Capacity(float left, float side, float room) => Math.Max(1, (int)((room - left - BeforeLine - side) / NarrowCell));

    /// <summary>Где проходит черта.</summary>
    public static float LineAt(int apps, float left, float cell) => left + apps * cell + BeforeLine;

    /// <summary>Над каким по счёту местом значок, который несут.</summary>
    /// <param name="middle">Его середина.</param>
    public static int PlaceAt(float middle, float left, float cell, int apps) => Math.Clamp((int)MathF.Floor((middle - left) / cell), 0, Math.Max(0, apps - 1));
}
