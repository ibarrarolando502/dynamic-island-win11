using System.Numerics;

namespace Island.Convert.Pictures;

/// <summary>
/// Сжимает картинку в WebP без потерь, RFC 9649: точка в точку, вместе с прозрачностью. Точки предсказываются по соседям, повторы записываются ссылками назад,
/// а остаток — кодами Хаффмана. Картинки, в которых мало цветов, записываются номерами из палитры.
/// </summary>
public static class WebpExact
{
    const int MinRepeat = 3, MaxRepeat = 4096, Window = 1 << 20;
    const int Literals = 256, Lengths = 24, Distances = 40;

    /// <param name="bgra">Точки подряд, строками сверху вниз, прозрачность отдельно от цвета.</param>
    public static byte[] Encode(byte[] bgra, int width, int height, CancellationToken cancel)
    {
        if (width > WebpPhoto.MaxSide || height > WebpPhoto.MaxSide) throw new WorkException(L($"картинка шире {WebpPhoto.MaxSide} точек, а в WebP больше не помещается", $"the picture is wider than {WebpPhoto.MaxSide} pixels, the most WebP can hold"));
        var pixels = new uint[width * height];
        bool hasAlpha = false;
        for (int i = 0; i < pixels.Length; i++)
        {
            uint pixel = BitConverter.ToUInt32(bgra, i * 4), alpha = pixel >> 24;
            hasAlpha |= alpha != 255;
            pixels[i] = alpha == 0 ? 0 : pixel; // цвет совсем прозрачной точки никто не увидит
        }

        var output = new Writer();
        output.Put(0x2F, 8);
        output.Put((uint)width - 1, 14);
        output.Put((uint)height - 1, 14);
        output.Put(hasAlpha ? 1u : 0, 1);
        output.Put(0, 3);
        int columns = width;
        if (Palette(pixels) is { } palette) (pixels, columns) = WritePalette(output, pixels, palette, width, height);
        else
        {
            output.Put(1, 1);
            output.Put(2, 2); // красный и синий записаны как разница с зелёным
            Parallel.For(0, height, y =>
            {
                for (int i = y * width; i < (y + 1) * width; i++)
                {
                    uint pixel = pixels[i], green = pixel >> 8 & 0xFF;
                    pixels[i] = pixel & 0xFF00FF00 | (pixel & 0x00FF00FF) + 0x01000100 - (green << 16 | green) & 0x00FF00FF;
                }
            });
            pixels = Predict(output, pixels, width, height, cancel);
        }
        output.Put(0, 1); // преобразований больше нет
        Write(output, pixels, columns, isMain: true, cancel);
        return WebpFile.Wrap("VP8L"u8, output.Finish());
    }

    // ---- Биты и коды ----

    sealed class Writer
    {
        byte[] _data = new byte[1 << 16];
        int _count, _used;
        ulong _bits;

        public void Put(uint value, int bits)
        {
            _bits |= (ulong)value << _used;
            _used += bits;
            while (_used >= 8)
            {
                if (_count == _data.Length) Array.Resize(ref _data, 2 * _count);
                _data[_count++] = (byte)_bits;
                _bits >>= 8;
                _used -= 8;
            }
        }

        public ReadOnlySpan<byte> Finish()
        {
            if (_used > 0) Put(0, 8 - _used);
            return _data.AsSpan(0, _count);
        }
    }

    /// <summary>Код Хаффмана: частые знаки короче редких.</summary>
    sealed class Codes
    {
        readonly byte[] _lengths;
        readonly uint[] _codes;

        public Codes(int[] counts, int limit)
        {
            _lengths = LengthsOf(counts, limit);
            _codes = new uint[counts.Length];
            var perLength = new int[limit + 2];
            foreach (byte length in _lengths) if (length > 0) perLength[length]++;
            var next = new uint[limit + 2];
            uint code = 0;
            for (int length = 1; length <= limit; length++) next[length] = code = code + (uint)perLength[length - 1] << 1;
            for (int i = 0; i < counts.Length; i++)
            {
                int length = _lengths[i];
                if (length == 0) continue;
                uint its = next[length]++, turned = 0; // в файле биты кода идут задом наперёд
                for (int bit = 0; bit < length; bit++) turned |= (its >> bit & 1) << (length - 1 - bit);
                _codes[i] = turned;
            }
        }

