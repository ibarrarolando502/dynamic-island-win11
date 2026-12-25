using System.Globalization;
using System.IO.Compression;
using System.Text;
using Island.Convert.Tables;

namespace Island.Convert.Words;

/// <param name="Size">Пункты; ноль — как во всём документе.</param>
public sealed record TextRun(string Text, float Size = 0, bool IsBold = false, bool IsItalic = false);

/// <summary>То, из чего складывается документ.</summary>
public abstract record Block;

/// <param name="Heading">Уровень заголовка; ноль — обычный текст.</param>
/// <param name="Indent">Отступ слева, пункты.</param>
public sealed record Paragraph(IReadOnlyList<TextRun> Runs, int Heading = 0, float Indent = 0, bool IsCentered = false, float Before = 0) : Block;

/// <param name="Extension">jpg или png.</param>
public sealed record InlinePicture(byte[] Data, string Extension, float Width, float Height) : Block;

public sealed record PageBreak : Block;

/// <summary>Размеры в пунктах.</summary>
public readonly record struct PageShape(float Width, float Height, float Margin)
{
    public static readonly PageShape A4 = new(595.3f, 841.9f, 56.7f);
}

/// <summary>Пишет документ Word: абзацы, заголовки, картинки.</summary>
public static class DocxWriter
{
    const string Head = """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""";
    const string Office = "http://schemas.openxmlformats.org/officeDocument/2006/relationships", Package = "http://schemas.openxmlformats.org/package/2006";
    const string Main = "http://schemas.openxmlformats.org/wordprocessingml/2006/main", Drawing = "http://schemas.openxmlformats.org/drawingml/2006";

    public static void Write(IEnumerable<Block> blocks, PageShape page, string font, float size, Stream target)
    {
        using var zip = new ZipArchive(target, ZipArchiveMode.Create, leaveOpen: true);
        var body = new StringBuilder();
        var pictures = new List<string>();
        foreach (var block in blocks)
        {
            switch (block)
            {
                case Paragraph paragraph: Write(body, paragraph, size); break;
                case PageBreak: body.Append("""<w:p><w:r><w:br w:type="page"/></w:r></w:p>"""); break;
                case InlinePicture picture:
                    string name = $"image{pictures.Count + 1}.{picture.Extension}";
                    using (var part = zip.CreateEntry("word/media/" + name, CompressionLevel.NoCompression).Open()) part.Write(picture.Data);
                    pictures.Add(name);
                    Write(body, picture, pictures.Count, page);
                    break;
            }
        }
        static int Twips(float points) => (int)MathF.Round(points * 20);
        Add("word/document.xml", $"""{Head}<w:document xmlns:w="{Main}" xmlns:r="{Office}" xmlns:wp="{Drawing}/wordprocessingDrawing" xmlns:a="{Drawing}/main" xmlns:pic="{Drawing}/picture"><w:body>{body}<w:sectPr><w:pgSz w:w="{Twips(page.Width)}" w:h="{Twips(page.Height)}"{(page.Width > page.Height ? " w:orient=\"landscape\"" : "")}/><w:pgMar w:top="{Twips(page.Margin)}" w:right="{Twips(page.Margin)}" w:bottom="{Twips(page.Margin)}" w:left="{Twips(page.Margin)}" w:header="708" w:footer="708" w:gutter="0"/></w:sectPr></w:body></w:document>""");
        Add("word/styles.xml", Styles(font, size));
        Add("word/_rels/document.xml.rels", $"""{Head}<Relationships xmlns="{Package}/relationships"><Relationship Id="rId0" Type="{Office}/styles" Target="styles.xml"/>{string.Concat(pictures.Select((name, i) => $"""<Relationship Id="rId{i + 1}" Type="{Office}/image" Target="media/{name}"/>"""))}</Relationships>""");
        Add("_rels/.rels", $"""{Head}<Relationships xmlns="{Package}/relationships"><Relationship Id="rId1" Type="{Office}/officeDocument" Target="word/document.xml"/></Relationships>""");
        Add("[Content_Types].xml", $"""{Head}<Types xmlns="{Package}/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Default Extension="jpg" ContentType="image/jpeg"/><Default Extension="png" ContentType="image/png"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/><Override PartName="/word/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml"/></Types>""");

        void Add(string name, string text)
        {
            using var part = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
            part.Write(text);
        }
    }

