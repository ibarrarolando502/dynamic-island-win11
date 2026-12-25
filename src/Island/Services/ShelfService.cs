using Island.Core;
using Island.Core.Files;
using Island.Settings;
using Island.Shell;
using Windows.Win32;

namespace Island.Services;

/// <summary>Помнит только пути. Пока файлы не положили и не открыли, не трогает ни диск, ни картинки.</summary>
internal sealed class ShelfService(AppSettings settings, MessageLoop loop) : IShelfService, IDisposable
{
    const int PictureSize = 96;

    /// <summary>
    /// Если новые файлы не помещаются, полка не берёт ни одного: взятую часть легко принять за всё.
    /// Картинки полной полки занимают 1,8 МБ.
    /// </summary>
    public const int Capacity = 50;

    readonly HashSet<string> _checking = new(StringComparer.OrdinalIgnoreCase); // пути, которые сейчас проверяются в фоне
    IReadOnlyList<string> _moving = [];
    // Не меняется, а заменяется новым: прежний может держать интерфейс. Запись в реестре бывает и испорченной, а пустая строка вместо пути уронила бы проверку.
    ShelfItem[] _items = [.. settings.Shelf.Where(Path.IsPathFullyQualified).Select(Create)];
    bool _isOpened, _disposed;

    public IReadOnlyList<ShelfItem> Items => _items;
    public event Action? Changed;

    static ShelfItem Create(string path) => new(path, Path.GetFileName(path) is { Length: > 0 } name ? name : path, IsFolder: false, Icon: null);

    static bool IsSame(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    public void Load()
    {
        _isOpened = true;
        // Каждый диск проверяется отдельно, чтобы уснувший сервер не задержал остальные.
        foreach (var drive in _items.Where(item => _checking.Add(item.Path)).GroupBy(item => Path.GetPathRoot(item.Path)))
            Check([.. drive.Select(item => item.Path)]);
    }

    async void Check(string[] paths)
    {
        var found = await Task.Run(() => paths.ToDictionary(path => path, path =>
        {
            var presence = Look(path);
            // Путь от 260 знаков проводник отдаёт коротким, вида C:\PROGRA~1\1AAC~1.DOC. Настоящее имя знает только диск: GetFullPath спрашивает его, если в пути есть «~».
            return (Presence: presence, Name: presence is Presence.File or Presence.Folder ? Create(Path.GetFullPath(path)).Name : "");
        }, StringComparer.OrdinalIgnoreCase));
        if (_disposed) return;
        Presence PresenceOf(ShelfItem item) => found.TryGetValue(item.Path, out var at) ? at.Presence : Presence.Unknown;
        // Всё сразу, а не по файлу: удалить могли и целую папку, а каждое событие перерисовывает страницу.
        Keep(item => PresenceOf(item) != Presence.Gone || _moving.Any(path => IsSame(path, item.Path) || FileNames.IsInside(item.Path, path)));
        Replace(item => PresenceOf(item) is Presence.File or Presence.Folder ? item with { Name = found[item.Path].Name, IsFolder = PresenceOf(item) == Presence.Folder } : item);

        string[] bare = [.. _items.Where(item => item.Icon is null && PresenceOf(item) is Presence.File or Presence.Folder).Select(item => item.Path)];
        int next = 0;
        await foreach (var picture in ShellPicture.LoadAsync(bare, PictureSize))
        {
            if (_disposed) return;
            string path = bare[next++];
            Replace(item => IsSame(item.Path, path) ? item with { Icon = picture } : item);
        }
        _checking.ExceptWith(paths);
    }

    enum Presence { Gone, Unknown, File, Folder }

    static Presence Look(string path)
    {
        for (string? at = path; at is not null; at = Path.GetDirectoryName(at))
        {
            try
            {
                bool isFolder = File.GetAttributes(at).HasFlag(FileAttributes.Directory);
                // Нашлась только папка выше: путь обрывается на ссылке, которая ведёт на отключённый диск.
                return at != path ? Presence.Unknown : isFolder ? Presence.Folder : Presence.File;
            }
            catch (FileNotFoundException)
            {
                // Папка на месте, а файла в ней нет. Но под буквой съёмного диска могла оказаться другая флешка.
                return PInvoke.GetDriveType(Path.GetPathRoot(path)) is PInvoke.DRIVE_REMOVABLE or PInvoke.DRIVE_CDROM ? Presence.Unknown : Presence.Gone;
            }
            catch (DirectoryNotFoundException) { } // нет и папки: удалена она или отключён диск, видно уровнем выше
            // Сервер молчит, диск не готов или его вынули посреди вопроса, нет прав.
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException) { return Presence.Unknown; }
        }
        return Presence.Unknown; // нет самого диска
    }

    public bool Add(IReadOnlyList<string> paths)
    {
        // Чужая программа может вписать в список и не путь, например ::{20D04FE0-…} вместо «Этого компьютера».
        ShelfItem[] added = [.. paths.Where(Path.IsPathFullyQualified).Distinct(StringComparer.OrdinalIgnoreCase).Select(path => Array.Find(_items, item => IsSame(item.Path, path)) ?? Create(path))];
        if (added.Length == 0) return true;
        ShelfItem[] others = [.. _items.Except(added)];
        if (others.Length + added.Length > Capacity) return false;
        Save([.. others, .. added]);
        if (_isOpened) Load();
        return true;
    }

    public void Remove(IReadOnlyList<ShelfItem> items) => Keep(other => !items.Any(item => IsSame(item.Path, other.Path)));

    public void Expect(IReadOnlyList<string> moving) => _moving = moving;

    public void Follow(string from, string to)
    {
        if (!_items.Any(item => IsSame(item.Path, from) || FileNames.IsInside(item.Path, from))) return; // его уже убрали, или он переехал вместе со своей папкой
        ShelfItem? Place(ShelfItem item)
        {
            bool isIts = IsSame(item.Path, from);
            if (!isIts && !FileNames.IsInside(item.Path, from)) return IsSame(item.Path, to) ? null : item; // там лежал файл, который тоже был на полке: его заменили
            string place = to.Length == 0 || isIts ? to : to + item.Path[from.Length..];
            return place.Length > 0 ? item with { Path = place, Name = Create(place).Name } : null;
        }
        ShelfItem[] items = [.. _items.Select(Place).OfType<ShelfItem>()];
        if (!items.SequenceEqual(_items)) Save(items);
    }

    public void DragOut(IReadOnlyList<ShelfItem> items)
    {
        if (items.Count > 0) FileDrag.Run(items.Select(item => item.Path), [.. items.Select(item => item.Icon).OfType<Picture>().Take(3)], loop);
    }

    void Keep(Func<ShelfItem, bool> isKept)
    {
        ShelfItem[] items = [.. _items.Where(isKept)];
        if (items.Length < _items.Length) Save(items);
    }

    void Save(ShelfItem[] items)
    {
        _items = items;
        _checking.IntersectWith(items.Select(item => item.Path)); // убранный файл могут тут же вернуть, и тогда он проверяется заново
        settings.Shelf = [.. items.Select(item => item.Path)];
        Changed?.Invoke();
    }

    void Replace(Func<ShelfItem, ShelfItem> change)
    {
        ShelfItem[] items = [.. _items.Select(change)];
        if (items.SequenceEqual(_items)) return; // ничего нового, или файл уже убрали
        _items = items;
        Changed?.Invoke();
    }

    public void Open(ShelfItem item) => Explorer.Open(item.Path);

    public void Dispose() => _disposed = true;
}