        /// <summary>Длины не больше предела: если дерево вышло глубже, редкие знаки считаются чаще, чем они есть.</summary>
        static byte[] LengthsOf(int[] counts, int limit)
        {
            var lengths = new byte[counts.Length];
            int[] used = [.. Enumerable.Range(0, counts.Length).Where(i => counts[i] > 0)];
            if (used.Length == 0) return lengths;
            if (used.Length == 1)
            {
                lengths[used[0]] = 1;
                return lengths;
            }
            for (int least = 1; ; least *= 2)
            {
                var queue = new PriorityQueue<int, (long, int)>();
                var parents = new int[2 * used.Length];
                var weights = new long[2 * used.Length];
                for (int i = 0; i < used.Length; i++) queue.Enqueue(i, (weights[i] = Math.Max(counts[used[i]], least), i));
                int node = used.Length;
                while (queue.Count > 1)
                {
                    int a = queue.Dequeue(), b = queue.Dequeue();
                    parents[a] = parents[b] = node;
                    queue.Enqueue(node, (weights[node] = weights[a] + weights[b], node));
                    node++;
                }
                var depths = new int[node];
                int deepest = 0;
                for (int i = node - 2; i >= 0; i--) deepest = Math.Max(deepest, depths[i] = depths[parents[i]] + 1);
                if (deepest > limit) continue;
                for (int i = 0; i < used.Length; i++) lengths[used[i]] = (byte)depths[i];
                return lengths;
            }
        }

        public void Put(Writer output, int symbol) => output.Put(_codes[symbol], _lengths[symbol]);

        /// <summary>Записывает сами длины. Код с единственным знаком дальше не занимает ни бита.</summary>
        public void Describe(Writer output)
        {
            int[] used = [.. Enumerable.Range(0, _lengths.Length).Where(i => _lengths[i] > 0)];
            if (used.Length <= 2 && used.All(symbol => symbol < 256))
            {
                output.Put(1, 1);
                output.Put(used.Length == 2 ? 1u : 0, 1);
                int first = used.Length > 0 ? used[0] : 0;
                output.Put(first > 1 ? 1u : 0, 1);
                output.Put((uint)first, first > 1 ? 8 : 1);
                if (used.Length == 2) output.Put((uint)used[1], 8);
            }
            else
            {
                output.Put(0, 1);
                var (symbols, extras) = Shorten(_lengths);
                var counts = new int[19];
                foreach (byte symbol in symbols) counts[symbol]++;
                var codes = new Codes(counts, 7);
                ReadOnlySpan<byte> order = [17, 18, 0, 1, 2, 3, 4, 5, 16, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15];
                int count = 19;
                while (count > 4 && codes._lengths[order[count - 1]] == 0) count--;
                output.Put((uint)count - 4, 4);
                for (int i = 0; i < count; i++) output.Put(codes._lengths[order[i]], 3);
                output.Put(0, 1); // длины записаны для всего алфавита
                if (counts.Count(value => value > 0) == 1) Array.Clear(codes._lengths);
                for (int i = 0; i < symbols.Count; i++)
                {
                    codes.Put(output, symbols[i]);
                    if (symbols[i] >= 16) output.Put(extras[i], symbols[i] switch { 16 => 2, 17 => 3, _ => 7 });
                }
            }
            if (used.Length == 1)
            {
                Array.Clear(_lengths);
                Array.Clear(_codes);
            }
        }

