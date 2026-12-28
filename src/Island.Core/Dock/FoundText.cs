namespace Island.Core.Dock;

/// <summary>Когда это было: чем давнее, тем короче сказано.</summary>
public static class AgoText
{
    static readonly string[] s_months = ["янв", "фев", "мар", "апр", "мая", "июн", "июл", "авг", "сен", "окт", "ноя", "дек"], s_english = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];

    /// <summary>Только что, 5 мин назад, 2 ч назад, вчера, 3 дня назад, 12 дек, 12 дек 2025.</summary>
    public static string Of(DateTime at, DateTime now)
    {
        var passed = now - at;
        int days = (now.Date - at.Date).Days;
        return days switch
        {
            < 0 => Date(at, now), // часы переводили, или дату файлу поставила программа
            0 when passed.TotalMinutes < 1 => L("только что", "just now"),
            0 when passed.TotalHours < 1 => L($"{(int)passed.TotalMinutes} мин назад", $"{(int)passed.TotalMinutes} min ago"),
            0 => L($"{(int)passed.TotalHours} ч назад", $"{(int)passed.TotalHours} h ago"),
            1 => L("вчера", "yesterday"),
            < 7 => L($"{DayText.Count(days)} назад", $"{days} days ago"),
            _ => Date(at, now),
        };
    }

    /// <summary>Сегодня, 14:05; 12 дек, 14:05.</summary>
    public static string Exact(DateTime at, DateTime now) => $"{(now.Date - at.Date).Days switch { 0 => L("сегодня", "today"), 1 => L("вчера", "yesterday"), _ => Date(at, now) }}, {at:HH:mm}";

    /// <summary>Год называют, только если он не нынешний.</summary>
    static string Date(DateTime at, DateTime now) => L($"{at.Day} {s_months[at.Month - 1]}", $"{s_english[at.Month - 1]} {at.Day}") + (at.Year == now.Year ? "" : L($" {at.Year}", $", {at.Year}"));
}

/// <summary>Где лежит файл: папками, как их называет проводник, а не путём.</summary>
public static class PlaceText
{
    const string Gap = " › ", Dots = "…";
    /// <summary>Больше папок не называют: важнее первая, она говорит, где искать, и последняя, в которой файл лежит.</summary>
    const int Most = 3;

    /// <param name="profile">Папка пользователя: её саму не называют.</param>
    public static string Of(string path, string profile)
    {
        string folder = Path.GetDirectoryName(path) ?? path;
        bool isOwn = profile.Length > 0 && folder.StartsWith(profile, StringComparison.OrdinalIgnoreCase) && (folder.Length == profile.Length || folder[profile.Length] == '\\');
        string[] parts = (isOwn ? folder[profile.Length..] : folder).Split('\\', StringSplitOptions.RemoveEmptyEntries);
        if (isOwn && parts.Length > 0) parts[0] = NameOf(parts[0]);
        return parts.Length switch
        {
            0 => isOwn ? L("Папка пользователя", "User folder") : folder,
            <= Most => string.Join(Gap, parts),
            _ => string.Join(Gap, parts[0], Dots, parts[^1]),
        };
    }

    /// <summary>Только та папка, в которой файл лежит.</summary>
    public static string Nearest(string path, string profile)
    {
        string folder = Path.GetDirectoryName(path) ?? path, name = Path.GetFileName(folder);
        return name.Length == 0 ? folder.TrimEnd('\\') : profile.Equals(Path.GetDirectoryName(folder), StringComparison.OrdinalIgnoreCase) ? NameOf(name) : name;
    }

    static string NameOf(string folder) => folder.ToLowerInvariant() switch
    {
        "desktop" => L("Рабочий стол", "Desktop"),
        "documents" => L("Документы", "Documents"),
        "downloads" => L("Загрузки", "Downloads"),
        "pictures" => L("Изображения", "Pictures"),
        "music" => L("Музыка", "Music"),
        "videos" => L("Видео", "Videos"),
        _ => folder,
    };
}

/// <summary>Что за файл, судя по его имени.</summary>
public static class FoundKinds
{
    public static FoundKind Of(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".doc" or ".docx" or ".docm" or ".rtf" or ".odt" or ".pdf" or ".txt" or ".md" or ".xls" or ".xlsx" or ".xlsm" or ".ods" or ".csv" or ".ppt" or ".pptx" or ".odp" or ".epub" or ".fb2" or ".djvu" or ".one" => FoundKind.Document,
        ".png" or ".jpg" or ".jpeg" or ".jfif" or ".gif" or ".bmp" or ".webp" or ".heic" or ".heif" or ".avif" or ".tif" or ".tiff" or ".svg" or ".ico" or ".psd" or ".raw" or ".cr2" or ".nef" or ".dng" => FoundKind.Picture,
        ".mp3" or ".wav" or ".flac" or ".m4a" or ".ogg" or ".opus" or ".aac" or ".wma" => FoundKind.Music,
        ".mp4" or ".mkv" or ".mov" or ".avi" or ".webm" or ".wmv" or ".m4v" => FoundKind.Video,
        _ => FoundKind.File,
    };
}
