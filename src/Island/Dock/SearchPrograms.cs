using System.Runtime.InteropServices;
using Island.Core.Dock;
using Island.Interop;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Storage.FileSystem;
using Windows.Win32.System.Com;
using Windows.Win32.UI.Shell;

namespace Island.Dock;

/// <summary>То, что поиск держит наготове.</summary>
/// <param name="Hidden">Слова, по которым это находят, хоть в имени их и нет.</param>
/// <param name="File">Файл программы без расширения.</param>
/// <param name="Names">Другие имена, под которыми это знают.</param>
/// <param name="Weight">На сколько очков оно нужнее прочего.</param>
sealed record SearchEntry(Found Item, string Hidden = "", string File = "", string[]? Names = null, int Weight = 0)
{
    /// <summary>На столько чужое имя слабее своего, а вопрос, из которого выкинули лишние слова, — слабее настоящего.</summary>
    const int Lesser = 40, Shorter = 60;

    public int Score(SearchQuery query)
    {
        int score = Match(query);
        if (query.Bare is { } bare) score = Math.Max(score, Match(bare) - Shorter);
        return score > 0 ? score + Weight : 0;
    }

    int Match(SearchQuery query)
    {
        int score = query.Score(Item.Name, Hidden, File);
        foreach (string name in Names ?? []) score = Math.Max(score, query.Score(name) - Lesser);
        if (score > 0 || Item.Kind != FoundKind.App) return score;
        score = query.ScoreBySound(Item.Name);
        foreach (string name in Names ?? []) score = Math.Max(score, query.ScoreBySound(name) - Lesser);
        return score;
    }

    /// <summary>Нашлось бы оно, не будь в набранном опечатки.</summary>
    public int Guess(SearchQuery query) => (Names ?? []).Append(Item.Name).Max(query.ScoreByTypo);
}

/// <summary>
/// Все программы меню «Пуск». Кроме имени, у них есть и другие слова, и знает их сама Windows: «cmd» у командной строки, «Command Prompt» — её же английское имя, «mspaint» — под этим именем Paint открывают из окна «Выполнить».
/// Звать только из помощника: оболочка занимает мегабайты.
/// </summary>
static unsafe class SearchPrograms
{
    public const string Start = AppCategories.Start;
    /// <summary>Программу ищут чаще, чем одноимённый файл, даже если тот меняли сегодня.</summary>
    const int Weight = 80;
    static readonly Guid s_appsFolder = new("1e87508d-89c2-42f0-8a7e-645a0f50ca58"), s_item = new("7e9fb0d3-919f-4307-ab2e-9b1860310c93"); // FOLDERID_AppsFolder, IShellItem2
    static readonly Guid s_enumItems = new("94f60519-2850-4924-aa5a-d15e84868039"), s_enum = new("70629033-e363-4a28-a567-0db78006e6d7"); // BHID_EnumItems, IEnumShellItems
    static readonly Guid s_model = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");
    // PKEY_AppUserModel_PackageFamilyName и HostEnvironment, PKEY_Keywords, PKEY_Link_TargetParsingPath, PKEY_Link_Arguments
    static readonly PropertyKey s_family = new() { Format = s_model, Id = 17 }, s_host = new() { Format = s_model, Id = 14 };
    static readonly PropertyKey s_keywords = new() { Format = new("F29F85E0-4FF9-1068-AB91-08002B27B3D9"), Id = 5 };
    static readonly PropertyKey s_target = new() { Format = new("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"), Id = 2 }, s_arguments = new() { Format = new("436F2667-14E2-4FEB-B30A-146C53B5B674"), Id = 100 };

    sealed record Program(string Name, string Id, string Family, string Target, string Arguments, string Keywords, int Host);

