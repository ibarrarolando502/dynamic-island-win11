using System.IO.Compression;
using System.Text;

namespace Island.Convert.Pdf;

/// <param name="Box">Видимая часть листа: левый нижний и правый верхний углы.</param>
/// <param name="Turn">Поворот по часовой стрелке: 0, 90, 180 или 270 градусов.</param>
sealed record PdfPage(Dictionary<string, object?> Info, Dictionary<string, object?> Resources, (double Left, double Bottom, double Right, double Top) Box, int Turn);

/// <summary>Файл PDF: находит объекты по номерам и распаковывает данные. Если оглавление файла испорчено, собирает его заново.</summary>
sealed class PdfFile
{
    readonly byte[] _data;
    readonly Dictionary<int, (long Offset, int Generation, int Container)> _places = []; // Container — номер потока, внутри которого лежит объект
    readonly Dictionary<int, object?> _objects = [];
    readonly Dictionary<int, Dictionary<int, object?>> _containers = [];
    readonly HashSet<int> _reading = [];
    readonly PdfCrypt? _crypt;
    readonly PdfRef? _cryptInfo;
    Dictionary<string, object?> _trailer = [];
    bool _isRebuilt;

    public PdfFile(byte[] data)
    {
        _data = data;
        if (Find("%PDF-"u8, 0, Math.Min(data.Length, 4096)) < 0) throw new WorkException(L("это не PDF", "this is not a PDF"));
        try { ReadPlaces(); }
        catch (Exception e) when (e is InvalidDataException or IndexOutOfRangeException or ArgumentException or InvalidCastException) { _places.Clear(); }
        if (_places.Count == 0 || Get<Dictionary<string, object?>>(_trailer, "Root") is not { } root || Get<Dictionary<string, object?>>(root, "Pages") is null) Rebuild();
        if (_trailer.GetValueOrDefault("Encrypt") is not { } crypt) return;
        _cryptInfo = crypt as PdfRef?;
        byte[] id = Get(_trailer.GetValueOrDefault("ID")) is List<object?> { Count: > 0 } ids && Get(ids[0]) is byte[] first ? first : [];
        _crypt = PdfCrypt.Open(Get(crypt) as Dictionary<string, object?> ?? [], id, Get);
        _objects.Clear(); // прочитанные раньше строки ещё зашифрованы
        _containers.Clear();
    }

    // ---- Оглавление ----

    int Find(ReadOnlySpan<byte> what, int from, int to) => from >= to ? -1 : _data.AsSpan(from, to - from).IndexOf(what) is >= 0 and var at ? from + at : -1;

    void ReadPlaces()
    {
        int start = _data.AsSpan(Math.Max(0, _data.Length - 2048)).LastIndexOf("startxref"u8);
        if (start < 0) return;
        var visited = new HashSet<long>();
        var queue = new Queue<long>();
        if (new PdfLexer(_data, Math.Max(0, _data.Length - 2048) + start + 9).Read() is double offset) queue.Enqueue((long)offset);
        while (queue.TryDequeue(out long at))
        {
            if (at < 0 || at >= _data.Length || !visited.Add(at)) continue;
            var lexer = new PdfLexer(_data, (int)at);
            var its = lexer.Read() is PdfWord { Text: "xref" } ? ReadTable(lexer) : ReadPacked((int)at);
            foreach (var (name, value) in its) _trailer.TryAdd(name, value); // свежие сведения читаются первыми
            if (its.GetValueOrDefault("XRefStm") is double mixed) queue.Enqueue((long)mixed);
            if (its.GetValueOrDefault("Prev") is double previous) queue.Enqueue((long)previous);
        }
    }

    Dictionary<string, object?> ReadTable(PdfLexer lexer)
    {
        while (true)
        {
            var value = lexer.Read();
            if (value is PdfWord { Text: "trailer" }) return lexer.Read() as Dictionary<string, object?> ?? [];
            if (value is not double first || lexer.Read() is not double count) throw new InvalidDataException("оглавление испорчено");
            for (int i = 0; i < count; i++)
            {
                if (lexer.Read() is not double offset || lexer.Read() is not double generation || lexer.Read() is not PdfWord kind) throw new InvalidDataException("оглавление испорчено");
                if (kind.Text == "n") _places.TryAdd((int)first + i, ((long)offset, (int)generation, 0));
                else _places.TryAdd((int)first + i, (-1, 0, 0));
            }
        }
    }

