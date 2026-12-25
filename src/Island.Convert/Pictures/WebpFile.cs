using System.Buffers.Binary;

namespace Island.Convert.Pictures;

static class WebpFile
{
    /// <summary>Обёртка RIFF вокруг сжатых данных.</summary>
    public static byte[] Wrap(ReadOnlySpan<byte> kind, ReadOnlySpan<byte> data)
    {
        int padded = data.Length + (data.Length & 1);
        var file = new byte[20 + padded];
        "RIFF"u8.CopyTo(file);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(4), 12 + padded);
        "WEBP"u8.CopyTo(file.AsSpan(8));
        kind.CopyTo(file.AsSpan(12));
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(16), data.Length);
        data.CopyTo(file.AsSpan(20));
        return file;
    }
}
