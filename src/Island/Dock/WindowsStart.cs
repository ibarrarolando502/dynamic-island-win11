using Island.Core.Dock;
using Island.Interop;
using Windows.Win32;
using Windows.Win32.System.Com;

namespace Island.Dock;

/// <summary>
/// Что закреплено в «Пуске» самой Windows: своё меню начинается с того же. Отвечает тот же предмет, что и команде Export-StartLayout, а сам файл «Пуска» зашифрован. Звать только из помощника.
/// </summary>
static unsafe class WindowsStart
{
    static readonly Guid s_class = new("75ab852c-0441-46d4-a205-ef0a33f98255"), s_face = new("0bac4102-61e9-48a5-93dd-d295aba65369"); // StartLayoutCmdlet, IStartLayoutCmdlet

    /// <param name="programs">Все программы: закреплённое, которого среди них нет, уже удалено.</param>
    /// <returns>null, если Windows не ответила.</returns>
    public static Found[]? Pins(Found[] programs)
    {
        string file = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            if (!Export(file)) return null;
            return [.. PinnedList.Parse(File.ReadAllText(file)).Select(its => its.IsLink ? SearchPrograms.IdOf(Environment.ExpandEnvironmentVariables(its.Name)) : its.Name)
                .Select(id => Array.Find(programs, its => its.Launch.Equals(SearchPrograms.Start + id, StringComparison.OrdinalIgnoreCase))).OfType<Found>()];
        }
        finally { File.Delete(file); }
    }

    static bool Export(string file)
    {
        nint its = 0;
        fixed (Guid* type = &s_class, face = &s_face) if (PInvoke.CoCreateInstance(type, null, CLSCTX.CLSCTX_INPROC_SERVER, face, (void**)&its).Failed) return false;
        int result;
        fixed (char* path = file) result = ((delegate* unmanaged<nint, char*, int>)RawCom.Table(its)[3])(its, path); // ExportStartLayout
        RawCom.Release(ref its);
        return result >= 0 && File.Exists(file);
    }
}