    /// <summary>В новых файлах оглавление само лежит в сжатом потоке.</summary>
    Dictionary<string, object?> ReadPacked(int at)
    {
        if (ReadObject(at, out _) is not PdfStream stream) throw new InvalidDataException("оглавление испорчено");
        var info = stream.Info;
        byte[] data = Unpack(stream, isPlain: true, out _);
        int[] widths = Get(info.GetValueOrDefault("W")) is List<object?> { Count: >= 3 } sizes ? [.. sizes.Select(size => (int)(double)size!)] : throw new InvalidDataException("оглавление испорчено");
        var parts = Get(info.GetValueOrDefault("Index")) as List<object?> ?? [0.0, info.GetValueOrDefault("Size")];
        int position = 0;
        long Field(int index, long usual)
        {
            if (widths[index] == 0) return usual;
            long value = 0;
            for (int i = 0; i < widths[index]; i++) value = value << 8 | data[position++];
            return value;
        }
        for (int part = 0; part + 1 < parts.Count; part += 2)
        {
            int first = (int)(double)parts[part]!, count = (int)(double)parts[part + 1]!;
            for (int i = 0; i < count && position + widths.Sum() <= data.Length; i++)
            {
                long kind = Field(0, 1), offset = Field(1, 0), generation = Field(2, 0);
                _places.TryAdd(first + i, kind == 1 ? (offset, (int)generation, 0) : kind == 2 ? (generation, 0, (int)offset) : (-1, 0, 0));
            }
        }
        return info;
    }

    /// <summary>Просматривает весь файл в поисках «12 0 obj»: так чинят файлы, которые недокачали или правили чем попало.</summary>
    void Rebuild()
    {
        _isRebuilt = true;
        _places.Clear();
        _objects.Clear();
        var trailers = new List<Dictionary<string, object?>>();
        for (int at = 0; (at = Find("obj"u8, at, _data.Length)) >= 0; at += 3)
        {
            if (at >= 3 && _data[at - 1] == 'd') continue; // endobj
            int i = at - 1;
            while (i > 0 && _data[i] is 32 or 10 or 13) i--;
            int end = i;
            while (i >= 0 && char.IsAsciiDigit((char)_data[i])) i--;
            if (i == end || i < 0 || !int.TryParse(Encoding.Latin1.GetString(_data, i + 1, end - i), out int generation)) continue;
            while (i > 0 && _data[i] is 32 or 10 or 13) i--;
            end = i;
            while (i >= 0 && char.IsAsciiDigit((char)_data[i])) i--;
            if (i == end || !int.TryParse(Encoding.Latin1.GetString(_data, i + 1, end - i), out int number)) continue;
            _places[number] = (i + 1, generation, 0); // правленый объект дописывают в конец
        }
        for (int at = 0; (at = Find("trailer"u8, at, _data.Length)) >= 0; at += 7)
            if (new PdfLexer(_data, at + 7).Read() is Dictionary<string, object?> trailer) trailers.Add(trailer);
        foreach (int number in _places.Keys.ToArray())
        {
            if (Get(new PdfRef(number, 0)) is not { } its) continue;
            var info = its as Dictionary<string, object?> ?? (its as PdfStream)?.Info;
            string? type = (info?.GetValueOrDefault("Type") as PdfName)?.Text;
            if (type == "XRef") trailers.Add(info!);
            else if (type == "Catalog") trailers.Insert(0, new() { ["Root"] = new PdfRef(number, 0) });
            else if (type == "ObjStm" && _crypt is null)
                foreach (int inner in Contents(number).Keys) _places.TryAdd(inner, (0, 0, number));
        }
        _trailer = [];
        for (int i = trailers.Count - 1; i >= 0; i--)
            foreach (var (name, value) in trailers[i])
                if (name != "Root" || Get(value) is Dictionary<string, object?>) _trailer.TryAdd(name, value);
        if (Get<Dictionary<string, object?>>(_trailer, "Root") is null) throw new WorkException(L("файл PDF повреждён", "the PDF is damaged"));
    }

    // ---- Объекты ----

    /// <summary>Значение, на которое ведёт ссылка; остальные возвращаются как есть.</summary>
    public object? Get(object? value)
    {
        for (int i = 0; value is PdfRef reference && i < 20; i++) value = Find(reference);
        return value is PdfRef ? null : value;
    }

