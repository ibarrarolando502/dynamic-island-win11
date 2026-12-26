using System.Text;

namespace Island.Core;

/// <summary>
/// История уведомлений. Windows помнит только те, до которых ещё не дошли руки, а мессенджеры убирают свои, едва их прочтут,
/// поэтому последние остров хранит сам. Новые первыми. Фотографии отправителей лежат вместе с ними: браузер стирает свои через несколько секунд.
/// А значков программ здесь нет, их находят заново, когда историю открывают.
/// </summary>
public sealed class NotificationHistory
{
    public const int Capacity = 50;
    public static readonly TimeSpan Age = TimeSpan.FromDays(7);
    /// <summary>Фотография весит почти десять килобайт. Одинаковые хранятся один раз, а разных бывает не больше этого: у старых сообщений останется значок программы.</summary>
    public const int MaxFaces = 20;
    /// <summary>Одно и то же за столько времени — это одно сообщение, которое программа обновляет: например, ход загрузки.</summary>
    static readonly TimeSpan Echo = TimeSpan.FromMinutes(1);
    /// <summary>Столько времени одинаковый отправитель — почти наверняка один и тот же чат.</summary>
    static readonly TimeSpan Burst = TimeSpan.FromMinutes(10);
    /// <summary>В прежнем, втором виде файла не было чатов и профилей браузера.</summary>
    const int Format = 3, OldFormat = 2, MaxText = 2000;

    List<AppNotification> _items = [];

    public IReadOnlyList<AppNotification> Items => _items;

    /// <summary>
    /// То же ли это сообщение. Одного номера мало: у прочитанного из файла его нет, а после перезагрузки Windows может дать тот же другому. Но когда номера есть у обоих,
    /// они различают сообщения, пришедшие разом.
    /// </summary>
    public static bool IsSame(AppNotification a, AppNotification b) => a.Time == b.Time && a.AppId == b.AppId && a.Title == b.Title && (a.Id == b.Id || a.Id == 0 || b.Id == 0);

    /// <summary>Программа повторила то же самое. А «Привет» от двух тёзок — это два сообщения.</summary>
    public static bool IsEcho(AppNotification a, AppNotification b) => a.AppId == b.AppId && a.Title == b.Title && a.Text == b.Text && (a.Time - b.Time).Duration() < Echo && ToastChat.MayBeSame(a.Chat, b.Chat);

    /// <summary>Пишет тот же человек: новое сообщение продолжает прежнее.</summary>
    public static bool IsSameChat(AppNotification a, AppNotification b) =>
        a.Title.Length > 0 && a.Title == b.Title && a.AppId == b.AppId && (a.Link == b.Link || a.Link.Length == 0 || b.Link.Length == 0);

    /// <summary>Добавляет новые сообщения, а у известных обновляет то, что узналось позже: сайт, чат и фотографию.</summary>
    /// <returns>true, если что-нибудь изменилось.</returns>
    public bool Merge(IEnumerable<AppNotification> fresh, DateTime now)
    {
        var before = _items;
        _items = [.. before];
        foreach (var item in fresh.Select(item => item with { Icon = null, IsReady = true }))
        {
            int at = _items.FindIndex(known => IsSame(known, item) && known.Text == item.Text);
            if (at < 0) at = _items.FindIndex(known => IsSame(known, item)); // текст программа могла поправить
            if (at < 0) _items.Add(item);
            else _items[at] = item with { Link = item.Link.Length > 0 ? item.Link : _items[at].Link, Face = item.Face ?? _items[at].Face, Chat = item.Chat.Length > 0 ? item.Chat : _items[at].Chat, Profile = item.Profile.Length > 0 ? item.Profile : _items[at].Profile }; // узнанное однажды не забывается: после перезапуска спросить уже не у кого
        }
        var kept = new List<AppNotification>();
        foreach (var item in _items.Where(item => now - item.Time <= Age).OrderByDescending(item => item.Time))
            if (kept.Count < Capacity && !kept.Exists(newer => IsEcho(newer, item) && newer.Chat.Length > 0 == item.Chat.Length > 0)) kept.Add(item); // из повторов остаётся последний. А чей чат ещё не узнали, тот, может быть, и не повтор: решится, когда узнают
        _items = kept;
        Share();
        return !_items.SequenceEqual(before);
    }

