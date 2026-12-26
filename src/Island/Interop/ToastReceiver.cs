using System.Runtime.InteropServices;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.UI.Notifications;

namespace Island.Interop;

/// <summary>
/// Приёмник щелчков: класс COM, который программа назвала сама и которому Windows отдаёт строку из уведомления, когда по нему щёлкнут.
/// Остров зовёт его точно так же, поэтому программа открывает тот самый чат. Работает это, пока уведомление лежит в центре уведомлений: о других программа уже забыла.
/// </summary>
static unsafe partial class ToastReceiver
{
    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHGetPropertyStoreFromParsingName(string path, nint context, uint flags, in Guid type, out nint store);

    /// <returns>false, если приёмника у программы нет.</returns>
    public static bool Click(string app, string launch)
    {
        if (Find(app) is not { } id)
        {
            Log.Write("щелчок", $"у {app} нет приёмника");
            return false;
        }
        var code = PInvoke.CoCreateInstance(id, null, CLSCTX.CLSCTX_LOCAL_SERVER, out INotificationActivationCallback* its);
        Log.Write("щелчок", $"приёмник {app}: ответ {code.Value:x8}");
        if (code.Failed) return false;
        PInvoke.CoAllowSetForegroundWindow((IUnknown*)its, null);
        fixed (char* name = app, line = launch) its->Activate(name, line, null, 0);
        return true;
    }

    static Guid? Find(string app) => Parse(Registry.GetValue(@"HKEY_CLASSES_ROOT\AppUserModelId\" + app, "CustomActivator", null) as string) ?? (app.Contains('!') ? InPackage(app) : InStartMenu(app));

    static Guid? Parse(string? text) => Guid.TryParse(text, out var id) ? id : null;

    /// <summary>Программа из магазина называет приёмник в описании своего пакета.</summary>
    static Guid? InPackage(string app)
    {
        const string name = "ToastActivatorCLSID=\"";
        string[] parts = app.Split('!');
        if (FolderOf(parts[0]) is not { } folder) return null;
        try
        {
            string manifest = File.ReadAllText(Path.Combine(folder, "AppxManifest.xml"));
            // Программ в пакете бывает и тридцать, а приёмник только у одной из них.
            int start = manifest.IndexOf($"Id=\"{parts[1]}\"", StringComparison.Ordinal), end = start < 0 ? -1 : manifest.IndexOf("</Application>", start, StringComparison.Ordinal);
            int at = end < 0 ? -1 : manifest.IndexOf(name, start, end - start, StringComparison.Ordinal);
            return at < 0 ? null : Parse(manifest[(at + name.Length)..].Split('"', 2)[0]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    static string? FolderOf(string family)
    {
        uint count = 0, length = 0;
        fixed (char* name = family)
        {
            PInvoke.GetPackagesByPackageFamily(name, &count, null, &length, null);
            if (count == 0) return null;
            var names = new PWSTR[count];
            char[] text = new char[length];
            fixed (PWSTR* all = names)
            fixed (char* its = text)
            {
                if (PInvoke.GetPackagesByPackageFamily(name, &count, all, &length, its) != 0) return null;
                uint size = 1024;
                char* path = stackalloc char[(int)size];
                return PInvoke.GetPackagePathByFullName((PCWSTR)all[0].Value, &size, path) == 0 ? new(path) : null;
            }
        }
    }

    /// <summary>Обычная программа — в свойствах своего ярлыка.</summary>
    static Guid? InStartMenu(string app)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var menu in (Environment.SpecialFolder[])[Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms])
        {
            string folder = Environment.GetFolderPath(menu);
            if (folder.Length == 0 || !Directory.Exists(folder)) continue;
            foreach (string file in Directory.EnumerateFiles(folder, "*.lnk", options))
            {
                // Имя программы стоит в самом файле ярлыка, а разбирать по всем правилам каждый из сотни — почти секунда.
                if (!Has(file, app) || SHGetPropertyStoreFromParsingName(file, 0, 0, PropertyStore.Type, out nint store) < 0) continue;
                var receiver = PropertyStore.App(store) == app ? PropertyStore.Receiver(store) : null;
                RawCom.Release(ref store);
                if (receiver is not null) return receiver;
            }
        }
        return null;
    }

    static bool Has(string file, string name)
    {
        try { return File.ReadAllBytes(file).AsSpan().IndexOf(MemoryMarshal.AsBytes(name.AsSpan())) >= 0; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}

/// <summary>Свойства ярлыка или окна: то, как программа представилась Windows.</summary>
static unsafe class PropertyStore
{
    /// <summary>VT_CLSID</summary>
    const ushort ClassId = 72;

    public static readonly Guid Type = new("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99");
    static readonly Guid s_model = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"); // System.AppUserModel

    /// <summary>Имя программы.</summary>
    public static string? App(nint store)
    {
        var value = Read(store, 5);
        string? name = value.Type == PropertyValue.Text ? Marshal.PtrToStringUni(value.Content) : null;
        PropertyValue.Clear(&value);
        return name;
    }

    /// <summary>Её приёмник щелчков.</summary>
    public static Guid? Receiver(nint store)
    {
        var value = Read(store, 26);
        Guid? id = value.Type == ClassId ? *(Guid*)value.Content : null;
        PropertyValue.Clear(&value);
        return id;
    }

    static PropertyValue Read(nint store, uint id)
    {
        const int getValue = 5; // номер метода IPropertyStore
        var key = new PropertyKey { Format = s_model, Id = id };
        PropertyValue value = default;
        ((delegate* unmanaged<nint, PropertyKey*, PropertyValue*, int>)RawCom.Table(store)[getValue])(store, &key, &value);
        return value;
    }
}
