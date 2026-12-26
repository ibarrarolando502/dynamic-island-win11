namespace Island.Convert.Pictures;

/// <summary>
/// Сжимает фотографию в WebP с потерями: это один ключевой кадр VP8, RFC 6386. Квадрат 16×16 точек предсказывается по соседям целиком или по частям 4×4,
/// выбирается то, что дешевле с учётом и ошибки, и записи, а в файл уходит только разница.
/// </summary>
public static unsafe class WebpPhoto
{
    public const int MaxSide = 16383;

    /// <param name="bgra">Точки подряд, строками сверху вниз; прозрачность не учитывается.</param>
    /// <param name="quality">0..100, как у JPEG.</param>
    public static byte[] Encode(byte[] bgra, int width, int height, int quality, CancellationToken cancel)
    {
        if (width > MaxSide || height > MaxSide) throw new WorkException(L($"картинка шире {MaxSide} точек, а в WebP больше не помещается", $"the picture is wider than {MaxSide} pixels, the most WebP can hold"));
        double part = quality / 100.0, linear = part < 0.75 ? part * 2 / 3 : 2 * part - 1;
        int step = Math.Clamp((int)(127 * (1 - Math.Cbrt(linear))), 0, 127);
        byte[] frame = new Frame(bgra, width, height, step, cancel).Encode();
        return WebpFile.Wrap("VP8 "u8, frame);
    }

    /// <summary>Записывает двоичные решения, тратя на вероятные меньше бита.</summary>
    internal sealed class Bits
    {
        byte[] _data = new byte[1 << 16];
        int _count, _left = 24;
        uint _range = 255, _bottom;

        public int Count => _count;

        public bool Put(bool value, int zero)
        {
            uint split = 1 + ((_range - 1) * (uint)zero >> 8);
            if (value)
            {
                _bottom += split;
                _range -= split;
            }
            else _range = split;
            while (_range < 128)
            {
                _range <<= 1;
                if ((_bottom & 0x80000000) != 0) Carry();
                _bottom <<= 1;
                if (--_left > 0) continue;
                Add((byte)(_bottom >> 24));
                _bottom &= 0xFFFFFF;
                _left = 8;
            }
            return value;
        }

        void Carry()
        {
            int i = _count - 1;
            while (_data[i] == 255) _data[i--] = 0;
            _data[i]++;
        }

        void Add(byte value)
        {
            if (_count == _data.Length) Array.Resize(ref _data, 2 * _count);
            _data[_count++] = value;
        }

        public void Number(int value, int bits)
        {
            while (--bits >= 0) Put((value >> bits & 1) != 0, 128);
        }

        public ReadOnlySpan<byte> Finish()
        {
            int c = _left;
            uint v = _bottom;
            if ((v & 1u << (32 - c)) != 0) Carry();
            v <<= c & 7;
            for (c >>= 3; --c >= 0;) v <<= 8;
            for (int i = 0; i < 4; i++, v <<= 8) Add((byte)(v >> 24));
            return _data.AsSpan(0, _count);
        }
    }

    /// <summary>Шаг, с которым округляются числа блока, и насколько охотно они округляются вверх.</summary>
    readonly record struct Step(int Dc, int Ac, int DcBias, int AcBias);

    const int DcMode = 0, TmMode = 1, VeMode = 2, HeMode = 3; // те же номера и у квадрата 16×16, и у части 4×4
    const int Kinds = 4, KindBands = 8, Neighbors = 3, Branches = 11;

    sealed class Frame
    {
        readonly int _width, _height, _columns, _rows, _yStride, _uvStride, _index;
        readonly byte[] _y, _u, _v;             // исходник
        readonly byte[] _y2, _u2, _v2;          // то, что увидит тот, кто откроет файл: предсказания строятся по нему
        readonly short[] _levels;               // все числа всех блоков, по 25 блоков на квадрат
        readonly byte[] _modes, _uvModes;       // 16 — квадрат разбит на части
        readonly byte[] _small;                 // способы предсказания частей
        readonly bool[] _skipped;
        readonly Step _yStep, _y2Step, _uvStep;
        readonly double _price;                 // во сколько единиц ошибки обходится один бит
        readonly CancellationToken _cancel;
        readonly byte[] _probabilities = Vp8Tables.Coefficients.ToArray();
        static readonly ushort[] s_cost = [.. Enumerable.Range(0, 256).Select(p => (ushort)Math.Round(-Math.Log2(Math.Max(p, 1) / 256.0) * 256))]; // в долях 1/256 бита

        // Соседи: были ли в блоке сверху и слева ненулевые числа. По 4 на яркость, по 2 на каждый цвет и одно на средние.
        readonly byte[] _above, _beside = new byte[9];

        public Frame(byte[] bgra, int width, int height, int index, CancellationToken cancel)
        {
            (_width, _height, _index, _cancel) = (width, height, index, cancel);
            (_columns, _rows) = ((width + 15) / 16, (height + 15) / 16);
            (_yStride, _uvStride) = (_columns * 16, _columns * 8);
            (_y, _u, _v) = (new byte[_yStride * _rows * 16], new byte[_uvStride * _rows * 8], new byte[_uvStride * _rows * 8]);
            (_y2, _u2, _v2) = (new byte[_y.Length], new byte[_u.Length], new byte[_v.Length]);
            int count = _columns * _rows;
            _levels = new short[count * 25 * 16];
            (_modes, _uvModes, _small, _skipped) = (new byte[count], new byte[count], new byte[count * 16], new bool[count]);
            _above = new byte[_columns * 9];
            int dc = Vp8Tables.DcSteps[index], ac = Vp8Tables.AcSteps[index];
            _yStep = new(dc, ac, 96, 110);
            _y2Step = new(dc * 2, Math.Max(8, ac * 155 / 100), 96, 108);
            _uvStep = new(Math.Min(132, dc), ac, 110, 115);
            _price = 0.018 * ac * ac;
            ToYuv(bgra);
        }

