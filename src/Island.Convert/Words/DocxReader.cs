using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Island.Convert.Tables;

namespace Island.Convert.Words;

/// <summary>
/// Читает документ Word и пересказывает его страницей HTML, которую потом печатает браузер: шрифты, списки, таблицы, картинки, сноски, колонтитулы, поля страниц.
/// Фигуры, диаграммы и формулы целиком так не передать.
/// </summary>
public sealed class DocxReader : IDisposable
{
    readonly ZipArchive _zip;
    readonly string _main;
    readonly XElement _body;
    readonly Dictionary<string, XElement> _styles = [];
    readonly XElement? _runDefaults, _paragraphDefaults;
    readonly string? _normal, _plainTable;
    readonly Dictionary<string, string> _fonts = [];
    readonly DocxNumbers _numbers;
    readonly Dictionary<string, Dictionary<string, (string Target, bool IsExternal)>> _relations = [];
    readonly List<XElement> _notes = []; // сноски в том порядке, в каком на них ссылаются
    readonly Dictionary<string, XElement?> _noteFiles = [];

    /// <summary>Где лежит то, что сейчас читается: у колонтитулов и сносок свои картинки.</summary>
    string _part;

    public DocxReader(Stream stream)
    {
        try { _zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true); }
        catch (InvalidDataException e) { throw new WorkException(L("это не документ Word или он защищён паролем", "this is not a Word document or it has a password"), e); }
        _main = _part = Relations("").Values.FirstOrDefault(its => its.Target.StartsWith("word/") && its.Target.EndsWith(".xml") && its.Target.Contains("document")).Target ?? "word/document.xml";
        _body = Load(_main).Child("body") ?? throw new WorkException(L("это не документ Word", "this is not a Word document"));

