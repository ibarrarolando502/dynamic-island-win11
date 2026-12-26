using Island.Convert;
using Island.Convert.Pdf;
using Island.Convert.Pictures;
using Island.Core.Files;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Island.Workshop;

/// <summary>Точки картинки: BGRA, строками сверху вниз, прозрачность отдельно от цвета.</summary>
sealed record Pixels(byte[] Data, int Width, int Height)
{
    public bool HasAlpha
    {
        get
        {
            for (int i = 3; i < Data.Length; i += 4) if (Data[i] != 255) return true;
            return false;
        }
    }

    /// <summary>Та же картинка на белом листе: в JPEG прозрачности нет, и без этого она стала бы чёрной.</summary>
    public Pixels OnWhite()
    {
        if (!HasAlpha) return this;
        var data = new byte[Data.Length];
        for (int i = 0; i < data.Length; i += 4)
        {
            int alpha = Data[i + 3];
            for (int c = 0; c < 3; c++) data[i + c] = (byte)((Data[i + c] * alpha + 255 * (255 - alpha) + 127) / 255);
            data[i + 3] = 255;
        }
        return this with { Data = data };
    }
}

/// <summary>Читает картинки всем, что умеет сама Windows, вместе с кодеками из магазина: HEIC, AVIF, снимки RAW. Пишет PNG, JPEG и WebP.</summary>
static class PictureFile
{
    static readonly HashSet<string> s_exact = ["png", "bmp", "dib", "gif", "ico", "tif", "tiff"];

    static T Wait<T>(IAsyncOperation<T> operation) => operation.AsTask(Job.Cancel).GetAwaiter().GetResult();

    /// <summary>Не средствами WinRT: о занятом файле те сказали бы «нет прав».</summary>
    static IRandomAccessStream Open(string path) => Files.OpenRead(path).AsRandomAccessStream();

