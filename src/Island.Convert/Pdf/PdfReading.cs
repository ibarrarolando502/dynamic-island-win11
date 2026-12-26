using System.Text;
using Island.Convert.Words;

namespace Island.Convert.Pdf;

/// <summary>Текст PDF, собранный обратно в абзацы.</summary>
/// <param name="Size">Размер основного текста.</param>
public sealed record PdfContents(IReadOnlyList<Block> Blocks, PageShape Page, string Font, float Size);

/// <summary>
/// В PDF нет ни абзацев, ни даже слов: только буквы на своих местах. Строки, столбцы, заголовки и абзацы восстанавливаются по расстояниям между ними.
/// </summary>
public static class PdfReading
{
    /// <summary>Кусок строки без больших просветов.</summary>
    sealed class Piece
    {
        public readonly List<TextRun> Runs = [];
        public double Left, Right, Base, Size;
        public int Length => Runs.Sum(run => run.Text.Length);
        public string Text => string.Concat(Runs.Select(run => run.Text));

        public void Add(Glyph glyph, bool hasSpace)
        {
            string text = hasSpace && !(Runs.Count > 0 && Runs[^1].Text.EndsWith(' ')) && glyph.Text != " " ? " " + glyph.Text : glyph.Text;
            float size = MathF.Round((float)glyph.Size * 2) / 2;
            if (Runs.Count > 0 && Runs[^1] is var last && last.IsBold == glyph.IsBold && last.IsItalic == glyph.IsItalic && last.Size == size) Runs[^1] = last with { Text = last.Text + text };
            else Runs.Add(new(text, size, glyph.IsBold, glyph.IsItalic));
            Right = Math.Max(Right, glyph.Right);
        }

        public void Add(Piece next)
        {
            double gap = next.Left - Right;
            if (gap > 0.17 * Size && !Text.EndsWith(' ') && !next.Text.StartsWith(' ')) next.Runs[0] = next.Runs[0] with { Text = " " + next.Runs[0].Text };
            Runs.AddRange(next.Runs);
            Right = Math.Max(Right, next.Right);
        }
    }

    sealed record Row(List<Piece> Pieces)
    {
        public double Left => Pieces[0].Left;
        public double Right => Pieces.Max(piece => piece.Right);
        public double Base => Pieces[0].Base;
        public double Size => Pieces.MaxBy(piece => piece.Length)!.Size;
        public string Text => string.Join('\t', Pieces.Select(piece => piece.Text.Trim()));
    }

    sealed record Sheet(List<Row> Rows, List<PagePicture> Pictures, double Width, double Height, int Number);

