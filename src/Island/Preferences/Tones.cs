using Windows.UI;

namespace Island.Preferences;

/// <summary>Серые окна настроек: чёрный фон, на нём группы строк, на них клавиши.</summary>
static class Tones
{
    public static readonly Color Group = Grey(0x16), GroupLit = Grey(0x1F);
    /// <summary>Черта между строками и клавиша.</summary>
    public static readonly Color Line = Grey(0x26), Cap = Line, CapLit = Grey(0x33);
    /// <summary>Выбранная часть переключателя страниц.</summary>
    public static readonly Color Chosen = Grey(0x33);
    public static readonly Color Quiet = Color.FromArgb(255, 0x7A, 0x7A, 0x7E);

    static Color Grey(byte level) => Color.FromArgb(255, level, level, level);
}