    public T? Get<T>(Dictionary<string, object?> of, string name) => Get(of.GetValueOrDefault(name)) is T value ? value : default;

    object? Find(PdfRef reference)
    {
        int number = reference.Number;
        if (_objects.TryGetValue(number, out var known)) return known;
        if (!_places.TryGetValue(number, out var place) || place.Offset < 0 || !_reading.Add(number)) return null;
        try
        {
            object? value = null;
            if (place.Container > 0) value = Contents(place.Container).GetValueOrDefault(number);
            else if (place.Offset < _data.Length)
            {
                value = ReadObject((int)place.Offset, out int its);
                if (its != number && !_isRebuilt) // оглавление врёт
                {
                    Rebuild();
                    _reading.Remove(number);
                    return Find(reference);
                }
                if (_crypt is not null && _cryptInfo?.Number != number) value = Decrypt(value, new(number, place.Generation));
            }
            return _objects[number] = value;
        }
        catch (Exception e) when (e is InvalidDataException or IndexOutOfRangeException or ArgumentException or InvalidCastException) { return _objects[number] = null; }
        finally { _reading.Remove(number); }
    }

    object? ReadObject(int at, out int number)
    {
        var lexer = new PdfLexer(_data, at);
        number = -1;
        if (lexer.Read() is not double its || lexer.Read() is not double generation || lexer.Read() is not PdfWord { Text: "obj" }) return null;
        number = (int)its;
        var value = lexer.Read();
        if (value is not Dictionary<string, object?> info) return value;
        lexer.SkipSpace();
        int start = lexer.Position;
        if (Find("stream"u8, start, Math.Min(start + 6, _data.Length)) != start) return value;
        start += 6;
        if (start < _data.Length && _data[start] == 13) start++;
        if (start < _data.Length && _data[start] == 10) start++;
        int length = Get(info.GetValueOrDefault("Length")) is double known ? (int)known : -1;
        // Длина бывает и неверной: тогда данные кончаются там, где стоит endstream.
        if (length < 0 || start + length > _data.Length || Find("endstream"u8, start + length, Math.Min(start + length + 20, _data.Length)) < 0)
        {
            int end = Find("endstream"u8, start, _data.Length);
            if (end < 0) end = _data.Length;
            else if (_data[end - 1] == 10) end -= _data[end - 2] == 13 ? 2 : 1;
            length = Math.Max(0, end - start);
        }
        return new PdfStream(info, _data, start, length, new(number, (int)generation));
    }

    /// <summary>Объекты, упакованные вместе в один поток.</summary>
    Dictionary<int, object?> Contents(int container)
    {
        if (_containers.TryGetValue(container, out var known)) return known;
        var found = _containers[container] = [];
        if (Find(new PdfRef(container, 0)) is not PdfStream stream) return found;
        byte[] data = Unpack(stream);
        int count = (int)Get<double>(stream.Info, "N"), first = (int)Get<double>(stream.Info, "First");
        var lexer = new PdfLexer(data);
        var places = new List<(int Number, int Offset)>();
        for (int i = 0; i < count; i++)
            if (lexer.Read() is double number && lexer.Read() is double offset) places.Add(((int)number, (int)offset));
        foreach (var (number, offset) in places) found[number] = new PdfLexer(data, first + offset).Read();
        return found;
    }

    object? Decrypt(object? value, PdfRef owner) => value switch
    {
        byte[] text => _crypt!.Decrypt(text, owner),
        List<object?> list => list.Select(item => Decrypt(item, owner)).ToList(),
        Dictionary<string, object?> its => its.ToDictionary(pair => pair.Key, pair => Decrypt(pair.Value, owner)),
        PdfStream stream => stream with { Info = (Dictionary<string, object?>)Decrypt(stream.Info, owner)! },
        _ => value,
    };

    // ---- Данные ----

    public byte[] Unpack(PdfStream stream) => Unpack(stream, isPlain: false, out _);

    /// <param name="rest">Сжатие, с которым справится только тот, кто рисует картинки: DCTDecode — это готовый JPEG.</param>
    public byte[] Unpack(PdfStream stream, out string? rest) => Unpack(stream, isPlain: false, out rest);