    /// <param name="scan">Рисует страницу целиком: так в документ попадают отсканированные листы, на которых текста нет.</param>
    public static PdfContents Read(byte[] data, bool hasPictures, Func<int, byte[]?>? scan, Action<double> report, CancellationToken cancel)
    {
        var file = new PdfFile(data);
        var reader = new PdfText(file, cancel);
        var pages = file.Pages();
        if (pages.Count == 0) throw new WorkException(L("в файле нет ни одной страницы", "the file has no pages"));
        var sheets = new List<Sheet>();
        var fonts = new Dictionary<string, int>();
        var sizes = new Dictionary<double, int>();
        for (int i = 0; i < pages.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            report((double)i / pages.Count);
            var (glyphs, pictures, width, height) = reader.Read(pages[i], hasPictures);
            foreach (var glyph in glyphs)
            {
                fonts[glyph.Font] = fonts.GetValueOrDefault(glyph.Font) + 1;
                double size = Math.Round(glyph.Size * 2) / 2;
                sizes[size] = sizes.GetValueOrDefault(size) + 1;
            }
            // Под распознанным текстом лежит сам скан: второй раз он не нужен.
            if (glyphs.Count > 40) pictures.RemoveAll(picture => picture.Width * picture.Height > 0.8 * width * height);
            sheets.Add(new(Order(RowsOf(glyphs)), pictures, width, height, i));
        }
        if (reader.IsUnreadable) throw new WorkException(L("текст в этом PDF записан без таблицы букв, прочитать его нельзя", "the text in this PDF has no letter table and cannot be read"));
        bool hasText = sheets.Sum(sheet => sheet.Rows.Sum(row => row.Text.Length)) > 0;
        if (!hasText && scan is null && sheets.All(sheet => sheet.Pictures.Count == 0)) throw new WorkException(L("в этом PDF нет текста, только картинки", "this PDF has no text, only pictures"));
        double body = sizes.Count > 0 ? sizes.MaxBy(pair => pair.Value).Key : 11;
        DropRepeated(sheets, body);
        double[] large = [.. sheets.SelectMany(sheet => sheet.Rows).Select(row => Math.Round(row.Size * 2) / 2).Where(size => size > body * 1.15).Distinct().OrderDescending().Take(3)];
        var blocks = new List<Block>();
        foreach (var sheet in sheets)
        {
            if (sheet.Rows.Sum(row => row.Text.Length) < 10 && scan is not null && (sheet.Pictures.Count == 0 || sheet.Pictures.Max(picture => picture.Width * picture.Height) > 0.5 * sheet.Width * sheet.Height) && scan(sheet.Number) is { } image)
            {
                blocks.Add(new InlinePicture(image, "jpg", (float)sheet.Width, (float)sheet.Height));
                continue;
            }
            int start = blocks.Count;
            Assemble(sheet, body, large, blocks);
            // Абзац мог начаться на прошлой странице.
            if (start > 0 && start < blocks.Count && blocks[start - 1] is Paragraph { Heading: 0 } before && blocks[start] is Paragraph { Heading: 0 } after && Flows(TextOf(before), TextOf(after)))
            {
                blocks[start - 1] = before with { Runs = Glue(before.Runs, after.Runs) };
                blocks.RemoveAt(start);
            }
        }
        var first = sheets[0];
        return new(blocks, new((float)first.Width, (float)first.Height, 56.7f), NameOf(fonts.Count > 0 ? fonts.MaxBy(pair => pair.Value).Key : ""), (float)Math.Clamp(body, 6, 24));
    }

    public static string ToText(PdfContents contents)
    {
        var text = new StringBuilder();
        foreach (var block in contents.Blocks)
        {
            if (block is not Paragraph paragraph) continue;
            if (paragraph.Heading > 0 && text.Length > 0) text.Append("\r\n");
            foreach (var run in paragraph.Runs) text.Append(run.Text.Replace("\n", "\r\n"));
            text.Append("\r\n");
        }
        return text.ToString();
    }

    static string TextOf(Paragraph paragraph) => string.Concat(paragraph.Runs.Select(run => run.Text));

    /// <summary>Фраза оборвалась на полуслове, и дальше она продолжается со строчной буквы.</summary>
    static bool Flows(string before, string after) => before.Length > 0 && after.Length > 0 && char.IsLower(after[0]) && (char.IsLetter(before[^1]) || before[^1] is ',' or '-' or '\u00AD' or '–' or '—');

    static List<TextRun> Glue(IReadOnlyList<TextRun> before, IReadOnlyList<TextRun> after)
    {
        var runs = before.ToList();
        for (int i = 0; i < after.Count; i++)
        {
            string text = after[i].Text;
            if (i == 0)
            {
                string end = runs[^1].Text.TrimEnd();
                bool isBroken = end.Length > 1 && end[^1] is '-' or '\u00AD' && char.IsLetter(end[^2]) && text.Length > 0 && char.IsLower(text[0]); // перенос посреди слова: «докумен-» и «та»
                runs[^1] = runs[^1] with { Text = isBroken ? end[..^1] : end };
                if (!isBroken) text = " " + text;
            }
            if (runs[^1] is var last && last.IsBold == after[i].IsBold && last.IsItalic == after[i].IsItalic && last.Size == after[i].Size) runs[^1] = last with { Text = last.Text + text };
            else runs.Add(after[i] with { Text = text });
        }
        return runs;
    }