    /// <summary>У значка кадры — это размеры, и нужен самый большой; у TIFF — страницы.</summary>
    public static List<Pixels> Read(string path, bool hasAllPages)
    {
        using var stream = Open(path);
        var decoder = Wait(BitmapDecoder.CreateAsync(stream));
        var frames = Enumerable.Range(0, (int)decoder.FrameCount).ToList();
        if (FileFormats.ExtensionOf(path) == "ico") frames = [frames.MaxBy(i => Wait(decoder.GetFrameAsync((uint)i)).PixelWidth)];
        else if (!hasAllPages || FileFormats.ExtensionOf(path) is not ("tif" or "tiff")) frames = [0];
        return [.. frames.Select(i =>
        {
            Job.Cancel.ThrowIfCancellationRequested();
            var frame = Wait(decoder.GetFrameAsync((uint)i));
            if ((long)frame.PixelWidth * frame.PixelHeight > 500_000_000) throw new WorkException(L("картинка слишком велика", "the picture is too big"));
            // Снимок, сделанный боком, поворачивается, а цвета с широким охватом приводятся к обычным.
            var data = Wait(frame.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, new BitmapTransform(), ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb));
            return new Pixels(data.DetachPixelData(), (int)frame.OrientedPixelWidth, (int)frame.OrientedPixelHeight);
        })];
    }

    public static byte[] Encode(Pixels pixels, FileFormat format, string source)
    {
        if (format == FileFormat.Webp)
            // Что было без потерь, без потерь и остаётся.
            return s_exact.Contains(FileFormats.ExtensionOf(source)) || pixels.HasAlpha
                ? WebpExact.Encode(pixels.Data, pixels.Width, pixels.Height, Job.Cancel)
                : WebpPhoto.Encode(pixels.Data, pixels.Width, pixels.Height, 88, Job.Cancel);
        using var memory = new InMemoryRandomAccessStream();
        bool isJpeg = format == FileFormat.Jpg;
        var settings = new BitmapPropertySet();
        if (isJpeg) settings["ImageQuality"] = new BitmapTypedValue(0.92f, PropertyType.Single);
        var encoder = Wait(BitmapEncoder.CreateAsync(isJpeg ? BitmapEncoder.JpegEncoderId : BitmapEncoder.PngEncoderId, memory, settings));
        if (isJpeg) pixels = pixels.OnWhite();
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, isJpeg || !pixels.HasAlpha ? BitmapAlphaMode.Ignore : BitmapAlphaMode.Straight, (uint)pixels.Width, (uint)pixels.Height, 96, 96, pixels.Data);
        encoder.FlushAsync().AsTask(Job.Cancel).GetAwaiter().GetResult();
        return ToArray(memory);
    }

    static byte[] ToArray(IRandomAccessStream memory)
    {
        var data = new byte[memory.Size];
        using var reader = memory.AsStreamForRead();
        memory.Seek(0);
        reader.ReadExactly(data);
        return data;
    }

    /// <summary>Картинка для страницы PDF. Обычный JPEG ложится туда как есть, снимок экрана — без потерь, остальное — хорошим JPEG.</summary>
    public static IEnumerable<PdfImage> ForPdf(string path)
    {
        if (FileFormats.IsAlready(path, FileFormat.Jpg) && ReadyJpeg(path) is { } ready)
        {
            yield return ready;
            yield break;
        }
        foreach (var page in Read(path, hasAllPages: true))
        {
            var pixels = page.OnWhite();
            byte[] jpeg = Encode(pixels, FileFormat.Jpg, path);
            if (s_exact.Contains(FileFormats.ExtensionOf(path)) && (long)pixels.Width * pixels.Height < 12_000_000)
            {
                var plain = new byte[pixels.Width * pixels.Height * 3];
                for (int i = 0, to = 0; i < pixels.Data.Length; i += 4) (plain[to++], plain[to++], plain[to++]) = (pixels.Data[i + 2], pixels.Data[i + 1], pixels.Data[i]);
                var exact = new PdfImage(plain, false, pixels.Width, pixels.Height);
                if (PdfWriter.Pack(exact).Length < 1.5 * jpeg.Length + 20_000)
                {
                    yield return exact;
                    continue;
                }
            }
            yield return new(jpeg, true, pixels.Width, pixels.Height);
        }
    }

    /// <returns>null, если снимок повёрнут, сохранён для печати в CMYK или устроен необычно: его придётся сжать заново.</returns>
    static PdfImage? ReadyJpeg(string path)
    {
        byte[] data;
        using (var file = Files.OpenRead(path))
        {
            if (file.Length > 200_000_000) return null;
            data = new byte[file.Length];
            file.ReadExactly(data);
        }
        if (data.Length < 4 || data[0] != 0xFF || data[1] != 0xD8) return null;
        for (int i = 2; i + 9 < data.Length;)
        {
            if (data[i] != 0xFF) return null;
            int mark = data[i + 1], length = data[i + 2] << 8 | data[i + 3];
            if (mark == 0xFF)
            {
                i++;
                continue;
            }
            // Поворот записан внутри EXIF: проще спросить о нём саму Windows.
            if (mark == 0xE1 && data.AsSpan(i + 4).StartsWith("Exif"u8) && IsTurned(path)) return null;
            if (mark is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                int colors = data[i + 9];
                return mark is 0xC0 or 0xC1 or 0xC2 && colors is 1 or 3 ? new(data, true, data[i + 7] << 8 | data[i + 8], data[i + 5] << 8 | data[i + 6], colors == 1) : null;
            }
            i += 2 + length;
        }
        return null;
    }

    static bool IsTurned(string path)
    {
        using var stream = Open(path);
        var decoder = Wait(BitmapDecoder.CreateAsync(stream));
        if (decoder.OrientedPixelWidth != decoder.PixelWidth) return true;
        try { return Wait(decoder.BitmapProperties.GetPropertiesAsync(["System.Photo.Orientation"])).TryGetValue("System.Photo.Orientation", out var value) && value.Value is ushort turn && turn > 1; }
        catch (Exception e) when ((uint)e.HResult is 0x88982F40 or 0x88982F41) { return false; } // сведений о повороте нет
    }

    /// <summary>Страницы PDF рисует сама Windows.</summary>
    public sealed class Pages : IDisposable
    {
        readonly IRandomAccessStream _stream;
        readonly Windows.Data.Pdf.PdfDocument _document;

        public Pages(string path)
        {
            _stream = Open(path);
            _document = Wait(Windows.Data.Pdf.PdfDocument.LoadFromStreamAsync(_stream));
        }

        public int Count => (int)_document.PageCount;

        /// <param name="dpi">200 точек на дюйм хватает и для печати, и для чтения с экрана.</param>
        public byte[] Draw(int page, FileFormat format, double dpi = 200)
        {
            using var its = _document.GetPage((uint)page);
            using var memory = new InMemoryRandomAccessStream();
            double scale = Math.Min(dpi / 96, 8000 / Math.Max(its.Size.Width, its.Size.Height));
            var options = new Windows.Data.Pdf.PdfPageRenderOptions
            {
                DestinationWidth = (uint)Math.Round(its.Size.Width * scale),
                DestinationHeight = (uint)Math.Round(its.Size.Height * scale),
                BitmapEncoderId = format == FileFormat.Jpg ? BitmapEncoder.JpegEncoderId : BitmapEncoder.PngEncoderId,
            };
            its.RenderToStreamAsync(memory, options).AsTask(Job.Cancel).GetAwaiter().GetResult();
            return ToArray(memory);
        }

        public void Dispose() => _stream.Dispose();
    }
}
