namespace Island.Core.Keys;

/// <summary>Значения те же, что у RegisterHotKey.</summary>
[Flags]
public enum KeyModifiers { None = 0, Alt = 1, Control = 2, Shift = 4, Windows = 8 }

/// <summary>Сочетание клавиш. Клавиша названа своим кодом Windows, поэтому от раскладки оно не зависит.</summary>
public readonly record struct KeyCombo(KeyModifiers Modifiers, int Key)
{
    static readonly (KeyModifiers Modifier, string Name)[] s_modifiers =
        [(KeyModifiers.Control, "Ctrl"), (KeyModifiers.Alt, "Alt"), (KeyModifiers.Shift, "Shift"), (KeyModifiers.Windows, "Win")];

    /// <summary>Как клавиша записана в реестре и как она названа на экране, см. <see cref="LabelOf"/>.</summary>
    static readonly (int Key, string Name, string Label)[] s_keys =
    [
        (0x08, "Backspace", "Backspace"), (0x09, "Tab", "Tab"), (0x0D, "Enter", "Enter"), (0x1B, "Esc", "Esc"), (0x20, "Space", "Пробел"),
        (0x21, "PageUp", "PgUp"), (0x22, "PageDown", "PgDn"), (0x23, "End", "End"), (0x24, "Home", "Home"),
        (0x25, "Left", "←"), (0x26, "Up", "↑"), (0x27, "Right", "→"), (0x28, "Down", "↓"), (0x2D, "Insert", "Ins"), (0x2E, "Delete", "Del"),
        (0x6A, "NumMultiply", "Num *"), (0x6B, "NumPlus", "Num +"), (0x6D, "NumMinus", "Num −"), (0x6E, "NumDecimal", "Num ."), (0x6F, "NumDivide", "Num /"),
        (0xAD, "VolumeMute", "Без звука"), (0xAE, "VolumeDown", "Тише"), (0xAF, "VolumeUp", "Громче"),
        (0xB0, "MediaNext", "След. трек"), (0xB1, "MediaPrevious", "Пред. трек"), (0xB2, "MediaStop", "Стоп"), (0xB3, "MediaPlay", "Пауза"),
        (0xBA, "Semicolon", ";"), (0xBB, "Equal", "="), (0xBC, "Comma", ","), (0xBD, "Minus", "-"), (0xBE, "Period", "."), (0xBF, "Slash", "/"),
        (0xC0, "Backquote", "`"), (0xDB, "BracketLeft", "["), (0xDC, "Backslash", "\\"), (0xDD, "BracketRight", "]"), (0xDE, "Quote", "'"),
    ];

    /// <summary>Можно ли отдать такое сочетание острову. Простая буква или Shift с буквой нужны, чтобы печатать, а у клавиш F1–F24 и у клавиш звука другого дела нет.</summary>
    public bool IsUsable => NameOf(Key, isLabel: false) is not null
        && ((Modifiers & ~KeyModifiers.Shift) != 0 || Key is >= 0x70 and <= 0x87 or >= 0xAD and <= 0xB3);

    /// <summary>По одной надписи на клавишу: «Ctrl», «Alt», «→».</summary>
    public IReadOnlyList<string> Labels => Describe(isLabel: true);

    /// <summary>Запись для реестра: «Ctrl+Alt+Right».</summary>
    public override string ToString() => string.Join('+', Describe(isLabel: false));

    /// <returns>null, если это не сочетание клавиш.</returns>
    public static KeyCombo? Parse(string text)
    {
        var modifiers = KeyModifiers.None;
        string[] names = text.Split('+', StringSplitOptions.TrimEntries);
        foreach (string name in names[..^1])
        {
            int at = Array.FindIndex(s_modifiers, known => known.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (at < 0) return null;
            modifiers |= s_modifiers[at].Modifier;
        }
        for (int key = 1; key < 0xFF; key++)
            if (NameOf(key, isLabel: false) is { } name && name.Equals(names[^1], StringComparison.OrdinalIgnoreCase)) return new(modifiers, key);
        return null;
    }

    List<string> Describe(bool isLabel)
    {
        var parts = new List<string>();
        foreach (var (modifier, name) in s_modifiers)
            if ((Modifiers & modifier) != 0) parts.Add(name);
        parts.Add(NameOf(Key, isLabel) ?? $"{Key}");
        return parts;
    }

    static string? NameOf(int key, bool isLabel) => key switch
    {
        >= '0' and <= '9' or >= 'A' and <= 'Z' => $"{(char)key}",
        >= 0x60 and <= 0x69 => isLabel ? $"Num {key - 0x60}" : $"Num{key - 0x60}",
        >= 0x70 and <= 0x87 => $"F{key - 0x6F}",
        _ => Array.Find(s_keys, known => known.Key == key) is { Name: not null } its ? isLabel ? LabelOf(its) : its.Name : null,
    };

    static string LabelOf((int Key, string Name, string Label) its) => !IsEnglish ? its.Label : its.Key switch
    {
        0x20 => "Space", 0xAD => "Mute", 0xAE => "Vol −", 0xAF => "Vol +", 0xB0 => "Next track", 0xB1 => "Prev track", 0xB2 => "Stop", 0xB3 => "Play",
        _ => its.Label,
    };
}