        /// <summary>Подряд идущие одинаковые длины записываются одним знаком: 16 — повторить прошлую, 17 и 18 — много нулей.</summary>
        static (List<byte> Symbols, List<byte> Extras) Shorten(byte[] lengths)
        {
            List<byte> symbols = [], extras = [];
            void Add(int symbol, int extra)
            {
                symbols.Add((byte)symbol);
                extras.Add((byte)extra);
            }
            int previous = 8;
            for (int i = 0; i < lengths.Length;)
            {
                int value = lengths[i], run = 1;
                while (i + run < lengths.Length && lengths[i + run] == value) run++;
                i += run;
                if (value == 0)
                {
                    while (run > 0)
                    {
                        int part = Math.Min(run, 138);
                        if (part < 3) for (int k = 0; k < part; k++) Add(0, 0);
                        else if (part < 11) Add(17, part - 3);
                        else Add(18, part - 11);
                        run -= part;
                    }
                    continue;
                }
                if (value != previous)
                {
                    Add(value, 0);
                    run--;
                    previous = value;
                }
                while (run > 0)
                {
                    int part = Math.Min(run, 6);
                    if (part < 3) for (int k = 0; k < part; k++) Add(value, 0);
                    else Add(16, part - 3);
                    run -= part;
                }
            }
            return (symbols, extras);
        }
    }

    /// <summary>Длина повтора или расстояние: знак показывает порядок величины, а биты следом уточняют её.</summary>
    static (int Symbol, int Bits, uint Extra) Split(int value)
    {
        if (value <= 2) return (value - 1, 0, 0);
        int its = value - 1, high = BitOperations.Log2((uint)its), second = its >> (high - 1) & 1;
        return (2 * high + second, high - 1, (uint)(its & ((1 << (high - 1)) - 1)));
    }

    // ---- Повторы ----

    /// <summary>Близкие точки, для которых в формате есть короткие номера: столбцов влево и строк вверх.</summary>
    static readonly (int Left, int Up)[] s_near =
    [
        (0, 1), (1, 0), (1, 1), (-1, 1), (0, 2), (2, 0), (1, 2), (-1, 2), (2, 1), (-2, 1), (2, 2), (-2, 2), (0, 3), (3, 0), (1, 3), (-1, 3), (3, 1), (-3, 1), (2, 3), (-2, 3), (3, 2), (-3, 2), (0, 4), (4, 0), (1, 4), (-1, 4), (4, 1), (-4, 1), (3, 3), (-3, 3),
        (2, 4), (-2, 4), (4, 2), (-4, 2), (0, 5), (3, 4), (-3, 4), (4, 3), (-4, 3), (5, 0), (1, 5), (-1, 5), (5, 1), (-5, 1), (2, 5), (-2, 5), (5, 2), (-5, 2), (4, 4), (-4, 4), (3, 5), (-3, 5), (5, 3), (-5, 3), (0, 6), (6, 0), (1, 6), (-1, 6), (6, 1), (-6, 1),
        (2, 6), (-2, 6), (6, 2), (-6, 2), (4, 5), (-4, 5), (5, 4), (-5, 4), (3, 6), (-3, 6), (6, 3), (-6, 3), (0, 7), (7, 0), (1, 7), (-1, 7), (5, 5), (-5, 5), (7, 1), (-7, 1), (4, 6), (-4, 6), (6, 4), (-6, 4), (2, 7), (-2, 7), (7, 2), (-7, 2), (3, 7), (-3, 7),
        (7, 3), (-7, 3), (5, 6), (-5, 6), (6, 5), (-6, 5), (8, 0), (4, 7), (-4, 7), (7, 4), (-7, 4), (8, 1), (8, 2), (6, 6), (-6, 6), (8, 3), (5, 7), (-5, 7), (7, 5), (-7, 5), (8, 4), (6, 7), (-6, 7), (7, 6), (-7, 6), (8, 5), (7, 7), (-7, 7), (8, 6), (8, 7),
    ];

    /// <summary>Одна запись: точка или повтор. Расстояние 0 — точка.</summary>
    readonly record struct Token(int Length, int Distance);