    public static List<SearchEntry> Load()
    {
        var all = Read();
        var english = EnglishNames();
        var aliases = Aliases();
        List<SearchEntry> found = [.. all.Where(its => !IsJunk(its)).Select(its =>
        {
            const int sandboxed = 1; // программа из магазина в своей песочнице: администратором ей не стать
            bool isStore = its.Family.Length > 0, isRunnable = Path.GetExtension(its.Target).ToLowerInvariant() is ".exe" or ".msc", isOwn = isRunnable && its.Arguments.Length == 0; // ярлык «cmd /k что-то» — это не сама командная строка
            string file = isRunnable ? Path.GetFileNameWithoutExtension(its.Target) : "", known = english.GetValueOrDefault(its.Name, "");
            string[] keys = [its.Name, its.Id, its.Id.Split('_', '!')[0], isOwn ? file : "", known];
            string[] names =
            [
                .. keys.SelectMany(key => SearchWords.Split(SearchWords.Programs.GetValueOrDefault(key))).Distinct(), known, PackageName(its.Family),
                .. aliases.Where(alias => alias.Id.Equals(its.Id, StringComparison.OrdinalIgnoreCase)).Select(alias => alias.Name),
            ];
            string path = Path.IsPathFullyQualified(its.Target) ? its.Target : "";
            var item = new Found(FoundKind.App, its.Name, Start + its.Id, path, CanElevate: its.Host != sandboxed && (isStore || isRunnable), Category: AppCategories.Of(Start + its.Id, path));
            return new SearchEntry(item, its.Keywords, isOwn && !SearchWords.Common.Contains(file) ? file : "", [.. names.Where(name => name.Length > 0)], SearchWords.Rare.Contains(file) || its.Name.EndsWith("(x86)", StringComparison.Ordinal) ? 0 : Weight);
        })];
        foreach (var (file, name, other, words) in SearchWords.Tools)
        {
            string path = Path.Combine(Environment.SystemDirectory, file);
            if (File.Exists(path) && !found.Exists(its => its.Item.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) found.Add(new(new(FoundKind.App, L(name, other), path, path, CanElevate: true, Category: AppCategory.System), File: Path.GetFileNameWithoutExtension(file), Names: SearchWords.Split(words), Weight: Weight));
        }
        return found;
    }

    /// <summary>Места, которые называют не так, как они записаны на диске: «Загрузки» — это папка Downloads, а у «Корзины» папки нет вовсе.</summary>
    public static List<SearchEntry> Places()
    {
        const int weight = 100; // такое слово набирают ради самого места
        List<SearchEntry> all =
        [
            Virtual("shell:MyComputerFolder", L("Этот компьютер", "This PC"), "Мой компьютер", "Компьютер", "Диски", "Локальный диск", "Жесткий диск", "Флешка", "This PC", "My Computer", "Computer", "Drives"),
            Virtual("shell:RecycleBinFolder", L("Корзина", "Recycle Bin"), "Корзина", "Recycle Bin", "Trash"),
            Virtual("shell:NetworkPlacesFolder", L("Сеть", "Network"), "Сетевое окружение", "Network"),
        ];
        try { Add(Workshop.Draft.Downloads(), L("Загрузки", "Downloads"), "Загрузки", "Скачанные", "Скачанные файлы", "Downloads"); }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException) { } // их перенесли на диск, которого сейчас нет
        Add(Special(Environment.SpecialFolder.MyDocuments), L("Документы", "Documents"), "Документы", "Мои документы", "Мои файлы", "Documents");
        Add(Special(Environment.SpecialFolder.DesktopDirectory), L("Рабочий стол", "Desktop"), "Рабочий стол", "Desktop");
        Add(Special(Environment.SpecialFolder.MyPictures), L("Изображения", "Pictures"), "Изображения", "Картинки", "Фото", "Фотографии", "Фотки", "Pictures", "Photos");
        Add(Path.Combine(Special(Environment.SpecialFolder.MyPictures), "Screenshots"), L("Снимки экрана", "Screenshots"), "Снимки экрана", "Скриншоты", "Screenshots");
        Add(Special(Environment.SpecialFolder.MyMusic), L("Музыка", "Music"), "Музыка", "Music");
        Add(Special(Environment.SpecialFolder.MyVideos), L("Видео", "Videos"), "Видео", "Videos");
        Add(Special(Environment.SpecialFolder.UserProfile), L("Папка пользователя", "User folder"), "Папка пользователя", "Моя папка", "Домашняя папка", "User folder", "Home");
        Add(Special(Environment.SpecialFolder.Startup), L("Папка автозагрузки", "Startup folder"), "Папка автозагрузки", "Startup folder");
        for (int i = 1; i <= 2 && all.Count >= i; i++) all[^i] = all[^i] with { Weight = 0 }; // эти две нужны редко
        foreach (var drive in DriveInfo.GetDrives())
        {
            bool isStick = drive.DriveType == DriveType.Removable;
            if (drive.DriveType != DriveType.Fixed && !(isStick && drive.IsReady)) continue; // у пустого устройства для карт памяти открывать нечего, а спящий диск будить незачем
            char letter = drive.Name[0];
            string[] names = [$"Диск {letter}", $"Drive {letter}", $"Локальный диск {letter}", .. SearchWords.InRussian(letter).Split(", ").Select(its => $"Диск {its}"), .. isStick ? ["Флешка", "Съемный диск", "USB"] : (string[])[]];
            all.Add(new(new(FoundKind.Folder, L($"Диск {letter}", $"Drive {letter}"), drive.Name, drive.Name), Names: names, Weight: weight));
        }
        return all;

        static string Special(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);
        static SearchEntry Virtual(string address, string name, params string[] names) => new(new(FoundKind.Folder, name, address), Names: names, Weight: weight);
        void Add(string path, string name, params string[] names)
        {
            if (IsFar(path) || Directory.Exists(path)) all.Add(new(new(FoundKind.Folder, name, path, path), Names: names, Weight: weight));
        }
    }

