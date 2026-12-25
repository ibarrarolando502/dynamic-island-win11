using System.IO.Compression;
using System.Text;

namespace Island.Convert.Pdf;

/// <summary>Буква или несколько слитно нарисованных. Точка отсчёта — левый верхний угол страницы, единица — пункт.</summary>
/// <param name="Base">Высота, на которой стоит строка.</param>
sealed record Glyph(string Text, double Left, double Right, double Base, double Size, bool IsBold, bool IsItalic, string Font);

/// <param name="Extension">jpg или png.</param>
sealed record PagePicture(byte[] Data, string Extension, double Left, double Top, double Width, double Height);

/// <summary>Проходит команды, которыми нарисована страница, и собирает из них буквы и картинки.</summary>
sealed class PdfText
{
    readonly record struct Matrix(double A, double B, double C, double D, double E, double F)
    {
        public static readonly Matrix Same = new(1, 0, 0, 1, 0, 0);
        public static Matrix operator *(Matrix m, Matrix n) => new(m.A * n.A + m.B * n.C, m.A * n.B + m.B * n.D, m.C * n.A + m.D * n.C, m.C * n.B + m.D * n.D, m.E * n.A + m.F * n.C + n.E, m.E * n.B + m.F * n.D + n.F);
        public (double X, double Y) Apply(double x, double y) => (x * A + y * C + E, x * B + y * D + F);
    }

    /// <summary>Всё, что сохраняют и возвращают команды q и Q.</summary>
    record struct State(Matrix Space, PdfFont? Font, double Size, double Letter, double Word, double Stretch, double Leading, double Rise);

    readonly PdfFile _file;
    readonly Dictionary<object, PdfFont> _fonts = new(ReferenceEqualityComparer.Instance);
    readonly CancellationToken _cancel;
    int _unknown, _known;

    public PdfText(PdfFile file, CancellationToken cancel) => (_file, _cancel) = (file, cancel);

    /// <summary>Большую часть букв перевести не удалось: таблицы для этого в файл не положили.</summary>
    public bool IsUnreadable => _unknown > 50 && _unknown > _known;