    static List<Token> FindRepeats(uint[] pixels, int width, CancellationToken cancel)
    {
        var tokens = new List<Token>(pixels.Length / 4 + 16);
        const int hashBits = 18, chain = 48;
        var heads = new int[1 << hashBits];
        var links = new int[pixels.Length];
        Array.Fill(heads, -1);
        int HashAt(int i) => (int)((pixels[i] * 0x9E3779B1u ^ pixels[i + 1] * 0x85EBCA6Bu) >> (32 - hashBits));
        void Remember(int i)
        {
            if (i + 1 >= pixels.Length) return;
            int hash = HashAt(i);
            links[i] = heads[hash];
            heads[hash] = i;
        }
        int Match(int from, int at)
        {
            int limit = Math.Min(MaxRepeat, pixels.Length - at);
            return pixels.AsSpan(from, limit).CommonPrefixLength(pixels.AsSpan(at, limit));
        }
        (int Length, int Distance) Best(int at)
        {
            if (at + MinRepeat > pixels.Length) return default;
            int best = 0, distance = 0;
            // Соседняя точка и точка строкой выше: такие ссылки короче всего.
            if (at >= 1 && Match(at - 1, at) is var run && run > best) (best, distance) = (run, 1);
            if (at >= width && Match(at - width, at) is var above && above > best) (best, distance) = (above, width);
            int from = heads[HashAt(at)];
            for (int i = 0; i < chain && from >= 0 && at - from <= Window && best < MaxRepeat; i++, from = links[from])
            {
                if (at + best < pixels.Length && pixels[from + best] != pixels[at + best]) continue;
                int length = Match(from, at);
                if (length > best + (at - from > 4096 ? 1 : 0)) (best, distance) = (length, at - from);
            }
            return best >= MinRepeat + (distance > 65536 ? 1 : 0) ? (best, distance) : default;
        }

        for (int at = 0; at < pixels.Length;)
        {
            if ((tokens.Count & 0xFFFF) == 0) cancel.ThrowIfCancellationRequested();
            var (length, distance) = Best(at);
            Remember(at);
            if (length > 0 && length < 64 && at + 1 < pixels.Length && Best(at + 1).Length > length + 1) length = 0; // со следующей точки повтор длиннее
            if (length == 0)
            {
                tokens.Add(default);
                at++;
                continue;
            }
            tokens.Add(new(length, distance));
            // Внутри длинных одноцветных мест запоминать каждую точку незачем: цепочки разрослись бы.
            for (int i = 1; i < length; i++) if (length < 256 || i % 8 == 0) Remember(at + i);
            at += length;
        }
        return tokens;
    }

    // ---- Запись точек ----

    static void Write(Writer output, uint[] pixels, int width, bool isMain, CancellationToken cancel)
    {
        var tokens = FindRepeats(pixels, width, cancel);
        var plane = new Dictionary<int, int>();
        for (int i = 0; i < s_near.Length; i++) plane.TryAdd(s_near[i].Left + s_near[i].Up * width, i + 1);
        int CodeOf(int distance) => plane.TryGetValue(distance, out int near) ? near : distance + 120;

        // Недавние цвета можно назвать номером. Сколько их помнить, решает проба.
        int[][] Count(int cacheBits)
        {
            int[][] counts = [new int[Literals + Lengths + (cacheBits > 0 ? 1 << cacheBits : 0)], new int[256], new int[256], new int[256], new int[Distances]];
            var cache = new uint[cacheBits > 0 ? 1 << cacheBits : 0];
            int at = 0;
            foreach (var token in tokens)
            {
                if (token.Distance > 0)
                {
                    counts[0][Literals + Split(token.Length).Symbol]++;
                    counts[4][Split(CodeOf(token.Distance)).Symbol]++;
                }
                else
                {
                    uint pixel = pixels[at];
                    int slot = cacheBits > 0 ? (int)(pixel * 0x1E35A7BDu >> (32 - cacheBits)) : -1;
                    if (slot >= 0 && cache[slot] == pixel) counts[0][Literals + Lengths + slot]++;
                    else
                    {
                        counts[0][pixel >> 8 & 0xFF]++;
                        counts[1][pixel >> 16 & 0xFF]++;
                        counts[2][pixel & 0xFF]++;
                        counts[3][pixel >> 24]++;
                    }
                }
                int end = at + Math.Max(1, token.Length);
                if (cacheBits > 0) for (; at < end; at++) cache[pixels[at] * 0x1E35A7BDu >> (32 - cacheBits)] = pixels[at];
                at = end;
            }
            return counts;
        }
        static double Bits(int[][] counts)
        {
            double bits = 0;
            foreach (int[] table in counts)
            {
                double total = table.Sum(value => (long)value);
                foreach (int value in table) if (value > 0) bits += value * Math.Log2(total / value) + 4;
            }
            return bits;
        }

        int chosen = 0;
        int[][] its = Count(0);
        double best = Bits(its);
        if (isMain)
            foreach (int bits in (int[])[4, 7, 10])
                if (Count(bits) is var other && Bits(other) is var price && price < best) (chosen, its, best) = (bits, other, price);

        output.Put(chosen > 0 ? 1u : 0, 1);
        if (chosen > 0) output.Put((uint)chosen, 4);
        if (isMain) output.Put(0, 1); // коды одни на всю картинку
        var codes = its.Select(table => new Codes(table, 15)).ToArray();
        foreach (var code in codes) code.Describe(output);

        var colors = new uint[chosen > 0 ? 1 << chosen : 0];
        int position = 0;
        foreach (var token in tokens)
        {
            if (token.Distance > 0)
            {
                var (symbol, bits, extra) = Split(token.Length);
                codes[0].Put(output, Literals + symbol);
                output.Put(extra, bits);
                (symbol, bits, extra) = Split(CodeOf(token.Distance));
                codes[4].Put(output, symbol);
                output.Put(extra, bits);
            }
            else
            {
                uint pixel = pixels[position];
                int slot = chosen > 0 ? (int)(pixel * 0x1E35A7BDu >> (32 - chosen)) : -1;
                if (slot >= 0 && colors[slot] == pixel) codes[0].Put(output, Literals + Lengths + slot);
                else
                {
                    codes[0].Put(output, (int)(pixel >> 8 & 0xFF));
                    codes[1].Put(output, (int)(pixel >> 16 & 0xFF));
                    codes[2].Put(output, (int)(pixel & 0xFF));
                    codes[3].Put(output, (int)(pixel >> 24));
                }
            }
            int end = position + Math.Max(1, token.Length);
            if (chosen > 0) for (; position < end; position++) colors[pixels[position] * 0x1E35A7BDu >> (32 - chosen)] = pixels[position];
            position = end;
        }
    }