    byte[] Unpack(PdfStream stream, bool isPlain, out string? rest)
    {
        rest = null;
        var data = stream.File.AsSpan(stream.Start, Math.Min(stream.Length, stream.File.Length - stream.Start)).ToArray();
        bool isOpen = isPlain || _crypt is null || (stream.Info.GetValueOrDefault("Type") as PdfName)?.Text == "XRef";
        if (!isOpen) data = _crypt!.Decrypt(data, stream.Owner);
        object? filters = Get(stream.Info.GetValueOrDefault("Filter") ?? stream.Info.GetValueOrDefault("F")), settings = Get(stream.Info.GetValueOrDefault("DecodeParms") ?? stream.Info.GetValueOrDefault("DP"));
        var names = filters is List<object?> list ? list.Select(item => (Get(item) as PdfName)?.Text).ToList() : [(filters as PdfName)?.Text];
        for (int i = 0; i < names.Count; i++)
        {
            var its = (settings is List<object?> all ? i < all.Count ? Get(all[i]) : null : settings) as Dictionary<string, object?>;
            switch (names[i])
            {
                case null: break;
                case "FlateDecode" or "Fl": data = Predict(Inflate(data), its); break;
                case "LZWDecode" or "LZW": data = Predict(Lzw(data, its is null ? 1 : (int)(Get(its.GetValueOrDefault("EarlyChange")) as double? ?? 1)), its); break;
                case "ASCIIHexDecode" or "AHx": data = new PdfLexer([(byte)'<', .. data, (byte)'>']).Read() as byte[] ?? []; break;
                case "ASCII85Decode" or "A85": data = Ascii85(data); break;
                case "RunLengthDecode" or "RL": data = RunLength(data); break;
                case "Crypt": break;
                default:
                    rest = names[i];
                    return data;
            }
        }
        return data;
    }

    /// <summary>Оборванный поток читается до обрыва: так поступают и просмотрщики.</summary>
    static byte[] Inflate(byte[] data)
    {
        var result = new MemoryStream();
        foreach (bool hasHeader in (bool[])[true, false])
        {
            result.SetLength(0);
            try
            {
                using Stream source = hasHeader ? new ZLibStream(new MemoryStream(data), CompressionMode.Decompress) : new DeflateStream(new MemoryStream(data, Math.Min(2, data.Length), Math.Max(0, data.Length - 2)), CompressionMode.Decompress);
                var buffer = new byte[1 << 16];
                for (int count; (count = source.Read(buffer)) > 0;) result.Write(buffer, 0, count);
            }
            catch (InvalidDataException) { }
            if (result.Length > 0) break;
        }
        return result.ToArray();
    }

    byte[] Predict(byte[] data, Dictionary<string, object?>? settings)
    {
        int Its(string name, int usual) => settings is not null && Get(settings.GetValueOrDefault(name)) is double value ? (int)value : usual;
        int predictor = Its("Predictor", 1);
        if (predictor < 2) return data;
        int bits = Its("BitsPerComponent", 8) * Its("Colors", 1), step = Math.Max(1, bits / 8), row = (bits * Its("Columns", 1) + 7) / 8;
        if (predictor == 2)
        {
            if (Its("BitsPerComponent", 8) == 8)
                for (int start = 0; start < data.Length; start += row)
                    for (int i = start + step; i < Math.Min(start + row, data.Length); i++) data[i] += data[i - step];
            return data;
        }
        int rows = (data.Length + row) / (row + 1);
        var result = new byte[rows * row];
        for (int y = 0; y < rows; y++)
        {
            int from = y * (row + 1), to = y * row, kind = data[from++];
            for (int x = 0; x < row && from + x < data.Length; x++)
            {
                int left = x >= step ? result[to + x - step] : 0, up = y > 0 ? result[to + x - row] : 0, corner = x >= step && y > 0 ? result[to + x - row - step] : 0;
                int guess = kind switch { 1 => left, 2 => up, 3 => (left + up) / 2, 4 => Paeth(left, up, corner), _ => 0 };
                result[to + x] = (byte)(data[from + x] + guess);
            }
        }
        return result;
    }

    static int Paeth(int left, int up, int corner)
    {
        int guess = left + up - corner, a = Math.Abs(guess - left), b = Math.Abs(guess - up), c = Math.Abs(guess - corner);
        return a <= b && a <= c ? left : b <= c ? up : corner;
    }

