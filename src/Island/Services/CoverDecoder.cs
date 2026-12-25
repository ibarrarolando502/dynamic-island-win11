using Island.Core;
using Windows.Storage.Streams;
using Windows.Win32;
using Windows.Win32.Graphics.Imaging;
using Windows.Win32.System.Com;

namespace Island.Services;

/// <summary>
/// Обложка плеера → маленький квадрат. WIC вызывается напрямую, а не через BitmapDecoder: тот держит распакованную картинку,
/// пока до него не доберётся сборщик мусора, а в простаивающем приложении это могут быть часы и десятки мегабайт.
/// </summary>
internal static class CoverDecoder
{
    /// <summary>
    /// Сторона в пикселях экрана: ровно столько обложка занимает на главной, и растягивать её не приходится. Массив при этом не попадает в кучу больших
    /// объектов: её порог поднят в Island.csproj.
    /// </summary>
    public static int Size { get; set; } = (int)Island.Views.PlayerCard.CoverSize;
    const ulong MaxFileSize = 32 << 20;

    /// <summary>null, если картинки нет или она испорчена. Вызывать не в потоке интерфейса.</summary>
    public static async Task<Cover?> DecodeAsync(IRandomAccessStreamReference source, CancellationToken cancel)
    {
        try
        {
            // Поток живёт в процессе плеера. Файл сначала копируется к себе: так зависший плеер не остановит
            // распаковку посередине, а ожидание можно прервать.
            using var file = new InMemoryRandomAccessStream();
            using (var remote = await source.OpenReadAsync().AsTask(cancel).WaitAsync(cancel).ConfigureAwait(false))
            {
                if (remote.Size is 0 or > MaxFileSize) return null;
                await RandomAccessStream.CopyAsync(remote, file).AsTask(cancel).WaitAsync(cancel).ConfigureAwait(false);
            }
            file.Seek(0);
            cancel.ThrowIfCancellationRequested();

            int size = Size;
            var pixels = Decode(file, size);
            return new Cover(pixels, size, AccentColor.From(pixels));
        }
        catch (Exception)
        {
            // Чужой процесс и чужой файл: сюда приходят любые коды WIC и RPC, а CsWinRT превращает их в исключения разных типов.
            // Причина не важна, трек просто показывается без обложки.
            return null;
        }
    }

    /// <returns>Квадрат size×size, BGRA с умноженной альфой.</returns>
    public static unsafe byte[] Decode(InMemoryRandomAccessStream file, int size)
    {
        IStream* stream = null;
        IWICImagingFactory* factory = null;
        IWICBitmapDecoder* decoder = null;
        IWICBitmapFrameDecode* frame = null;
        IWICFormatConverter* converter = null;
        IWICBitmapScaler* scaler = null;
        IWICBitmapClipper* clipper = null;
        try
        {
            var unknown = (IUnknown*)((WinRT.IWinRTObject)file).NativeObject.ThisPtr;
            var streamId = IStream.IID_Guid;
            PInvoke.CreateStreamOverRandomAccessStream(unknown, &streamId, (void**)&stream).ThrowOnFailure();
            PInvoke.CoCreateInstance(PInvoke.CLSID_WICImagingFactory, null, CLSCTX.CLSCTX_INPROC_SERVER, out factory).ThrowOnFailure();

            decoder = factory->CreateDecoderFromStream(stream, null, WICDecodeOptions.WICDecodeMetadataCacheOnDemand);
            decoder->GetFrame(0, &frame);
            uint width, height;
            frame->GetSize(&width, &height);

            // Сначала вырезается середина, потом масштаб: для очень вытянутой картинки обратный порядок
            // требовал бы промежуточной строки в сотни тысяч пикселей.
            int side = (int)Math.Min(width, height);
            var square = new WICRect { X = ((int)width - side) / 2, Y = ((int)height - side) / 2, Width = side, Height = side };
            factory->CreateBitmapClipper(&clipper);
            clipper->Initialize((IWICBitmapSource*)frame, &square);

            // Цвета приводятся до масштабирования: палитру усреднять нельзя, а прозрачные края без умноженной альфы дают кайму.
            var format = PInvoke.GUID_WICPixelFormat32bppPBGRA;
            factory->CreateFormatConverter(&converter);
            converter->Initialize((IWICBitmapSource*)clipper, &format, WICBitmapDitherType.WICBitmapDitherTypeNone, null, 0, WICBitmapPaletteType.WICBitmapPaletteTypeCustom);

            factory->CreateBitmapScaler(&scaler);
            scaler->Initialize((IWICBitmapSource*)converter, (uint)size, (uint)size, WICBitmapInterpolationMode.WICBitmapInterpolationModeFant);

            var pixels = new byte[size * size * 4];
            fixed (byte* buffer = pixels)
                scaler->CopyPixels(null, (uint)size * 4, (uint)pixels.Length, buffer);
            return pixels;
        }
        finally
        {
            if (scaler != null) scaler->Release();
            if (converter != null) converter->Release();
            if (clipper != null) clipper->Release();
            if (frame != null) frame->Release();
            if (decoder != null) decoder->Release();
            if (factory != null) factory->Release();
            if (stream != null) stream->Release();
        }
    }
}
