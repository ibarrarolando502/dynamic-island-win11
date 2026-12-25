using System.Text;
using Island.Core;

namespace Island.Services;

/// <summary>Отмеченные треки в обычном текстовом файле, по строке на каждый: его можно открыть, поправить и унести с собой.</summary>
sealed class Favorites : IFavorites
{
    static readonly string s_file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Program.Name, "Любимые треки.txt");

    Favorite[]? _items; // null, пока файл ни разу не прочитан

    public IReadOnlyList<Favorite> Items => (_items ??= Read()) ?? [];

    public void Reload() => _items = Read() ?? _items; // файл держит другая программа: остаётся то, что помнится

    public bool? Toggle(Favorite track)
    {
        Reload();
        if (_items is null) return null; // что в файле, так и не известно: запись стёрла бы весь список
        bool isNew = !Items.Contains(track);
        Save(isNew ? [track, .. Items] : [.. Items.Where(item => item != track)]);
        return isNew;
    }

    public void Remove(Favorite track)
    {
        Reload();
        if (Items.Contains(track)) Save([.. Items.Where(item => item != track)]);
    }

    void Save(Favorite[] items)
    {
        _items = items;
        try
        {
            string fresh = s_file + ".new";
            Directory.CreateDirectory(Path.GetDirectoryName(s_file)!);
            File.WriteAllLines(fresh, items.Reverse().Select(item => item.ToString()), Encoding.UTF8);
            File.Move(fresh, s_file, overwrite: true); // если питание пропадёт посреди записи, останется прежний файл
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // до перезапуска звёздочка всё равно помнится
    }

    public void OpenFile() => Explorer.Open(s_file);

    /// <summary>В файле новые внизу, как в любом списке, который дописывают, а здесь первыми.</summary>
    /// <returns>null, если файл есть, но прочитать его не вышло.</returns>
    static Favorite[]? Read()
    {
        try { return [.. File.ReadAllLines(s_file, Encoding.UTF8).Select(Favorite.Parse).OfType<Favorite>().Reverse().Distinct()]; }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return []; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