    public (List<Glyph> Glyphs, List<PagePicture> Pictures, double Width, double Height) Read(PdfPage page, bool hasPictures)
    {
        var glyphs = new List<Glyph>();
        var pictures = new List<PagePicture>();
        var (left, bottom, right, top) = page.Box;
        double width = right - left, height = top - bottom;
        // Страница переворачивается так, чтобы читать её слева направо и сверху вниз.
        var space = page.Turn switch
        {
            90 => new Matrix(0, 1, 1, 0, -bottom, -left),
            180 => new Matrix(-1, 0, 0, 1, right, -bottom),
            270 => new Matrix(0, -1, -1, 0, top, right),
            _ => new Matrix(1, 0, 0, -1, -left, top),
        };
        if (page.Turn is 90 or 270) (width, height) = (height, width);
        Run(ContentOf(page.Info.GetValueOrDefault("Contents")), page.Resources, space, 0);

        // Заполненные поля форм нарисованы отдельно от страницы.
        if (_file.Get(page.Info.GetValueOrDefault("Annots")) is List<object?> notes)
            foreach (var item in notes)
                if (_file.Get(item) is Dictionary<string, object?> note && _file.Get<PdfName>(note, "Subtype")?.Text == "Widget" && ((int)_file.Get<double>(note, "F") & 2) == 0
                    && _file.Get<Dictionary<string, object?>>(note, "AP") is { } looks && _file.Get(looks.GetValueOrDefault("N")) is PdfStream look && _file.BoxOf(note.GetValueOrDefault("Rect")) is { } place)
                {
                    var own = MatrixOf(look.Info.GetValueOrDefault("Matrix"));
                    var box = _file.BoxOf(look.Info.GetValueOrDefault("BBox")) ?? place;
                    var (x, y) = own.Apply(box.Left, box.Bottom);
                    Run(_file.Unpack(look), _file.Get<Dictionary<string, object?>>(look.Info, "Resources") ?? page.Resources, own * new Matrix(1, 0, 0, 1, place.Left - x, place.Bottom - y) * space, 1);
                }
        glyphs.RemoveAll(glyph => glyph.Base < -2 || glyph.Base > height + glyph.Size || glyph.Right < 0 || glyph.Left > width);
        return (glyphs, pictures, width, height);

        void Run(byte[] content, Dictionary<string, object?> resources, Matrix start, int depth)
        {
            if (depth > 12) return;
            var state = new State(start, null, 0, 0, 0, 1, 0, 0);
            var saved = new Stack<State>();
            Matrix text = Matrix.Same, line = Matrix.Same;
            var values = new List<object?>();
            var lexer = new PdfLexer(content);
            int count = 0;
            double Value(int index) => index < values.Count && values[index] is double number ? number : 0;
            while (lexer.Read(out var value))
            {
                if (value is not PdfWord word)
                {
                    values.Add(value);
                    if (values.Count > 1000) values.Clear(); // это уже не команды
                    continue;
                }
                if ((++count & 0xFFF) == 0) _cancel.ThrowIfCancellationRequested();
                switch (word.Text)
                {
                    case "q": if (saved.Count < 200) saved.Push(state); break;
                    case "Q": if (saved.TryPop(out var before)) state = before; break;
                    case "cm": state.Space = new Matrix(Value(0), Value(1), Value(2), Value(3), Value(4), Value(5)) * state.Space; break;
                    case "BT": text = line = Matrix.Same; break;
                    case "Tf":
                        state.Size = Value(1);
                        state.Font = values.Count > 0 && values[0] is PdfName name && _file.Get<Dictionary<string, object?>>(resources, "Font") is { } fonts ? FontOf(_file.Get(fonts.GetValueOrDefault(name.Text))) : null;
                        break;
                    case "Tc": state.Letter = Value(0); break;
                    case "Tw": state.Word = Value(0); break;
                    case "Tz": state.Stretch = Value(0) / 100; break;
                    case "TL": state.Leading = Value(0); break;
                    case "Ts": state.Rise = Value(0); break;
                    case "Td": text = line = new Matrix(1, 0, 0, 1, Value(0), Value(1)) * line; break;
                    case "TD":
                        state.Leading = -Value(1);
                        text = line = new Matrix(1, 0, 0, 1, Value(0), Value(1)) * line;
                        break;
                    case "Tm": text = line = new(Value(0), Value(1), Value(2), Value(3), Value(4), Value(5)); break;
                    case "T*": text = line = new Matrix(1, 0, 0, 1, 0, -state.Leading) * line; break;
                    case "Tj": if (values is [.., byte[] its]) Show(its); break;
                    case "'" or "\"":
                        if (word.Text == "\"") (state.Word, state.Letter) = (Value(0), Value(1));
                        text = line = new Matrix(1, 0, 0, 1, 0, -state.Leading) * line;
                        if (values is [.., byte[] next]) Show(next);
                        break;
                    case "TJ":
                        if (values is [.., List<object?> parts])
                            foreach (var part in parts)
                                if (part is byte[] piece) Show(piece);
                                else if (part is double shift) text = new Matrix(1, 0, 0, 1, -shift / 1000 * state.Size * state.Stretch, 0) * text;
                        break;
                    case "Do":
                        if (values is [PdfName shape, ..] && _file.Get<Dictionary<string, object?>>(resources, "XObject") is { } shapes && _file.Get(shapes.GetValueOrDefault(shape.Text)) is PdfStream drawn)
                        {
                            if (_file.Get<PdfName>(drawn.Info, "Subtype")?.Text == "Form") Run(_file.Unpack(drawn), _file.Get<Dictionary<string, object?>>(drawn.Info, "Resources") ?? resources, MatrixOf(drawn.Info.GetValueOrDefault("Matrix")) * state.Space, depth + 1);
                            else if (hasPictures) Take(drawn, state.Space);
                        }
                        break;
                    case "BI": SkipInline(lexer, content); break;
                }
                values.Clear();
            }

            void Show(byte[] codes)
            {
                if (state.Font is not { } font) return;
                foreach (var (_, letters, wide, isSpace) in font.Read(codes))
                {
                    double advance = (wide * font.Unit * state.Size + state.Letter + (isSpace ? state.Word : 0)) * state.Stretch;
                    var place = text * state.Space;
                    var (x, y) = place.Apply(0, state.Rise);
                    var (endX, endY) = place.Apply(advance - state.Letter * state.Stretch, state.Rise);
                    var (upX, upY) = (place.C * state.Size, place.D * state.Size);
                    double size = Math.Sqrt(upX * upX + upY * upY);
                    if (letters.Length > 0) _known++;
                    else _unknown++;
                    // Наклонные надписи и текст, идущий снизу вверх, в общий порядок чтения не вписать.
                    if (letters.Length > 0 && size is > 1 and < 400 && Math.Abs(endY - y) <= Math.Abs(endX - x) * 0.05 + 0.01 && endX >= x - 0.01)
                        glyphs.Add(new(letters, x, endX, y, size, font.IsBold, font.IsItalic, font.Family));
                    text = new Matrix(1, 0, 0, 1, advance, 0) * text;
                }
            }

            void Take(PdfStream picture, Matrix place)
            {
                var (x1, y1) = place.Apply(0, 0);
                var (x2, y2) = place.Apply(1, 1);
                double wide = Math.Abs(x2 - x1), tall = Math.Abs(y2 - y1);
                if (wide < 24 || tall < 24 || pictures.Count >= 200) return; // линейки, точки и узор фона
                if (PictureOf(picture) is { } data) pictures.Add(new(data.Data, data.Extension, Math.Min(x1, x2), Math.Min(y1, y2), wide, tall));
            }
        }
    }