    /// <summary>В файле шрифты названы слитно и с добавками.</summary>
    static string NameOf(string family) => family.Replace("PSMT", "").Replace("PS", "").Replace("MT", "") switch
    {
        "TimesNewRoman" or "Times" or "TimesRoman" or "Times New Roman" => "Times New Roman",
        "Arial" or "Helvetica" => "Arial",
        "CourierNew" or "Courier" => "Courier New",
        "SegoeUI" => "Segoe UI",
        var name and ("Calibri" or "Cambria" or "Verdana" or "Tahoma" or "Georgia" or "Consolas" or "Garamond" or "Aptos") => name,
        _ => "Calibri",
    };

    // ---- Из букв строки ----

    static List<Row> RowsOf(List<Glyph> glyphs)
    {
        // Полужирный иногда рисуют, печатая те же буквы дважды с крошечным сдвигом.
        var seen = new Dictionary<(string, int, int), int>();
        var letters = new List<Glyph>(glyphs.Count);
        foreach (var glyph in glyphs)
        {
            double cell = Math.Max(1, glyph.Size * 0.25);
            int column = (int)Math.Round(glyph.Left / cell), row = (int)Math.Round(glyph.Base / cell);
            int twin = -1;
            if (glyph.Text != " ")
                for (int dx = -1; dx <= 1 && twin < 0; dx++)
                    for (int dy = -1; dy <= 1 && twin < 0; dy++)
                        if (seen.TryGetValue((glyph.Text, column + dx, row + dy), out int index) && Math.Abs(letters[index].Left - glyph.Left) < glyph.Size * 0.12 && Math.Abs(letters[index].Base - glyph.Base) < glyph.Size * 0.12) twin = index;
            if (twin >= 0)
            {
                letters[twin] = letters[twin] with { IsBold = true };
                continue;
            }
            seen[(glyph.Text, column, row)] = letters.Count;
            letters.Add(glyph);
        }

        var pieces = new List<Piece>();
        Piece? piece = null;
        foreach (var glyph in letters)
        {
            double gap = piece is null ? 0 : glyph.Left - piece.Right;
            bool isSameLine = piece is not null && (Math.Abs(glyph.Base - piece.Base) < 0.25 * piece.Size || glyph.Size < 0.8 * piece.Size && Math.Abs(glyph.Base - piece.Base) < 0.5 * piece.Size); // и показатель степени
            if (piece is null || !isSameLine || gap > 1.1 * piece.Size || gap < -0.6 * piece.Size)
            {
                if (glyph.Text.Trim().Length == 0) continue;
                pieces.Add(piece = new() { Left = glyph.Left, Right = glyph.Right, Base = glyph.Base, Size = glyph.Size });
                piece.Add(glyph, hasSpace: false);
            }
            else piece.Add(glyph, gap > 0.17 * piece.Size);
        }

        // Одна строка могла быть нарисована по частям и вперемешку с другими.
        var rows = new List<List<Piece>>();
        foreach (var its in pieces.OrderBy(its => its.Base))
        {
            var near = rows.Count > 0 && Math.Abs(rows[^1][0].Base - its.Base) < 0.3 * Math.Max(rows[^1][0].Size, its.Size) ? rows[^1] : null;
            if (near is null) rows.Add([its]);
            else near.Add(its);
        }
        var result = new List<Row>();
        foreach (var row in rows)
        {
            var joined = new List<Piece>();
            foreach (var its in row.OrderBy(its => its.Left))
            {
                if (joined.Count > 0 && its.Left - joined[^1].Right < 1.1 * Math.Max(joined[^1].Size, its.Size)) joined[^1].Add(its);
                else joined.Add(its);
            }
            result.Add(new(joined));
        }
        return result;
    }

