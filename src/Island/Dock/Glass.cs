using System.Numerics;
using Island.Rendering;
using Windows.UI;
using Windows.UI.Composition;

namespace Island.Dock;

/// <summary>
/// Стекло, из которого сделаны панель и всё, что над ней открывается: размытое то, что за окном, поверх него чернота, а по краю тихая кромка.
/// Остров наверху остаётся чёрным: он притворяется краем экрана, а панель лежит на столе.
/// </summary>
static class Glass
{
    /// <summary>
    /// Насколько стекло темнее того, что за ним. Над обоями оно светлое, как на образце, а над окнами темнее: под ним бывает и белая страница, на которой белых значков не прочесть.
    /// Без размытия, если прозрачность в Windows выключена, просвечивать не должно ничего.
    /// </summary>
    const double Tint = 0.46, WindowTint = 0.74, SolidTint = 0.94;
    /// <summary>Меню лежит поверх карточки из такого же стекла и чуть темнее её.</summary>
    const double MenuDepth = 0.3;

    // На чёрном второстепенное писали серым. Под стеклом бывает что угодно, поэтому здесь те же слова белые, но полупрозрачные: светлеет фон — светлеют и они.
    public static readonly Color Soft = Palette.White(0.82), Quiet = Palette.White(0.6), Faint = Palette.White(0.34);
    /// <summary>Пройденная часть спокойной шкалы.</summary>
    public static readonly Color Level = Palette.White(0.5);
    /// <summary>То, что есть, но внимания не просит: полоска прокрутки, шкала программы без звука.</summary>
    public static readonly Color Still = Palette.White(0.28);
    /// <summary>Буквы в списке программ и слово, которое ещё рано нажимать: тише остальных, но найти их нужно.</summary>
    public static readonly Color Idle = Palette.White(0.45);
    /// <summary>Кромка меню поверх карточки: стекло на стекле, поэтому она чуть заметнее.</summary>
    static readonly Color s_menuEdge = Palette.White(0.13);

    public static Color ShadeOf(bool isTransparent, bool isOverWindow) => Black(!isTransparent ? SolidTint : isOverWindow ? WindowTint : Tint);

    /// <summary>Чернота меню поверх карточки с такой чернотой.</summary>
    public static Color ShadeOfMenu(bool isTransparent, bool isOverWindow) => Black(!isTransparent ? 1 : 1 - (1 - ShadeOf(true, isOverWindow).A / 255.0) * (1 - MenuDepth));

    static Color Black(double part) => Color.FromArgb((byte)(255 * part), 0, 0, 0);

    /// <summary>То, что за окном, размытое. Непрозрачности у предков такого стекла быть не должно: тогда его рисуют отдельно от всего и показывать ему нечего. Гасят само стекло.</summary>
    public static CompositionBrush CreateBackdrop(Compositor compositor) => compositor.CreateHostBackdropBrush();

    /// <summary>Кромка, которая меняет размер вместе с телом.</summary>
    /// <param name="radius">Выражение: радиус угла.</param>
    public static ShapeVisual CreateEdge(Painter painter, IShape shape, string radius)
    {
        float thickness = MathF.Max(1, MathF.Floor(painter.Scale)) / painter.Scale;
        var outline = painter.Compositor.CreateRoundedRectangleGeometry();
        outline.Offset = new(thickness / 2);
        shape.Bind(outline, "Size", $"s.Size - Vector2({thickness}, {thickness})");
        shape.Bind(outline, "CornerRadius", $"Vector2({radius} - {thickness / 2}, {radius} - {thickness / 2})");
        var edge = CreateLine(painter.Compositor, outline, Palette.GlassEdge, thickness);
        shape.Bind(edge, "Size", "s.Size");
        return edge;
    }

    /// <summary>Кромка кусочка стекла, который размера не меняет.</summary>
    public static ShapeVisual CreatePlateEdge(Painter painter, Vector2 size, float radius, bool isMenu)
    {
        float thickness = MathF.Max(1, MathF.Floor(painter.Scale)) / painter.Scale;
        var outline = painter.Compositor.CreateRoundedRectangleGeometry();
        (outline.Offset, outline.Size, outline.CornerRadius) = (new(thickness / 2), size - new Vector2(thickness), new(radius - thickness / 2));
        var edge = CreateLine(painter.Compositor, outline, isMenu ? s_menuEdge : Palette.GlassEdge, thickness);
        edge.Size = size;
        return edge;
    }

    static ShapeVisual CreateLine(Compositor compositor, CompositionGeometry outline, Color color, float thickness)
    {
        var line = compositor.CreateSpriteShape(outline);
        (line.StrokeBrush, line.StrokeThickness) = (compositor.CreateColorBrush(color), thickness);
        var edge = compositor.CreateShapeVisual();
        edge.Shapes.Add(line);
        return edge;
    }

    /// <summary>Обрезка по телу, у которого меняется размер.</summary>
    /// <param name="radius">Выражение: радиус угла.</param>
    public static RectangleClip CreateClip(Compositor compositor, IShape shape, string radius)
    {
        var clip = compositor.CreateRectangleClip();
        shape.Bind(clip, "Right", "s.Size.X");
        shape.Bind(clip, "Bottom", "s.Size.Y");
        // Радиусы анимируются только по осям и только под этими именами.
        foreach (string corner in (ReadOnlySpan<string>)["TopLeft", "TopRight", "BottomLeft", "BottomRight"])
            foreach (string axis in (ReadOnlySpan<string>)["X", "Y"])
                shape.Bind(clip, $"{corner}Radius{axis}", radius);
        return clip;
    }

    /// <summary>Слой во всё тело.</summary>
    public static SpriteVisual CreateFill(Compositor compositor, IShape shape, CompositionBrush? brush)
    {
        var sprite = compositor.CreateSpriteVisual();
        sprite.Brush = brush;
        shape.Bind(sprite, "Size", "s.Size");
        return sprite;
    }
}
