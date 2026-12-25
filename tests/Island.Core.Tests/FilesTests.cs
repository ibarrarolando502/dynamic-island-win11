using Island.Core.Files;

namespace Island.Core.Tests;

public class FilesTests
{
    static readonly string[] s_all = [@"C:\а.png", @"C:\б.jpg", @"C:\в.txt", @"C:\г", @"C:\д.pdf"];

    static string[] Chosen(Selection selection) => [.. s_all.Where(selection.Contains).Select(path => Path.GetFileNameWithoutExtension(path))];

    [Fact]
    public void Clicks_select_as_in_explorer()
    {
        var selection = new Selection();
        selection.Toggle(s_all[1]);
        selection.Toggle(s_all[3]);
        Assert.Equal(["б", "г"], Chosen(selection));
        selection.Toggle(s_all[1]);
        Assert.Equal(["г"], Chosen(selection));

        // Shift тянет от последнего щелчка и прежнее выделение снимает, а вместе с Ctrl оставляет.
        selection.Toggle(s_all[1]);
        selection.Extend(s_all[2], s_all, keepsOthers: false);
        Assert.Equal(["б", "в"], Chosen(selection));
        selection.Extend(s_all[0], s_all, keepsOthers: false); // в другую сторону от того же места
        Assert.Equal(["а", "б"], Chosen(selection));
        selection.Toggle(s_all[4]);
        selection.Extend(s_all[3], s_all, keepsOthers: true);
        Assert.Equal(["а", "б", "г", "д"], Chosen(selection));
    }

    [Fact]
    public void Selection_survives_changes_of_the_list()
    {
        var selection = new Selection();
        selection.Extend(s_all[1], s_all, keepsOthers: false); // прошлого щелчка не было: от начала
        Assert.Equal(["а", "б"], Chosen(selection));
        selection.SelectAll(s_all);
        Assert.Equal(5, selection.Count);
        selection.Keep([s_all[4], s_all[0].ToUpperInvariant()]);
        Assert.Equal(["а", "д"], Chosen(selection));
        selection.Extend(@"C:\нет", s_all, keepsOthers: false);
        Assert.Equal(2, selection.Count);
        selection.Clear();
        Assert.Equal(0, selection.Count);
    }

