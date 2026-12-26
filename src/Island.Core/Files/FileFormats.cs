namespace Island.Core.Files;

/// <summary>Во что остров умеет превращать файлы.</summary>
public enum FileFormat { Png, Jpg, Webp, Pdf, /// <summary>Все картинки страницами одного файла.</summary>
    OnePdf, Docx, Txt, Xlsx, Csv, Mp3, M4a, Wav, Flac, Mp4 }

/// <summary>Что во что превращается. Судит только по именам: содержимое проверит тот, кто будет превращать.</summary>
public static class FileFormats
{
    const string Pictures = "png jpg jpeg jpe jfif webp bmp dib gif tif tiff ico heic heif avif jxl dng cr2 cr3 nef arw orf rw2 raf";

    /// <summary>Печатью в PDF занимается браузер, и без него этих превращений нет.</summary>
    const string Printed = "docx docm txt log md html htm xlsx xlsm csv tsv";

    static readonly (string Extensions, FileFormat[] Targets)[] s_kinds =
    [
        (Pictures, [FileFormat.Png, FileFormat.Jpg, FileFormat.Webp, FileFormat.Pdf]),
        ("pdf", [FileFormat.Docx, FileFormat.Txt, FileFormat.Png, FileFormat.Jpg]),
        ("docx docm", [FileFormat.Pdf, FileFormat.Txt]),
        ("txt log md", [FileFormat.Pdf, FileFormat.Docx]),
        ("html htm", [FileFormat.Pdf]),
        ("xlsx xlsm", [FileFormat.Csv, FileFormat.Pdf]),
        ("csv tsv", [FileFormat.Xlsx, FileFormat.Pdf]),
        ("mp3 wav flac m4a aac wma ogg opus", [FileFormat.Mp3, FileFormat.M4a, FileFormat.Wav, FileFormat.Flac]),
        ("mp4 m4v mov mkv avi wmv webm mpg mpeg 3gp ts mts m2ts", [FileFormat.Mp4, FileFormat.Mp3, FileFormat.M4a, FileFormat.Wav]),
    ];

    /// <summary>Расширение без точки, строчными буквами.</summary>
    public static string ExtensionOf(string path) => Path.GetExtension(path).TrimStart('.').ToLowerInvariant();

    public static string ExtensionOf(FileFormat format) => format == FileFormat.OnePdf ? "pdf" : format.ToString().ToLowerInvariant();

    /// <summary>Файл уже в этом формате, и превращать его не нужно.</summary>
    public static bool IsAlready(string path, FileFormat format) => ExtensionOf(path) switch
    {
        "jpeg" or "jpe" or "jfif" => format == FileFormat.Jpg,
        var extension => format != FileFormat.OnePdf && extension == ExtensionOf(format),
    };

    public static bool IsPicture(string path) => Has(Pictures, ExtensionOf(path));

    /// <summary>Форматы, в которые можно превратить каждый из этих файлов. Те, что уже в нужном формате, останутся как есть.</summary>
    /// <param name="hasBrowser">Есть ли кому печатать документы в PDF.</param>
    public static List<FileFormat> Common(IReadOnlyList<string> paths, bool hasBrowser = true)
    {
        List<FileFormat>? common = null;
        foreach (string path in paths)
        {
            string extension = ExtensionOf(path);
            var targets = Array.Find(s_kinds, kind => Has(kind.Extensions, extension)).Targets ?? [];
            bool Fits(FileFormat format) => IsAlready(path, format) || Array.IndexOf(targets, format) >= 0 && (hasBrowser || format != FileFormat.Pdf || !Has(Printed, extension));
            if (common is null) common = [.. targets.Where(Fits)];
            else common.RemoveAll(format => !Fits(format));
        }
        if (common is null) return [];
        common.RemoveAll(format => paths.All(path => IsAlready(path, format)));
        if (paths.Count > 1 && paths.All(IsPicture)) common.Add(FileFormat.OnePdf);
        return common;
    }

    /// <summary>Как формат называется на острове: одним словом, места на карточке немного.</summary>
    public static string NameOf(FileFormat format) => format switch
    {
        FileFormat.Webp => "WebP",
        FileFormat.OnePdf => L("Один PDF", "One PDF"),
        FileFormat.Docx => "Word",
        FileFormat.Txt => L("Текст", "Text"),
        FileFormat.Xlsx => "Excel",
        _ => format.ToString().ToUpperInvariant(),
    };

    static bool Has(string extensions, string extension)
    {
        foreach (var one in extensions.AsSpan().Split(' '))
            if (extensions.AsSpan(one).SequenceEqual(extension)) return true;
        return false;
    }
}