    static byte[] Lzw(byte[] data, int early)
    {
        var result = new MemoryStream();
        var table = new List<byte[]>();
        void Reset()
        {
            table.Clear();
            for (int i = 0; i < 258; i++) table.Add(i < 256 ? [(byte)i] : []);
        }
        Reset();
        int width = 9, bits = 0, count = 0;
        byte[]? previous = null;
        foreach (byte value in data)
        {
            bits = bits << 8 | value;
            count += 8;
            if (count < width) continue;
            int code = bits >> (count - width) & ((1 << width) - 1);
            count -= width;
            bits &= (1 << count) - 1;
            if (code == 257) break;
            if (code == 256)
            {
                Reset();
                (width, previous) = (9, null);
                continue;
            }
            byte[] its = code < table.Count ? table[code] : previous is null ? [] : [.. previous, previous[0]];
            result.Write(its);
            if (previous is not null && its.Length > 0) table.Add([.. previous, its[0]]);
            previous = its;
            width = table.Count + early >= 2048 ? 12 : table.Count + early >= 1024 ? 11 : table.Count + early >= 512 ? 10 : 9;
        }
        return result.ToArray();
    }

    static byte[] Ascii85(byte[] data)
    {
        var result = new MemoryStream();
        long group = 0;
        int count = 0;
        foreach (byte value in data)
        {
            if (value == '~') break;
            if (value == 'z' && count == 0) result.Write([0, 0, 0, 0]);
            if (value is < (byte)'!' or > (byte)'u') continue;
            group = group * 85 + value - '!';
            if (++count < 5) continue;
            result.Write([(byte)(group >> 24), (byte)(group >> 16), (byte)(group >> 8), (byte)group]);
            (group, count) = (0, 0);
        }
        if (count > 1)
        {
            for (int i = count; i < 5; i++) group = group * 85 + 84;
            for (int i = 0; i < count - 1; i++) result.WriteByte((byte)(group >> (24 - 8 * i)));
        }
        return result.ToArray();
    }

    static byte[] RunLength(byte[] data)
    {
        var result = new MemoryStream();
        for (int i = 0; i < data.Length && data[i] != 128;)
        {
            int length = data[i++];
            if (length < 128)
            {
                result.Write(data, i, Math.Min(length + 1, data.Length - i));
                i += length + 1;
            }
            else if (i < data.Length)
            {
                for (int k = 0; k < 257 - length; k++) result.WriteByte(data[i]);
                i++;
            }
        }
        return result.ToArray();
    }

    // ---- Страницы ----

    public List<PdfPage> Pages()
    {
        var pages = new List<PdfPage>();
        var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
        Visit(Get<Dictionary<string, object?>>(Get<Dictionary<string, object?>>(_trailer, "Root")!, "Pages"), [], 0);
        return pages;

        void Visit(Dictionary<string, object?>? node, Dictionary<string, object?> inherited, int depth)
        {
            if (node is null || depth > 60 || !visited.Add(node)) return;
            var its = new Dictionary<string, object?>(inherited);
            foreach (string name in (string[])["Resources", "MediaBox", "CropBox", "Rotate"])
                if (node.GetValueOrDefault(name) is { } own) its[name] = own;
            if (Get(node.GetValueOrDefault("Kids")) is List<object?> kids)
            {
                foreach (var kid in kids) Visit(Get(kid) as Dictionary<string, object?>, its, depth + 1);
                return;
            }
            var box = BoxOf(its.GetValueOrDefault("CropBox")) ?? BoxOf(its.GetValueOrDefault("MediaBox")) ?? (0, 0, 612, 792);
            int turn = ((int)(Get(its.GetValueOrDefault("Rotate")) as double? ?? 0) % 360 + 360) % 360;
            pages.Add(new(node, Get<Dictionary<string, object?>>(its, "Resources") ?? [], box, turn));
        }
    }

    public (double Left, double Bottom, double Right, double Top)? BoxOf(object? value)
    {
        if (Get(value) is not List<object?> { Count: >= 4 } list) return null;
        double[] sides = [.. list.Take(4).Select(side => Get(side) as double? ?? 0)];
        var box = (Math.Min(sides[0], sides[2]), Math.Min(sides[1], sides[3]), Math.Max(sides[0], sides[2]), Math.Max(sides[1], sides[3]));
        return box.Item3 - box.Item1 > 1 && box.Item4 - box.Item2 > 1 ? box : null;
    }
}