        var styles = Load(FolderOf(_main) + "styles.xml");
        _runDefaults = styles.Child("docDefaults").Child("rPrDefault").Child("rPr");
        _paragraphDefaults = styles.Child("docDefaults").Child("pPrDefault").Child("pPr");
        foreach (var style in styles.All("style"))
        {
            if (style.Get("styleId") is not { } id) continue;
            _styles[id] = style;
            if (style.Get("default") is not ("1" or "true")) continue;
            if (style.Get("type") == "paragraph") _normal = id;
            if (style.Get("type") == "table") _plainTable = id;
        }
        var theme = Load(FolderOf(_main) + "theme/theme1.xml").Child("themeElements").Child("fontScheme");
        foreach (string kind in (string[])["major", "minor"])
            if (theme.Child(kind + "Font").Child("latin").Get("typeface") is { Length: > 0 } font) _fonts[kind] = font;
        _numbers = new(Load(FolderOf(_main) + "numbering.xml"), style => (int?)_styles.GetValueOrDefault(style).Child("pPr").Child("numPr").Child("numId").Number("val"));
    }

    // ---- Файлы внутри документа ----

    static string FolderOf(string path) => path[..(path.LastIndexOf('/') + 1)];

    XElement? Load(string path)
    {
        if (_zip.GetEntry(path) is not { } entry) return null;
        using var xml = XmlReader.Create(entry.Open(), new() { DtdProcessing = DtdProcessing.Prohibit, CloseInput = true });
        try { return XDocument.Load(xml, LoadOptions.PreserveWhitespace).Root; }
        catch (XmlException e) { throw new WorkException(L("документ повреждён", "the document is damaged"), e); }
    }

    Dictionary<string, (string Target, bool IsExternal)> Relations(string part)
    {
        if (_relations.TryGetValue(part, out var known)) return known;
        string folder = FolderOf(part);
        var found = new Dictionary<string, (string, bool)>();
        foreach (var its in Load($"{folder}_rels/{part[folder.Length..]}.rels").All("Relationship"))
        {
            if (its.Get("Id") is not { } id || its.Get("Target") is not { } target) continue;
            bool isExternal = its.Get("TargetMode") == "External";
            found[id] = (isExternal ? target : target.StartsWith('/') ? target[1..] : Resolve(folder + target), isExternal);
        }
        return _relations[part] = found;
    }

    static string Resolve(string path)
    {
        var parts = new List<string>();
        foreach (string part in path.Split('/'))
        {
            if (part == ".." && parts.Count > 0) parts.RemoveAt(parts.Count - 1);
            else if (part is not ("." or "..")) parts.Add(part);
        }
        return string.Join('/', parts);
    }

    // ---- Оформление ----

    string? FontOf(string theme) => _fonts.GetValueOrDefault(theme.StartsWith("major") ? "major" : "minor");

    /// <summary>Стиль и все, на которых он основан, от самого общего.</summary>
    List<XElement> Chain(string? id)
    {
        var chain = new List<XElement>();
        while (id is not null && _styles.TryGetValue(id, out var style) && !chain.Contains(style))
        {
            chain.Insert(0, style);
            id = style.Value("basedOn");
        }
        return chain;
    }

    RunLook BaseRun => new RunLook().With(_runDefaults, FontOf);

    (ParagraphLook Paragraph, RunLook Run) LookOf(XElement paragraph, RunLook run)
    {
        var its = paragraph.Child("pPr");
        var look = new ParagraphLook().With(_paragraphDefaults);
        var styles = Chain(its.Value("pStyle") ?? _normal);
        foreach (var style in styles)
        {
            look = look.With(style.Child("pPr"));
            run = run.With(style.Child("rPr"), FontOf);
        }
        // Отступы списка сильнее стиля, но слабее того, что записано у самого абзаца.
        var written = new ParagraphLook().With(its);
        if ((written.Number ?? look.Number) is { } list and > 0)
        {
            int level = its.Child("numPr") is null ? look.Level : written.Level;
            bool isOwn = its.Child("numPr") is not null || styles.All(style => style.Child("pPr").Child("ind") is null);
            if (isOwn) look = look.With(_numbers.LevelOf(list, level).Child("pPr"));
            look = look with { Number = list, Level = level };
        }
        return (look.With(its), run);
    }

    // ---- HTML ----

    readonly StringBuilder _html = new();

    /// <param name="title">Название для свойств PDF.</param>
    public string ToHtml(string title)
    {
        var pages = new StringBuilder();
        var section = new List<XElement>();
        int count = 0;
        string shape = "";
        foreach (var block in _body.Elements())
        {
            var end = block.Is("sectPr") ? block : block.Child("pPr").Child("sectPr");
            if (!block.Is("sectPr")) section.Add(block);
            if (end is null) continue;
            WriteSection(end, section);
            section.Clear();
        }
        if (section.Count > 0) WriteSection(null, section);
        if (_notes.Count > 0)
        {
            _html.Append("<div class=notes>");
            for (int i = 0; i < _notes.Count; i++)
            {
                _html.Append($"<div class=note><sup>{i + 1}</sup> ");
                WriteBlocks(_notes[i].Elements(), BaseRun with { Size = 8.5f });
                _html.Append("</div>");
            }
            _html.Append("</div>");
        }
        var run = BaseRun;
        return $$"""
            <!DOCTYPE html><html><head><meta charset="utf-8"><title>{{XlsxWriter.Escape(title)}}</title><style>
            {{pages}}
            body { margin: 0; font: {{run.Size.ToString(CultureInfo.InvariantCulture)}}pt {{run.Family}}; color: #000 }
            .p { white-space: pre-wrap; position: relative; tab-size: 35.4pt; overflow-wrap: break-word } .n { display: inline-block; text-indent: 0; white-space: pre }
            .flex { display: flex } .flex > i { flex: 1; margin: 0 3pt .3em; border-bottom: 1pt none #000 }
            table { border-collapse: collapse } td { vertical-align: top; box-sizing: border-box } a { color: inherit; text-decoration: inherit } sup { font-size: 65% }
            .notes { border-top: .5pt solid #000; margin-top: 18pt; padding-top: 4pt; font-size: 8.5pt } .note .p { display: inline }
            </style></head><body>{{_html}}</body></html>
            """;

        void WriteSection(XElement? its, List<XElement> blocks)
        {
            string css = PageCss(its);
            int columns = (int)(its.Child("cols").Number("num") ?? 1);
            // Раздел «на той же странице» с теми же полями новой страницы не начинает.
            if (count == 0 || css != shape || its.Value("type") != "continuous") pages.Append(css.Replace("@page", $"@page s{++count}"));
            shape = css;
            _html.Append($"<div style=\"page:s{count}{(columns > 1 ? $";column-count:{columns};column-gap:{Number((its.Child("cols").Number("space") ?? 720) / 20)}pt" : "")}\">");
            WriteBlocks(blocks, BaseRun);
            _html.Append("</div>");
        }
    }

    static string Number(float value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    string PageCss(XElement? section)
    {
        XElement? size = section.Child("pgSz"), margins = section.Child("pgMar");
        float Points(XElement? its, string name, float usual) => Math.Abs(its.Number(name) / 20 ?? usual);
        var css = new StringBuilder($"@page {{ size: {Number(Points(size, "w", 595.3f))}pt {Number(Points(size, "h", 841.9f))}pt; margin: {Number(Points(margins, "top", 56.7f))}pt {Number(Points(margins, "right", 42.5f))}pt {Number(Points(margins, "bottom", 56.7f))}pt {Number(Points(margins, "left", 85))}pt; ");
        bool hasFirst = section.Flag("titlePg") == true;
        foreach (string kind in (string[])["header", "footer"]) css.Append(Around(section, kind, "default"));
        css.Append("}\n");
        if (hasFirst)
        {
            css.Append("@page:first { ");
            foreach (string kind in (string[])["header", "footer"])
            {
                string side = kind == "header" ? "top" : "bottom";
                foreach (string place in (string[])["left", "center", "right"]) css.Append($"@{side}-{place} {{ content: none }} ");
                css.Append(Around(section, kind, "first"));
            }
            css.Append("}\n");
        }
        return css.ToString();
    }

    /// <summary>Колонтитул: браузер умеет повторять на страницах только текст, слева, посередине и справа.</summary>
    string Around(XElement? section, string kind, string type)
    {
        if (section.All(kind + "Reference").FirstOrDefault(its => its.Get("type") == type).Get("id") is not { } id || !Relations(_main).TryGetValue(id, out var target) || Load(target.Target) is not { } root) return "";
        string side = kind == "header" ? "top" : "bottom";
        var places = new Dictionary<string, List<string>> { ["left"] = [], ["center"] = [], ["right"] = [] };
        var look = BaseRun;
        foreach (var paragraph in root.Descendants().Where(its => its.Is("p")))
        {
            var (its, run) = LookOf(paragraph, BaseRun);
            string[] parts = Words(paragraph).Split('\t');
            if (parts.All(part => part.Trim().Length == 0)) continue;
            look = paragraph.Descendants().FirstOrDefault(one => one.Is("r")).Child("rPr") is { } own ? run.With(own, FontOf) : run;
            if (parts.Length == 1) places[its.Align is "center" or "right" ? its.Align : "left"].Add(parts[0]);
            else
                for (int i = 0; i < Math.Min(parts.Length, 3); i++)
                    if (parts[i].Trim().Length > 0) places[i == 0 ? "left" : i == 1 && parts.Length > 2 ? "center" : i == 1 ? "right" : "right"].Add(parts[i]);
        }
        var css = new StringBuilder();
        foreach (var (place, lines) in places)
            if (lines.Count > 0) css.Append($"@{side}-{place} {{ content: {string.Join(" \"\\A \" ", lines.Select(Content))}; white-space: pre; font: {Number(look.Size)}pt {look.Family}; color: #{look.Color ?? "000"} }} ");
        return css.ToString();

        // Номер страницы в тексте отмечен знаками, которых в документах не бывает.
        static string Content(string line) => $"\"{line.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\u0001", "\" counter(page) \"").Replace("\u0002", "\" counter(pages) \"")}\"";
    }

    /// <summary>Текст колонтитула; поля с номером страницы заменены знаками 1 и 2.</summary>
    static string Words(XElement paragraph)
    {
        var text = new StringBuilder();
        string? field = null;
        bool isResult = false;
        foreach (var its in paragraph.Descendants())
        {
            if (its.Is("fldSimple") && FieldOf(its.Get("instr")) is { } simple)
            {
                text.Append(simple);
                (field, isResult) = ("", true); // то, что внутри, — номер на момент сохранения
            }
            else if (its.Is("fldChar"))
            {
                string? type = its.Get("fldCharType");
                if (type == "begin") (field, isResult) = ("", false);
                else if (type == "separate") isResult = true;
                else if (type == "end")
                {
                    if (FieldOf(field) is { } sign) text.Append(sign);
                    (field, isResult) = (null, false);
                }
            }
            else if (its.Is("instrText")) field += its.Value;
            else if (its.Is("tab") && its.Parent!.Is("r")) text.Append('\t');
            else if (its.Is("t") && !(isResult && FieldOf(field) is not null || its.Ancestors().Any(one => one.Is("fldSimple") && FieldOf(one.Get("instr")) is not null))) text.Append(its.Value);
        }
        return text.ToString();

        static string? FieldOf(string? code) => code?.Trim().Split(' ')[0].ToUpperInvariant() switch { "PAGE" => "\u0001", "NUMPAGES" or "SECTIONPAGES" => "\u0002", _ => null };
    }

    void WriteBlocks(IEnumerable<XElement> blocks, RunLook run)
    {
        var list = Flat(blocks).ToList();
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].Is("tbl")) WriteTable(list[i], run);
            else WriteParagraph(list[i], run, StyleAt(i - 1), StyleAt(i + 1));
        }

        string? StyleAt(int index) => index >= 0 && index < list.Count && list[index].Is("p") ? list[index].Child("pPr").Value("pStyle") ?? _normal : null;
    }

    /// <summary>Абзацы и таблицы, в какие бы обёртки их ни вложили.</summary>
    static IEnumerable<XElement> Flat(IEnumerable<XElement> blocks)
    {
        foreach (var its in blocks)
        {
            if (its.Is("p") || its.Is("tbl")) yield return its;
            else if (its.Is("sdt")) foreach (var inner in Flat(its.Child("sdtContent")?.Elements() ?? [])) yield return inner;
            else if (its.Is("ins") || its.Is("moveTo") || its.Is("customXml")) foreach (var inner in Flat(its.Elements())) yield return inner;
        }
    }

    void WriteParagraph(XElement paragraph, RunLook around, string? styleBefore, string? styleAfter)
    {
        var (look, run) = LookOf(paragraph, around);
        string? style = paragraph.Child("pPr").Value("pStyle") ?? _normal;
        float before = look.IsContextual && style == styleBefore ? 0 : look.Before, after = look.IsContextual && style == styleAfter ? 0 : look.After;
        string label = "";
        if (look.Number is > 0 and var list && _numbers.Next(list, look.Level) is { Length: > 0 } number)
        {
            var level = _numbers.LevelOf(list, look.Level);
            var its = run.With(paragraph.Child("pPr").Child("rPr"), FontOf).With(level.Child("rPr") is { } own && level.Value("numFmt") != "bullet" ? own : null, FontOf);
            string gap = level.Value("suff") switch { "nothing" => "", "space" => " ", _ => "  " };
            label = $"<span class=n style=\"min-width:{Number(Math.Max(0, -look.First))}pt;{its.Css(run)}\">{XlsxWriter.Escape(number)}{gap}</span>";
        }

        var text = new StringBuilder();
        WriteRuns(text, paragraph.Elements(), run);
        string[] parts = text.ToString().Split('\f'); // посреди абзаца начинается новая страница
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts.Length > 1 && parts[i].Length == 0 && i == parts.Length - 1) // разрыв последним знаком: новая страница начнётся со следующего абзаца
            {
                _html.Append("<div style=\"break-after:page\"></div>");
                continue;
            }
            var css = new StringBuilder(run.Css(BaseRun));
            css.Append("line-height:").Append(look.LineRule == "auto" ? Number(look.Line / 240 * run.NaturalLine) : Number(look.LineRule == "exact" ? look.Line / 20 : Math.Max(look.Line / 20, run.Size * run.NaturalLine)) + "pt").Append(';');
            // Отступы сверху и снизу в Word складываются, а поля в HTML слились бы в одно.
            string space = look.Back is null && look.Borders is null ? "padding" : "margin";
            if (before > 0 && i == 0) css.Append($"{space}-top:{Number(before)}pt;");
            if (after > 0 && i == parts.Length - 1) css.Append($"{space}-bottom:{Number(after)}pt;");
            if (look.Left != 0) css.Append($"margin-left:{Number(look.Left)}pt;");
            if (look.Right != 0) css.Append($"margin-right:{Number(look.Right)}pt;");
            if (look.First != 0 && i == 0) css.Append($"text-indent:{Number(look.First)}pt;");
            if (look.Align is not null) css.Append($"text-align:{look.Align};");
            if (look.Back is not null) css.Append($"background:{look.Back};");
            if (look.Borders is not null) css.Append(look.Borders);
            if (look.BreaksPage && i == 0 || i > 0) css.Append("break-before:page;");
            if (look.KeepsNext) css.Append("break-after:avoid;");

            string content = parts[i];
            bool isFlex = look.RightTab is not null && content.Count(letter => letter == '\t') == 1 && !content.Contains("<br>");
            if (isFlex) content = $"<span>{label}{content.Replace("\t", $"</span><i style=\"border-bottom-style:{(look.RightTab == "dot" ? "dotted" : look.RightTab is "hyphen" or "underscore" ? "solid" : "none")}\"></i><span>")}</span>";
            else content = (i == 0 ? label : "") + (content.Length > 0 ? content : label.Length > 0 && i == 0 ? "" : "<br>");
            _html.Append($"<div class=\"p{(isFlex ? " flex" : "")}\" style=\"{css.Replace('"', '\'')}\">{content}</div>\n");
        }
    }

    void WriteRuns(StringBuilder text, IEnumerable<XElement> elements, RunLook run)
    {
        foreach (var its in elements)
        {
            switch (its.Name.LocalName)
            {
                case "r": WriteRun(text, its, run); break;
                case "ins" or "smartTag" or "moveTo" or "fldSimple" or "customXml" or "dir" or "bdo": WriteRuns(text, its.Elements(), run); break;
                case "sdt": WriteRuns(text, its.Child("sdtContent")?.Elements() ?? [], run); break;
                case "bookmarkStart" when its.Get("name") is { } name: text.Append($"<a id=\"{XlsxWriter.Escape(name)}\"></a>"); break;
                case "oMath" or "oMathPara": text.Append("<i>").Append(XlsxWriter.Escape(string.Concat(its.Descendants().Where(one => one.Is("t")).Select(one => one.Value)))).Append("</i>"); break;
                case "hyperlink":
                    string? link = its.Get("id") is { } id && Relations(_part).TryGetValue(id, out var target) ? target.Target : its.Get("anchor") is { } anchor ? "#" + anchor : null;
                    if (link is not null) text.Append($"<a href=\"{XlsxWriter.Escape(link)}\">");
                    WriteRuns(text, its.Elements(), run);
                    if (link is not null) text.Append("</a>");
                    break;
            }
        }
    }

    void WriteRun(StringBuilder text, XElement element, RunLook around)
    {
        var its = element.Child("rPr");
        var run = around;
        foreach (var style in Chain(its.Value("rStyle"))) run = run.With(style.Child("rPr"), FontOf);
        run = run.With(its, FontOf);
        if (run.IsHidden) return;
        int start = text.Length;
        WriteContent(text, element, run);
        string css = run.Css(around);
        if (css.Length == 0 || text.Length == start) return;
        // Новая страница посреди куска разорвала бы и его обёртку.
        string content = text.ToString(start, text.Length - start);
        text.Length = start;
        text.AppendJoin('\f', content.Split('\f').Select(part => part.Length == 0 ? "" : $"<span style=\"{css}\">{part}</span>"));
    }

    void WriteContent(StringBuilder text, XElement parent, RunLook run)
    {
        foreach (var its in parent.Elements())
        {
            switch (its.Name.LocalName)
            {
                case "t": text.Append(XlsxWriter.Escape(its.Value)); break;
                case "tab": text.Append('\t'); break;
                case "br" when its.Get("type") == "page": text.Append('\f'); break;
                case "br" or "cr": text.Append("<br>"); break;
                case "noBreakHyphen": text.Append('\u2011'); break;
                case "softHyphen": text.Append('\u00AD'); break;
                case "sym" when int.TryParse(its.Get("char"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int code): text.Append($"<span style=\"font-family:'{its.Get("font")}'\">&#x{code:X};</span>"); break;
                case "drawing": WriteDrawing(text, its); break;
                case "pict" or "object": WriteOldPicture(text, its); break;
                case "AlternateContent": WriteContent(text, its.Child("Choice") ?? its.Child("Fallback") ?? its, run); break;
                case "footnoteReference" or "endnoteReference":
                    string file = its.Is("footnoteReference") ? "footnotes" : "endnotes";
                    if (!_noteFiles.TryGetValue(file, out var notes)) _noteFiles[file] = notes = Load($"{FolderOf(_main)}{file}.xml");
                    if (notes?.Elements().FirstOrDefault(note => note.Get("id") == its.Get("id")) is not { } found) break;
                    _notes.Add(found);
                    text.Append($"<sup>{_notes.Count}</sup>");
                    break;
            }
        }
    }

    // ---- Картинки ----

    void WriteDrawing(StringBuilder text, XElement drawing)
    {
        var frame = drawing.Elements().FirstOrDefault();
        const float point = 12700; // столько EMU в пункте
        float width = (frame.Child("extent").Number("cx") ?? 0) / point, height = (frame.Child("extent").Number("cy") ?? 0) / point;
        string place = "display:inline-block;";
        if (frame.Get("simplePos") is not null) // стоит не в строке, а сам по себе
        {
            XElement? across = frame.Child("positionH"), down = frame.Child("positionV");
            float left = float.TryParse(across.Child("posOffset")?.Value, CultureInfo.InvariantCulture, out float x) ? x / point : 0, top = float.TryParse(down.Child("posOffset")?.Value, CultureInfo.InvariantCulture, out float y) ? y / point : 0;
            string? align = across.Child("align")?.Value;
            if (frame.Child("wrapNone") is not null) place = $"position:absolute;{(align == "right" ? "right:0" : align == "center" ? $"left:calc(50% - {Number(width / 2)}pt)" : $"left:{Number(left)}pt")};top:{(down.Get("relativeFrom") == "paragraph" ? Number(top) : "0")}pt;z-index:{(frame.Get("behindDoc") is "1" or "true" ? -1 : 1)};";
            else if (frame.Child("wrapTopAndBottom") is not null) place = $"display:block;margin:0 {(align is "center" or null && left > 20 ? "auto" : "0")};";
            else place = $"float:{(align == "right" || left > 200 ? "right" : "left")};margin:3pt {(align == "right" || left > 200 ? "0 3pt 9pt" : "9pt 3pt 0")};";
        }
        var blip = drawing.Descendants().FirstOrDefault(its => its.Is("blip"));
        if (blip.Get("embed") is { } id) WritePicture(text, id, width, height, place, blip!.Parent.Child("srcRect"));
        else if (drawing.Descendants().FirstOrDefault(its => its.Is("txbxContent")) is { } box) WriteBox(text, box, width, place);
    }

    void WriteOldPicture(StringBuilder text, XElement its)
    {
        var shape = its.Descendants().FirstOrDefault(one => one.Get("style")?.Contains("width") == true);
        float Size(string name) => shape.Get("style")?.Split(';').Select(part => part.Split(':')).FirstOrDefault(part => part.Length == 2 && part[0].Trim() == name) is [_, var value]
            && float.TryParse(value.Trim().TrimEnd('p', 't', 'i', 'n', 'x'), NumberStyles.Float, CultureInfo.InvariantCulture, out float number) ? value.Contains("in") ? number * 72 : value.Contains("px") ? number * 0.75f : number : 0;
        if (its.Descendants().FirstOrDefault(one => one.Is("imagedata")).Get("id") is { } id) WritePicture(text, id, Size("width"), Size("height"), "display:inline-block;", null);
        else if (its.Descendants().FirstOrDefault(one => one.Is("txbxContent")) is { } box) WriteBox(text, box, Size("width"), "display:inline-block;");
    }

    void WriteBox(StringBuilder text, XElement box, float width, string place)
    {
        int start = _html.Length;
        WriteBlocks(box.Elements(), BaseRun);
        string content = _html.ToString(start, _html.Length - start);
        _html.Length = start;
        text.Append($"<span style=\"{place}{(width > 0 ? $"width:{Number(width)}pt;" : "")}text-indent:0;white-space:normal\">{content.Replace("\f", "")}</span>");
    }

    void WritePicture(StringBuilder text, string id, float width, float height, string place, XElement? crop)
    {
        string size = width > 0 && height > 0 ? $"width:{Number(width)}pt;height:{Number(height)}pt;" : "";
        string? type = null;
        byte[] data = [];
        if (Relations(_part).TryGetValue(id, out var target) && !target.IsExternal && _zip.GetEntry(target.Target) is { } entry)
        {
            type = Path.GetExtension(target.Target).ToLowerInvariant() switch { ".png" => "png", ".jpg" or ".jpeg" => "jpeg", ".gif" => "gif", ".bmp" => "bmp", ".svg" => "svg+xml", ".webp" => "webp", _ => null };
            using var memory = new MemoryStream();
            using (var stream = entry.Open()) stream.CopyTo(memory);
            data = memory.ToArray();
        }
        if (type is null) // чертежи WMF и EMF браузер не рисует
        {
            text.Append($"<span style=\"{place}{size}border:.5pt solid #ccc;box-sizing:border-box\"></span>");
            return;
        }
        string source = $"data:image/{type};base64,{System.Convert.ToBase64String(data)}";
        float Cut(string side) => (crop.Number(side) ?? 0) / 100_000;
        float left = Cut("l"), right = Cut("r"), top = Cut("t"), bottom = Cut("b");
        if (size.Length == 0 || left + right + top + bottom == 0 || left + right >= 0.99f || top + bottom >= 0.99f) text.Append($"<img src=\"{source}\" style=\"{place}{size}max-width:100%\">");
        else
        {
            float whole = width / (1 - left - right), tall = height / (1 - top - bottom);
            text.Append($"<span style=\"{place}{size}overflow:hidden\"><img src=\"{source}\" style=\"width:{Number(whole)}pt;height:{Number(tall)}pt;margin:{Number(-top * tall)}pt 0 0 {Number(-left * whole)}pt\"></span>");
        }
    }

    // ---- Таблицы ----

    sealed record TableCell(XElement Its, int Column, int Width, bool IsStart, bool IsMerged);

    void WriteTable(XElement table, RunLook run)
    {
        var its = table.Child("tblPr");
        var styles = Chain(its.Value("tblStyle") ?? _plainTable);
        foreach (var style in styles) run = run.With(style.Child("rPr"), FontOf);
        XElement? borders = its.Child("tblBorders") ?? styles.Select(style => style.Child("tblPr").Child("tblBorders")).LastOrDefault(found => found is not null);
        XElement? inner = its.Child("tblCellMar") ?? styles.Select(style => style.Child("tblPr").Child("tblCellMar")).LastOrDefault(found => found is not null);
        string Side(string name, string other, float usual) => Number((inner.Child(name) ?? inner.Child(other)).Number("w") / 20 ?? usual);
        string padding = $"padding:{Side("top", "top", 0)}pt {Side("right", "end", 5.4f)}pt {Side("bottom", "bottom", 0)}pt {Side("left", "start", 5.4f)}pt;";

        var grid = table.Child("tblGrid").All("gridCol").Select(column => (column.Number("w") ?? 0) / 20).ToList();
        var rows = table.Elements().SelectMany(row => row.Is("tr") ? [row] : row.Is("sdt") ? row.Child("sdtContent").All("tr") : row.Is("ins") ? row.All("tr") : []).ToList();
        var cells = rows.Select(CellsOf).ToList();
        float total = grid.Sum();
        string align = its.Value("jc") switch { "center" => "margin:0 auto;", "right" or "end" => "margin-left:auto;", _ => its.Child("tblInd").Number("w") is { } left ? $"margin-left:{Number(left / 20)}pt;" : "" };
        _html.Append($"<table style=\"{align}{(total > 0 ? $"width:{Number(total)}pt;max-width:100%;table-layout:fixed" : "")}\">");
        foreach (float width in grid) _html.Append($"<col style=\"width:{Number(width)}pt\">");

        var look = its.Child("tblLook");
        int mask = int.TryParse(look.Get("val"), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int bits) ? bits : 0;
        bool Has(string name, int bit) => look.Get(name) is { } flag ? flag is "1" or "true" : (mask & bit) != 0;
        bool hasFirstRow = Has("firstRow", 0x20), hasLastRow = Has("lastRow", 0x40), hasFirstColumn = Has("firstColumn", 0x80), hasLastColumn = Has("lastColumn", 0x100), hasBands = !Has("noHBand", 0x200);
        int columns = Math.Max(grid.Count, cells.Select(row => row.Sum(cell => cell.Width)).DefaultIfEmpty().Max());
        for (int r = 0; r < rows.Count; r++)
        {
            var row = rows[r].Child("trPr");
            float height = row.Child("trHeight").Number("val") / 20 ?? 0;
            _html.Append($"<tr style=\"{(height > 0 ? $"height:{Number(height)}pt;" : "")}break-inside:avoid\">");
            if (cells[r] is [{ Column: > 0 and var skipped }, ..]) _html.Append($"<td colspan={skipped} style=\"border:none\"></td>");
            foreach (var cell in cells[r])
            {
                if (cell.IsMerged && !cell.IsStart) continue;
                int span = 1;
                if (cell.IsMerged) while (r + span < rows.Count && cells[r + span].Any(under => under.Column == cell.Column && under is { IsMerged: true, IsStart: false })) span++;

                // Оформление таблицы: вся она, полосы, крайние столбцы и строки, а сильнее всего — сказанное у самой ячейки.
                var parts = new List<string>();
                if (hasBands) parts.Add((r - (hasFirstRow ? 1 : 0)) % 2 == 0 ? "band1Horz" : "band2Horz");
                if (hasFirstColumn && cell.Column == 0) parts.Add("firstCol");
                if (hasLastColumn && cell.Column + cell.Width == columns) parts.Add("lastCol");
                if (hasFirstRow && r == 0) parts = ["firstRow"];
                if (hasLastRow && r == rows.Count - 1 && r > 0) parts = ["lastRow"];
                var special = parts.SelectMany(part => styles.SelectMany(style => style.All("tblStylePr")).Where(style => style.Get("type") == part)).ToList();
                var own = cell.Its.Child("tcPr");
                var layers = styles.Select(style => style.Child("tcPr")).Concat(special.Select(style => style.Child("tcPr"))).Append(own).ToList();

                string? back = layers.Select(layer => layer.Child("shd").Get("fill")).LastOrDefault(fill => fill is not null);
                var css = new StringBuilder(padding);
                if (back is not null and not "auto") css.Append($"background:#{back};");
                foreach (string side in (string[])["top", "bottom", "left", "right"])
                {
                    bool isEdge = side switch { "top" => r == 0, "bottom" => r + span == rows.Count, "left" => cell.Column == 0, _ => cell.Column + cell.Width >= columns };
                    string inside = side is "top" or "bottom" ? "insideH" : "insideV", alias = side == "left" ? "start" : side == "right" ? "end" : side;
                    XElement? border = isEdge ? borders.Child(side) ?? borders.Child(alias) : borders.Child(inside);
                    foreach (var layer in layers) if ((layer.Child("tcBorders").Child(side) ?? layer.Child("tcBorders").Child(alias)) is { } its0) border = its0;
                    css.Append(ParagraphLook.BorderCss(border, side));
                }
                if (own.Value("vAlign") is { } vertical and ("center" or "bottom")) css.Append($"vertical-align:{(vertical == "center" ? "middle" : "bottom")};");
                var letters = run;
                foreach (var style in special) letters = letters.With(style.Child("rPr"), FontOf);
                _html.Append($"<td{(cell.Width > 1 ? $" colspan={cell.Width}" : "")}{(span > 1 ? $" rowspan={span}" : "")} style=\"{css}\">");
                WriteBlocks(cell.Its.Elements(), letters);
                _html.Append("</td>");
            }
            _html.Append("</tr>\n");
        }
        _html.Append("</table>\n");
    }

    static List<TableCell> CellsOf(XElement row)
    {
        var cells = new List<TableCell>();
        int column = (int)(row.Child("trPr").Child("gridBefore").Number("val") ?? 0);
        foreach (var its in row.Elements().SelectMany(cell => cell.Is("tc") ? [cell] : cell.Is("sdt") ? cell.Child("sdtContent").All("tc") : []))
        {
            var own = its.Child("tcPr");
            int width = Math.Max(1, (int)(own.Child("gridSpan").Number("val") ?? 1));
            var merge = own.Child("vMerge");
            cells.Add(new(its, column, width, merge.Get("val") == "restart", merge is not null));
            column += width;
        }
        return cells;
    }

    // ---- Текст без оформления ----

    public string ToText()
    {
        var text = new StringBuilder();
        foreach (var block in Flat(_body.Elements())) Add(block);
        return text.ToString();

        void Add(XElement block)
        {
            if (block.Is("p"))
            {
                var (look, _) = LookOf(block, BaseRun);
                if (look.Number is > 0 and var list && _numbers.Next(list, look.Level) is { Length: > 0 } number) text.Append(' ', 2 * look.Level).Append(number).Append(' ');
                text.Append(Plain(block)).Append("\r\n");
                return;
            }
            foreach (var row in block.Elements().Where(its => its.Is("tr")))
                text.AppendJoin('\t', CellsOf(row).Select(cell => string.Join(' ', cell.Its.Descendants().Where(its => its.Is("p")).Select(Plain)))).Append("\r\n");
            text.Append("\r\n");
        }

        static string Plain(XElement paragraph)
        {
            var line = new StringBuilder();
            foreach (var its in paragraph.Descendants())
            {
                if (its.Ancestors().TakeWhile(above => above != paragraph).Any(above => above.Is("del") || above.Is("moveFrom") || above.Is("Fallback") || above.Is("txbxContent"))) continue;
                if (its.Is("t")) line.Append(its.Value);
                else if (its.Is("tab") && its.Parent!.Is("r")) line.Append('\t');
                else if (its.Is("br") && its.Get("type") != "page" || its.Is("cr")) line.Append("\r\n");
                else if (its.Is("noBreakHyphen")) line.Append('-');
            }
            return line.ToString();
        }
    }

    public void Dispose() => _zip.Dispose();
}