        /// <summary>Цвет хранится вчетверо реже яркости: глаз этого почти не замечает.</summary>
        void ToYuv(byte[] bgra)
        {
            int fullHeight = _rows * 16;
            Parallel.For(0, fullHeight, y =>
            {
                int row = Math.Min(y, _height - 1) * _width * 4;
                for (int x = 0; x < _yStride; x++)
                {
                    int at = row + Math.Min(x, _width - 1) * 4;
                    _y[y * _yStride + x] = (byte)((16839 * bgra[at + 2] + 33059 * bgra[at + 1] + 6420 * bgra[at] + (16 << 16) + (1 << 15)) >> 16);
                }
            });
            Parallel.For(0, fullHeight / 2, y =>
            {
                for (int x = 0; x < _uvStride; x++)
                {
                    int r = 0, g = 0, b = 0;
                    for (int dy = 0; dy < 2; dy++)
                        for (int dx = 0; dx < 2; dx++)
                        {
                            int at = (Math.Min(2 * y + dy, _height - 1) * _width + Math.Min(2 * x + dx, _width - 1)) * 4;
                            (b, g, r) = (b + bgra[at], g + bgra[at + 1], r + bgra[at + 2]);
                        }
                    _u[y * _uvStride + x] = (byte)Math.Clamp((-9719 * r - 19081 * g + 28800 * b + (128 << 18) + (1 << 17)) >> 18, 0, 255);
                    _v[y * _uvStride + x] = (byte)Math.Clamp((28800 * r - 24116 * g - 4684 * b + (128 << 18) + (1 << 17)) >> 18, 0, 255);
                }
            });
        }

        public byte[] Encode()
        {
            long headerBits = 0;
            for (int row = 0; row < _rows; row++)
            {
                _cancel.ThrowIfCancellationRequested();
                Array.Clear(_beside);
                for (int column = 0; column < _columns; column++)
                {
                    // Описание всех квадратов обязано уместиться в 512 КБ: у огромной фотографии на разбиение 4×4 места хватает не всем.
                    bool canSplit = headerBits < 480L * 1024 * 8 / (_columns * _rows) * (row * _columns + column + 64);
                    headerBits += Choose(column, row, canSplit);
                }
            }
            return Write();
        }

        // ---- Выбор ----

        /// <returns>Сколько примерно бит займёт описание квадрата.</returns>
        int Choose(int column, int row, bool canSplit)
        {
            int at = row * _columns + column;
            byte* above = stackalloc byte[16 + 4 + 1], beside = stackalloc byte[16];
            fixed (byte* source = &_y[row * 16 * _yStride + column * 16], result = &_y2[row * 16 * _yStride + column * 16])
            {
                Edges(result, _yStride, 16, column, row, above, beside);
                above++;
                if (row > 0 && column + 1 < _columns) for (int i = 0; i < 4; i++) above[16 + i] = result[16 + i - _yStride];
                else for (int i = 0; i < 4; i++) above[16 + i] = row == 0 ? (byte)127 : above[15];

                // Целиком.
                short* levels = stackalloc short[25 * 16], best = stackalloc short[25 * 16];
                byte* guess = stackalloc byte[256], drawn = stackalloc byte[256], bestDrawn = stackalloc byte[256];
                double bestScore = double.MaxValue;
                int bestMode = 0;
                for (int mode = 0; mode < 4; mode++)
                {
                    Predict(mode, 16, above, beside, column > 0, row > 0, guess);
                    var (error, bits) = Try16(source, guess, drawn, levels, column);
                    double score = error + _price * (bits / 256.0 + (mode is DcMode or VeMode ? 2 : 3));
                    if (score >= bestScore) continue;
                    (bestScore, bestMode) = (score, mode);
                    Copy(levels, best, 25 * 16);
                    Buffer.MemoryCopy(drawn, bestDrawn, 256, 256);
                }

                // Частями 4×4: предсказание каждой видит уже готовые соседние.
                int modeBits = 3;
                if (canSplit)
                {
                    byte* modes = stackalloc byte[16];
                    var (score, bits) = Try4(source, above, beside, drawn, levels, modes, column, row, bestScore);
                    if (score < bestScore)
                    {
                        bestMode = 16;
                        modeBits = bits;
                        Copy(levels, best, 25 * 16);
                        Buffer.MemoryCopy(drawn, bestDrawn, 256, 256);
                        for (int i = 0; i < 16; i++) _small[at * 16 + i] = modes[i];
                    }
                }
                _modes[at] = (byte)bestMode;
                if (bestMode < 16) for (int i = 0; i < 16; i++) _small[at * 16 + i] = (byte)bestMode;
                for (int y = 0; y < 16; y++) Buffer.MemoryCopy(bestDrawn + y * 16, result + y * _yStride, 16, 16);
                fixed (short* saved = &_levels[at * 400]) Copy(best, saved, 25 * 16);
                ChooseColor(column, row, at);
                Remember(at, column);
                return modeBits + 3;
            }
        }

        static void Copy(short* from, short* to, int count) => Buffer.MemoryCopy(from, to, count * 2, count * 2);

