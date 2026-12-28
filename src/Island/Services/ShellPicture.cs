using Island.Core;
using Island.Interop;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.System.Diagnostics.Debug;
using Windows.Win32.UI.Shell;

namespace Island.Services;

/// <summary>
/// Миниатюра или значок файла, как в проводнике, или значок программы, как в меню «Пуск». Готовит их оболочка Windows, а она занимает в процессе до 4 МБ и остаётся в нём навсегда.
/// Поэтому работает не сам остров, а помощник: эта же программа, запущенная на долю секунды с особым параметром.
/// Заодно чужое расширение оболочки не может ни уронить остров, ни подвесить.
/// </summary>
static class ShellPicture
{
    /// <summary>Параметр, с которым запускается помощник; за ним следуют размер и имена.</summary>
    public const string Argument = "--pictures";

    /// <summary>Если картинки нет так долго, то её, скорее всего, и не будет: например, замолчал сервер.</summary>
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    /// <summary>По картинке на каждое имя, в том же порядке; null, если её нет. Поток интерфейса не ждёт.</summary>
    /// <param name="names">Пути к файлам; программы: shell:AppsFolder\ и имя программы для Windows (AUMID); сайты: site: и адрес.</param>
    public static async IAsyncEnumerable<Picture?> LoadAsync(string[] names, int size)
    {
        for (int next = 0; next < names.Length;)
        {
            string arguments = Describe(names[next..], size);
            using var helper = await Task.Run(() => Helper.Start(arguments));
            if (helper is null) yield break;

            // Помощник, который упал или завис на каком-то файле, для следующих запускается заново.
            for (bool isAlive = true; isAlive && next < names.Length; next++)
            {
                var pixels = new byte[size * size * 4];
                try { await Task.Run(() => helper.Output.ReadExactly(pixels)).WaitAsync(Patience); }
                catch (EndOfStreamException) { isAlive = false; }
                catch (TimeoutException)
                {
                    isAlive = false;
                    helper.Kill();
                }
                yield return isAlive && pixels.AsSpan().ContainsAnyExcept((byte)0) ? new Picture(pixels, size) : null;
            }
        }
    }

