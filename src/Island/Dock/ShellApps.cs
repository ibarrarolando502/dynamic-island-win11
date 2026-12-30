using System.Diagnostics;
using System.Runtime.InteropServices;
using Island.Core;
using Island.Core.Dock;
using Island.Interop;
using Island.Services;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.UI.Shell;
using Windows.Win32.UI.Shell.Common;

namespace Island.Dock;

/// <summary>Что о программах знает оболочка Windows. Звать только из помощника: см. <see cref="AppHelper"/>.</summary>
static unsafe class ShellApps
{
    /// <summary>Раздел реестра, где Windows держит закреплённое.</summary>
    public const string PinsKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Taskband";
    const string Start = @"shell:AppsFolder\";
    /// <summary>Столько миллисекунд окно может думать над своим значком.</summary>
    const uint IconPatience = 250;

    /// <summary>ApplicationResolver: им же пользуется панель Windows.</summary>
    static readonly void* s_resolver = Create(new("660B90C8-73A9-4B58-8CAE-355B7F55341B"), new("DE25675A-72DE-44B4-9373-05170450C140"));

    static void* Create(Guid type, Guid face)
    {
        void* its;
        return PInvoke.CoCreateInstance(&type, null, CLSCTX.CLSCTX_INPROC_SERVER, &face, &its).Succeeded ? its : null;
    }

    public static List<AppInfo> Pinned(int size) => [.. ReadPins().Select(pin => Describe(pin, size)).OfType<AppInfo>()];

    static List<byte[]> ReadPins()
    {
        using var key = Registry.CurrentUser.OpenSubKey(PinsKey);
        return Taskband.Parse(key?.GetValue("Favorites") as byte[]);
    }

    /// <returns>null, если закреплённого ярлыка больше нет.</returns>
    static AppInfo? Describe(byte[] pin, int size)
    {
        if (ItemOf(pin) is var item && item is null || NameOf(item, SIGDN.SIGDN_DESKTOPABSOLUTEPARSING) is not { } path) return null;
        bool isFile = Path.IsPathFullyQualified(path);
        if (isFile && !File.Exists(path)) return null;
        string id = IdOf(item) ?? path[(path.LastIndexOf('\\') + 1)..], launch = isFile ? path : Start + id;
        // Ярлыку человек мог выбрать и другой значок, поэтому сначала он сам.
        return new(id, NameOf(item, SIGDN.SIGDN_NORMALDISPLAY) ?? Path.GetFileNameWithoutExtension(path), launch, Draw(launch, size) ?? Draw(Start + id, size), isFile ? SearchPrograms.FileOf(path) : "");
    }

    static IShellItem* ItemOf(byte[] pin)
    {
        var face = IShellItem.IID_Guid;
        void* item;
        fixed (byte* its = pin) return PInvoke.SHCreateItemFromIDList((ITEMIDLIST*)its, &face, &item).Succeeded ? (IShellItem*)item : null;
    }

    /// <summary>GetDisplayName по номеру: предмет без такого имени — не исключение, а просто код ошибки.</summary>
    static string? NameOf(IShellItem* item, SIGDN kind)
    {
        char* name;
        return ((delegate* unmanaged<void*, SIGDN, char**, int>)RawCom.Table((nint)item)[5])(item, kind, &name) < 0 ? null : Marshal.PtrToStringUni((nint)name);
    }

    /// <summary>GetAppIDForShortcut: имя, под которым собрались бы окна того, что запустит этот предмет.</summary>
    static string? IdOf(IShellItem* item)
    {
        char* id;
        return s_resolver is null || ((delegate* unmanaged<void*, void*, char**, int>)RawCom.Table((nint)s_resolver)[3])(s_resolver, item, &id) < 0 ? null : Marshal.PtrToStringUni((nint)id);
    }

    /// <summary>GetAppIDForWindow: имя, под которым окно собирает панель Windows. Понимает и программы из магазина, чьими окнами владеет не сама программа.</summary>
    /// <param name="isDeclared">Имя назвала сама программа или её ярлык; иначе это путь к её файлу.</param>
    static string? IdOf(HWND window, out bool isDeclared)
    {
        char* id = null;
        BOOL isPinningBarred, isExplicit = false, isShared;
        bool isUnknown = s_resolver is null || ((delegate* unmanaged<void*, HWND, char**, BOOL*, BOOL*, BOOL*, int>)RawCom.Table((nint)s_resolver)[5])(s_resolver, window, &id, &isPinningBarred, &isExplicit, &isShared) < 0;
        isDeclared = isExplicit;
        return isUnknown ? null : Marshal.PtrToStringUni((nint)id);
    }