    /// <summary>
    /// Столбцы текста читаются по очереди, а строки таблицы — целиком. Отличаются они заполнением: в столбцах текст доходит почти до просвета, а в таблице ячейки короткие.
    /// </summary>
    static List<Row> Order(List<Row> rows)
    {
        if (rows.Count < 6) return rows;
        double left = rows.Min(row => row.Left), right = rows.Max(row => row.Right), width = right - left;
        var (bestFrom, bestTo, bestAt) = (0, 0, 0.0);
        var candidates = rows.SelectMany(row => row.Pieces.Zip(row.Pieces.Skip(1), (a, b) => (From: a.Right, To: b.Left))).Where(gap => gap.To - gap.From > 8).Select(gap => Math.Round((gap.From + gap.To) / 4) * 2)
            .Where(at => at > left + 0.15 * width && at < right - 0.15 * width).Distinct();
        foreach (double at in candidates)
        {
            for (int from = 0; from < rows.Count;)
            {
                int to = from;
                while (to < rows.Count && !rows[to].Pieces.Any(piece => piece.Left < at - 2 && piece.Right > at + 2)) to++;
                if (to - from > bestTo - bestFrom && IsColumns(rows[from..to], at)) (bestFrom, bestTo, bestAt) = (from, to, at);
                from = to + 1;
            }
        }
        if (bestTo == bestFrom) return rows;
        List<Row> Side(bool isLeft) => [.. rows[bestFrom..bestTo].Select(row => new Row([.. row.Pieces.Where(piece => piece.Left < bestAt == isLeft)])).Where(row => row.Pieces.Count > 0)];
        return [.. Order(rows[..bestFrom]), .. Order(Side(true)), .. Order(Side(false)), .. Order(rows[bestTo..])];
    }

    static bool IsColumns(List<Row> rows, double at)
    {
        var sides = new[] { true, false }.Select(isLeft => rows.Select(row => row.Pieces.Where(piece => piece.Left < at == isLeft).ToList()).Where(pieces => pieces.Count > 0).ToList()).ToArray();
        if (sides[0].Count < 5 || sides[1].Count < 5) return false;
        foreach (var side in sides)
        {
            double width = side.Max(pieces => pieces[^1].Right) - side.Min(pieces => pieces[0].Left);
            if (width < 60 || side.Average(pieces => pieces.Sum(piece => piece.Right - piece.Left)) < 0.62 * width || side.Average(pieces => pieces.Sum(piece => piece.Length)) < 16) return false;
        }
        return true;
    }

    /// <summary>Колонтитулы повторяются почти на каждой странице, а посреди документа Word они только мешали бы.</summary>
    static void DropRepeated(List<Sheet> sheets, double body)
    {
        if (sheets.Count < 3) return;
        static string Mask(Row row) => string.Concat(row.Text.Select(letter => char.IsAsciiDigit(letter) ? '0' : letter)).Replace("00", "0").Replace("00", "0") + $"|{Math.Round(row.Base / 4)}";
        var counts = new Dictionary<string, int>();
        IEnumerable<Row> Edges(Sheet sheet) => sheet.Rows.Where(row => (row.Base < 0.11 * sheet.Height || row.Base > 0.9 * sheet.Height) && row.Size < 1.15 * body); // крупное наверху — это «Глава 5»
        foreach (var sheet in sheets)
            foreach (string mask in Edges(sheet).Select(Mask).Distinct()) counts[mask] = counts.GetValueOrDefault(mask) + 1;
        foreach (var sheet in sheets)
        {
            var extra = Edges(sheet).Where(row => counts[Mask(row)] >= Math.Max(3, sheets.Count * 0.4)).ToHashSet();
            sheet.Rows.RemoveAll(extra.Contains);
        }
    }

    // ---- Из строк абзацы ----

