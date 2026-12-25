using System.Globalization;
using System.IO.Compression;
using System.Text;
using Island.Convert;
using Island.Convert.Pdf;
using Island.Convert.Pictures;
using Island.Convert.Tables;
using Island.Convert.Words;

namespace Island.Core.Tests;

public class ConvertTests
{
    static readonly CultureInfo s_russian = MakeRussian();

    static CultureInfo MakeRussian()
    {
        var culture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
        culture.NumberFormat.NumberDecimalSeparator = ",";
        culture.TextInfo.ListSeparator = ";";
        culture.DateTimeFormat.ShortDatePattern = "dd.MM.yyyy";
        return culture;
    }

    // ---- Архив ----

    [Fact]
    public void Archive_keeps_folders()
    {
        var root = Directory.CreateTempSubdirectory("island-");
        try
        {
            string At(string name) => Path.Combine(root.FullName, name);
            Directory.CreateDirectory(At(@"Папка\внутри"));
            Directory.CreateDirectory(At(@"Папка\пустая"));
            File.WriteAllText(At(@"Папка\внутри\а.txt"), "привет");
            File.WriteAllText(At("а.txt"), "другой");
            File.WriteAllBytes(At("пусто.bin"), []);
            using var file = new MemoryStream();
            var parts = new List<double>();
            Zipper.Pack([At("Папка"), At("а.txt"), At(@"Папка\внутри\а.txt"), At("пусто.bin")], file, (part, _) => parts.Add(part), default);
            using var zip = new ZipArchive(file, ZipArchiveMode.Read);
            Assert.Equal(["Папка/", "Папка/внутри/", "Папка/внутри/а.txt", "Папка/пустая/", "а.txt", "а (2).txt", "пусто.bin"], zip.Entries.Select(entry => entry.FullName));
            using var reader = new StreamReader(zip.GetEntry("а (2).txt")!.Open());
            Assert.Equal("привет", reader.ReadToEnd());
            Assert.Equal(parts.Order(), parts);
            Assert.All(parts, part => Assert.InRange(part, 0, 1));

            var missing = Assert.Throws<FileException>(() => Zipper.Pack([At("нет.txt")], new MemoryStream(), (_, _) => { }, default));
            Assert.Equal("нет.txt", missing.Name);
        }
        finally { root.Delete(recursive: true); }
    }

    // ---- Таблицы ----

    static Cell[][] Csv(string text, CultureInfo? culture = null) => [.. new CsvReader(text, culture ?? s_russian).Rows()];

    static string Show(Cell cell) => $"{cell.Kind}:{CsvWriter.Show(cell, s_russian)}";

    [Theory]
    [InlineData("1234,56", "Number:1234,56")]
    [InlineData("1 234,56", "Number:1234,56")]
    [InlineData("-15", "Number:-15")]
    [InlineData("12,5%", "Percent:12,5%")]
    [InlineData("25.12.2026", "Date:25.12.2026")]
    [InlineData("03.01.2027 9:30", "DateTime:03.01.2027 09:30")]
    [InlineData("2026-12-25T10:15:30", "DateTime:25.12.2026 10:15:30")]
    [InlineData("31.02.2027", "Text:31.02.2027")]           // такого дня нет
    [InlineData("007", "Text:007")]                         // артикул
    [InlineData("+79161234567", "Text:+79161234567")]
    [InlineData("1234567890123456", "Text:1234567890123456")] // Excel помнит только 15 знаков
    [InlineData("1.2.3", "Text:1.2.3")]
    [InlineData("0,30000000000000004", "Text:0,30000000000000004")]
    [InlineData("", "Empty:")]
    public void Tells_numbers_from_lookalikes(string text, string expected) => Assert.Equal(expected, Show(Csv($"имя;{text};конец\r\n")[0][1]));

    [Fact]
    public void Finds_the_separator_itself()
    {
        Assert.Equal(3, Csv("a,b,c\n1,2,3\n")[0].Length);
        Assert.Equal(3, Csv("a\tb\tc\n1\t2\t3\n")[0].Length);
        Assert.Equal(2, Csv("имя;заметка\nиван;\"да, нет, может\"\nмария;ну, так\n")[1].Length);
        Assert.Equal(2, Csv("sep=|\na|b\n")[0].Length);
        Assert.Equal("Number:1234,5", Show(Csv("a,b\n\"1,234.50\",x\n")[1][0])); // разделитель — запятая, значит, дробь с точкой
        Assert.Equal("Number:1,5", Show(Csv("a;b\n1.5;x\n2.25;y\n")[1][0]));
    }

    [Fact]
    public void Quotes_hide_separators_and_line_breaks()
    {
        var rows = Csv("а;\"б;\"\"в\"\"\r\nг\";д\r\nе");
        Assert.Equal(2, rows.Length);
        Assert.Equal("б;\"в\"\r\nг", rows[0][1].Text);
        Assert.Equal("е", rows[1][0].Text);
    }

