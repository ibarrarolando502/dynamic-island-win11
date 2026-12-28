using System.Xml;
using Island.Core.Dock;
using Island.Interop;
using Microsoft.Win32;
using Windows.Win32;

namespace Island.Dock;

/// <summary>
/// Параметры Windows: и страницы, и отдельные переключатели на них, и то, что осталось в панели управления. Список вместе со словами, по которым их ищут, Windows держит в файле, и её собственный поиск читает его же.
/// Звать только из помощника: читается всё это в несколько потоков и занимает мегабайты.
/// </summary>
static unsafe class SearchSettings
{
    const string Folder = @"%windir%\ImmersiveControlPanel\Settings", Catalogue = "AllSystemSettings_{FDB289F3-FCFC-4702-8015-18926E996EC1}.xml", AnyCatalogue = "AllSystemSettings_*.xml";
    const string Security = "{6E6DDBCB-9C89-434B-A994-D5F22239523B}"; // «Безопасность Windows»
    const string Panels = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\ControlPanel\NameSpace";
    /// <summary>Страница целиком нужнее одного переключателя на ней, а старая панель управления — нужнее всего реже.</summary>
    const int PageWeight = 40, PartWeight = -60, ClassicWeight = -80;
    const int Threads = 4;

    /// <summary>Новое в Windows включают постепенно, и в списке рядом лежат строки и для тех, у кого оно уже есть, и для остальных. Здесь то, что включено в выпущенной Windows.</summary>
    static readonly HashSet<string> s_features =
    [
        "SettingsKeywordsCleanup", "KeywordsCleanupOnRemoveActionWordsOff", "ShouldDisplayAIComponentsWithRemoval", "ScreenTintOnRemoveActionWordsOff", "Search_SearchMyAccounts", "L1_Privacy_Settings_Redesign",
        "EnableUninstallSystemComponentsForDMARegions", "PasskeyRewordAutofill", "SettingsL3SearchOffRemoveActionWordsOff", "K2RecoSettingsSearch",
    ];

    /// <summary>Строка списка: что стоит в каком её поле.</summary>
    sealed class Line : Dictionary<string, string>
    {
        public string Of(string field) => GetValueOrDefault(field);
        string GetValueOrDefault(string field) => TryGetValue(field, out string? its) ? its : "";
        public bool IsClassic => Of("HostID").Length > 0;
        /// <summary>Страница целиком, а не то, что на ней стоит.</summary>
        public bool IsPage => !IsClassic && Of("GroupID").Length + Of("SettingID").Length == 0;
    }

