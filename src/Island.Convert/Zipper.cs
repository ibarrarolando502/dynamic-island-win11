using System.IO.Compression;
using System.Text;
using Island.Core.Files;

namespace Island.Convert;

/// <summary>Складывает файлы и папки в один ZIP. Вложенные папки остаются папками, даже пустые.</summary>
public static class Zipper
{
    /// <summary>Уже сжатое второй раз не ужать: только время уйдёт.</summary>
    static readonly HashSet<string> s_packed = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".7z", ".rar", ".gz", ".bz2", ".xz", ".zst", ".cab", ".jpg", ".jpeg", ".png", ".webp", ".heic", ".avif", ".gif", ".mp3", ".m4a", ".aac", ".ogg", ".opus", ".flac", ".wma",
        ".mp4", ".mov", ".mkv", ".avi", ".webm", ".wmv", ".m4v", ".docx", ".xlsx", ".pptx", ".odt", ".ods", ".epub", ".apk", ".jar", ".msix", ".nupkg",
    };

    readonly record struct Item(string Path, string Name, long Length, bool IsFolder);

    /// <param name="report">Доля готового и файл, до которого дошло дело.</param>
    public static void Pack(IReadOnlyList<string> paths, Stream target, Action<double, string> report, CancellationToken cancel)
    {
        var items = new List<Item>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string path in paths)
        {
            // Из разных папок могли собраться файлы с одинаковыми именами.
            string name = FileNames.Free(FileNames.NameOf(path), taken => names.Contains(taken));
            names.Add(name);
            Collect(path, name, items, cancel);
        }

        double total = Math.Max(1, items.Sum(item => (double)item.Length + 1)), done = 0; // пустые файлы и папки тоже дело
        using var zip = new ZipArchive(target, ZipArchiveMode.Create, leaveOpen: true, Encoding.UTF8);
        var buffer = new byte[1 << 18];
        foreach (var item in items)
        {
            cancel.ThrowIfCancellationRequested();
            report(done / total, FileNames.NameOf(item.Path));
            var entry = zip.CreateEntry(item.IsFolder ? item.Name + "/" : item.Name, s_packed.Contains(Path.GetExtension(item.Path)) ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
            entry.LastWriteTime = TimeOf(item);
            if (!item.IsFolder)
            {
                using var source = Reading(item.Path, () => Files.OpenRead(item.Path));
                using var output = entry.Open();
                long copied = 0;
                for (int count; (count = Reading(item.Path, () => source.Read(buffer))) > 0;)
                {
                    cancel.ThrowIfCancellationRequested();
                    output.Write(buffer, 0, count);
                    copied += count;
                    report((done + Math.Min(copied, item.Length)) / total, FileNames.NameOf(item.Path));
                }
            }
            done += item.Length + 1;
        }
    }

    /// <summary>Архив без одного из файлов — не архив. Но нужно хотя бы сказать, на каком он споткнулся.</summary>
    static T Reading<T>(string path, Func<T> read)
    {
        try { return read(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new FileException(FileNames.NameOf(path), e); }
    }

    static void Collect(string path, string name, List<Item> items, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        if (!Directory.Exists(path))
        {
            items.Add(new(path, name, Reading(path, () => new FileInfo(path).Length), IsFolder: false));
            return;
        }
        items.Add(new(path, name, 0, IsFolder: true));
        foreach (var entry in new DirectoryInfo(path).EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }).OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase))
        {
            // Ссылка на папку может вести и в саму себя. Файлы из облака помечены похоже, но ссылками не считаются.
            bool isFolder = entry.Attributes.HasFlag(FileAttributes.Directory);
            if (isFolder && entry.Attributes.HasFlag(FileAttributes.ReparsePoint) && entry.LinkTarget is not null) continue;
            if (isFolder) Collect(entry.FullName, $"{name}/{entry.Name}", items, cancel);
            else items.Add(new(entry.FullName, $"{name}/{entry.Name}", ((FileInfo)entry).Length, IsFolder: false));
        }
    }

    /// <summary>ZIP помнит время с 1980 года по 2107-й.</summary>
    static DateTimeOffset TimeOf(Item item)
    {
        var time = item.IsFolder ? Directory.GetLastWriteTime(item.Path) : File.GetLastWriteTime(item.Path);
        return time.Year is >= 1980 and <= 2107 ? time : new DateTime(1980, 1, 1);
    }
}

/// <summary>Мелочи, общие для всех превращений.</summary>
public static class Files
{
    /// <summary>Файл может быть открыт и в другой программе: читать его это не мешает.</summary>
    public static FileStream OpenRead(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);

    /// <summary>Имя, под которым файл можно создать: без знаков, запрещённых в Windows.</summary>
    public static string Clean(string name)
    {
        var clean = string.Concat(name.Select(letter => letter < ' ' || "<>:\"/\\|?*".Contains(letter) ? '_' : letter)).Trim().TrimEnd('.');
        return clean.Length > 100 ? clean[..100].TrimEnd() : clean.Length > 0 ? clean : L("Без имени", "Untitled");
    }
}
