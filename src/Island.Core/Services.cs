namespace Island.Core;

// Договор между интерфейсом и системой. Реализаций две: настоящая (Services) и демонстрационная (--demo).
// Службы создаются в потоке интерфейса, все события приходят в нём же и только тогда, когда значение действительно изменилось.

public interface IMediaService
{
    /// <summary>null, если ни один плеер не открыт.</summary>
    MediaSnapshot? Current { get; }
    event Action? Changed;

    void TogglePlayPause();
    void Next();
    void Previous();
    void Seek(TimeSpan position);
    /// <summary>Включает повтор трека или выключает. Что именно, говорит тот, кто просит: пока трек сменяется, на экране ещё прежний, и «наоборот» значило бы не то, что он видит.</summary>
    void SetRepeat(bool isOn);
    /// <summary>Трек повторяет сам остров, а не плеер: закрыть остров — и повтор кончится.</summary>
    bool IsLooping { get; }
}

public interface IVolumeService
{
    /// <summary>Громкость основного устройства вывода, 0..1.</summary>
    float Level { get; }
    bool IsMuted { get; }

    /// <summary>Громкость или отключение звука изменились. Смена самого устройства событием не считается.</summary>
    event Action? Changed;
    /// <summary>Звук идёт через другое устройство, и громкость у него своя. Никто её не менял, и сообщать о ней незачем, а обновить там, где она и так видна, нужно.</summary>
    event Action? DeviceChanged;

    /// <summary>Ставит громкость 0..1 и включает звук, если он был выключен. Новое значение придёт событием.</summary>
    void SetLevel(float level);
    /// <summary>Прибавляет или убавляет, как клавиши громкости: прибавка заодно включает звук.</summary>
    void Step(float by);
    /// <summary>Выключает звук или включает его с прежней громкостью.</summary>
    void ToggleMute();
}

/// <summary>Громкость программы, из которой идёт музыка. Windows ведёт её отдельно от общей, и видно её в микшере громкости.</summary>
public interface IPlayerVolume
{
    /// <summary>Место на такой же шкале, как у общей громкости, 0..1; null, если в прошлый раз звука этой программы не нашлось.</summary>
    float? Level { get; }
    bool IsMuted { get; }

    /// <summary>Ответ на <see cref="Step"/>. Приходит и на краю шкалы, где менять уже нечего.</summary>
    event Action? Answered;

    /// <summary>Прибавляет или убавляет, не трогая ни общей громкости, ни других программ: прибавка заодно включает звук.</summary>
    /// <param name="media">Что играет: по нему узнаётся и программа.</param>
    void Step(MediaSnapshot media, float by);
}

public enum SoundDeviceKind { Speakers, Headphones, Monitor, Laptop }

/// <param name="Name">Полное имя, какое пишет Windows: «Динамики (Realtek(R) Audio)».</param>
public sealed record SoundDevice(string Id, string Name, SoundDeviceKind Kind)
{
    /// <summary>
    /// Что это и чьё. «Динамиками» Windows зовёт и колонки, и выходы, в которых тишина, поэтому различить их можно только по второму.
    /// Скобки бывают и внутри скобок, поэтому ищется та, которую закрывает последняя.
    /// </summary>
    public (string What, string Whose) Parts
    {
        get
        {
            string name = Name.Trim();
            if (!name.EndsWith(')')) return (name, "");
            for (int at = name.Length - 1, depth = 0; at > 0; at--)
            {
                depth += name[at] switch { ')' => 1, '(' => -1, _ => 0 };
                if (depth == 0) return (name[..at].TrimEnd(), name[(at + 1)..^1].Trim());
            }
            return (name, "");
        }
    }
}

/// <summary>Куда идёт звук.</summary>
public interface ISoundDevices
{
    /// <summary>null, пока о нём не спрашивали или если устройств нет.</summary>
    SoundDevice? Current { get; }
    /// <summary>Все, на которые звук можно перевести, в том же порядке, что и у Windows.</summary>
    IReadOnlyList<SoundDevice> Items { get; }
    bool CanSwitch { get; }
    event Action? Changed;

    /// <summary>Узнаёт, какие устройства есть сейчас. Вызывается, когда открывают плеер.</summary>
    void Load();
    /// <summary>Переводит звук на следующее устройство по кругу.</summary>
    void Next();
    /// <summary>Переводит звук на это устройство.</summary>
    void Choose(SoundDevice device);
    /// <summary>Запоминает, наушники ли это на самом деле: от колонок Windows отличает их не всегда, а догадка острова могла и не оправдаться.</summary>
    void Mark(SoundDevice device, bool isHeadphones);
}