    Matrix MatrixOf(object? value)
    {
        if (_file.Get(value) is not List<object?> { Count: 6 } list) return Matrix.Same;
        double[] its = [.. list.Select(item => _file.Get(item) as double? ?? 0)];
        return new(its[0], its[1], its[2], its[3], its[4], its[5]);
    }

    byte[] ContentOf(object? value)
    {
        if (_file.Get(value) is PdfStream one) return _file.Unpack(one);
        if (_file.Get(value) is not List<object?> parts) return [];
        using var all = new MemoryStream();
        foreach (var part in parts)
        {
            if (_file.Get(part) is not PdfStream stream) continue;
            all.Write(_file.Unpack(stream));
            all.WriteByte((byte)'\n'); // команды на границе частей не слипнутся
        }
        return all.ToArray();
    }

    PdfFont? FontOf(object? value)
    {
        if (value is not Dictionary<string, object?> info) return null;
        if (!_fonts.TryGetValue(info, out var font)) _fonts[info] = font = new(_file, info);
        return font;
    }

    /// <summary>Мелкая картинка прямо среди команд: её байты командами не считаются.</summary>
    static void SkipInline(PdfLexer lexer, byte[] content)
    {
        while (lexer.Read(out var value) && value is not PdfWord { Text: "ID" }) { }
        for (int i = lexer.Position + 1; i + 2 < content.Length; i++)
        {
            if (content[i] != 'E' || content[i + 1] != 'I' || content[i - 1] is not (10 or 13 or 32) || content[i + 2] is not (10 or 13 or 32 or (byte)'Q')) continue;
            lexer.Position = i + 2;
            return;
        }
        lexer.Position = content.Length;
    }

    // ---- Картинки ----