        /// <summary>Точки над квадратом и слева от него. За краем картинки формат велит считать, что сверху 127, а слева 129.</summary>
        static void Edges(byte* result, int stride, int size, int column, int row, byte* above, byte* beside)
        {
            above[0] = row == 0 ? (byte)127 : column == 0 ? (byte)129 : result[-stride - 1];
            for (int i = 0; i < size; i++)
            {
                above[i + 1] = row > 0 ? result[i - stride] : (byte)127;
                beside[i] = column > 0 ? result[i * stride - 1] : (byte)129;
            }
        }

        static byte Clip(int value) => (byte)((value & ~255) == 0 ? value : value < 0 ? 0 : 255);

        static void Predict(int mode, int size, byte* above, byte* beside, bool hasLeft, bool hasTop, byte* guess)
        {
            if (mode == DcMode)
            {
                int sum = 0, shift = size == 16 ? 4 : 3;
                if (hasTop) for (int i = 0; i < size; i++) sum += above[i];
                if (hasLeft) for (int i = 0; i < size; i++) sum += beside[i];
                byte value = hasTop && hasLeft ? (byte)((sum + size) >> (shift + 1)) : hasTop || hasLeft ? (byte)((sum + size / 2) >> shift) : (byte)128;
                new Span<byte>(guess, size * size).Fill(value);
                return;
            }
            for (int y = 0; y < size; y++, guess += size)
                for (int x = 0; x < size; x++)
                    guess[x] = mode == VeMode ? above[x] : mode == HeMode ? beside[y] : Clip(beside[y] + above[x] - above[-1]);
        }

        (int Error, int Bits) Try16(byte* source, byte* guess, byte* drawn, short* levels, int column)
        {
            short* numbers = stackalloc short[256], middle = stackalloc short[16];
            for (int i = 0; i < 16; i++)
            {
                int x = i % 4 * 4, y = i / 4 * 4;
                Forward(source + y * _yStride + x, _yStride, guess + y * 16 + x, 16, numbers + i * 16);
            }
            ForwardMiddle(numbers, middle);
            // Средние шестнадцати частей записаны отдельным блоком.
            int bits = 0, context = _above[column * 9 + 8] + _beside[8], last = Quantize(middle, levels + 24 * 16, 0, _y2Step);
            bits += Cost(levels + 24 * 16, last, 1, context, 0);
            byte* top = stackalloc byte[4], left = stackalloc byte[4];
            for (int i = 0; i < 4; i++) (top[i], left[i]) = (_above[column * 9 + i], _beside[i]);
            for (int i = 0; i < 16; i++)
            {
                last = Quantize(numbers + i * 16, levels + i * 16, 1, _yStep);
                bits += Cost(levels + i * 16, last, 0, top[i % 4] + left[i / 4], 1);
                top[i % 4] = left[i / 4] = (byte)(last >= 0 ? 1 : 0);
            }
            InverseMiddle(middle, numbers);
            int error = 0;
            for (int i = 0; i < 16; i++)
            {
                int x = i % 4 * 4, y = i / 4 * 4;
                Inverse(numbers + i * 16, guess + y * 16 + x, 16, drawn + y * 16 + x, 16);
                error += Error(source + y * _yStride + x, _yStride, drawn + y * 16 + x, 16);
            }
            return (error, bits);
        }

        (double Score, int ModeBits) Try4(byte* source, byte* above, byte* beside, byte* drawn, short* levels, byte* modes, int column, int row, double limit)
        {
            int at = row * _columns + column, modeBits = 256; // первая ветвь дерева: «частями»
            double score = _price * 2;
            byte* top = stackalloc byte[4], left = stackalloc byte[4], edge = stackalloc byte[13], guess = stackalloc byte[16], bestGuess = stackalloc byte[16];
            short* numbers = stackalloc short[16];
            for (int i = 0; i < 4; i++) (top[i], left[i]) = (_above[column * 9 + i], _beside[i]);
            for (int i = 0; i < 16; i++) levels[24 * 16 + i] = 0;
            for (int i = 0; i < 16; i++)
            {
                int bx = i % 4, by = i / 4;
                byte* its = source + by * 4 * _yStride + bx * 4, place = drawn + by * 64 + bx * 4;
                // Края: четыре точки слева снизу вверх, угол и восемь точек сверху.
                for (int k = 0; k < 4; k++) edge[3 - k] = bx > 0 ? place[k * 16 - 1] : beside[by * 4 + k];
                edge[4] = by > 0 ? bx > 0 ? place[-17] : beside[by * 4 - 1] : above[bx * 4 - 1];
                for (int k = 0; k < 8; k++)
                    edge[5 + k] = by == 0 ? above[bx * 4 + k] : bx == 3 && k >= 4 ? above[12 + k] : place[k - 16];

                int modeAbove = by > 0 ? modes[i - 4] : row > 0 ? _small[(at - _columns) * 16 + 12 + bx] : DcMode, modeLeft = bx > 0 ? modes[i - 1] : column > 0 ? _small[(at - 1) * 16 + by * 4 + 3] : DcMode;
                double best = double.MaxValue;
                int bestMode = 0, bestBits = 0;
                for (int mode = 0; mode < 10; mode++)
                {
                    PredictSmall(mode, edge + 4, guess);
                    int error = Error(its, _yStride, guess, 4), bits = SmallCost(mode, modeAbove, modeLeft);
                    // Насколько дорого обойдётся остаток, пока видно только по его величине.
                    double guessScore = Math.Min(error, 0.45 * error + 24 * _yStep.Ac) + _price * bits / 256;
                    if (guessScore >= best) continue;
                    (best, bestMode, bestBits) = (guessScore, mode, bits);
                    Buffer.MemoryCopy(guess, bestGuess, 16, 16);
                }
                modes[i] = (byte)bestMode;
                modeBits += bestBits;
                Forward(its, _yStride, bestGuess, 4, numbers);
                int last = Quantize(numbers, levels + i * 16, 0, _yStep);
                int cost = Cost(levels + i * 16, last, 3, top[bx] + left[by], 0);
                top[bx] = left[by] = (byte)(last >= 0 ? 1 : 0);
                Inverse(numbers, bestGuess, 4, place, 16);
                score += Error(its, _yStride, place, 16) + _price * (cost + bestBits) / 256;
                if (score >= limit) return (score, 0);
            }
            return (score, modeBits / 256);
        }