    [Theory]
    [InlineData(@"C:\Отчёт.docx", "Отчёт.zip")]
    [InlineData(@"C:\архив.tar.gz", "архив.tar.zip")]
    [InlineData(@"C:\.gitignore", ".gitignore.zip")]
    [InlineData(@"C:\нет такой папки\", "нет такой папки.zip")]
    [InlineData(@"D:\", "D.zip")]
    public void One_file_names_the_archive(string path, string expected) => Assert.Equal(expected, FileNames.Archive([path], new(2026, 12, 25)));

    [Fact]
    public void Several_files_are_named_by_the_day() => Assert.Equal("Archive_2027-01-05.zip", FileNames.Archive(s_all, new(2027, 1, 5, 23, 59, 0)));

    [Fact]
    public void Taken_names_get_a_number()
    {
        string[] taken = ["Отчёт.pdf", "Отчёт (2).pdf", "Папка", ".env"];
        string Free(string name) => FileNames.Free(name, one => taken.Contains(one, StringComparer.OrdinalIgnoreCase));
        Assert.Equal("Отчёт (3).pdf", Free("отчёт.pdf").Replace('о', 'О'));
        Assert.Equal("Папка (2)", Free("Папка"));
        Assert.Equal(".env (2)", Free(".env"));
        Assert.Equal("Новый.pdf", Free("Новый.pdf"));
    }

    [Theory]
    [InlineData("короткое.txt", 20, "короткое.txt")]
    [InlineData("Снимок экрана 2026-12-25 140501.png", 20, "Снимок э… 140501.png")]
    [InlineData("😀😀😀😀😀😀😀😀😀😀😀😀😀😀", 11, "😀😀…😀😀😀")]
    public void Long_names_keep_both_ends(string name, int length, string expected)
    {
        string shown = FileNames.Short(name, length);
        Assert.Equal(expected, shown);
        Assert.DoesNotContain('\uFFFD', System.Text.Encoding.UTF8.GetString(System.Text.Encoding.UTF8.GetBytes(shown))); // эмодзи не разрезан
    }

    static string Formats(params string[] names) => string.Join(' ', FileFormats.Common(names));

    [Fact]
    public void Offers_only_what_fits_every_file()
    {
        Assert.Equal("Jpg Webp Pdf", Formats("а.png"));
        Assert.Equal("Png Webp Pdf", Formats("а.JPEG"));
        Assert.Equal("Png Jpg Webp Pdf OnePdf", Formats("а.png", "б.jpg")); // один станет PNG, другой им и был
        Assert.Equal("Jpg Webp Pdf OnePdf", Formats("а.png", "б.png"));
        Assert.Equal("Png Jpg Pdf", Formats("а.heic", "б.pdf"));
        Assert.Equal("Docx Txt Png Jpg", Formats("а.pdf"));
        Assert.Equal("Pdf Txt", Formats("а.docx"));
        Assert.Equal("Pdf", Formats("а.docx", "б.xlsx", "в.pdf"));
        Assert.Equal("Csv Pdf", Formats("а.xlsx"));
        Assert.Equal("Xlsx Pdf", Formats("а.csv"));
        Assert.Equal("Mp3 M4a Wav", Formats("а.mp4"));
        Assert.Equal("Mp3 M4a Wav", Formats("а.mov", "б.flac"));
        Assert.Equal("", Formats("а.png", "б.mp3"));
        Assert.Equal("", Formats("папка"));
        Assert.Equal("", Formats("а.exe", "б.png"));
        Assert.Equal("", Formats());
        Assert.Equal([FileFormat.Txt], FileFormats.Common(["а.docx"], hasBrowser: false)); // печатать некому
        Assert.Contains(FileFormat.Pdf, FileFormats.Common(["а.png"], hasBrowser: false));
    }

    [Fact]
    public void Offers_no_more_formats_than_fit_in_a_row_of_the_card()
    {
        string[] kinds = ["png", "jpg", "webp", "heic", "pdf", "docx", "txt", "html", "xlsx", "csv", "mp3", "ogg", "mov", "mp4", "zip"];
        foreach (string one in kinds)
            foreach (string other in kinds)
                Assert.InRange(FileFormats.Common([$"а.{one}", $"б.{other}"]).Count, 0, 5);
        Assert.All(Enum.GetValues<FileFormat>(), format => Assert.InRange(FileFormats.NameOf(format).Length, 2, 8));
    }

    [Fact]
    public void Tells_where_each_file_has_moved()
    {
        Assert.Equal((@"C:\отчёт.pdf", @"D:\Архив\отчёт (2).pdf"), FileJobReport.Move("moved\tC:\\отчёт.pdf\tD:\\Архив\\отчёт (2).pdf")); // имя было занято, и проводник дополнил его номером
        Assert.Equal((@"C:\2", ""), FileJobReport.Move("moved\tC:\\2")); // где он теперь, выяснить не удалось
        Assert.Null(FileJobReport.Move("made\tC:\\а.zip"));
    }

    [Theory]
    [InlineData(@"C:\Фото\1.jpg", @"C:\Фото", true)]
    [InlineData(@"C:\Фото\лето\1.jpg", @"c:\фото\", true)]
    [InlineData(@"C:\Фото", @"C:\Фото", false)]
    [InlineData(@"C:\Фото\", @"C:\Фото", false)]
    [InlineData(@"C:\Фотографии\1.jpg", @"C:\Фото", false)]
    [InlineData(@"C:\1.jpg", @"C:\Фото", false)]
    public void Knows_what_lies_inside_a_folder(string path, string folder, bool isInside) => Assert.Equal(isInside, FileNames.IsInside(path, folder));

    static FileJob? Finish(FileJobKind kind, int count, params string[] lines)
    {
        var report = new FileJobReport(kind, count);
        foreach (string line in lines) report.Take(line);
        return report.Finish();
    }

    [Fact]
    public void Tells_how_it_ended()
    {
        var zip = Finish(FileJobKind.Zip, 3, "temporary\tC:\\a.zip.part", "progress\t500\tа.txt", "made\tC:\\a.zip", "end")!;
        Assert.Equal((FileJobState.Done, "Архив готов", "a.zip", @"C:\a.zip"), (zip.State, zip.Title, zip.Text, zip.Result));

        var some = Finish(FileJobKind.Convert, 3, "made\tC:\\1.png", "made\tC:\\2.png", "failed\tтри.jpg\tфайл повреждён", "end")!;
        Assert.Equal((FileJobState.Done, "Готово, кроме 1", "три.jpg: файл повреждён"), (some.State, some.Title, some.Text));
        Assert.Equal("5 файлов", Finish(FileJobKind.Convert, 5, "made\t1", "made\t2", "made\t3", "made\t4", "made\t5", "end")!.Text);

        var none = Finish(FileJobKind.Convert, 1, "failed\t\tфайл открывается только с паролем", "end")!;
        Assert.Equal((FileJobState.Failed, "Файл открывается только с паролем"), (none.State, none.Text));

        var moved = Finish(FileJobKind.Move, 3, "folder\tD:\\Проекты\\Новый", "moved\tC:\\1\tD:\\Проекты\\Новый\\1", "moved\tC:\\2", "end")!;
        Assert.Equal(("Перемещено 2 из 3 в «Новый»", @"D:\Проекты\Новый"), (moved.Title, moved.Result));

        Assert.Null(Finish(FileJobKind.Zip, 1, "canceled", "end"));       // передумали
        Assert.Null(new FileJobReport(FileJobKind.Move, 2).Finish(isStopped: true)); // остановили, пока открыто окно выбора папки: помощник не успел ничего сказать
        Assert.Equal(FileJobState.Failed, new FileJobReport(FileJobKind.Move, 2).Finish()!.State); // а вот это уже сбой
        var part = new FileJobReport(FileJobKind.Move, 3);
        part.Take("folder\tD:\\Проекты");
        part.Take("moved\tC:\\1\tD:\\Проекты\\1");
        Assert.Equal((FileJobState.Done, "Перемещено 1 из 3 в «Проекты»", "1 файл"), (part.Finish(isStopped: true) is var its ? (its!.State, its.Title, its.Text) : default));
        var half = Finish(FileJobKind.Convert, 5, "made\t1", "made\t2", "canceled", "end")!; // готовое остаётся
        Assert.Equal((FileJobState.Done, "2 файла"), (half.State, half.Text));
        Assert.Null(Finish(FileJobKind.Move, 1, "folder\tD:\\x", "end")); // на все вопросы проводника ответили «Пропустить»
    }

    [Fact]
    public void Notices_a_crash()
    {
        var report = new FileJobReport(FileJobKind.Zip, 1);
        report.Take("temporary\tC:\\a.zip.part");
        Assert.Equal(0.25, report.Take("progress\t250\tа.txt")!.Progress);
        Assert.Equal([@"C:\a.zip.part"], report.Temporary);
        Assert.Equal(FileJobState.Failed, report.Finish()!.State);
        report.Take("end");
        Assert.Empty(report.Temporary);
    }

    [Theory]
    [InlineData("Отчёт за декабрь.pdf", "Отчёт за декабрь.pdf")]
    [InlineData("Archive_2026-12-25.zip", "Archive_|2026-|12-|25.zip")]
    [InlineData(".gitignore", ".gitignore")]
    [InlineData("a-", "a-")]
    public void Long_names_can_be_split_into_lines(string name, string expected) => Assert.Equal(expected.Replace('|', '\u200B'), FileNames.Breakable(name));

    [Fact]
    public void Knows_a_photo_from_an_icon()
    {
        var photo = new byte[4 * 4 * 4];
        photo.AsSpan().Fill(255);
        Assert.True(new Picture(photo, 4).IsFull);
        foreach (int corner in (int[])[0, 3, 12, 15])
        {
            var icon = (byte[])photo.Clone();
            icon[4 * corner + 3] = 254;
            Assert.False(new Picture(icon, 4).IsFull);
        }
    }
}