    /// <returns>null, если картинка сжата так, как остров не умеет.</returns>
    (byte[] Data, string Extension)? PictureOf(PdfStream picture)
    {
        int width = (int)(_file.Get<double>(picture.Info, "Width")), height = (int)(_file.Get<double>(picture.Info, "Height"));
        if (width <= 0 || height <= 0 || (long)width * height > 100_000_000 || _file.Get(picture.Info.GetValueOrDefault("ImageMask")) is true) return null;
        byte[] data = _file.Unpack(picture, out string? rest);
        var (kind, palette) = ColorsOf(picture.Info.GetValueOrDefault("ColorSpace") ?? picture.Info.GetValueOrDefault("CS"));
        if (rest is "DCTDecode" or "DCT") return kind == 4 ? null : (data, "jpg"); // у JPEG для типографии цвета в Word вывернулись бы
        if (rest is not null || kind == 0) return null;
        int bits = (int)(_file.Get(picture.Info.GetValueOrDefault("BitsPerComponent")) as double? ?? 8), channels = palette is null ? kind : 1;
        int row = (width * channels * bits + 7) / 8;
        if (bits is not (1 or 2 or 4 or 8) || data.Length < row * height) return null;

        byte[]? alpha = _file.Get(picture.Info.GetValueOrDefault("SMask")) is PdfStream mask && (int)_file.Get<double>(mask.Info, "Width") == width && (int)_file.Get<double>(mask.Info, "Height") == height
            && (_file.Get(mask.Info.GetValueOrDefault("BitsPerComponent")) as double? ?? 8) == 8 && _file.Unpack(mask, out string? maskRest) is var opacity && maskRest is null && opacity.Length >= width * height ? opacity : null;
        bool isInverted = _file.Get(picture.Info.GetValueOrDefault("Decode")) is List<object?> { Count: > 1 } decode && _file.Get(decode[0]) is 1.0 && palette is null;
        int step = alpha is null ? 3 : 4;
        var pixels = new byte[width * height * step];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int Channel(int index)
                {
                    int bit = (x * channels + index) * bits, value = data[y * row + bit / 8] >> (8 - bits - bit % 8) & ((1 << bits) - 1);
                    if (palette is not null) return value;
                    value = value * 255 / ((1 << bits) - 1);
                    return isInverted ? 255 - value : value;
                }
                int to = (y * width + x) * step;
                if (palette is not null)
                {
                    int from = Channel(0) * 3;
                    for (int i = 0; i < 3; i++) pixels[to + i] = from + i < palette.Length ? palette[from + i] : (byte)0;
                }
                else if (channels == 1) pixels[to] = pixels[to + 1] = pixels[to + 2] = (byte)Channel(0);
                else if (channels == 3) for (int i = 0; i < 3; i++) pixels[to + i] = (byte)Channel(i);
                else
                {
                    int black = 255 - Channel(3);
                    for (int i = 0; i < 3; i++) pixels[to + i] = (byte)((255 - Channel(i)) * black / 255);
                }
                if (alpha is not null) pixels[to + 3] = alpha[y * width + x];
            }
        return (Png(pixels, width, height, step), "png");
    }

    /// <summary>Сколько красок в точке, а для палитры ещё и она сама; 0 — пространство незнакомо.</summary>
    (int Channels, byte[]? Palette) ColorsOf(object? value)
    {
        value = _file.Get(value);
        if (value is PdfName name) return (name.Text switch { "DeviceGray" or "G" or "CalGray" => 1, "DeviceRGB" or "RGB" or "CalRGB" => 3, "DeviceCMYK" or "CMYK" => 4, _ => 0 }, null);
        if (value is not List<object?> { Count: > 1 } list || _file.Get(list[0]) is not PdfName kind) return (0, null);
        switch (kind.Text)
        {
            case "CalGray": return (1, null);
            case "CalRGB" or "Lab": return (kind.Text == "Lab" ? 0 : 3, null);
            case "ICCBased": return (_file.Get(list[1]) is PdfStream profile ? (int)_file.Get<double>(profile.Info, "N") : 0, null);
            case "Indexed" or "I" when list.Count > 3:
                var (channels, _) = ColorsOf(list[1]);
                byte[] table = _file.Get(list[3]) switch { byte[] bytes => bytes, PdfStream stream => _file.Unpack(stream), _ => [] };
                if (channels is not (1 or 3 or 4)) return (0, null);
                var palette = new byte[table.Length / channels * 3];
                for (int i = 0; i < table.Length / channels; i++)
                    for (int c = 0; c < 3; c++)
                        palette[i * 3 + c] = channels == 1 ? table[i] : channels == 3 ? table[i * 3 + c] : (byte)((255 - table[i * 4 + c]) * (255 - table[i * 4 + 3]) / 255);
                return (channels, palette);
            default: return (0, null);
        }
    }

    /// <summary>PNG без лишнего: для картинок, которые в PDF лежали просто точками.</summary>
    internal static byte[] Png(byte[] pixels, int width, int height, int channels)
    {
        using var file = new MemoryStream();
        file.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        static byte[] Big(int value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];
        void Chunk(string name, byte[] data)
        {
            byte[] body = [.. Encoding.ASCII.GetBytes(name), .. data];
            file.Write(Big(data.Length));
            file.Write(body);
            uint sum = uint.MaxValue;
            foreach (byte value in body)
            {
                sum ^= value;
                for (int i = 0; i < 8; i++) sum = (sum & 1) != 0 ? sum >> 1 ^ 0xEDB88320 : sum >> 1;
            }
            file.Write(Big((int)~sum));
        }
        Chunk("IHDR", [.. Big(width), .. Big(height), 8, (byte)(channels == 4 ? 6 : 2), 0, 0, 0]);
        using var packed = new MemoryStream();
        using (var zip = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
        {
            int row = width * channels;
            var line = new byte[row + 1];
            line[0] = 1; // каждая точка записана как разница с соседней слева
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < row; x++) line[x + 1] = (byte)(pixels[y * row + x] - (x >= channels ? pixels[y * row + x - channels] : 0));
                zip.Write(line);
            }
        }
        Chunk("IDAT", packed.ToArray());
        Chunk("IEND", []);
        return file.ToArray();
    }
}