    static void Assemble(Sheet sheet, double body, double[] large, List<Block> blocks)
    {
        var rows = sheet.Rows;
        var waiting = sheet.Pictures.OrderBy(picture => picture.Top).ToList();
        double left = rows.Count > 0 ? rows.GroupBy(row => Math.Round(row.Left / 3)).MaxBy(group => group.Count())!.Min(row => row.Left) : 0;
        for (int i = 0; i < rows.Count;)
        {
            var row = rows[i];
            foreach (var picture in waiting.Where(picture => picture.Top < row.Base - row.Size && picture.Left < row.Right && picture.Left + picture.Width > row.Left).ToList()) Take(picture);
            int end = i + 1;
            // Соседние строки одного столбца: их правый край подсказывает, где строка кончилась сама, а где её оборвали.
            double edge = rows.Skip(Math.Max(0, i - 3)).Take(12).Where(other => Math.Abs(other.Left - row.Left) < 40).Max(other => other.Right);
            while (end < rows.Count && Continues(rows[end - 1], rows[end], end - 2 >= i ? rows[end - 1].Base - rows[end - 2].Base : 0, edge)) end++;
            var part = rows[i..end];
            i = end;

            double size = Math.Round(part[0].Size * 2) / 2;
            int heading = part.Count <= 3 && part.Sum(line => line.Text.Length) < 200 && Array.IndexOf(large, size) is >= 0 and var rank ? rank + 1 : 0;
            double middle = sheet.Width / 2;
            bool isCentered = part.All(line => Math.Abs((line.Left + line.Right) / 2 - middle) < 6 && line.Left > left + 24) && part[0].Pieces.Count == 1;
            double indent = isCentered ? 0 : part.Min(line => line.Left) - left;
            blocks.Add(new Paragraph(Join(part), heading, indent is > 12 and < 250 ? (float)Math.Round(indent) : 0, isCentered));
        }
        foreach (var picture in waiting.ToList()) Take(picture);

        void Take(PagePicture picture)
        {
            waiting.Remove(picture);
            blocks.Add(new InlinePicture(picture.Data, picture.Extension, (float)picture.Width, (float)picture.Height));
        }

        bool Continues(Row previous, Row next, double step, double edge)
        {
            if (previous.Pieces.Count > 1 || next.Pieces.Count > 1) return false; // строки таблицы не склеиваются
            if (Math.Abs(previous.Size - next.Size) > 0.12 * previous.Size) return false;
            if (previous.Pieces[0].Runs.All(run => run.IsBold) != next.Pieces[0].Runs.All(run => run.IsBold)) return false; // подзаголовок
            double gap = next.Base - previous.Base;
            if (gap < 0 && Flows(previous.Text, next.Text)) return true; // продолжение в соседнем столбце
            if (gap <= 0 || gap > 1.9 * previous.Size || step > 0 && Math.Abs(gap - step) > 0.2 * previous.Size) return false;
            string text = next.Text;
            if (text.Length > 0 && ("•▪◦–—-*✓➢".Contains(text[0]) && text.Length > 1 && text[1] is ' ' or '\t' || StartsWithNumber(text))) return false;
            if (next.Left > previous.Left + 0.8 * next.Size && next.Left < previous.Left + 60) return false; // красная строка
            string word = text.Split(' ')[0];
            return previous.Right + word.Length * 0.45 * next.Size > edge - 0.5 * next.Size; // следующее слово в эту строку не поместилось бы
        }
    }

    /// <summary>«1.», «2)», «3.1.» в начале строки — новый пункт.</summary>
    static bool StartsWithNumber(string text)
    {
        int i = 0;
        while (i < text.Length && (char.IsAsciiDigit(text[i]) || text[i] == '.' && i > 0)) i++;
        if (i == 0 || i > 8) return false;
        bool isMarked = text[i - 1] == '.' || i < text.Length && text[i] == ')';
        return isMarked && (text[i - 1] == '.' ? i : i + 1) is var next && next < text.Length && text[next] == ' ' && !(i >= 5 && text[..i].Count(letter => letter == '.') == 1);
    }

    static List<TextRun> Join(List<Row> rows)
    {
        List<TextRun> runs = [];
        foreach (var row in rows)
        {
            var line = new List<TextRun>();
            for (int i = 0; i < row.Pieces.Count; i++)
                for (int k = 0; k < row.Pieces[i].Runs.Count; k++)
                {
                    var run = row.Pieces[i].Runs[k];
                    string text = k == 0 ? (i > 0 ? "\t" : "") + run.Text.TrimStart() : run.Text;
                    if (line.Count > 0 && line[^1] is var last && last.IsBold == run.IsBold && last.IsItalic == run.IsItalic && last.Size == run.Size) line[^1] = last with { Text = last.Text + text };
                    else line.Add(run with { Text = text });
                }
            runs = runs.Count == 0 ? line : Glue(runs, line);
        }
        if (runs.Count > 0) runs[^1] = runs[^1] with { Text = runs[^1].Text.TrimEnd() };
        return runs;
    }
}