    /// <summary>Набрали то, что набирают в окне «Выполнить»: путь целиком, «%temp%», «winver», «devmgmt.msc».</summary>
    public static Found? Command(string text)
    {
        string its = Environment.ExpandEnvironmentVariables(text.Trim().Trim('"'));
        if (its.Length == 2 && its[1] == ':') its += '\\';
        if (its.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) return PInvoke.SHCreateItemFromParsingName(its, null, out IShellItem* place).Succeeded ? Named(place, its) : null;
        if (its.StartsWith("ms-settings:", StringComparison.OrdinalIgnoreCase)) return new(FoundKind.Setting, its, its);
        if (its.Length > 2 && char.IsAsciiLetter(its[0]) && its[1] == ':' && its[2] == '\\' && (IsFar(its) || Directory.Exists(its) || File.Exists(its)))
        {
            string name = Path.GetFileName(its.TrimEnd('\\'));
            return new((IsFar(its) ? Path.GetExtension(its).Length > 0 : File.Exists(its)) ? FoundKinds.Of(its) : FoundKind.Folder, name.Length > 0 ? name : its, its, its);
        }
        if (its.Length < 3 || its.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        foreach (string folder in (ReadOnlySpan<string>)[Environment.SystemDirectory, Environment.GetFolderPath(Environment.SpecialFolder.Windows)])
            foreach (string end in (ReadOnlySpan<string>)["", ".msc", ".cpl", ".exe"]) // «services» — это окно служб, а не их процесс
                if (Path.Combine(folder, its + end) is var file && Path.GetExtension(file).ToLowerInvariant() is ".exe" or ".msc" or ".cpl" && File.Exists(file) && (end != ".exe" || !IsConsole(file))) return new(FoundKind.App, Path.GetFileName(file), file, file, CanElevate: true, Category: AppCategory.System);
        return null;
    }

    /// <summary>AppUserModelID программы, на которую указывает ярлык; пусто, если его нет.</summary>
    public static string IdOf(string link)
    {
        void* item;
        fixed (char* path = link) fixed (Guid* face = &s_item) if (PInvoke.SHCreateItemFromParsingName(path, null, face, &item).Failed) return "";
        nint its = (nint)item;
        string id = Text(its, new() { Format = s_model, Id = 5 });
        RawCom.Release(ref its);
        return id;
    }

    /// <summary>Файл, который запустит этот ярлык или он сам. Пусто, если ярлык даёт программе ещё и параметры: «cmd /k что-то» — это не сама командная строка.</summary>
    public static string FileOf(string path)
    {
        void* item;
        fixed (char* name = path) fixed (Guid* face = &s_item) if (PInvoke.SHCreateItemFromParsingName(name, null, face, &item).Failed) return "";
        nint its = (nint)item;
        string target = Text(its, s_target), arguments = Text(its, s_arguments);
        RawCom.Release(ref its);
        return arguments.Length > 0 ? "" : target.Length == 0 ? path : Path.IsPathFullyQualified(target) ? target : ""; // ярлык Проводника ведёт не к файлу
    }

    static Found? Named(IShellItem* place, string address)
    {
        string name = Name((nint)place, 0);
        place->Release();
        return name.Length > 0 ? new(FoundKind.Folder, name, address) : null;
    }

    static List<Program> Read()
    {
        List<Program> all = [];
        nint root = 0, list = 0;
        void* its;
        fixed (Guid* folder = &s_appsFolder, face = &s_item) if (PInvoke.SHGetKnownFolderItem(folder, KNOWN_FOLDER_FLAG.KF_FLAG_DEFAULT, default, face, &its).Failed) return all;
        root = (nint)its;
        fixed (Guid* handler = &s_enumItems, face = &s_enum) ((delegate* unmanaged<nint, void*, Guid*, Guid*, nint*, int>)RawCom.Table(root)[3])(root, null, handler, face, &list); // BindToHandler
        const int portion = 64;
        nint* items = stackalloc nint[portion];
        for (uint count = portion; list != 0 && count > 0;)
        {
            count = 0;
            ((delegate* unmanaged<nint, uint, nint*, uint*, int>)RawCom.Table(list)[3])(list, portion, items, &count); // Next
            for (int i = 0; i < count; i++)
            {
                nint item = items[i];
                const uint shown = 0, relative = 0x80018001; // SIGDN_NORMALDISPLAY и SIGDN_PARENTRELATIVEPARSING: второе — это и есть AppUserModelID
                string family = Text(item, s_family);
                if (Name(item, shown) is { Length: > 0 } name && Name(item, relative) is { Length: > 0 } id)
                    all.Add(new(name, id, family, family.Length > 0 ? "" : Text(item, s_target), family.Length > 0 ? "" : Text(item, s_arguments), Text(item, s_keywords), Number(item, s_host)));
                RawCom.Release(ref item);
            }
        }
        RawCom.Release(ref list);
        RawCom.Release(ref root);
        return all;
    }

    static string Take(char* text)
    {
        string its = text is null ? "" : new(text);
        PInvoke.CoTaskMemFree(text);
        return its;
    }

    static string Name(nint item, uint kind)
    {
        char* text = null;
        return ((delegate* unmanaged<nint, uint, char**, int>)RawCom.Table(item)[5])(item, kind, &text) < 0 ? "" : Take(text);
    }

    static string Text(nint item, PropertyKey key)
    {
        char* text = null;
        return ((delegate* unmanaged<nint, PropertyKey*, char**, int>)RawCom.Table(item)[17])(item, &key, &text) < 0 ? "" : Take(text);
    }

    static int Number(nint item, PropertyKey key)
    {
        uint number = 0;
        return ((delegate* unmanaged<nint, PropertyKey*, uint*, int>)RawCom.Table(item)[18])(item, &key, &number) < 0 ? -1 : (int)number;
    }

    /// <summary>В «Пуске» лежат и ссылки на сайты, и справка, и программы удаления: ищут не их.</summary>
    static bool IsJunk(Program its)
    {
        if (its.Family.Length > 0) return false;
        if (its.Target.StartsWith("steam://rungameid/", StringComparison.OrdinalIgnoreCase) || its.Target.StartsWith("com.epicgames.launcher://apps/", StringComparison.OrdinalIgnoreCase)) return false; // ярлык игры — тоже ссылка
        string target = its.Target.Length > 0 ? its.Target : its.Id, file = Path.GetFileNameWithoutExtension(target);
        if (target.Contains("://") || Path.GetExtension(target).ToLowerInvariant() is ".url" or ".htm" or ".html" or ".website" or ".chm" or ".hlp" or ".txt" or ".pdf" or ".rtf" or ".doc" or ".docx" or ".md" or ".xml" or ".ini") return true;
        if (IsGone(its.Target)) return true; // программу удалили, а ярлык остался
        if (file.StartsWith("unins", StringComparison.OrdinalIgnoreCase) || file.Equals("msiexec", StringComparison.OrdinalIgnoreCase) && its.Arguments.Contains("/x", StringComparison.OrdinalIgnoreCase)) return true;
        foreach (string word in (ReadOnlySpan<string>)["Uninstall", "Удалить ", "Удаление ", "Деинсталл"]) if (its.Name.StartsWith(word, StringComparison.OrdinalIgnoreCase)) return true;
        return its.Name.EndsWith("Uninstall", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Консольное средство мелькнуло бы окном и закрылось, а зовут их обычными словами: «label», «print», «sort». «Logoff» и вовсе завершил бы сеанс. Такие предлагают, только если имя набрали вместе с «.exe».</summary>
    static bool IsConsole(string file)
    {
        const int header = 0x3C, subsystem = 24 + 68, native = 1, console = 3; // место заголовка PE и поле Subsystem в нём
        using var its = new BinaryReader(File.OpenRead(file));
        its.BaseStream.Position = header;
        its.BaseStream.Position = its.ReadInt32() + subsystem;
        return its.ReadUInt16() is native or console;
    }

    /// <summary>Чужой диск не трогают: сервер, до которого не достучаться, молчал бы по полминуты.</summary>
    public static bool IsFar(string path) => path.StartsWith(@"\\", StringComparison.Ordinal) || path.Length > 2 && char.IsAsciiLetter(path[0]) && path[1] == ':' && new DriveInfo(path[..1]).DriveType == DriveType.Network;

    static bool IsGone(string path) => path.Length > 2 && char.IsAsciiLetter(path[0]) && path[1] == ':' && !IsFar(path) && !File.Exists(path) && !Directory.Exists(path);

    /// <summary>«Microsoft.WindowsCalculator_8wekyb3d8bbwe» — это «Calculator»: иначе на слово «windows» откликались бы и калькулятор, и камера.</summary>
    static string PackageName(string family)
    {
        int dot = family.IndexOf('.'), end = family.LastIndexOf('_');
        if (end <= dot + 1) return "";
        string name = family[(dot + 1)..end];
        foreach (string maker in (ReadOnlySpan<string>)["Windows", "Microsoft"]) if (name.Length > maker.Length && name.StartsWith(maker, StringComparison.Ordinal)) name = name[maker.Length..];
        return name.TrimStart('.');
    }

    /// <summary>Файл ярлыка называется «Command Prompt.lnk», а показанное имя для него записано рядом, в desktop.ini.</summary>
    static Dictionary<string, string> EnglishNames()
    {
        Dictionary<string, string> names = new(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0, IgnoreInaccessible = true };
        const int length = 512;
        char* text = stackalloc char[length];
        foreach (var root in (ReadOnlySpan<Environment.SpecialFolder>)[Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.Programs])
        {
            string folder = Environment.GetFolderPath(root);
            if (!Directory.Exists(folder)) continue;
            foreach (string file in Directory.EnumerateFiles(folder, "desktop.ini", options))
            {
                bool isInside = false;
                string[] lines;
                try { lines = File.ReadAllLines(file); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                foreach (string line in lines)
                {
                    if (line.StartsWith('[')) isInside = line.StartsWith("[LocalizedFileNames]", StringComparison.OrdinalIgnoreCase);
                    else if (isInside && line.IndexOf(".lnk=", StringComparison.OrdinalIgnoreCase) is > 0 and var at)
                        fixed (char* source = Environment.ExpandEnvironmentVariables(line[(at + 5)..].Trim()))
                            if (PInvoke.SHLoadIndirectString(source, text, length, null).Succeeded) names.TryAdd(new(text), line[..at]);
                }
            }
        }
        return names;
    }

    /// <summary>Под какими именами программы из магазина открывают из окна «Выполнить»: «mspaint», «wt». Это особые ссылки, и куда они ведут, написано в них самих.</summary>
    static List<(string Name, string Id)> Aliases()
    {
        List<(string, string)> aliases = [];
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Microsoft\WindowsApps");
        if (!Directory.Exists(folder)) return aliases;
        const uint readLink = 0x900A8, appLink = 0x8000001B; // FSCTL_GET_REPARSE_POINT, IO_REPARSE_TAG_APPEXECLINK
        const int size = 4096, header = 12;
        byte* data = stackalloc byte[size];
        foreach (string file in Directory.EnumerateFiles(folder, "*.exe"))
        {
            HANDLE link;
            fixed (char* name = file) link = PInvoke.CreateFile(name, 0, FILE_SHARE_MODE.FILE_SHARE_READ | FILE_SHARE_MODE.FILE_SHARE_WRITE | FILE_SHARE_MODE.FILE_SHARE_DELETE, null, FILE_CREATION_DISPOSITION.OPEN_EXISTING, FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_OPEN_REPARSE_POINT | FILE_FLAGS_AND_ATTRIBUTES.FILE_FLAG_BACKUP_SEMANTICS, default);
            if ((nint)link.Value == -1) continue;
            uint read = 0;
            bool isRead = PInvoke.DeviceIoControl(link, readLink, null, 0, data, size, &read, null);
            PInvoke.CloseHandle(link);
            if (isRead && read > header + 4 && *(uint*)data == appLink && new string((char*)(data + header), 0, (int)(read - header) / 2).Split('\0') is [_, { Length: > 0 } id, ..]) aliases.Add((Path.GetFileNameWithoutExtension(file), id));
        }
        return aliases;
    }
}