        void ChooseColor(int column, int row, int at)
        {
            byte* aboveU = stackalloc byte[9], aboveV = stackalloc byte[9], besideU = stackalloc byte[8], besideV = stackalloc byte[8], guess = stackalloc byte[64], drawn = stackalloc byte[128], bestDrawn = stackalloc byte[128];
            short* levels = stackalloc short[128], best = stackalloc short[128], numbers = stackalloc short[16];
            int offset = row * 8 * _uvStride + column * 8;
            fixed (byte* u = &_u[offset], v = &_v[offset], u2 = &_u2[offset], v2 = &_v2[offset])
            {
                Edges(u2, _uvStride, 8, column, row, aboveU, besideU);
                Edges(v2, _uvStride, 8, column, row, aboveV, besideV);
                double bestScore = double.MaxValue;
                for (int mode = 0; mode < 4; mode++)
                {
                    int bits = (mode switch { DcMode => 1, VeMode => 2, _ => 3 }) * 256, error = 0;
                    for (int plane = 0; plane < 2; plane++)
                    {
                        byte* source = plane == 0 ? u : v;
                        Predict(mode, 8, (plane == 0 ? aboveU : aboveV) + 1, plane == 0 ? besideU : besideV, column > 0, row > 0, guess);
                        int context = 4 + plane * 2, top0 = _above[column * 9 + context], top1 = _above[column * 9 + context + 1];
                        for (int i = 0; i < 4; i++)
                        {
                            int x = i % 2 * 4, y = i / 2 * 4;
                            short* its = levels + plane * 64 + i * 16;
                            Forward(source + y * _uvStride + x, _uvStride, guess + y * 8 + x, 8, numbers);
                            int last = Quantize(numbers, its, 0, _uvStep), left = i % 2 == 0 ? _beside[context + i / 2] : HasAny(levels + plane * 64 + (i - 1) * 16) ? 1 : 0;
                            int up = i < 2 ? i == 0 ? top0 : top1 : HasAny(levels + plane * 64 + (i - 2) * 16) ? 1 : 0;
                            bits += Cost(its, last, 2, up + left, 0);
                            byte* place = drawn + plane * 64 + y * 8 + x;
                            Inverse(numbers, guess + y * 8 + x, 8, place, 8);
                            error += Error(source + y * _uvStride + x, _uvStride, place, 8);
                        }
                    }
                    double score = error + _price * bits / 256;
                    if (score >= bestScore) continue;
                    bestScore = score;
                    _uvModes[at] = (byte)mode;
                    Copy(levels, best, 128);
                    Buffer.MemoryCopy(drawn, bestDrawn, 128, 128);
                }
                for (int y = 0; y < 8; y++)
                {
                    Buffer.MemoryCopy(bestDrawn + y * 8, u2 + y * _uvStride, 8, 8);
                    Buffer.MemoryCopy(bestDrawn + 64 + y * 8, v2 + y * _uvStride, 8, 8);
                }
                fixed (short* saved = &_levels[at * 400 + 256]) Copy(best, saved, 128);
            }
        }

        static bool HasAny(short* levels)
        {
            for (int i = 0; i < 16; i++) if (levels[i] != 0) return true;
            return false;
        }

        /// <summary>Записывает для следующих квадратов, где в этом остались ненулевые числа.</summary>
        void Remember(int at, int column)
        {
            fixed (short* levels = &_levels[at * 400])
            {
                bool isEmpty = true;
                for (int i = 0; i < 400 && isEmpty; i++) isEmpty = levels[i] == 0;
                _skipped[at] = isEmpty;
                int above = column * 9;
                bool isSplit = _modes[at] == 16;
                for (int i = 0; i < 4; i++)
                {
                    _above[above + i] = (byte)(!isEmpty && HasAny(levels + (12 + i) * 16) ? 1 : 0);
                    _beside[i] = (byte)(!isEmpty && HasAny(levels + (4 * i + 3) * 16) ? 1 : 0);
                }
                for (int plane = 0; plane < 2; plane++)
                    for (int i = 0; i < 2; i++)
                    {
                        _above[above + 4 + plane * 2 + i] = (byte)(HasAny(levels + (16 + plane * 4 + 2 + i) * 16) ? 1 : 0);
                        _beside[4 + plane * 2 + i] = (byte)(HasAny(levels + (16 + plane * 4 + 2 * i + 1) * 16) ? 1 : 0);
                    }
                // У разбитого квадрата блока средних нет, и память о прошлом остаётся.
                if (!isSplit) _above[above + 8] = _beside[8] = (byte)(HasAny(levels + 24 * 16) ? 1 : 0);
            }
        }

        // ---- Преобразования ----

        static int Error(byte* a, int aStride, byte* b, int bStride)
        {
            int sum = 0;
            for (int y = 0; y < 4; y++, a += aStride, b += bStride)
                for (int x = 0; x < 4; x++) sum += (a[x] - b[x]) * (a[x] - b[x]);
            return sum;
        }

