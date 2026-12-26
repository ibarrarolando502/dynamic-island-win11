using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Island.Convert.Pdf;

/// <summary>
/// Расшифровывает файлы, закрытые от правки, но не от чтения: пароль у них пустой, и открывает их любой просмотрщик.
/// Если для чтения нужен пароль, честно отказывается.
/// </summary>
sealed class PdfCrypt
{
    static readonly byte[] s_padding = System.Convert.FromHexString("28BF4E5E4E758A4164004E56FFFA01082E2E00B6D0683E802F0CA9FE6453697A");

    readonly byte[] _key;
    readonly bool _isAes, _isNew;

    PdfCrypt(byte[] key, bool isAes, bool isNew) => (_key, _isAes, _isNew) = (key, isAes, isNew);

    /// <param name="get">Находит значение по ссылке.</param>
    public static PdfCrypt Open(Dictionary<string, object?> info, byte[] id, Func<object?, object?> get)
    {
        T? Its<T>(Dictionary<string, object?> of, string name) => get(of.GetValueOrDefault(name)) is T value ? value : default;
        if (Its<PdfName>(info, "Filter")?.Text != "Standard") throw new WorkException(L("файл защищён способом, который остров не знает", "the file is protected in a way the island does not know"));
        int version = (int)Its<double>(info, "V"), revision = (int)Its<double>(info, "R"), length = Its<double>(info, "Length") is > 0 and var bits ? (int)bits / 8 : 5;
        byte[] owner = Its<byte[]>(info, "O") ?? [], user = Its<byte[]>(info, "U") ?? [];
        bool isAes = false;
        if (version >= 4)
        {
            string filter = Its<PdfName>(info, "StmF")?.Text ?? "Identity";
            var its = Its<Dictionary<string, object?>>(info, "CF") is { } filters ? Its<Dictionary<string, object?>>(filters, filter) : null;
            isAes = its is not null && Its<PdfName>(its, "CFM")?.Text is "AESV2" or "AESV3";
            length = version == 5 ? 32 : 16;
        }
        if (version == 1) length = 5;
        if (revision >= 5) return new(NewKey(info, user, revision, Its<byte[]>(info, "UE") ?? []), true, true);

        // Ключ собирается из пустого пароля и записанного в самом файле.
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        hash.AppendData(s_padding);
        hash.AppendData(owner.AsSpan(0, Math.Min(32, owner.Length)));
        var rights = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(rights, unchecked((int)(long)Its<double>(info, "P")));
        hash.AppendData(rights);
        hash.AppendData(id);
        if (revision >= 4 && get(info.GetValueOrDefault("EncryptMetadata")) is false) hash.AppendData([255, 255, 255, 255]);
        byte[] key = hash.GetHashAndReset();
        if (revision >= 3) for (int i = 0; i < 50; i++) key = MD5.HashData(key.AsSpan(0, length));
        key = key[..length];

        // Верен ли он, видно по подписи.
        byte[] check;
        if (revision == 2) check = Rc4(key, s_padding);
        else
        {
            check = Rc4(key, MD5.HashData([.. s_padding, .. id]));
            for (int i = 1; i < 20; i++) check = Rc4([.. key.Select(value => (byte)(value ^ i))], check);
        }
        if (!user.AsSpan(0, Math.Min(user.Length, check.Length)).SequenceEqual(check)) throw new WorkException(L("файл открывается только с паролем", "the file needs a password"));
        return new(key, isAes, false);
    }

    /// <summary>Файлы с AES-256: ключ лежит в самом файле, зашифрованный паролем.</summary>
    static byte[] NewKey(Dictionary<string, object?> info, byte[] user, int revision, byte[] wrapped)
    {
        if (user.Length < 48 || wrapped.Length < 32) throw new WorkException(L("файл защищён, а его защита повреждена", "the file is protected and its protection is damaged"));
        byte[] Hash(ReadOnlySpan<byte> salt) => revision == 5 ? SHA256.HashData(salt) : Harden(salt);
        if (!Hash(user.AsSpan(32, 8)).AsSpan().SequenceEqual(user.AsSpan(0, 32))) throw new WorkException(L("файл открывается только с паролем", "the file needs a password"));
        using var aes = Aes.Create();
        aes.Key = Hash(user.AsSpan(40, 8));
        return aes.DecryptCbc(wrapped.AsSpan(0, 32), new byte[16], PaddingMode.None);
    }

    static byte[] Harden(ReadOnlySpan<byte> salt)
    {
        byte[] key = SHA256.HashData(salt);
        using var aes = Aes.Create();
        for (int round = 0; ; round++)
        {
            var block = new byte[64 * key.Length];
            for (int i = 0; i < 64; i++) key.CopyTo(block, i * key.Length);
            aes.Key = key[..16];
            byte[] mixed = aes.EncryptCbc(block, key.AsSpan(16, 16), PaddingMode.None);
            int kind = mixed.AsSpan(0, 16).ToArray().Sum(value => value) % 3;
            key = kind == 0 ? SHA256.HashData(mixed) : kind == 1 ? SHA384.HashData(mixed) : SHA512.HashData(mixed);
            if (round >= 63 && mixed[^1] <= round - 32) return key[..32];
        }
    }

    public byte[] Decrypt(ReadOnlySpan<byte> data, PdfRef owner)
    {
        byte[] key = _key;
        if (!_isNew)
        {
            // У каждого объекта ключ свой.
            byte[] its = [.. _key, (byte)owner.Number, (byte)(owner.Number >> 8), (byte)(owner.Number >> 16), (byte)owner.Generation, (byte)(owner.Generation >> 8), .. _isAes ? "sAlT"u8 : default];
            key = MD5.HashData(its)[..Math.Min(16, _key.Length + 5)];
        }
        if (!_isAes) return Rc4(key, data);
        if (data.Length < 32 || data.Length % 16 != 0 && (data = data[..(data.Length & ~15)]).Length < 32) return [];
        using var aes = Aes.Create();
        aes.Key = key;
        byte[] plain = aes.DecryptCbc(data[16..], data[..16], PaddingMode.None);
        int padding = plain[^1];
        return padding is >= 1 and <= 16 && padding <= plain.Length ? plain[..^padding] : plain;
    }

    static byte[] Rc4(ReadOnlySpan<byte> key, ReadOnlySpan<byte> data)
    {
        Span<byte> box = stackalloc byte[256];
        for (int i = 0; i < 256; i++) box[i] = (byte)i;
        for (int i = 0, j = 0; i < 256; i++)
        {
            j = (j + box[i] + key[i % key.Length]) & 255;
            (box[i], box[j]) = (box[j], box[i]);
        }
        var result = new byte[data.Length];
        for (int k = 0, i = 0, j = 0; k < data.Length; k++)
        {
            i = (i + 1) & 255;
            j = (j + box[i]) & 255;
            (box[i], box[j]) = (box[j], box[i]);
            result[k] = (byte)(data[k] ^ box[(box[i] + box[j]) & 255]);
        }
        return result;
    }
}