    // ---- Палитра ----

    /// <returns>null, если цветов больше 256.</returns>
    static uint[]? Palette(uint[] pixels)
    {
        var colors = new HashSet<uint>();
        uint last = pixels[0] + 1;
        foreach (uint pixel in pixels)
        {
            if (pixel == last) continue;
            last = pixel;
            if (colors.Add(pixel) && colors.Count > 256) return null;
        }
        return [.. colors.Order()];
    }

    /// <summary>Заменяет цвета номерами; если их мало, в одну точку упаковывается по несколько соседних.</summary>
    /// <returns>Новые точки и сколько их теперь в строке.</returns>
    static (uint[] Pixels, int Columns) WritePalette(Writer output, uint[] pixels, uint[] palette, int width, int height)
    {
        output.Put(1, 1);
        output.Put(3, 2);
        output.Put((uint)palette.Length - 1, 8);
        var changes = new uint[palette.Length];
        for (int i = 0; i < palette.Length; i++) changes[i] = i == 0 ? palette[0] : Subtract(palette[i], palette[i - 1]);
        Write(output, changes, palette.Length, isMain: false, default);

        int shift = palette.Length <= 2 ? 3 : palette.Length <= 4 ? 2 : palette.Length <= 16 ? 1 : 0, bits = 8 >> shift, columns = (width + (1 << shift) - 1) >> shift;
        var numbers = new Dictionary<uint, uint>();
        for (int i = 0; i < palette.Length; i++) numbers[palette[i]] = (uint)i;
        var packed = new uint[columns * height];
        uint lastColor = pixels[0], lastNumber = numbers[lastColor];
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                uint pixel = pixels[y * width + x];
                if (pixel != lastColor) (lastColor, lastNumber) = (pixel, numbers[pixel]);
                packed[y * columns + (x >> shift)] |= lastNumber << 8 + (x & (1 << shift) - 1) * bits;
            }
        for (int i = 0; i < packed.Length; i++) packed[i] |= 0xFF000000;
        return (packed, columns);
    }

    // ---- Предсказание ----

    static uint Subtract(uint a, uint b) => (a & 0xFF00FF00) + 0x00FF00FF - (b & 0xFF00FF00) & 0xFF00FF00 | (a & 0x00FF00FF) + 0xFF00FF00 - (b & 0x00FF00FF) & 0x00FF00FF;
    static uint Average(uint a, uint b) => ((a ^ b) & 0xFEFEFEFE) / 2 + (a & b);

    static uint Guess(int mode, uint left, uint top, uint topRight, uint topLeft)
    {
        switch (mode)
        {
            case 0: return 0xFF000000;
            case 1: return left;
            case 2: return top;
            case 3: return topRight;
            case 4: return topLeft;
            case 5: return Average(Average(left, topRight), top);
            case 6: return Average(left, topLeft);
            case 7: return Average(left, top);
            case 8: return Average(topLeft, top);
            case 9: return Average(top, topRight);
            case 10: return Average(Average(left, topLeft), Average(top, topRight));
            case 11:
                int toLeft = 0, toTop = 0;
                for (int shift = 0; shift < 32; shift += 8)
                {
                    int corner = (int)(topLeft >> shift & 0xFF);
                    toLeft += Math.Abs((int)(top >> shift & 0xFF) - corner);
                    toTop += Math.Abs((int)(left >> shift & 0xFF) - corner);
                }
                return toLeft < toTop ? left : top;
            default:
                uint middle = Average(left, top), result = 0;
                for (int shift = 0; shift < 32; shift += 8)
                {
                    int corner = (int)(topLeft >> shift & 0xFF), value;
                    if (mode == 12) value = (int)(left >> shift & 0xFF) + (int)(top >> shift & 0xFF) - corner;
                    else
                    {
                        int its = (int)(middle >> shift & 0xFF);
                        value = its + (its - corner) / 2;
                    }
                    result |= (uint)Math.Clamp(value, 0, 255) << shift;
                }
                return result;
        }
    }

    /// <summary>Для каждого квадрата 16×16 выбирает способ, после которого остаётся меньше всего.</summary>
    static uint[] Predict(Writer output, uint[] pixels, int width, int height, CancellationToken cancel)
    {
        const int bits = 4, side = 1 << bits;
        int columns = (width + side - 1) / side, rows = (height + side - 1) / side;
        var modes = new uint[columns * rows];
        var result = new uint[pixels.Length];
        // Цена остатка: сколько примерно битов займёт число от -128 до 127.
        var price = new byte[256];
        for (int i = 0; i < 256; i++) price[i] = (byte)(i == 0 ? 1 : 2 * BitOperations.Log2((uint)Math.Abs((int)(sbyte)i)) + 3);

        uint At(int mode, int x, int y)
        {
            int i = y * width + x;
            return y == 0 ? x == 0 ? 0xFF000000 : pixels[i - 1] : x == 0 ? pixels[i - width] : Guess(mode, pixels[i - 1], pixels[i - width], pixels[i - width + 1], pixels[i - width - 1]);
        }
        Parallel.For(0, rows, new ParallelOptions { CancellationToken = cancel }, row =>
        {
            for (int column = 0; column < columns; column++)
            {
                int right = Math.Min(width, (column + 1) * side), bottom = Math.Min(height, (row + 1) * side), best = 0;
                long bestPrice = long.MaxValue;
                for (int mode = 0; mode < 14; mode++)
                {
                    long sum = 0;
                    for (int y = row * side; y < bottom && sum < bestPrice; y++)
                        for (int x = column * side; x < right; x++)
                        {
                            uint rest = Subtract(pixels[y * width + x], At(mode, x, y));
                            sum += price[rest & 0xFF] + price[rest >> 8 & 0xFF] + price[rest >> 16 & 0xFF] + price[rest >> 24];
                        }
                    if (sum < bestPrice) (bestPrice, best) = (sum, mode);
                }
                modes[row * columns + column] = 0xFF000000 | (uint)best << 8;
                for (int y = row * side; y < bottom; y++)
                    for (int x = column * side; x < right; x++) result[y * width + x] = Subtract(pixels[y * width + x], At(best, x, y));
            }
        });
        output.Put(1, 1);
        output.Put(0, 2);
        output.Put(bits - 2, 3);
        Write(output, modes, columns, isMain: false, cancel);
        return result;
    }
}