        static void Forward(byte* source, int stride, byte* guess, int guessStride, short* result)
        {
            int* t = stackalloc int[16];
            for (int i = 0; i < 4; i++, source += stride, guess += guessStride)
            {
                int d0 = source[0] - guess[0], d1 = source[1] - guess[1], d2 = source[2] - guess[2], d3 = source[3] - guess[3];
                int a0 = d0 + d3, a1 = d1 + d2, a2 = d1 - d2, a3 = d0 - d3;
                t[i * 4] = (a0 + a1) * 8;
                t[i * 4 + 1] = (a2 * 2217 + a3 * 5352 + 1812) >> 9;
                t[i * 4 + 2] = (a0 - a1) * 8;
                t[i * 4 + 3] = (a3 * 2217 - a2 * 5352 + 937) >> 9;
            }
            for (int i = 0; i < 4; i++)
            {
                int a0 = t[i] + t[12 + i], a1 = t[4 + i] + t[8 + i], a2 = t[4 + i] - t[8 + i], a3 = t[i] - t[12 + i];
                result[i] = (short)((a0 + a1 + 7) >> 4);
                result[4 + i] = (short)(((a2 * 2217 + a3 * 5352 + 12000) >> 16) + (a3 != 0 ? 1 : 0));
                result[8 + i] = (short)((a0 - a1 + 7) >> 4);
                result[12 + i] = (short)((a3 * 2217 - a2 * 5352 + 51000) >> 16);
            }
        }

        static void ForwardMiddle(short* numbers, short* result)
        {
            int* t = stackalloc int[16];
            for (int i = 0; i < 4; i++, numbers += 64)
            {
                int a0 = numbers[0] + numbers[32], a1 = numbers[16] + numbers[48], a2 = numbers[16] - numbers[48], a3 = numbers[0] - numbers[32];
                (t[i * 4], t[i * 4 + 1], t[i * 4 + 2], t[i * 4 + 3]) = (a0 + a1, a3 + a2, a3 - a2, a0 - a1);
            }
            for (int i = 0; i < 4; i++)
            {
                int a0 = t[i] + t[8 + i], a1 = t[4 + i] + t[12 + i], a2 = t[4 + i] - t[12 + i], a3 = t[i] - t[8 + i];
                result[i] = (short)((a0 + a1) >> 1);
                result[4 + i] = (short)((a3 + a2) >> 1);
                result[8 + i] = (short)((a3 - a2) >> 1);
                result[12 + i] = (short)((a0 - a1) >> 1);
            }
        }

        static void InverseMiddle(short* numbers, short* blocks)
        {
            int* t = stackalloc int[16];
            for (int i = 0; i < 4; i++)
            {
                int a0 = numbers[i] + numbers[12 + i], a1 = numbers[4 + i] + numbers[8 + i], a2 = numbers[4 + i] - numbers[8 + i], a3 = numbers[i] - numbers[12 + i];
                (t[i], t[8 + i], t[4 + i], t[12 + i]) = (a0 + a1, a0 - a1, a3 + a2, a3 - a2);
            }
            for (int i = 0; i < 4; i++, blocks += 64)
            {
                int dc = t[i * 4] + 3, a0 = dc + t[i * 4 + 3], a1 = t[i * 4 + 1] + t[i * 4 + 2], a2 = t[i * 4 + 1] - t[i * 4 + 2], a3 = dc - t[i * 4 + 3];
                blocks[0] = (short)((a0 + a1) >> 3);
                blocks[16] = (short)((a3 + a2) >> 3);
                blocks[32] = (short)((a0 - a1) >> 3);
                blocks[48] = (short)((a3 - a2) >> 3);
            }
        }

        static int Mul1(int value) => (value * 20091 >> 16) + value;
        static int Mul2(int value) => value * 35468 >> 16;

        static void Inverse(short* numbers, byte* guess, int guessStride, byte* result, int stride)
        {
            int* t = stackalloc int[16];
            for (int i = 0; i < 4; i++)
            {
                int a = numbers[i] + numbers[8 + i], b = numbers[i] - numbers[8 + i], c = Mul2(numbers[4 + i]) - Mul1(numbers[12 + i]), d = Mul1(numbers[4 + i]) + Mul2(numbers[12 + i]);
                (t[i * 4], t[i * 4 + 1], t[i * 4 + 2], t[i * 4 + 3]) = (a + d, b + c, b - c, a - d);
            }
            for (int i = 0; i < 4; i++, guess += guessStride, result += stride)
            {
                int dc = t[i] + 4, a = dc + t[8 + i], b = dc - t[8 + i], c = Mul2(t[4 + i]) - Mul1(t[12 + i]), d = Mul1(t[4 + i]) + Mul2(t[12 + i]);
                result[0] = Clip(guess[0] + ((a + d) >> 3));
                result[1] = Clip(guess[1] + ((b + c) >> 3));
                result[2] = Clip(guess[2] + ((b - c) >> 3));
                result[3] = Clip(guess[3] + ((a - d) >> 3));
            }
        }

        /// <summary>Округляет числа блока; на их место кладёт те, что получатся при чтении файла.</summary>
        /// <returns>Номер последнего ненулевого числа в порядке записи; -1, если таких нет.</returns>
        static int Quantize(short* numbers, short* levels, int first, Step step)
        {
            int last = -1;
            if (first == 1) levels[0] = 0;
            var zigzag = Vp8Tables.Zigzag;
            for (int n = first; n < 16; n++)
            {
                int at = zigzag[n], value = numbers[at], q = n == 0 ? step.Dc : step.Ac, size = Math.Abs(value);
                int level = Math.Min(2047, (size * 256 + (n == 0 ? step.DcBias : step.AcBias) * q) / (256 * q));
                if (level == 0)
                {
                    levels[n] = numbers[at] = 0;
                    continue;
                }
                if (value < 0) level = -level;
                levels[n] = (short)level;
                numbers[at] = (short)Math.Clamp(level * q, short.MinValue, short.MaxValue);
                last = n;
            }
            return last;
        }