    /// <summary>
    /// Что об отправителе известно по истории: из самого этого сообщения, а если его там нет, из недавнего от того же человека.
    /// Мессенджер может убрать своё так быстро, что спросить о нём уже не у кого.
    /// </summary>
    public AppNotification? Recall(AppNotification item)
    {
        var told = _items.Where(known => known.Link.Length > 0 || known.Face is not null);
        return told.FirstOrDefault(known => IsSame(known, item)) ?? told.FirstOrDefault(known => IsSameChat(known, item) && (known.Time - item.Time).Duration() < Burst);
    }

    /// <summary>О сообщении узнали всё, что можно. До этого лицо, сайт и чат могли быть догадкой, и она забывается.</summary>
    /// <returns>true, если что-нибудь изменилось.</returns>
    public bool Settle(AppNotification item)
    {
        int at = _items.FindIndex(known => IsSame(known, item));
        if (at < 0 || _items[at].Link == item.Link && _items[at].Face == item.Face && _items[at].Chat == item.Chat && _items[at].Profile == item.Profile) return false;
        _items[at] = _items[at] with { Link = item.Link, Face = item.Face, Chat = item.Chat, Profile = item.Profile };
        return true;
    }

    /// <summary>Одному отправителю хватит одной фотографии, сколько бы он ни написал.</summary>
    void Share()
    {
        var faces = new List<Picture>();
        for (int i = 0; i < _items.Count; i++)
        {
            if (_items[i].Face is not { } face) continue;
            var same = faces.Find(face.IsSame);
            if (same is null && faces.Count < MaxFaces) faces.Add(same = face);
            if (!ReferenceEquals(same, face)) _items[i] = _items[i] with { Face = same };
        }
    }

    public bool Remove(AppNotification item) => _items.RemoveAll(known => IsSame(known, item) && (known.Text == item.Text || known.Id != 0 && known.Id == item.Id)) > 0;

    public void Clear() => _items = [];

    // ---- Файл ----

    public byte[] Write()
    {
        using var memory = new MemoryStream();
        using (var writer = new BinaryWriter(memory, Encoding.UTF8))
        {
            Picture[] faces = [.. _items.Select(item => item.Face).OfType<Picture>().Distinct(ReferenceEqualityComparer.Instance).Cast<Picture>()];
            writer.Write(Format);
            writer.Write(faces.Length);
            foreach (var face in faces)
            {
                writer.Write(face.Size);
                writer.Write(face.Pixels);
            }
            writer.Write(_items.Count);
            foreach (var item in _items)
            {
                writer.Write(item.Time.Ticks);
                foreach (string text in (ReadOnlySpan<string>)[item.App, item.Title, item.Text, item.AppId, item.Link, item.Chat, item.Profile]) writer.Write(text.Length > MaxText ? text[..MaxText] : text);
                writer.Write(item.Face is { } its ? Array.FindIndex(faces, known => ReferenceEquals(known, its)) : -1);
            }
        }
        return memory.ToArray();
    }

    /// <summary>Читает записанное раньше. Повреждённый файл — не беда, история просто начнётся заново.</summary>
    /// <returns>null, если прочесть его не вышло.</returns>
    public static NotificationHistory? Read(byte[] data)
    {
        try
        {
            using var reader = new BinaryReader(new MemoryStream(data), Encoding.UTF8);
            int format = reader.ReadInt32();
            if (format is not (Format or OldFormat)) return null;
            var faces = new Picture[Count(MaxFaces)];
            for (int i = 0; i < faces.Length; i++)
            {
                int size = Count(256);
                byte[] pixels = reader.ReadBytes(size * size * 4);
                if (pixels.Length < size * size * 4) return null;
                faces[i] = new(pixels, size);
            }
            var history = new NotificationHistory();
            for (int left = Count(Capacity); left > 0; left--)
            {
                var time = new DateTime(reader.ReadInt64(), DateTimeKind.Utc);
                string app = reader.ReadString(), title = reader.ReadString(), text = reader.ReadString(), appId = reader.ReadString(), link = reader.ReadString(), chat = format == OldFormat ? "" : reader.ReadString(), profile = format == OldFormat ? "" : reader.ReadString();
                int face = reader.ReadInt32();
                history._items.Add(new(0, app, title, text, time, null, appId, link, face < 0 ? null : faces[face], Chat: chat, Profile: profile)); // номер ноль: в центре уведомлений его, возможно, уже нет
            }
            return history;

            int Count(int most) => reader.ReadInt32() is var value && value >= 0 && value <= most ? value : throw new FormatException();
        }
        catch (Exception e) when (e is IOException or FormatException or ArgumentException or IndexOutOfRangeException) { return null; }
    }
}
