using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Memory;

namespace Island.Shell;

static unsafe class Clipboard
{
    /// <summary>Ссылки длиннее не бывает, а в буфере обмена может лежать и целая книга.</summary>
    const int MaxLength = 4096;
    const uint UnicodeText = 13;

    /// <summary>null, если там не текст, он слишком длинный или буфер обмена занят другой программой.</summary>
    public static string? ReadText()
    {
        if (!PInvoke.OpenClipboard(default)) return null;
        try
        {
            var memory = (HGLOBAL)(nint)PInvoke.GetClipboardData(UnicodeText).Value;
            char* text = (char*)PInvoke.GlobalLock(memory);
            if (text == null) return null;
            try
            {
                var characters = new ReadOnlySpan<char>(text, (int)Math.Min(PInvoke.GlobalSize(memory) / sizeof(char), MaxLength));
                int end = characters.IndexOf('\0');
                return end < 0 ? null : characters[..end].Trim("\r\n").ToString();
            }
            finally { PInvoke.GlobalUnlock(memory); }
        }
        finally { PInvoke.CloseClipboard(); }
    }

    /// <param name="window">Буфер обмена должен кому-то принадлежать, иначе положить в него ничего нельзя.</param>
    /// <returns>false, если он занят другой программой.</returns>
    public static bool WriteText(nint window, string text)
    {
        if (!PInvoke.OpenClipboard((HWND)window)) return false;
        try
        {
            var memory = PInvoke.GlobalAlloc(GLOBAL_ALLOC_FLAGS.GMEM_MOVEABLE, (nuint)((text.Length + 1) * sizeof(char)));
            char* target = (char*)PInvoke.GlobalLock(memory);
            if (target == null) return false;
            text.CopyTo(new Span<char>(target, text.Length));
            target[text.Length] = '\0';
            PInvoke.GlobalUnlock(memory);
            PInvoke.EmptyClipboard();
            return !PInvoke.SetClipboardData(UnicodeText, (HANDLE)(nint)memory.Value).IsNull; // дальше памятью владеет система
        }
        finally { PInvoke.CloseClipboard(); }
    }
}