        // ---- Предсказание частей 4×4 ----

        /// <param name="e">Угловая точка; левые лежат перед ней снизу вверх, верхние — после.</param>
        static void PredictSmall(int mode, byte* e, byte* b)
        {
            static byte Avg3(int x, int y, int z) => (byte)((x + 2 * y + z + 2) >> 2);
            static byte Avg2(int x, int y) => (byte)((x + y + 1) >> 1);
            byte* a = e + 1; // верхние; левая i-я — e[-1 - i]
            switch (mode)
            {
                case DcMode:
                    int sum = 4;
                    for (int i = 0; i < 4; i++) sum += a[i] + e[-1 - i];
                    for (int i = 0; i < 16; i++) b[i] = (byte)(sum >> 3);
                    break;
                case TmMode:
                    for (int y = 0; y < 4; y++) for (int x = 0; x < 4; x++) b[y * 4 + x] = Clip(e[-1 - y] + a[x] - e[0]);
                    break;
                case VeMode:
                    for (int x = 0; x < 4; x++) b[x] = b[4 + x] = b[8 + x] = b[12 + x] = Avg3(a[x - 1], a[x], a[x + 1]);
                    break;
                case HeMode:
                    for (int y = 0; y < 4; y++)
                    {
                        byte value = y == 3 ? Avg3(e[-3], e[-4], e[-4]) : Avg3(e[-y], e[-1 - y], e[-2 - y]);
                        for (int x = 0; x < 4; x++) b[y * 4 + x] = value;
                    }
                    break;
                case 4: // вниз и влево
                    b[0] = Avg3(a[0], a[1], a[2]);
                    b[1] = b[4] = Avg3(a[1], a[2], a[3]);
                    b[2] = b[5] = b[8] = Avg3(a[2], a[3], a[4]);
                    b[3] = b[6] = b[9] = b[12] = Avg3(a[3], a[4], a[5]);
                    b[7] = b[10] = b[13] = Avg3(a[4], a[5], a[6]);
                    b[11] = b[14] = Avg3(a[5], a[6], a[7]);
                    b[15] = Avg3(a[6], a[7], a[7]);
                    break;
                case 5: // вниз и вправо
                    b[12] = Avg3(e[-4], e[-3], e[-2]);
                    b[13] = b[8] = Avg3(e[-3], e[-2], e[-1]);
                    b[14] = b[9] = b[4] = Avg3(e[-2], e[-1], e[0]);
                    b[15] = b[10] = b[5] = b[0] = Avg3(e[-1], e[0], e[1]);
                    b[11] = b[6] = b[1] = Avg3(e[0], e[1], e[2]);
                    b[7] = b[2] = Avg3(e[1], e[2], e[3]);
                    b[3] = Avg3(e[2], e[3], e[4]);
                    break;
                case 6: // круто вправо
                    b[12] = Avg3(e[-3], e[-2], e[-1]);
                    b[8] = Avg3(e[-2], e[-1], e[0]);
                    b[13] = b[4] = Avg3(e[-1], e[0], e[1]);
                    b[9] = b[0] = Avg2(e[0], e[1]);
                    b[14] = b[5] = Avg3(e[0], e[1], e[2]);
                    b[10] = b[1] = Avg2(e[1], e[2]);
                    b[15] = b[6] = Avg3(e[1], e[2], e[3]);
                    b[11] = b[2] = Avg2(e[2], e[3]);
                    b[7] = Avg3(e[2], e[3], e[4]);
                    b[3] = Avg2(e[3], e[4]);
                    break;
                case 7: // круто влево
                    b[0] = Avg2(a[0], a[1]);
                    b[4] = Avg3(a[0], a[1], a[2]);
                    b[8] = b[1] = Avg2(a[1], a[2]);
                    b[5] = b[12] = Avg3(a[1], a[2], a[3]);
                    b[9] = b[2] = Avg2(a[2], a[3]);
                    b[13] = b[6] = Avg3(a[2], a[3], a[4]);
                    b[10] = b[3] = Avg2(a[3], a[4]);
                    b[14] = b[7] = Avg3(a[3], a[4], a[5]);
                    b[11] = Avg3(a[4], a[5], a[6]);
                    b[15] = Avg3(a[5], a[6], a[7]);
                    break;
                case 8: // полого вниз
                    b[12] = Avg2(e[-4], e[-3]);
                    b[13] = Avg3(e[-4], e[-3], e[-2]);
                    b[8] = b[14] = Avg2(e[-3], e[-2]);
                    b[9] = b[15] = Avg3(e[-3], e[-2], e[-1]);
                    b[10] = b[4] = Avg2(e[-2], e[-1]);
                    b[11] = b[5] = Avg3(e[-2], e[-1], e[0]);
                    b[6] = b[0] = Avg2(e[-1], e[0]);
                    b[7] = b[1] = Avg3(e[-1], e[0], e[1]);
                    b[2] = Avg3(e[0], e[1], e[2]);
                    b[3] = Avg3(e[1], e[2], e[3]);
                    break;
                default: // полого вверх
                    int l0 = e[-1], l1 = e[-2], l2 = e[-3], l3 = e[-4];
                    b[0] = Avg2(l0, l1);
                    b[1] = Avg3(l0, l1, l2);
                    b[2] = b[4] = Avg2(l1, l2);
                    b[3] = b[5] = Avg3(l1, l2, l3);
                    b[6] = b[8] = Avg2(l2, l3);
                    b[7] = b[9] = Avg3(l2, l3, l3);
                    b[10] = b[11] = b[12] = b[13] = b[14] = b[15] = (byte)l3;
                    break;
            }
        }

