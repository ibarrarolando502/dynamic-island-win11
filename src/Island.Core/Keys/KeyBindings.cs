namespace Island.Core.Keys;

/// <summary>Всё, что остров умеет делать по клавишам. Имена хранятся в реестре: переименованное действие забыло бы свои клавиши.</summary>
public enum IslandAction
{
    Player, Calendar, NewEvent, Timer, Files, System,
    PlayPause, NextTrack, PreviousTrack,
    VolumeUp, VolumeDown, Mute, SoundDevice, Microphone, BrightnessUp, BrightnessDown,
    ToggleIsland,
    Notifications,
    Favorites,
}

public enum ActionGroup { Cards, Music, Levels, Island }

/// <param name="Name">Как действие названо в настройках.</param>
public sealed record ActionInfo(IslandAction Action, ActionGroup Group, string Name, KeyCombo? Default)
{
    const KeyModifiers Usual = KeyModifiers.Control | KeyModifiers.Alt;

    /// <summary>В том порядке, в котором они стоят в настройках.</summary>
    public static IReadOnlyList<ActionInfo> All { get; } =
    [
        new(IslandAction.Player, ActionGroup.Cards, "Плеер", new(Usual, 'P')),
        new(IslandAction.Calendar, ActionGroup.Cards, "Календарь", new(Usual, 'C')),
        new(IslandAction.NewEvent, ActionGroup.Cards, "Новое событие", new(Usual, 'N')),
        new(IslandAction.Timer, ActionGroup.Cards, "Таймер", new(Usual, 'T')),
        new(IslandAction.Files, ActionGroup.Cards, "Файлы", new(Usual, 'F')),
        new(IslandAction.Notifications, ActionGroup.Cards, "Уведомления", new(Usual, 'U')),
        new(IslandAction.Favorites, ActionGroup.Cards, "Любимые треки", new(Usual, 'L')),
        new(IslandAction.System, ActionGroup.Cards, "Показатели компьютера", new(Usual, 'S')),
        new(IslandAction.PlayPause, ActionGroup.Music, "Играть или пауза", new(Usual, 0x0D)),
        new(IslandAction.NextTrack, ActionGroup.Music, "Следующий трек", new(Usual, 0x27)),
        new(IslandAction.PreviousTrack, ActionGroup.Music, "Предыдущий трек", new(Usual, 0x25)),
        new(IslandAction.VolumeUp, ActionGroup.Levels, "Громче", new(Usual, 0x26)),
        new(IslandAction.VolumeDown, ActionGroup.Levels, "Тише", new(Usual, 0x28)),
        new(IslandAction.Mute, ActionGroup.Levels, "Выключить звук", null),
        new(IslandAction.SoundDevice, ActionGroup.Levels, "Другое устройство звука", new(Usual, 'O')),
        new(IslandAction.Microphone, ActionGroup.Levels, "Выключить микрофон", new(Usual, 'K')),
        new(IslandAction.BrightnessUp, ActionGroup.Levels, "Ярче", new(Usual, 0x21)),
        new(IslandAction.BrightnessDown, ActionGroup.Levels, "Темнее", new(Usual, 0x22)),
        new(IslandAction.ToggleIsland, ActionGroup.Island, "Спрятать или показать остров", new(Usual, 'H')),
    ];

    public static string NameOf(ActionGroup group) => group switch
    {
        ActionGroup.Cards => "Открыть",
        ActionGroup.Music => "Музыка",
        ActionGroup.Levels => "Звук и яркость",
        _ => "Остров",
    };
}

/// <summary>Какие клавиши к чему привязаны. Не меняется: правка даёт новый набор.</summary>
public sealed class KeyBindings
{
    readonly Dictionary<IslandAction, KeyCombo?> _combos;

    KeyBindings(Dictionary<IslandAction, KeyCombo?> combos) => _combos = combos;

    public static KeyBindings Default { get; } = new(ActionInfo.All.ToDictionary(info => info.Action, info => info.Default));

    /// <summary>null, если клавиш у действия нет.</summary>
    public KeyCombo? this[IslandAction action] => _combos[action];

    /// <summary>Какому действию принадлежит сочетание.</summary>
    public IslandAction? OwnerOf(KeyCombo combo)
    {
        foreach (var (action, its) in _combos)
            if (its == combo) return action;
        return null;
    }

    /// <summary>Привязывает сочетание к действию. У другого действия оно при этом пропадает: одно нажатие двух дел не делает.</summary>
    public KeyBindings With(IslandAction action, KeyCombo? combo)
    {
        var combos = new Dictionary<IslandAction, KeyCombo?>(_combos);
        if (combo is { } its && OwnerOf(its) is { } owner) combos[owner] = null;
        combos[action] = combo;
        return new(combos);
    }

    /// <summary>Записаны только отличия от исходных: новое исходное сочетание достанется и тем, кто клавиш не менял. «Mute=» значит, что клавиши сняли.</summary>
    public string[] Write() => [.. ActionInfo.All.Where(info => _combos[info.Action] != info.Default).Select(info => $"{info.Action}={_combos[info.Action]}")];

    /// <summary>Непонятные строки пропускает: их могла записать другая версия.</summary>
    public static KeyBindings Read(IEnumerable<string> lines)
    {
        var bindings = Default;
        foreach (string line in lines)
        {
            if (line.Split('=', 2) is not [var name, var text] || !Enum.TryParse(name, out IslandAction action) || !Enum.IsDefined(action)) continue;
            if (text.Length == 0) bindings = bindings.With(action, null);
            else if (KeyCombo.Parse(text) is { IsUsable: true } combo) bindings = bindings.With(action, combo);
        }
        return bindings;
    }
}
