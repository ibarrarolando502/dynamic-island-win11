namespace Island.Core.Files;

/// <summary>Имена новых файлов: понятные и никогда не занятые.</summary>
public static class FileNames
{
    /// <summary>Один файл или папка дают архиву своё имя, несколько — сегодняшнее число.</summary>
    public static string Archive(IReadOnlyList<string> paths, DateTime today) =>
        (paths.Count == 1 ? Bare(paths[0]) : $"Archive_{today.Year:0000}-{today.Month:00}-{today.Day:00}") + ".zip";

    /// <summary>Имя без расширения. У папок точка в имени ничего не отделяет, но отличить их по одному пути нельзя: спрашивается диск.</summary>
    static string Bare(string path)
    {
        string name = NameOf(path);
        string bare = Directory.Exists(path) ? name : Path.GetFileNameWithoutExtension(name);
        return bare.Length > 0 ? bare : name; // «.gitignore»
    }

    /// <summary>Имя файла или папки; у целого диска — его буква.</summary>
    public static string NameOf(string path)
    {
        path = Path.TrimEndingDirectorySeparator(path);
        return Path.GetFileName(path) is { Length: > 0 } name ? name : path.TrimEnd('\\', '/', ':');
    }

    /// <summary>Лежит ли это внутри папки, на любой глубине.</summary>
    public static bool IsInside(string path, string folder)
    {
        folder = Path.TrimEndingDirectorySeparator(folder);
        return path.Length > folder.Length + 1 && path[folder.Length] is '\\' or '/' && path.StartsWith(folder, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Если имя занято, добавляет к нему номер, как проводник: «Отчёт (2).pdf».</summary>
    public static string Free(string name, Func<string, bool> isTaken)
    {
        if (!isTaken(name)) return name;
        string bare = Path.GetFileNameWithoutExtension(name), extension = Path.GetExtension(name);
        if (bare.Length == 0) (bare, extension) = (name, "");
        for (int number = 2; ; number++)
            if ($"{bare} ({number}){extension}" is var next && !isTaken(next)) return next;
    }

    /// <summary>То же имя с невидимыми местами переноса: иначе «Archive_2026-12-25.zip», в котором нет пробелов, не разделить на две строки.</summary>
    public static string Breakable(string name)
    {
        var text = new System.Text.StringBuilder(name.Length + 8);
        for (int i = 0; i < name.Length; i++)
        {
            text.Append(name[i]);
            if (i < name.Length - 1 && (name[i] is '_' or '-')) text.Append('\u200B'); // но не перед расширением: одинокое «.pdf» во второй строке хуже
        }
        return text.ToString();
    }

    /// <summary>Длинное имя с многоточием посередине: у снимков экрана и копий различаются только концы имён.</summary>
    public static string Short(string name, int length)
    {
        if (name.Length <= length) return name;
        int tail = (length + 2) / 2, head = length - tail - 1;
        // Эмодзи занимает два знака, и резать между ними нельзя.
        if (char.IsLowSurrogate(name[head])) head--;
        if (char.IsLowSurrogate(name[^tail])) tail--;
        return $"{name[..head]}…{name[^tail..]}";
    }
}