    static Picture? Draw(string name, int size, bool isIcon = true) => ShellPicture.Draw(name, size, isIcon) is var pixels && pixels.AsSpan().ContainsAnyExcept((byte)0) ? new(pixels, size) : null;

    /// <summary>О программах, у которых открыто сразу несколько окон, оболочку спрашивают один раз.</summary>
    static readonly Dictionary<string, AppInfo?> s_started = [];

    /// <returns>null, если окна уже нет.</returns>
    public static AppInfo? OwnerOf(HWND window, int size)
    {
        if (!PInvoke.IsWindow(window)) return null;
        string? path = WindowOwner.PathOf(window), id = IdOf(window, out bool isDeclared) ?? path;
        if (id is null) return AppHelper.Guess((nint)window.Value) with { Icon = WindowIcon.Take(window, size, IconPatience) }; // защищённая программа не говорит о себе ничего
        if (!s_started.TryGetValue(id, out var app)) s_started[id] = app = InStart(id, size);
        if (app is not null)
        {
            // Python и ему подобные в «Пуске» есть, но окна показывают чужие, и значок у такого окна свой. Себя она окну не назвала: имя взято из пути к файлу.
            return !isDeclared && WindowIcon.Take(window, size, IconPatience) is { } own && !own.LooksLike(app.Icon!) ? app with { Icon = own } : app;
        }
        var (launch, name) = RelaunchOf(window);
        path = launch ?? path;
        // Значок окна, а не файла: иначе все игры на Java и сценарии на Python были бы на одно лицо.
        return new(id, name ?? (path is null ? id : DescriptionOf(path)), path ?? "", WindowIcon.Take(window, size, IconPatience) ?? (path is null ? null : Draw(path, size)), launch ?? "");
    }

    /// <summary>
    /// Окно вправе само сказать, чем запускать его программу и как её звать. Без этого Steam оказался бы «Steam Client WebHelper»: окна показывает его подсобная программа.
    /// </summary>
    static (string? File, string? Name) RelaunchOf(HWND window)
    {
        if (WindowOwner.StoreOf(window) is var store && store == 0) return default;
        string? file = PropertyStore.Relaunch(store)?.Trim(' ', '"'), name = PropertyStore.RelaunchName(store);
        // Строка с параметрами файлом не окажется, а без них она бесполезна. Имя с собакой — ссылка на библиотеку.
        return (File.Exists(file) ? file : null, name is null or "" || name[0] == '@' ? null : name);
    }

    /// <summary>Программа из меню «Пуск».</summary>
    /// <returns>null, если её там нет.</returns>
    static AppInfo? InStart(string id, int size)
    {
        IShellItem* item;
        var face = IShellItem.IID_Guid;
        fixed (char* name = Start + id) if (PInvoke.SHCreateItemFromParsingName(name, null, &face, (void**)&item).Failed) return null;
        return Draw(Start + id, size) is { } icon ? new(id, NameOf(item, SIGDN.SIGDN_NORMALDISPLAY) ?? id, Start + id, icon) : null;
    }

    /// <summary>Программа, у которой окна может и не быть: её знают по файлу или по имени из магазина.</summary>
    public static AppInfo Of(string id, int size) => Path.IsPathFullyQualified(id) ? new(IdOf(id) ?? id, DescriptionOf(id), id, Draw(id, size), SearchPrograms.FileOf(id)) : InStart(id, size) ?? new(id, id.Split('!')[0].Split('_')[0], "", null);

    /// <summary>Имя, под которым собрались бы окна программы из этого файла или ярлыка.</summary>
    static string? IdOf(string path)
    {
        void* item;
        var face = IShellItem.IID_Guid;
        fixed (char* name = path) return PInvoke.SHCreateItemFromParsingName(name, null, &face, &item).Succeeded && IdOf((IShellItem*)item) is { Length: > 0 } id ? id : null;
    }

    static string DescriptionOf(string path)
    {
        string? about = null;
        try { about = FileVersionInfo.GetVersionInfo(path).FileDescription?.Trim(); }
        catch (FileNotFoundException) { } // программу уже удалили или обновили, а окно ещё открыто
        return string.IsNullOrEmpty(about) ? Path.GetFileNameWithoutExtension(path) : about;
    }
}
