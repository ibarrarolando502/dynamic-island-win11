namespace Island.Core.Dock;

/// <summary>Что это за устройство: по нему выбирают значок и решают, можно ли к нему подключиться отсюда.</summary>
public enum GadgetKind { Other, Headphones, Speaker, Mouse, Keyboard, Gamepad, Phone, Computer, Watch }

/// <summary>Устройство Bluetooth: своё, с которым компьютер уже знаком, или найденное рядом.</summary>
/// <param name="Battery">Заряд в процентах; null, если устройство о нём не говорит.</param>
/// <param name="CanConnect">Подключиться можно отсюда: так умеют те, у кого есть звук. Остальные подключаются сами, когда их включают.</param>
/// <param name="CanDisconnect">Отсюда можно и отключить. Мышь и клавиатуру нельзя: вернуть их было бы уже нечем.</param>
/// <param name="IsBusy">Подключается или отключается прямо сейчас.</param>
public sealed record Gadget(string Id, string Name, GadgetKind Kind, bool IsConnected = false, int? Battery = null, bool CanConnect = false, bool CanDisconnect = false, bool IsBusy = false);

public enum PairStage
{
    /// <summary>Знакомятся, спрашивать пока нечего.</summary>
    Waiting,
    /// <summary>На устройстве должен быть тот же код, и человек это подтверждает.</summary>
    Compare,
    /// <summary>Код набирают на самом устройстве: так знакомятся клавиатуры.</summary>
    Show,
    /// <summary>Код написан на устройстве или в его описании, и вводят его здесь.</summary>
    Enter,
    Failed,
    /// <summary>Познакомились: устройство теперь среди своих.</summary>
    Done,
}

/// <param name="Id">С каким устройством знакомятся.</param>
/// <param name="Code">Код, который показывают.</param>
public readonly record struct Pairing(string Id, PairStage Stage, string Code = "");

/// <summary>Устройства Bluetooth: свои и те, что нашлись рядом.</summary>
public interface IBluetoothService
{
    /// <summary>Свои: сначала подключённые. Пусто, пока о них не спрашивали.</summary>
    IReadOnlyList<Gadget> Items { get; }
    /// <summary>Windows уже ответила, и если устройств нет, то их нет действительно.</summary>
    bool IsReady { get; }
    /// <summary>Найденные рядом, с которыми ещё не знакомы. Пусто, пока их не ищут.</summary>
    IReadOnlyList<Gadget> Found { get; }
    /// <summary>null, если ни с кем сейчас не знакомятся.</summary>
    Pairing? Pairing { get; }
    event Action? Changed;

    /// <summary>Узнаёт своих один раз: на карточке написано, что подключено.</summary>
    void Load();
    /// <summary>Страницу открыли или закрыли. Пока она открыта, о переменах Windows сообщает сама.</summary>
    void Watch(bool isOn);
    /// <summary>Ищет новые устройства. Пока идёт поиск, звук в беспроводных наушниках может прерываться, поэтому он длится, только пока открыта его страница.</summary>
    void Search(bool isOn);

    void Connect(Gadget gadget);
    void Disconnect(Gadget gadget);
    void Forget(Gadget gadget);
    void Pair(Gadget gadget);
    /// <summary>Отвечает на вопрос о коде.</summary>
    /// <param name="code">Набранный код; пусто, если его лишь сверяли; null — отказ.</param>
    void Answer(string? code);
}

/// <summary>Как из того, что устройство говорит о себе, получается его вид.</summary>
public static class Gadgets
{
    /// <param name="categories">Как его называет сама Windows: «Input.Gaming», «Audio.Headphone».</param>
    /// <param name="major">Класс обычного Bluetooth; null, если его нет.</param>
    /// <param name="appearance">Вид у Bluetooth LE; null, если его нет.</param>
    public static GadgetKind KindOf(IEnumerable<string> categories, int? major, int? minor, int? appearance)
    {
        // Класс точнее: категория бывает и общей, «Audio», и чужой, если устройство умеет несколько дел сразу.
        var kind = major is { } its ? FromClass(its, minor ?? 0) : GadgetKind.Other;
        if (kind == GadgetKind.Other && appearance is { } look) kind = FromAppearance(look);
        return kind != GadgetKind.Other ? kind : categories.Select(FromCategory).FirstOrDefault(found => found != GadgetKind.Other);
    }

    /// <summary>Номера из описания Bluetooth: старшая часть класса и младшая.</summary>
    static GadgetKind FromClass(int major, int minor) => major switch
    {
        1 => GadgetKind.Computer,
        2 => GadgetKind.Phone,
        4 => minor switch { 1 or 2 or 6 => GadgetKind.Headphones, 5 or 7 or 8 or 10 => GadgetKind.Speaker, _ => GadgetKind.Other },
        5 => (minor & 0x0F) is 1 or 2 ? GadgetKind.Gamepad : (minor & 0x10) != 0 ? GadgetKind.Keyboard : (minor & 0x20) != 0 ? GadgetKind.Mouse : GadgetKind.Other,
        7 => minor == 1 ? GadgetKind.Watch : GadgetKind.Other,
        _ => GadgetKind.Other,
    };

    static GadgetKind FromAppearance(int look) => look switch
    {
        961 => GadgetKind.Keyboard,
        962 => GadgetKind.Mouse,
        963 or 964 => GadgetKind.Gamepad,
        _ => (look >> 6) switch { 1 => GadgetKind.Phone, 2 => GadgetKind.Computer, 3 => GadgetKind.Watch, 0x21 => GadgetKind.Speaker, 0x25 => GadgetKind.Headphones, _ => GadgetKind.Other },
    };

    static GadgetKind FromCategory(string category)
    {
        ReadOnlySpan<(string Word, GadgetKind Kind)> words =
        [
            ("Headphone", GadgetKind.Headphones), ("Headset", GadgetKind.Headphones), ("Speaker", GadgetKind.Speaker), ("Mouse", GadgetKind.Mouse), ("Keyboard", GadgetKind.Keyboard),
            ("Gaming", GadgetKind.Gamepad), ("Phone", GadgetKind.Phone), ("Computer", GadgetKind.Computer), ("Watch", GadgetKind.Watch),
        ];
        foreach (var (word, kind) in words) if (category.Contains(word, StringComparison.OrdinalIgnoreCase)) return kind;
        return GadgetKind.Other;
    }

    /// <summary>Подключённые первыми, дальше по имени. Пока страница открыта, строки не меняются местами: новые встают в конец своей части.</summary>
    /// <param name="order">Как они стояли в прошлый раз.</param>
    public static IReadOnlyList<Gadget> Arrange(IEnumerable<Gadget> items, IReadOnlyList<string> order)
    {
        var places = order.Select((id, i) => (id, i)).ToDictionary(its => its.id, its => its.i);
        return [.. items.OrderBy(its => places.GetValueOrDefault(its.Id, int.MaxValue)).ThenByDescending(its => its.IsConnected).ThenBy(its => its.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(its => its.Id, StringComparer.Ordinal)];
    }
}
