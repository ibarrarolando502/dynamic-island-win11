using Windows.Win32;
using Windows.Win32.Foundation;

namespace Island.Interop;

/// <summary>Программы из магазина. Называют их по семейству, а Windows о многом спрашивает по полному имени, в котором есть ещё и версия.</summary>
static unsafe class Packages
{
    /// <returns>null, если такой программы нет.</returns>
    public static string? NameOf(string family)
    {
        uint count = 0, length = 0;
        fixed (char* name = family)
        {
            PInvoke.GetPackagesByPackageFamily(name, &count, null, &length, null);
            if (count == 0) return null;
            var names = new PWSTR[count];
            char[] text = new char[length];
            fixed (PWSTR* all = names)
            fixed (char* its = text) return PInvoke.GetPackagesByPackageFamily(name, &count, all, &length, its) == 0 ? new(all[0].Value) : null;
        }
    }

    /// <summary>Папка, в которую она установлена.</summary>
    public static string? FolderOf(string family)
    {
        if (NameOf(family) is not { } full) return null;
        uint size = 1024;
        char* path = stackalloc char[(int)size];
        fixed (char* name = full) return PInvoke.GetPackagePathByFullName(name, &size, path) == 0 ? new(path) : null;
    }
}