        // ---- Цена записи ----

        static readonly (int Branch, bool Bit)[][] s_paths = Paths();

        /// <summary>Путь по дереву к каждому из десяти способов.</summary>
        static (int, bool)[][] Paths()
        {
            // DC, 2 | TM, 4 | VE, 6 | 8, 12 | HE, 10 | RD, VR | LD, 14 | VL, 16 | HD, HU; листья записаны как -1 - номер
            int[] tree = [-1, 2, -2, 4, -3, 6, 8, 12, -4, 10, -6, -7, -5, 14, -8, 16, -9, -10];
            var paths = new (int, bool)[10][];
            Walk(0, []);
            return paths;

            void Walk(int node, (int, bool)[] path)
            {
                for (int bit = 0; bit < 2; bit++)
                {
                    int next = tree[node + bit];
                    (int, bool)[] longer = [.. path, (node >> 1, bit == 1)];
                    if (next > 0) Walk(next, longer);
                    else paths[-1 - next] = longer;
                }
            }
        }

        static int SmallCost(int mode, int above, int left)
        {
            var chances = Vp8Tables.SmallModes.Slice((above * 10 + left) * 9, 9);
            int cost = 0;
            foreach (var (branch, bit) in s_paths[mode]) cost += s_cost[bit ? 256 - chances[branch] : chances[branch]];
            return cost;
        }

        /// <summary>Во сколько долей бита обойдутся числа блока, если вероятности обычные.</summary>
        static int Cost(short* levels, int last, int kind, int context, int first)
        {
            var chances = Vp8Tables.Coefficients.Slice(kind * KindBands * Neighbors * Branches, KindBands * Neighbors * Branches);
            var bands = Vp8Tables.Bands;
            int p = (bands[first] * Neighbors + context) * Branches;
            if (last < 0) return s_cost[chances[p]];
            int cost = s_cost[256 - chances[p]];
            for (int n = first; n < 16;)
            {
                int v = Math.Abs((int)levels[n++]), next = bands[n] * Neighbors * Branches;
                if (v == 0)
                {
                    cost += s_cost[chances[p + 1]];
                    p = next;
                    continue;
                }
                cost += s_cost[256 - chances[p + 1]] + 256;
                if (v == 1)
                {
                    cost += s_cost[chances[p + 2]];
                    p = next + Branches;
                }
                else
                {
                    cost += s_cost[256 - chances[p + 2]];
                    if (v <= 4) cost += s_cost[chances[p + 3]] + (v == 2 ? s_cost[chances[p + 4]] : s_cost[256 - chances[p + 4]] + s_cost[v == 3 ? chances[p + 5] : 256 - chances[p + 5]]);
                    else if (v <= 10) cost += s_cost[256 - chances[p + 3]] + s_cost[chances[p + 6]] + (v <= 6 ? s_cost[chances[p + 7]] + 256 : s_cost[256 - chances[p + 7]] + 512);
                    else cost += s_cost[256 - chances[p + 3]] + s_cost[256 - chances[p + 6]] + 512 + 256 * (32 - System.Numerics.BitOperations.LeadingZeroCount((uint)v));
                    p = next + 2 * Branches;
                }
                if (n == 16) return cost;
                cost += s_cost[n <= last ? 256 - chances[p] : chances[p]];
                if (n > last) return cost;
            }
            return cost;
        }

        // ---- Запись ----

        /// <summary>Проходит все числа в порядке записи. Первый раз — чтобы сосчитать, как часто случается каждая ветвь, второй — чтобы записать.</summary>
        void WriteLevels(Bits? output, int[]? ones, int[]? totals)
        {
            Array.Clear(_above);
            for (int row = 0; row < _rows; row++)
            {
                Array.Clear(_beside);
                for (int column = 0; column < _columns; column++)
                {
                    int at = row * _columns + column, above = column * 9;
                    bool isSplit = _modes[at] == 16;
                    if (_skipped[at])
                    {
                        for (int i = 0; i < (isSplit ? 8 : 9); i++) _above[above + i] = _beside[i] = 0;
                        continue;
                    }
                    fixed (short* levels = &_levels[at * 400])
                    {
                        if (!isSplit) _above[above + 8] = _beside[8] = Block(levels + 24 * 16, 1, _above[above + 8] + _beside[8], 0);
                        for (int i = 0; i < 16; i++) _above[above + i % 4] = _beside[i / 4] = Block(levels + i * 16, isSplit ? 3 : 0, _above[above + i % 4] + _beside[i / 4], isSplit ? 0 : 1);
                        for (int plane = 0; plane < 2; plane++)
                            for (int i = 0; i < 4; i++)
                            {
                                int up = above + 4 + plane * 2 + i % 2, left = 4 + plane * 2 + i / 2;
                                _above[up] = _beside[left] = Block(levels + (16 + plane * 4 + i) * 16, 2, _above[up] + _beside[left], 0);
                            }
                    }
                }
            }

            byte Block(short* levels, int kind, int context, int first)
            {
                int last = 15;
                while (last >= first && levels[last] == 0) last--;
                var bands = Vp8Tables.Bands;
                int start = kind * KindBands * Neighbors * Branches, p = start + (bands[first] * Neighbors + context) * Branches;
                if (!Put(last >= first, p)) return 0;
                for (int n = first; n < 16;)
                {
                    int level = levels[n++], v = Math.Abs(level), next = start + bands[n] * Neighbors * Branches;
                    if (!Put(v != 0, p + 1))
                    {
                        p = next;
                        continue;
                    }
                    if (!Put(v > 1, p + 2)) p = next + Branches;
                    else
                    {
                        if (!Put(v > 4, p + 3))
                        {
                            if (Put(v != 2, p + 4)) Put(v == 4, p + 5);
                        }
                        else if (!Put(v > 10, p + 6))
                        {
                            if (!Put(v > 6, p + 7)) output?.Put(v == 6, 159);
                            else
                            {
                                output?.Put(v >= 9, 165);
                                output?.Put((v & 1) == 0, 145);
                            }
                        }
                        else
                        {
                            int group = v < 19 ? 0 : v < 35 ? 1 : v < 67 ? 2 : 3;
                            Put(group >= 2, p + 8);
                            Put((group & 1) != 0, p + (group < 2 ? 9 : 10));
                            ReadOnlySpan<byte> chances = group switch { 0 => [173, 148, 140], 1 => [176, 155, 140, 135], 2 => [180, 157, 141, 134, 130], _ => [254, 254, 243, 230, 196, 177, 153, 140, 133, 130, 129] };
                            int rest = v - (3 + (8 << group));
                            for (int i = 0; i < chances.Length; i++) output?.Put((rest >> (chances.Length - 1 - i) & 1) != 0, chances[i]);
                        }
                        p = next + 2 * Branches;
                    }
                    output?.Put(level < 0, 128);
                    if (n == 16 || !Put(n <= last, p)) return 1;
                }
                return 1;
            }

            bool Put(bool value, int branch)
            {
                if (output is not null) return output.Put(value, _probabilities[branch]);
                totals![branch]++;
                if (value) ones![branch]++;
                return value;
            }
        }