    public static List<SearchEntry> Load()
    {
        string folder = Environment.ExpandEnvironmentVariables(Folder), file = Path.Combine(folder, Catalogue);
        if (!File.Exists(file)) file = Directory.Exists(folder) ? Directory.EnumerateFiles(folder, AnyCatalogue).FirstOrDefault() ?? "" : ""; // в другой Windows он может называться иначе
        if (file.Length == 0) return [];
        var panels = PanelsHere();
        (Line Its, string Launch)[] lines = [.. Parse(file).Where(IsHere).Select(its => (its, LaunchOf(its, panels))).Where(its => its.Item2.Length > 0)];

        // Надписи лежат в библиотеках, на языке Windows; одна от другой они не зависят.
        var texts = new (string Name, string Words)[lines.Length];
        Task.WaitAll([.. Enumerable.Range(0, Threads).Select(first => Task.Run(() =>
        {
            for (int i = first; i < lines.Length; i += Threads) texts[i] = (TextOf(lines[i].Its.Of("Description")), $"{TextOf(lines[i].Its.Of("HighKeywords"))};{TextOf(lines[i].Its.Of("Keywords"))}");
        }))]);

        Dictionary<string, string> pages = []; // как страница называется
        for (int i = 0; i < lines.Length; i++) if (lines[i].Its.IsPage && texts[i].Name.Length > 0) pages.TryAdd(lines[i].Its.Of("PageID"), texts[i].Name);
        List<SearchEntry> all = [];
        for (int i = 0; i < lines.Length; i++)
        {
            var (its, launch) = lines[i];
            if (texts[i].Name.Length == 0) continue;
            string page = its.Of("PageID"), note = its.Of("HostID") == Security ? L("безопасность Windows", "Windows Security") : its.IsClassic ? L("панель управления", "Control Panel") : its.IsPage ? "" : pages.GetValueOrDefault(page, "");
            string glyph = its.Of("FontFamily") is "Segoe Fluent Icons" or "Segoe MDL2 Assets" ? its.Of("Glyph") : ""; // третий шрифт есть только у самих «Параметров»
            all.Add(new(new(FoundKind.Setting, texts[i].Name, launch, Note: note, Glyph: glyph), texts[i].Words, Names: SearchWords.Split(WordsOf(its, launch)), Weight: !its.IsPage ? its.IsClassic ? ClassicWeight : PartWeight : SearchWords.Rare.Contains(page) ? 0 : PageWeight));
        }
        foreach (var (launch, name, other, glyph, words) in SearchWords.Hubs) all.Add(new(new(FoundKind.Setting, L(name, other), launch, Glyph: glyph), Names: SearchWords.Split(words), Weight: PageWeight));
        return [.. all.OrderByDescending(its => its.Weight).DistinctBy(its => its.Item.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>У «Параметров» имена есть только у страниц целиком, а в остальных строках узнают по концу строки запуска.</summary>
    static string? WordsOf(Line its, string launch) =>
        its.IsPage ? SearchWords.Settings.GetValueOrDefault(its.Of("PageID"))
        : its.IsClassic ? SearchWords.Settings.FirstOrDefault(words => launch.EndsWith(words.Key, StringComparison.OrdinalIgnoreCase)).Value : null;

    static List<Line> Parse(string file)
    {
        List<Line> all = [];
        using var stream = File.OpenRead(file);
        using var reader = XmlReader.Create(stream, new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        string field = "";
        bool isPlaced = false;
        while (reader.Read())
        {
            if (reader.NodeType == XmlNodeType.Element)
            {
                field = reader.Name;
                if (field != "SearchableContent") continue;
                isPlaced = false;
                all.Add(new() { ["With"] = reader.GetAttribute("IncludeWithFeature") ?? "", ["Without"] = reader.GetAttribute("ExcludeWithFeature") ?? "" });
            }
            else if (reader.NodeType == XmlNodeType.EndElement) isPlaced |= reader.Name == "Path"; // один параметр бывает на нескольких страницах, и главная названа первой
            else if (reader.NodeType == XmlNodeType.Text && all.Count > 0 && !(isPlaced && field is "PageID" or "GroupID" or "SettingID")) all[^1].TryAdd(field, reader.Value.Trim());
        }
        return all;
    }

    // ---- Что из этого есть на компьютере ----

    static bool IsHere(Line its) => (its.Of("With") is "" || s_features.Contains(its.Of("With"))) && (its.Of("Without") is "" || !s_features.Contains(its.Of("Without"))) && IsMet(its.Of("Condition")) && HasDevice(its.Of("PageID"));

    /// <summary>Условие: «shcond://v1#RegkeyExists;0;Regkey;HKEY_…», где единица значит «наоборот». О том, сервер ли это и планшет ли, спрашивать незачем.</summary>
    static bool IsMet(string condition)
    {
        if (condition.IndexOf('#') is not (> 0 and var at)) return true;
        string[] parts = condition[(at + 1)..].Split(';');
        string key = Value("Regkey");
        // Чего в реестре читать нельзя, того для нас и нет.
        bool isSo = parts[0] switch
        {
            "RegkeyExists" => Registry.GetValue(key, "", "") is not null,
            "RegvalExists" => Registry.GetValue(key, Value("Regval"), null) is not null,
            "RegvalEquals" => $"{Registry.GetValue(key, Value("Regval"), null)}".StartsWith(Value("RegvalExpected"), StringComparison.OrdinalIgnoreCase),
            "COMCondition" or "IsUserAdmin" => true, // первое знает только сама панель, а разрешение во втором спросят и так
            _ => false,
        };
        return isSo != (parts.Length > 1 && parts[1] == "1");

        string Value(string name) => Array.IndexOf(parts, name) is >= 0 and var i && i + 1 < parts.Length ? parts[i + 1] : "";
    }

    static readonly int s_touch = PInvoke.GetSystemMetrics(Windows.Win32.UI.WindowsAndMessaging.SYSTEM_METRICS_INDEX.SM_DIGITIZER);

    static bool HasDevice(string page)
    {
        const int touch = 0x43, pen = 0x0C;
        return page switch
        {
            "SettingsPageDevicesTouch" => (s_touch & touch) != 0,
            "SettingsPageDevicesPen" => (s_touch & (touch | pen)) != 0,
            "SettingsPageDevicesTouchpad" => PInvoke.GetSystemPowerStatus(out var power) && power.BatteryFlag is not (128 or 255), // сенсорная панель есть у ноутбука, а у него есть и батарея
            _ => true,
        };
    }

    /// <summary>Страницы старой панели управления, которые в этой Windows остались.</summary>
    static HashSet<string> PanelsHere()
    {
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
        foreach (var root in (ReadOnlySpan<RegistryKey>)[Registry.LocalMachine, Registry.CurrentUser])
        {
            using var all = root.OpenSubKey(Panels);
            foreach (string id in all?.GetSubKeyNames() ?? [])
                if (Registry.GetValue($@"HKEY_CLASSES_ROOT\CLSID\{id}", "System.ApplicationName", null) is string name) names.Add(name);
        }
        return names;
    }

    // ---- Чем открыть ----

    /// <returns>«page=…» понимает сама программа «Параметры», остальное — строка запуска. Пусто, если открывать нечего.</returns>
    static string LaunchOf(Line its, HashSet<string> panels)
    {
        string link = its.Of("DeepLink");
        if (!its.IsClassic)
        {
            string page = its.Of("PageID"), target = its.Of("SettingID") is { Length: > 0 } setting ? setting : its.Of("GroupID");
            return page.StartsWith("SettingsPage", StringComparison.Ordinal) ? $"page={page}{(target.Length > 0 ? $"&target={target}" : "")}&ActivationType=Search" : ""; // так их открывает и поиск Windows
        }
        if (its.Of("HostID") == Security) return $"windowsdefender://{SectionOf(link)}";
        if (link.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) return link;
        if (link.StartsWith("Microsoft.", StringComparison.Ordinal)) return link.Split('\\', 2) is var parts && panels.Contains(parts[0]) ? $"control.exe /name {parts[0]}{(parts.Length > 1 ? $" /page {parts[1]}" : "")}" : "";
        string line = Environment.ExpandEnvironmentVariables(link).Trim('"');
        return IsRunnable(line) ? line : "";
    }

    static string SectionOf(string link) => link switch
    {
        "AppBrowser" or "SmartScreenPua" or "ExploitProtection" or "SmartApp" => "appbrowser",
        "AccountProtection" or "DynamicLock" => "account",
        "DeviceSecurity" or "DataEncryption" or "CoreIsolation" or "SecurityProcessor" or "SecurityProcessorTroubleshooting" => "devicesecurity",
        "RansomwareProtection" or "ProtectedFolders" or "AllowAppThroughFolder" => "ransomwareprotection",
        "Family" or "Network" or "PerfHealth" or "Threat" or "ThreatSettings" => link.ToLowerInvariant(),
        _ => "", // начальная страница
    };

    /// <summary>Есть ли программа и то, что ей велено открыть. Мастера устранения неполадок и вкладки Internet Explorer в списке остались, а самих их больше нет.</summary>
    static bool IsRunnable(string line)
    {
        if (line.IndexOf(".exe", StringComparison.OrdinalIgnoreCase) is not (> 0 and var at)) return false;
        string file = line[..(at + 4)], rest = line[(at + 4)..];
        if (!File.Exists(InSystem(file)) || file.EndsWith("msdt.exe", StringComparison.OrdinalIgnoreCase) || rest.Contains("inetcpl", StringComparison.OrdinalIgnoreCase) || rest.Contains("pwlauncher", StringComparison.OrdinalIgnoreCase)) return false;
        return rest.Split([' ', ',', '"'], StringSplitOptions.RemoveEmptyEntries).All(word => Path.GetExtension(word).ToLowerInvariant() is not (".dll" or ".cpl" or ".msc") || File.Exists(InSystem(word)));

        static string InSystem(string name) => Path.IsPathRooted(name) ? name : Path.Combine(Environment.SystemDirectory, name);
    }

    // ---- Надписи ----

    /// <summary>«@{windows?ms-resource://…}», «@shell32.dll,-1» или несколько подряд: «@@a.dll,-1@a.dll,-2».</summary>
    static string TextOf(string source)
    {
        if (!source.StartsWith('@')) return source;
        if (source.StartsWith("@@", StringComparison.Ordinal)) return string.Join(';', source.Split('@', StringSplitOptions.RemoveEmptyEntries).Select(its => TextOf("@" + its)));
        if (source.StartsWith("@{", StringComparison.Ordinal) && source.IndexOf('?') is > 0 and var at && source[2..at] is var family && family.Contains('_'))
        {
            string? full;
            lock (s_packages) if (!s_packages.TryGetValue(family, out full)) s_packages[family] = full = Packages.NameOf(family); // надписи отдают только по полному имени
            if (full is null) return "";
            source = $"@{{{full}{source[at..]}";
        }
        const int length = 4096;
        char* text = stackalloc char[length];
        fixed (char* its = source) return PInvoke.SHLoadIndirectString(its, text, length, null).Succeeded ? new string(text).Trim() : "";
    }

    static readonly Dictionary<string, string?> s_packages = [];
}
