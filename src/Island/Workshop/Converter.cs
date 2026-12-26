using System.Text;
using Island.Convert;
using Island.Convert.Pdf;
using Island.Convert.Tables;
using Island.Convert.Words;
using Island.Core.Files;
using Island.Services;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace Island.Workshop;

/// <summary>Превращает файлы. Новый файл встаёт рядом с исходным, сам исходный не меняется.</summary>
static class Converter
{
    public static void Convert(List<string> paths, FileFormat format)
    {
        paths.RemoveAll(path => FileFormats.IsAlready(path, format));
        if (format == FileFormat.OnePdf)
        {
            Job.Say("made", MakeOnePdf(paths));
            return;
        }
        var made = new string?[paths.Count];
        var reasons = new string?[paths.Count];
        var parts = new double[paths.Count];
        try
        {
            // Картинки считает процессор, и по нескольку сразу выходит быстрее; остальное делают по одному.
            if (paths.Count > 1 && paths.All(FileFormats.IsPicture))
                Parallel.For(0, paths.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 3), CancellationToken = Job.Cancel }, One);
            else
                for (int i = 0; i < paths.Count; i++) One(i);
        }
        catch (AggregateException e) when (e.InnerExceptions.All(inner => inner is OperationCanceledException)) { throw new OperationCanceledException(); }
        finally
        {
            for (int i = 0; i < paths.Count; i++)
                if (made[i] is { } path) Job.Say("made", path);
                else if (reasons[i] is { } reason) Job.Say("failed", FileNames.NameOf(paths[i]), reason);
        }

        void One(int i)
        {
            Job.Cancel.ThrowIfCancellationRequested();
            string name = FileNames.NameOf(paths[i]);
            void Report(double part)
            {
                parts[i] = part;
                Job.Report(parts.Sum() / paths.Count, name);
            }
            Report(0);
            try { made[i] = Convert(paths[i], format, Report); }
            catch (Exception e) when (e is not OperationCanceledException && !Job.Cancel.IsCancellationRequested) { reasons[i] = Job.Reason(e); }
            Report(1);
        }
    }

    static string FolderOf(string path) => Path.GetDirectoryName(path) ?? "";

    /// <summary>Место для нового файла: то же имя, но другое расширение.</summary>
    static Draft DraftFor(string path, FileFormat format) => Draft.Create(FolderOf(path), $"{Path.GetFileNameWithoutExtension(path)}.{FileFormats.ExtensionOf(format)}");

    static string Write(string path, FileFormat format, Action<Stream> write)
    {
        using var draft = DraftFor(path, format);
        using (var file = new FileStream(draft.Path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 16)) write(file);
        return draft.Finish();
    }

    static string Print(string path, Action<string> print)
    {
        using var draft = DraftFor(path, FileFormat.Pdf);
        print(draft.Path);
        return draft.Finish();
    }

    static string Convert(string path, FileFormat format, Action<double> report)
    {
        string extension = FileFormats.ExtensionOf(path), title = Path.GetFileNameWithoutExtension(path);
        if (FileFormats.IsPicture(path))
            return format == FileFormat.Pdf
                ? Write(path, format, file => WritePictures(file, [path], _ => { }))
                : PictureFile.Encode(PictureFile.Read(path, hasAllPages: false)[0], format, path) is var data ? Write(path, format, file => file.Write(data)) : "";
        switch (extension)
        {
            case "pdf" when format is FileFormat.Png or FileFormat.Jpg: return DrawPages(path, format, report);
            case "pdf": return ReadPdf(path, format, report);
            case "docx" or "docm":
                using (var file = Files.OpenRead(path))
                using (var document = new DocxReader(file))
                {
                    if (format == FileFormat.Txt) return WriteText(path, document.ToText());
                    string page = document.ToHtml(title);
                    report(0.4);
                    return Print(path, target => Browser.Print(page, target));
                }
            case "txt" or "log" or "md":
                string text;
                using (var file = Files.OpenRead(path)) text = TextFile.Read(file);
                return format == FileFormat.Docx
                    ? Write(path, format, file => DocxWriter.Write(DocxWriter.FromText(text), PageShape.A4, "Calibri", 11, file))
                    : Print(path, target => Browser.Print(TextPage(title, text), target));
            case "html" or "htm": return Print(path, target => Browser.PrintFile(path, target));
            case "xlsx" or "xlsm": return ReadBook(path, format, title);
            case "csv" or "tsv":
                CsvReader table;
                using (var file = Files.OpenRead(path)) table = new(TextFile.Read(file), WindowsLook.Culture);
                return format == FileFormat.Xlsx
                    ? Write(path, format, file => XlsxWriter.Write(table.Rows(), title, file, WindowsLook.Culture, Job.Cancel))
                    : Print(path, target => Browser.Print(TablePage.Make(title, [new("", table.Rows())], WindowsLook.Culture), target));
            default: return Transcode(path, format, report);
        }
    }

    // ---- Картинки и PDF ----

    static void WritePictures(Stream file, IReadOnlyList<string> paths, Action<int> report)
    {
        using var writer = new PdfWriter(file);
        for (int i = 0; i < paths.Count; i++)
        {
            Job.Cancel.ThrowIfCancellationRequested();
            report(i);
            foreach (var page in PictureFile.ForPdf(paths[i])) writer.Add(page);
        }
    }

    static string MakeOnePdf(List<string> paths)
    {
        using var draft = Draft.Create(FolderOf(paths[0]), Path.GetFileNameWithoutExtension(paths[0]) + ".pdf");
        using (var file = new FileStream(draft.Path, FileMode.Create, FileAccess.ReadWrite, FileShare.None, 1 << 16))
            WritePictures(file, paths, i => Job.Report((double)i / paths.Count, FileNames.NameOf(paths[i])));
        return draft.Finish();
    }

    /// <summary>Одна страница становится картинкой рядом, а много — папкой с картинками.</summary>
    static string DrawPages(string path, FileFormat format, Action<double> report)
    {
        using var pages = new PictureFile.Pages(path);
        string title = Path.GetFileNameWithoutExtension(path), extension = FileFormats.ExtensionOf(format);
        if (pages.Count == 1) return pages.Draw(0, format) is var data ? Write(path, format, file => file.Write(data)) : "";
        using var draft = Draft.Create(FolderOf(path), title, isFolder: true);
        string digits = new('0', $"{pages.Count}".Length);
        for (int i = 0; i < pages.Count; i++)
        {
            Job.Cancel.ThrowIfCancellationRequested();
            report((double)i / pages.Count);
            File.WriteAllBytes(Path.Combine(draft.Path, $"{title} {(i + 1).ToString(digits)}.{extension}"), pages.Draw(i, format));
        }
        return draft.Finish();
    }

    static string ReadPdf(string path, FileFormat format, Action<double> report)
    {
        byte[] data;
        using (var file = Files.OpenRead(path))
        {
            if (file.Length > 1_000_000_000) throw new WorkException(L("файл слишком велик", "the file is too big"));
            data = new byte[file.Length];
            file.ReadExactly(data);
        }
        if (format == FileFormat.Txt) return WriteText(path, PdfReading.ToText(PdfReading.Read(data, hasPictures: false, null, report, Job.Cancel)));
        PictureFile.Pages? pages = null;
        try
        {
            var contents = PdfReading.Read(data, hasPictures: true, page => (pages ??= new(path)).Draw(page, FileFormat.Jpg, dpi: 150), report, Job.Cancel);
            return Write(path, format, file => DocxWriter.Write(contents.Blocks, contents.Page, contents.Font, contents.Size, file));
        }
        finally { pages?.Dispose(); }
    }

    // ---- Текст и таблицы ----

    static string WriteText(string path, string text) => Write(path, FileFormat.Txt, file => file.Write([.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(text)]));

    static string TextPage(string title, string text) => $$"""
        <!DOCTYPE html><html><head><meta charset="utf-8"><title>{{System.Net.WebUtility.HtmlEncode(title)}}</title><style>
        @page { size: A4; margin: 15mm } body { margin: 0 } pre { font: 9.5pt/1.4 Consolas, monospace; white-space: pre-wrap; overflow-wrap: anywhere; margin: 0; tab-size: 4 }
        </style></head><body><pre>{{System.Net.WebUtility.HtmlEncode(text)}}</pre></body></html>
        """;

    /// <summary>Из книги с одним листом получается один CSV, с несколькими — папка.</summary>
    static string ReadBook(string path, FileFormat format, string title)
    {
        using var file = Files.OpenRead(path);
        using var book = new XlsxReader(file);
        if (format == FileFormat.Pdf) return TablePage.Make(title, book.Sheets, WindowsLook.Culture) is var page ? Print(path, target => Browser.Print(page, target)) : "";
        var sheets = book.Sheets.Where(sheet => sheet.Rows.Any(row => row.Length > 0)).ToList();
        if (sheets.Count == 0) throw new WorkException(L("таблица пуста", "the table is empty"));
        if (sheets.Count == 1) return Write(path, format, target => CsvWriter.Write(sheets[0].Rows, target, WindowsLook.Culture));
        using var draft = Draft.Create(FolderOf(path), title, isFolder: true);
        foreach (var sheet in sheets)
        {
            Job.Cancel.ThrowIfCancellationRequested();
            string name = FileNames.Free(Files.Clean(sheet.Name) + ".csv", taken => File.Exists(Path.Combine(draft.Path, taken)));
            using var target = File.Create(Path.Combine(draft.Path, name));
            CsvWriter.Write(sheet.Rows, target, WindowsLook.Culture);
        }
        return draft.Finish();
    }

    // ---- Звук и видео ----

    /// <summary>Перекодирует сама Windows, теми же кодеками, что и её проигрыватель.</summary>
    static string Transcode(string path, FileFormat format, Action<double> report)
    {
        using (Files.OpenRead(path)) { } // о занятом файле кодеки сказали бы «нет прав»
        using var draft = DraftFor(path, format);
        var source = StorageFile.GetFileFromPathAsync(path).AsTask(Job.Cancel).GetAwaiter().GetResult();
        var target = StorageFile.GetFileFromPathAsync(draft.Path).AsTask(Job.Cancel).GetAwaiter().GetResult();
        var profile = format switch
        {
            FileFormat.Mp3 => MediaEncodingProfile.CreateMp3(AudioEncodingQuality.High),
            FileFormat.M4a => MediaEncodingProfile.CreateM4a(AudioEncodingQuality.High),
            FileFormat.Wav => MediaEncodingProfile.CreateWav(AudioEncodingQuality.High),
            FileFormat.Flac => MediaEncodingProfile.CreateFlac(AudioEncodingQuality.High),
            _ => VideoProfile(source),
        };
        var prepared = new MediaTranscoder().PrepareFileTranscodeAsync(source, target, profile).AsTask(Job.Cancel).GetAwaiter().GetResult();
        if (!prepared.CanTranscode) throw new WorkException(prepared.FailureReason switch
        {
            TranscodeFailureReason.CodecNotFound => L("в Windows нет кодека для этого файла", "Windows has no codec for this file"),
            TranscodeFailureReason.InvalidProfile => L("Windows не смогла подобрать для него кодировщик", "Windows found no encoder for it"),
            _ => L("Windows не умеет читать этот файл", "Windows cannot read this file"),
        });
        prepared.TranscodeAsync().AsTask(Job.Cancel, new Reporter(report)).GetAwaiter().GetResult();
        return draft.Finish();
    }

    sealed class Reporter(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value / 100);
    }

    /// <summary>Видео остаётся того же размера, если он не больше 4K, и с той же частотой кадров.</summary>
    static MediaEncodingProfile VideoProfile(StorageFile file)
    {
        var profile = MediaEncodingProfile.CreateMp4(VideoEncodingQuality.HD1080p);
        var source = MediaEncodingProfile.CreateFromFileAsync(file).AsTask(Job.Cancel).GetAwaiter().GetResult();
        if (source.Video is { Width: > 0, Height: > 0 } video)
        {
            // Больше 4K кодировщик Windows не берёт: такое видео уменьшается, а остальное остаётся как было.
            double scale = Math.Min(1, Math.Min(3840.0 / Math.Max(video.Width, video.Height), 2160.0 / Math.Min(video.Width, video.Height)));
            uint width = (uint)(video.Width * scale) & ~1u, height = (uint)(video.Height * scale) & ~1u;
            (profile.Video.Width, profile.Video.Height) = (width, height);
            double rate = 30;
            if (video.FrameRate is { Numerator: > 0, Denominator: > 0 } frames)
            {
                (profile.Video.FrameRate.Numerator, profile.Video.FrameRate.Denominator) = (frames.Numerator, frames.Denominator);
                rate = Math.Clamp((double)frames.Numerator / frames.Denominator, 1, 120);
            }
            double usual = width * (double)height * rate * 0.11; // столько бит в секунду хватает H.264 для хорошей картинки
            profile.Video.Bitrate = (uint)Math.Clamp(video.Bitrate > 0 ? Math.Min(video.Bitrate * 1.3, 2 * usual) : usual, 500_000, 80_000_000);
        }
        if (source.Audio is null) profile.Audio = null;
        return profile;
    }
}