    [Fact]
    public void Excel_file_returns_the_same()
    {
        const string text = "Имя;Сумма;Дата;Доля;Код\r\n\"Иван «П»; <&>\";1234,56;25.12.2026;12,5%;007\r\n;;03.01.2027 09:30;;\r\n";
        using var file = new MemoryStream();
        XlsxWriter.Write(new CsvReader(text, s_russian).Rows(), "Лист/1", file, s_russian, default);
        using var book = new XlsxReader(file);
        var sheet = Assert.Single(book.Sheets);
        Assert.Equal("Лист_1", sheet.Name);
        using var back = new MemoryStream();
        CsvWriter.Write(sheet.Rows, back, s_russian);
        Assert.Equal(text.Replace("09:30;;", "09:30;;"), TextFile.Read(back.ToArray()));
    }

    [Fact]
    public void Excel_days_are_real_days()
    {
        Assert.Equal(new(2026, 12, 25), CsvWriter.FromSerial(46381));
        Assert.Equal(46381, CsvWriter.ToSerial(new(2026, 12, 25)));
        Assert.Equal(new(1900, 1, 1), CsvWriter.FromSerial(1)); // до выдуманного 29 февраля 1900-го счёт сдвинут
        Assert.Equal(1, CsvWriter.ToSerial(new(1900, 1, 1)));
        Assert.Equal(new(1900, 3, 1), CsvWriter.FromSerial(61));
    }

