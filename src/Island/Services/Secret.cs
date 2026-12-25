using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security.Cryptography;

namespace Island.Services;

/// <summary>Шифрование средствами Windows: прочесть такое сможет только этот же пользователь на этом же компьютере.</summary>
static unsafe class Secret
{
    /// <returns>null, если Windows отказалась.</returns>
    public static byte[]? Protect(byte[] data) => Crypt(data, isProtecting: true);

    /// <returns>null, если это зашифровано не здесь или повреждено.</returns>
    public static byte[]? Unprotect(byte[] data) => Crypt(data, isProtecting: false);

    static byte[]? Crypt(byte[] data, bool isProtecting)
    {
        fixed (byte* bytes = data)
        {
            CRYPT_INTEGER_BLOB input = new() { cbData = (uint)data.Length, pbData = bytes }, output;
            bool isDone = isProtecting
                ? PInvoke.CryptProtectData(&input, default, null, null, null, PInvoke.CRYPTPROTECT_UI_FORBIDDEN, &output)
                : PInvoke.CryptUnprotectData(&input, null, null, null, null, PInvoke.CRYPTPROTECT_UI_FORBIDDEN, &output);
            if (!isDone) return null;
            byte[] result = new ReadOnlySpan<byte>(output.pbData, (int)output.cbData).ToArray();
            PInvoke.LocalFree((HLOCAL)(nint)output.pbData);
            return result;
        }
    }
}
