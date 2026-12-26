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

    /// <summary>Файл программы с этим приёмником: по нему узнают её окна.</summary>
    /// <returns>null, если приёмника нет или его адрес Windows держит внутри пакета.</returns>
    public static string? FileOf(string app)
    {
        const string end = ".exe";
        if (Find(app) is not { } id || Registry.GetValue($@"HKEY_CLASSES_ROOT\CLSID\{id:B}\LocalServer32", null, null) is not string line) return null;
        int at = line.IndexOf(end, StringComparison.OrdinalIgnoreCase); // дальше параметры, а кавычки вокруг пути ставят не все
        return at < 0 ? null : line[..(at + end.Length)].Trim(' ', '"');
    }

    static (string App, Guid? Id) s_found = ("", null); // спрашивают дважды, а искать среди ярлыков долго

    static Guid? Find(string app)
    {
        if (s_found.App != app) s_found = (app, Look(app));
        return s_found.Id;
    }

    static Guid? Look(string app) => Parse(Registry.GetValue(@"HKEY_CLASSES_ROOT\AppUserModelId\" + app, "CustomActivator", null) as string) ?? (app.Contains('!') ? InPackage(app) : InStartMenu(app));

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
    static Guid? InStartMenu(string app) => AskShortcut(app, PropertyStore.Receiver);

    /// <summary>Файл, который запускает ярлык программы.</summary>
    /// <returns>null, если ярлыка нет.</returns>
    public static string? TargetOf(string app) => AskShortcut(app, store => PropertyStore.Target(store) is { } path ? new Named(path) : (Named?)null)?.Path;

    readonly record struct Named(string Path);

    /// <summary>Первый ответ среди ярлыков программы в меню «Пуск».</summary>
    static T? AskShortcut<T>(string app, Func<nint, T?> ask) where T : struct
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
                var answer = PropertyStore.App(store) == app ? ask(store) : null;
                RawCom.Release(ref store);
                if (answer is not null) return answer;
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
    static readonly Guid s_link = new("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"); // System.Link

    /// <summary>Имя программы.</summary>
    public static string? App(nint store) => Text(store, s_model, 5);

    /// <summary>Файл, на который указывает ярлык.</summary>
    public static string? Target(nint store) => Text(store, s_link, 2);

    /// <summary>Её приёмник щелчков.</summary>
    public static Guid? Receiver(nint store)
    {
        var value = Read(store, s_model, 26);
        Guid? id = value.Type == ClassId ? *(Guid*)value.Content : null;
        PropertyValue.Clear(&value);
        return id;
    }

    static string? Text(nint store, Guid group, uint id)
    {
        var value = Read(store, group, id);
        string? text = value.Type == PropertyValue.Text ? Marshal.PtrToStringUni(value.Content) : null;
        PropertyValue.Clear(&value);
        return text;
    }

    static PropertyValue Read(nint store, Guid group, uint id)
    {
        const int getValue = 5; // номер метода IPropertyStore
        var key = new PropertyKey { Format = group, Id = id };
        PropertyValue value = default;
        ((delegate* unmanaged<nint, PropertyKey*, PropertyValue*, int>)RawCom.Table(store)[getValue])(store, &key, &value);
        return value;
    }
}
