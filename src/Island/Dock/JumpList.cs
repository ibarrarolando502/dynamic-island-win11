using System.Runtime.InteropServices;
using Island.Core.Dock;
using Island.Interop;
using Windows.Win32;
using Windows.Win32.System.Com;
using Windows.Win32.UI.Shell;

namespace Island.Dock;

/// <summary>
/// Задачи из меню, которое программа показывает на панели Windows. Прочесть чужие оболочка не даёт, но сама держит их в файлах. Звать только из помощника.
/// Файл — это версия, число разделов и ноль, а дальше разделы: вид, у раздела программы имя, число ярлыков и сами ярлыки подряд; за каждым разделом — метка.
/// </summary>
static unsafe class JumpList
{
    const int Named = 0, Known = 1, Tasks = 2;

    /// <returns>Пусто, если программа задач не назвала.</returns>
    public static List<AppTask> TasksOf(string id)
    {
        var found = new List<AppTask>();
        string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Recent), "CustomDestinations", $"{Hash(id):x}.customDestinations-ms");
        byte[] bytes;
        try { bytes = File.ReadAllBytes(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return found; }

        IStream* stream;
        fixed (byte* its = bytes) stream = PInvoke.SHCreateMemStream(its, (uint)bytes.Length);
        try
        {
            stream->Seek(sizeof(int), SeekOrigin.Begin, null);
            int sections = Take<int>(stream);
            Take<int>(stream);
            for (; sections > 0; sections--)
            {
                int kind = Take<int>(stream);
                if (kind == Named) stream->Seek(Take<ushort>(stream) * sizeof(char), SeekOrigin.Current, null);
                if (kind == Known) Take<int>(stream); // «Последние» или «Частые»: их список Windows ведёт отдельно
                else
                    for (int count = Take<int>(stream); count > 0; count--)
                    {
                        // Среди своих разделов бывают и не ярлыки, а длины их не знает никто. Чужой класс из файла создавать нельзя.
                        if (Take<Guid>(stream) != typeof(ShellLink).GUID) return found;
                        if (Load(stream) is { } task && kind == Tasks) found.Add(task);
                    }
                Take<int>(stream);
            }
        }
        catch (Exception e) when (e is COMException or EndOfStreamException) { } // испорченный файл: годится то, что уже прочитано
        return found;
    }

    static T Take<T>(IStream* stream) where T : unmanaged
    {
        T value;
        uint count;
        stream->Read(&value, (uint)sizeof(T), &count);
        return count == sizeof(T) ? value : throw new EndOfStreamException();
    }

    /// <returns>null, если это черта между задачами.</returns>
    static AppTask? Load(IStream* stream)
    {
        const int length = 2048;
        char* text = stackalloc char[length];
        PInvoke.CoCreateInstance(typeof(ShellLink).GUID, null, CLSCTX.CLSCTX_INPROC_SERVER, out IShellLinkW* link).ThrowOnFailure();
        link->QueryInterface(out IPersistStream* its).ThrowOnFailure();
        its->Load(stream);
        nint store = RawCom.Query((nint)link, PropertyStore.Type);
        link->GetDescription(text, length);
        string title = PropertyStore.Title(store) is { Length: > 0 } own ? own : new(text); // заголовок бывает и строкой другого вида (VT_BSTR), как у Discord, а пояснение рядом то же
        if (title.Length == 0) return null;
        if (title[0] == '@') // надпись лежит в библиотеке программы, на языке Windows
        {
            fixed (char* name = title) if (PInvoke.SHLoadIndirectString(name, text, length, null).Failed) return null;
            title = new(text);
        }
        link->GetPath(text, length, null, 0);
        string file = new(text);
        link->GetArguments(text, length);
        string arguments = new(text);
        link->GetWorkingDirectory(text, length);
        return file.Length == 0 ? null : new(title, file, arguments, new(text));
    }

    /// <summary>Так Windows называет файл: CRC-64 от имени программы заглавными буквами.</summary>
    static ulong Hash(string id)
    {
        ulong hash = ulong.MaxValue;
        foreach (byte its in MemoryMarshal.AsBytes(id.ToUpperInvariant().AsSpan()))
        {
            hash ^= its;
            for (int bit = 0; bit < 8; bit++) hash = hash >> 1 ^ ((hash & 1) == 0 ? 0 : 0x92C64265D32139A4);
        }
        return hash;
    }
}