    [Fact]
    public void Reads_old_encodings()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        const string russian = "Привет, это старый файл", german = "Rechnung für Müller, Straße 5";
        Assert.Equal(russian, TextFile.Read(Encoding.GetEncoding(1251).GetBytes(russian)));
        Assert.Equal(russian, TextFile.Read(Encoding.GetEncoding(866).GetBytes(russian)));
        Assert.Equal(russian, TextFile.Read(Encoding.UTF8.GetBytes(russian)));
        Assert.Equal(russian, TextFile.Read([.. Encoding.Unicode.Preamble, .. Encoding.Unicode.GetBytes(russian)]));
        Assert.Equal(german, TextFile.Read(Encoding.GetEncoding(1252).GetBytes(german)));
        Assert.Equal("plain text", TextFile.Read(Encoding.Unicode.GetBytes("plain text")));
    }

    // ---- Документы ----

    static byte[] Docx(params Block[] blocks)
    {
        using var file = new MemoryStream();
        DocxWriter.Write(blocks, PageShape.A4, "Calibri", 11, file);
        return file.ToArray();
    }

    [Fact]
    public void Word_document_survives_the_way_back()
    {
        byte[] file = Docx(new Paragraph([new("Глава <1>")], Heading: 1), new Paragraph([new("Обычный и "), new("жирный", IsBold: true), new(" текст\tс табуляцией")]), new PageBreak(), new Paragraph([new("Вторая страница")]));
        using var document = new DocxReader(new MemoryStream(file));
        Assert.Equal("Глава <1>\r\nОбычный и жирный текст\tс табуляцией\r\n\r\nВторая страница\r\n", document.ToText());
        string html = document.ToHtml("Проба & Ко");
        Assert.Contains("<title>Проба &amp; Ко</title>", html);
        Assert.Contains("Глава &lt;1&gt;", html);
        Assert.Contains("font-weight:bold;\">жирный</span>", html);
        Assert.Contains("size: 595.3pt 841.9pt", html);
    }

    [Fact]
    public void Refuses_other_files_politely()
    {
        Assert.Throws<WorkException>(() => new DocxReader(new MemoryStream("не документ"u8.ToArray())));
        Assert.Throws<WorkException>(() => new XlsxReader(new MemoryStream(Docx(new Paragraph([new("а")])))));
        Assert.Throws<WorkException>(() => Read("просто текст"u8.ToArray()));
        Assert.Throws<WorkException>(() => Read("%PDF-1.4\nи больше ничего"u8.ToArray()));
    }

    // ---- PDF ----

    static PdfContents Read(byte[] file) => PdfReading.Read(file, hasPictures: true, null, _ => { }, default);

    /// <summary>Самый простой PDF: одна страница, один шрифт, команды как есть.</summary>
    static byte[] Pdf(string content, bool hasTable = true)
    {
        var file = new StringBuilder("%PDF-1.4\n");
        var places = new List<int>();
        void Add(string body)
        {
            places.Add(file.Length);
            file.Append($"{places.Count} 0 obj\n{body}\nendobj\n");
        }
        Add("<< /Type /Catalog /Pages 2 0 R >>");
        Add("<< /Type /Pages /Kids [3 0 R] /Count 1 /MediaBox [0 0 595 842] >>");
        Add("<< /Type /Page /Parent 2 0 R /Contents 5 0 R /Resources << /Font << /F 4 0 R >> >> >>");
        Add("<< /Type /Font /Subtype /TrueType /BaseFont /ArialMT /Encoding /WinAnsiEncoding /FirstChar 32 /LastChar 255 /Widths [" + string.Concat(Enumerable.Repeat("500 ", 224)) + "] >>");
        Add($"<< /Length {content.Length} >>\nstream\n{content}\nendstream");
        int table = file.Length;
        file.Append($"xref\n0 {places.Count + 1}\n0000000000 65535 f \n");
        foreach (int place in places) file.Append($"{place:0000000000} 00000 n \n");
        file.Append($"trailer\n<< /Size {places.Count + 1} /Root 1 0 R >>\nstartxref\n{(hasTable ? table : 7)}\n%%EOF");
        return Encoding.Latin1.GetBytes(file.ToString());
    }

    static string Line(double x, double y, string text, int size = 10) => $"BT /F {size} Tf {x} {y} Td ({text}) Tj ET\n";

    [Fact]
    public void Joins_lines_into_paragraphs()
    {
        // Строки одной ширины, перенос слова и короткая последняя строка, а дальше новый абзац.
        string content = Line(50, 700, "First line of the paragraph goes to the edge and docu-") + Line(50, 688, "ment continues here until the very end of this line ok") + Line(50, 676, "short end.")
            + Line(50, 650, "Another paragraph.") + Line(50, 760, "Big title", 20);
        var contents = Read(Pdf(content));
        Assert.Equal("Big title\r\nFirst line of the paragraph goes to the edge and document continues here until the very end of this line ok short end.\r\nAnother paragraph.\r\n", PdfReading.ToText(contents));
        Assert.Equal(1, ((Paragraph)contents.Blocks[0]).Heading);
        Assert.Equal(("Arial", 10f), (contents.Font, contents.Size));
        Assert.Equal(PdfReading.ToText(contents), PdfReading.ToText(Read(Pdf(content, hasTable: false)))); // оглавление файла испорчено
    }

    [Fact]
    public void Reads_columns_one_by_one_and_tables_row_by_row()
    {
        var columns = new StringBuilder();
        for (int i = 0; i < 8; i++) columns.Append(Line(50, 700 - 12 * i, $"left column line number {i} is long")).Append(Line(300, 700 - 12 * i, $"right column line number {i} is long"));
        string text = PdfReading.ToText(Read(Pdf(columns.ToString())));
        Assert.True(text.IndexOf("left column line number 7") < text.IndexOf("right column line number 0"));

        var table = new StringBuilder();
        for (int i = 0; i < 8; i++) table.Append(Line(50, 700 - 14 * i, $"row {i}")).Append(Line(300, 700 - 14 * i, $"{i * 10}"));
        Assert.Contains("row 3\t30\r\nrow 4\t40", PdfReading.ToText(Read(Pdf(table.ToString()))));
    }

    [Fact]
    public void Pictures_become_pages()
    {
        using var file = new MemoryStream();
        using (var writer = new PdfWriter(file))
        {
            writer.Add(new([.. Enumerable.Range(0, 40 * 30 * 3).Select(i => (byte)(i * 7))], false, 40, 30));
            writer.Add(new([1, 2, 3], true, 100, 200));
        }
        var its = new PdfFile(file.ToArray());
        Assert.Equal(2, its.Pages().Count);
        var (_, _, right, top) = its.Pages()[0].Box;
        Assert.Equal(4.0 / 3, right / top, 2);
        Assert.InRange(right, 700, 843); // альбомный лист не больше А4
        var picture = Assert.IsType<InlinePicture>(Read(file.ToArray()).Blocks[0]);
        Assert.Equal(("png", 40), (picture.Extension, picture.Data[19]));
    }

    // ---- WebP ----

    [Fact]
    public void Webp_is_well_formed()
    {
        const int width = 70, height = 33;
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++) (pixels[(y * width + x) * 4], pixels[(y * width + x) * 4 + 1], pixels[(y * width + x) * 4 + 2], pixels[(y * width + x) * 4 + 3]) = ((byte)(x * 3), (byte)(y * 7), (byte)(x * y), 255);
        // Эти же байты открывали эталонным декодером: сжатая без потерь картинка совпала точь-в-точь, а с потерями разошлась не больше, чем у самой Google.
        byte[] exact = WebpExact.Encode(pixels, width, height, default), photo = WebpPhoto.Encode(pixels, width, height, 85, default);
        foreach (byte[] file in (byte[][])[exact, photo])
        {
            Assert.Equal("RIFF", Encoding.ASCII.GetString(file, 0, 4));
            Assert.Equal(file.Length - 8, BitConverter.ToInt32(file, 4));
            Assert.Equal(0, file.Length % 2);
        }
        Assert.Equal(("VP8L", 0x2F), (Encoding.ASCII.GetString(exact, 12, 4), (int)exact[20]));
        Assert.Equal((width - 1) | (height - 1) << 14, BitConverter.ToInt32(exact, 21) & 0xFFFFFFF);
        Assert.Equal("VP8 ", Encoding.ASCII.GetString(photo, 12, 4));
        Assert.Equal((width, height), (BitConverter.ToInt16(photo, 26), BitConverter.ToInt16(photo, 28)));
        Assert.Throws<WorkException>(() => WebpExact.Encode([], 20000, 1, default));
    }
}