    /// <summary>Косая черта перед кавычкой отменила бы её, поэтому в конце пути она удваивается.</summary>
    static string Describe(string[] names, int size) => $"{Argument} {size}{string.Concat(names.Select(name => $" \"{name}{(name.EndsWith('\\') ? "\\" : "")}\""))}";

    /// <summary>Вся работа помощника. Освобождать за собой ему незачем: он сейчас завершится.</summary>
    public static void Serve(string size, string[] names)
    {
        // Если упадёт чужое расширение, Windows не станет писать отчёт и дамп о сбое острова, и следующие картинки не прождут их две-три секунды.
        PInvoke.SetErrorMode(THREAD_ERROR_MODE.SEM_FAILCRITICALERRORS | THREAD_ERROR_MODE.SEM_NOGPFAULTERRORBOX);
        // Зависшего помощника завершает остров, но сам остров к тому времени мог и закрыться.
        using var patience = new Timer(_ => PInvoke.TerminateProcess(PInvoke.GetCurrentProcess(), 1));
        using var output = Console.OpenStandardOutput();
        foreach (string name in names)
        {
            patience.Change(2 * Patience, Timeout.InfiniteTimeSpan);
            output.Write(Draw(name, int.Parse(size)));
        }
    }

    /// <param name="isIcon">Нужен значок, а не миниатюра.</param>
    /// <returns>BGRA с умноженной альфой; одни нули, если картинки нет.</returns>
    public static unsafe byte[] Draw(string name, int size, bool isIcon = false)
    {
        var pixels = new byte[size * size * 4];
        if (name.StartsWith(ToastDetails.SitePrefix))
        {
            if (ToastDetails.DrawSite(name[ToastDetails.SitePrefix.Length..], size) is { } site) return site.Pixels;
            name = NotificationService.EdgeItem; // своего значка у сайта нет, зато известно, какой браузер о нём пишет
        }
        if (PInvoke.SHCreateItemFromParsingName(name, null, out IShellItemImageFactory* factory).Failed) return pixels;
        // Миниатюра программы — тот же значок, но мельче и с полями.
        bool isApp = isIcon || name.StartsWith("shell:");
        var (source, width, height) = Ask(factory, size, isApp ? SIIGBF.SIIGBF_ICONONLY : SIIGBF.SIIGBF_RESIZETOFIT);
        if (width == 0 || isApp && source.AsSpan().SequenceEqual(BlankPage(size))) return pixels;
        // Фотография и кадр видео заполняют весь квадрат, лишнее обрезается. Поэтому они нужны крупнее: по короткой стороне.
        if (width != height && IsOpaque(source) && Math.Min(width, height) > 1 && Math.Max(width, height) < 4 * Math.Min(width, height))
        {
            var large = Ask(factory, size * Math.Max(width, height) / (Math.Min(width, height) - 1) + 1, SIIGBF.SIIGBF_RESIZETOFIT); // с запасом: короткая сторона могла быть округлена вверх
            if (Math.Min(large.Width, large.Height) >= size) (source, width, height) = large;
        }

        // Остальное встаёт посередине. А у высокой картинки середина чуть выше: там лица и заголовки.
        int left = (size - width) / 2, top = (size - height) / (height > size ? 4 : 2);
        for (int y = Math.Max(0, -top); y < Math.Min(height, size - top); y++)
            for (int x = Math.Max(0, -left); x < Math.Min(width, size - left); x++)
            {
                int from = 4 * (y * width + x), to = 4 * ((top + y) * size + left + x), alpha = source[from + 3]; // альфу оболочка отдаёт неумноженной
                for (int i = 0; i < 3; i++) pixels[to + i] = (byte)(source[from + i] * alpha / 255);
                pixels[to + 3] = (byte)alpha;
            }
        return pixels;
    }

    /// <summary>
    /// Чистый листок. Его Windows рисует вместо значка программе, которой нет в меню «Пуск»: например, службе, от имени которой пишет Edge.
    /// Точно такой же у файла без расширения, а этот есть в любой Windows.
    /// </summary>
    static unsafe byte[] BlankPage(int size)
    {
        string file = Path.Combine(Environment.SystemDirectory, @"drivers\etc\hosts");
        return PInvoke.SHCreateItemFromParsingName(file, null, out IShellItemImageFactory* factory).Failed ? [] : Ask(factory, size, SIIGBF.SIIGBF_ICONONLY).Pixels;
    }

    static bool IsOpaque(byte[] pixels)
    {
        for (int i = 3; i < pixels.Length; i += 4)
            if (pixels[i] != 255) return false;
        return true;
    }

    /// <summary>Картинка, которая помещается в квадрат с такой стороной; пропорции сохраняются.</summary>
    static unsafe (byte[] Pixels, int Width, int Height) Ask(IShellItemImageFactory* factory, int side, SIIGBF kind)
    {
        HBITMAP bitmap;
        // GetImage по номеру: файл без картинки — не исключение, а просто код ошибки.
        if (((delegate* unmanaged<void*, SIZE, SIIGBF, HBITMAP*, int>)RawCom.Table((nint)factory)[3])(factory, new(side, side), kind, &bitmap) < 0) return ([], 0, 0);
        BITMAP shape;
        PInvoke.GetObject(bitmap, sizeof(BITMAP), &shape);

        var source = new byte[shape.bmWidth * shape.bmHeight * 4];
        var info = new BITMAPINFO();
        info.bmiHeader.biSize = (uint)sizeof(BITMAPINFOHEADER);
        (info.bmiHeader.biWidth, info.bmiHeader.biHeight) = (shape.bmWidth, -shape.bmHeight); // минус: строки сверху вниз
        (info.bmiHeader.biPlanes, info.bmiHeader.biBitCount) = (1, 32);
        fixed (byte* bits = source) PInvoke.GetDIBits(PInvoke.GetDC(default), bitmap, 0, (uint)shape.bmHeight, bits, &info, DIB_USAGE.DIB_RGB_COLORS);
        return (source, shape.bmWidth, shape.bmHeight);
    }
}