/// <summary>Сохранённые треки. Отдать своё «нравится» плееры Windows не умеют, поэтому список ведёт сам остров.</summary>
public interface IFavorites
{
    /// <summary>Новые первыми.</summary>
    IReadOnlyList<Favorite> Items { get; }

    /// <summary>Отмечает трек или снимает отметку.</summary>
    /// <returns>true, если он теперь в списке; null, если список держит другая программа и записать в него нельзя.</returns>
    bool? Toggle(Favorite track);
    /// <summary>Снимает отметку. Если её уже нет, ничего не меняет.</summary>
    void Remove(Favorite track);

    /// <summary>Читает список заново: его могли поправить руками. Вызывается, когда его открывают.</summary>
    void Reload();

    /// <summary>Открывает весь список в обычном редакторе.</summary>
    void OpenFile();
}

/// <summary>Отмеченный трек. В файле это строка «Исполнитель — Название».</summary>
public sealed record Favorite(string Title, string Artist)
{
    const string Dash = " — ";

    /// <summary>
    /// Как трек назвал сам плеер, но без переводов строк и сразу таким, каким он прочтётся из файла: у трека без исполнителя тире бывает в самом названии,
    /// и иначе записанный трек не узнал бы сам себя.
    /// </summary>
    public static Favorite Of(MediaSnapshot media)
    {
        var track = new Favorite(media.Title.ReplaceLineEndings(" ").Trim(), media.Artist.ReplaceLineEndings(" ").Trim());
        return Parse(track.ToString()) ?? track;
    }

    public override string ToString() => Artist.Length > 0 ? Artist + Dash + Title : Title;

    /// <returns>null для пустой строки.</returns>
    public static Favorite? Parse(string line)
    {
        line = line.Trim();
        int at = line.IndexOf(Dash, StringComparison.Ordinal);
        return line.Length == 0 ? null : at > 0 ? new(line[(at + Dash.Length)..], line[..at]) : new(line, "");
    }
}

/// <summary>Яркость одного экрана: того, на котором живёт остров, или того, на котором стоит панель задач.</summary>
public interface IBrightnessService
{
    /// <summary>0..1 или null, если экран не даёт её узнать.</summary>
    float? Level { get; }

    /// <summary>Яркость изменилась: клавишами ноутбука или через <see cref="SetLevel"/>. Ответ на <see cref="Load"/> сюда не входит.</summary>
    event Action? Changed;

    /// <summary>Экран ответил на <see cref="Load"/> или так и промолчал: тогда <see cref="Level"/> равен null.</summary>
    event Action? Loaded;

    /// <summary>Узнаёт текущую яркость. Внешний монитор отвечает долго и сам об изменениях не сообщает, поэтому его спрашивают, только когда это нужно.</summary>
    void Load();

    /// <summary>Ставит яркость 0..1. Пока ползунок ведут мышью, вызывается десятки раз в секунду.</summary>
    void SetLevel(float level);
}

public interface IMicrophoneService
{
    bool IsAvailable { get; }
    bool IsMuted { get; }
    event Action? Changed;

    void ToggleMute();
}

public readonly record struct PowerStatus(int Percent, bool IsPluggedIn);

public interface IPowerService
{
    /// <summary>null, если батареи нет.</summary>
    PowerStatus? Status { get; }
    event Action? Changed;

    /// <summary>Windows погасила экран.</summary>
    event Action? ScreenTurnedOff;
}

/// <summary>Уровни звука для визуализатора. Между Start и Stop вызывается Read около 60 раз в секунду.</summary>
public interface ISpectrumSource
{
    void Start();
    void Stop();

    /// <summary>Заполняет уровни полос от низких частот к высоким, 0..1, уже сглаженные.</summary>
    void Read(Span<float> levels);
}

public interface ISystemActions
{
    /// <summary>Экран заблокирован, и острова на нём никто не видит.</summary>
    bool IsLocked { get; }

    /// <summary>Открывает настройки острова: это отдельное окно со своим процессом.</summary>
    /// <param name="ofTaskbar">Сразу страницу панели задач.</param>
    void OpenSettings(bool ofTaskbar = false);

    /// <summary>Ищет трек на YouTube в обычном браузере.</summary>
    void Search(string track);
}