    static string Styles(string font, float size)
    {
        int half = (int)MathF.Round(size * 2);
        string Heading(int level, float factor) => $"""<w:style w:type="paragraph" w:styleId="Heading{level}"><w:name w:val="heading {level}"/><w:basedOn w:val="Normal"/><w:next w:val="Normal"/><w:qFormat/><w:pPr><w:keepNext/><w:spacing w:before="240" w:after="80"/><w:outlineLvl w:val="{level - 1}"/></w:pPr><w:rPr><w:b/><w:sz w:val="{(int)MathF.Round(half * factor)}"/></w:rPr></w:style>""";
        return $"""{Head}<w:styles xmlns:w="{Main}"><w:docDefaults><w:rPrDefault><w:rPr><w:rFonts w:ascii="{font}" w:hAnsi="{font}" w:cs="{font}" w:eastAsia="{font}"/><w:sz w:val="{half}"/><w:szCs w:val="{half}"/></w:rPr></w:rPrDefault><w:pPrDefault><w:pPr><w:spacing w:after="120" w:line="259" w:lineRule="auto"/></w:pPr></w:pPrDefault></w:docDefaults><w:style w:type="paragraph" w:default="1" w:styleId="Normal"><w:name w:val="Normal"/><w:qFormat/></w:style>{Heading(1, 1.6f)}{Heading(2, 1.3f)}{Heading(3, 1.12f)}</w:styles>""";
    }

    static void Write(StringBuilder body, Paragraph paragraph, float size)
    {
        body.Append("<w:p><w:pPr>");
        if (paragraph.Heading > 0) body.Append($"<w:pStyle w:val=\"Heading{Math.Min(paragraph.Heading, 3)}\"/>");
        if (paragraph.Before > 0) body.Append($"<w:spacing w:before=\"{(int)(paragraph.Before * 20)}\"/>");
        if (paragraph.Indent > 0) body.Append($"<w:ind w:left=\"{(int)(paragraph.Indent * 20)}\"/>");
        if (paragraph.IsCentered) body.Append("<w:jc w:val=\"center\"/>");
        body.Append("</w:pPr>");
        foreach (var run in paragraph.Runs)
        {
            body.Append("<w:r><w:rPr>");
            if (run.IsBold) body.Append("<w:b/>");
            if (run.IsItalic) body.Append("<w:i/>");
            if (run.Size > 0 && MathF.Abs(run.Size - size) >= 0.5f && paragraph.Heading == 0) body.Append($"<w:sz w:val=\"{(int)MathF.Round(run.Size * 2)}\"/>");
            body.Append("</w:rPr>");
            string[] lines = run.Text.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0) body.Append("<w:br/>");
                string[] parts = lines[i].Split('\t');
                for (int j = 0; j < parts.Length; j++)
                {
                    if (j > 0) body.Append("<w:tab/>");
                    if (parts[j].Length > 0) body.Append("<w:t xml:space=\"preserve\">").Append(XlsxWriter.Escape(parts[j])).Append("</w:t>");
                }
            }
            body.Append("</w:r>");
        }
        body.Append("</w:p>\n");
    }

    static void Write(StringBuilder body, InlinePicture picture, int number, PageShape page)
    {
        float room = page.Width - 2 * page.Margin, tall = page.Height - 2 * page.Margin - 20;
        float scale = Math.Min(1, Math.Min(room / picture.Width, tall / picture.Height));
        long width = (long)(picture.Width * scale * 12700), height = (long)(picture.Height * scale * 12700);
        body.Append(CultureInfo.InvariantCulture, $"""<w:p><w:r><w:drawing><wp:inline distT="0" distB="0" distL="0" distR="0"><wp:extent cx="{width}" cy="{height}"/><wp:docPr id="{number}" name="Picture {number}"/><a:graphic><a:graphicData uri="{Drawing}/picture"><pic:pic><pic:nvPicPr><pic:cNvPr id="{number}" name="Picture {number}"/><pic:cNvPicPr/></pic:nvPicPr><pic:blipFill><a:blip r:embed="rId{number}"/><a:stretch><a:fillRect/></a:stretch></pic:blipFill><pic:spPr><a:xfrm><a:off x="0" y="0"/><a:ext cx="{width}" cy="{height}"/></a:xfrm><a:prstGeom prst="rect"><a:avLst/></a:prstGeom></pic:spPr></pic:pic></a:graphicData></a:graphic></wp:inline></w:drawing></w:r></w:p>""");
    }

    /// <summary>Обычный текст: каждая строка — абзац.</summary>
    public static IEnumerable<Block> FromText(string text) =>
        text.ReplaceLineEndings("\n").TrimEnd('\n').Split('\n').SelectMany(line => line.Contains('\f')
            ? line.Split('\f').SelectMany((part, i) => i == 0 ? (Block[])[Line(part)] : [new PageBreak(), Line(part)])
            : [Line(line)]);

    static Paragraph Line(string text) => new([new(text)]);
}
