using System.Text;

namespace Island.Convert;

/// <summary>Читает текст в той кодировке, в которой он записан. Старые программы пишут по байту на букву, а сами файлы об этом молчат.</summary>
public static class TextFile
{
    static TextFile() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static string Read(Stream stream)
    {
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return Read(memory.GetBuffer().AsSpan(0, (int)memory.Length));
    }

    public static string Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF])) return Encoding.UTF8.GetString(bytes[3..]);
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE])) return Encoding.Unicode.GetString(bytes[2..]);
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF])) return Encoding.BigEndianUnicode.GetString(bytes[2..]);
        if (LooksWide(bytes)) return Encoding.Unicode.GetString(bytes);
        try { return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes); }
        catch (DecoderFallbackException) { return Encoding.GetEncoding(OldCodePage(bytes)).GetString(bytes); }
    }

    /// <summary>UTF-16 без метки: у латиницы и цифр каждый второй байт нулевой.</summary>
    static bool LooksWide(ReadOnlySpan<byte> bytes)
    {
        int zeros = 0, count = Math.Min(bytes.Length & ~1, 4096);
        for (int i = 1; i < count; i += 2) if (bytes[i] == 0) zeros++;
        return count >= 4 && zeros > count / 2 * 0.4;
    }

    /// <summary>Кодировка, в которой пишут старые программы на этом компьютере.</summary>
    public static int CodePage { get; set; } = 1252;

    /// <summary>
    /// В русском тексте буквы «старше» обычных идут подряд, целыми словами, а во французском или немецком стоят поодиночке.
    /// Кодировку DOS выдают строчные «а…п»: в ней они лежат от 0xA0 до 0xAF, а в кодировке Windows там почти пусто.
    /// </summary>
    static int OldCodePage(ReadOnlySpan<byte> bytes)
    {
        int high = 0, together = 0, dos = 0;
        for (int i = 0; i < bytes.Length; i++)
        {
            int value = bytes[i];
            if (value < 0x80) continue;
            high++;
            if (i > 0 && bytes[i - 1] >= 0x80 || i + 1 < bytes.Length && bytes[i + 1] >= 0x80) together++;
            if (value is >= 0xA0 and <= 0xAF) dos++;
        }
        if (CodePage is not (1250 or 1251 or 1252 or 1254 or 1257)) return CodePage;
        return together < high * 0.6 ? CodePage : dos > high * 0.2 ? 866 : 1251;
    }
}