        byte[] Write()
        {
            var header = new Bits();
            header.Number(0, 1); // цвет: обычный YUV
            header.Number(0, 1); // значения при чтении ограничивать
            header.Number(0, 1); // участков с разным качеством нет
            header.Number(0, 1); // сглаживание границ обычное
            int smoothing = Math.Min(63, Vp8Tables.AcSteps[_index] / 4 * 300 / 256);
            header.Number(smoothing < 2 ? 0 : smoothing, 6);
            header.Number(0, 3);
            header.Number(0, 1);
            header.Number(0, 2); // числа лежат одним куском
            header.Number(_index, 7);
            for (int i = 0; i < 5; i++) header.Number(0, 1); // шаг у всех видов блоков обычный
            header.Number(0, 1);

            // Вероятности, посчитанные по этой самой картинке. Свою стоит записать, только если она окупится.
            int[] ones = new int[_probabilities.Length], totals = new int[_probabilities.Length];
            WriteLevels(null, ones, totals);
            for (int i = 0; i < _probabilities.Length; i++)
            {
                int old = _probabilities[i], own = ones[i] > 0 ? 255 - (int)((long)ones[i] * 255 / totals[i]) : 255, update = Vp8Tables.Updates[i];
                long Price(int chance) => (long)ones[i] * s_cost[256 - chance] + (long)(totals[i] - ones[i]) * s_cost[chance];
                own = Math.Max(1, own);
                bool isOwn = Price(old) + s_cost[update] > Price(own) + s_cost[256 - update] + 8 * 256;
                header.Put(isOwn, update);
                if (!isOwn) continue;
                header.Number(own, 8);
                _probabilities[i] = (byte)own;
            }

            int count = _columns * _rows, skipped = _skipped.Count(its => its), chance = Math.Clamp((count - skipped) * 255 / count, 1, 255);
            header.Number(skipped > 0 ? 1 : 0, 1);
            if (skipped > 0) header.Number(chance, 8);
            for (int at = 0; at < count; at++)
            {
                if (skipped > 0) header.Put(_skipped[at], chance);
                int mode = _modes[at];
                if (header.Put(mode != 16, 145))
                {
                    if (header.Put(mode is TmMode or HeMode, 156)) header.Put(mode == TmMode, 128);
                    else header.Put(mode == VeMode, 163);
                }
                else
                    for (int i = 0; i < 16; i++)
                    {
                        int above = i >= 4 ? _small[at * 16 + i - 4] : at >= _columns ? _small[(at - _columns) * 16 + 12 + i] : DcMode, left = i % 4 > 0 ? _small[at * 16 + i - 1] : at % _columns > 0 ? _small[(at - 1) * 16 + i + 3] : DcMode;
                        var chances = Vp8Tables.SmallModes.Slice((above * 10 + left) * 9, 9);
                        foreach (var (branch, bit) in s_paths[_small[at * 16 + i]]) header.Put(bit, chances[branch]);
                    }
                int color = _uvModes[at];
                if (header.Put(color != DcMode, 142) && header.Put(color != VeMode, 114)) header.Put(color == TmMode, 183);
            }
            var numbers = new Bits();
            WriteLevels(numbers, null, null);

            var first = header.Finish();
            var second = numbers.Finish();
            if (first.Length >= 1 << 19) throw new WorkException(L("картинка слишком велика для WebP", "the picture is too big for WebP"));
            var frame = new byte[10 + first.Length + second.Length];
            int tag = 1 << 4 | first.Length << 5; // ключевой кадр, который видно
            (frame[0], frame[1], frame[2]) = ((byte)tag, (byte)(tag >> 8), (byte)(tag >> 16));
            (frame[3], frame[4], frame[5]) = (0x9D, 0x01, 0x2A);
            (frame[6], frame[7], frame[8], frame[9]) = ((byte)_width, (byte)(_width >> 8), (byte)_height, (byte)(_height >> 8));
            first.CopyTo(frame.AsSpan(10));
            second.CopyTo(frame.AsSpan(10 + first.Length));
            return frame;
        }
    }
}
