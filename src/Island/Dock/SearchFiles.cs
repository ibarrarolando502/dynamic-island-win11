using System.Runtime.InteropServices;
using Island.Core.Dock;
using Windows.Win32;
using Windows.Win32.System.Com;
using Windows.Win32.System.Search;

namespace Island.Dock;

/// <summary>
/// Файлы и папки. Имена их уже собраны в указателе Windows, им же пользуется и её собственный поиск; спрашивают его на языке, похожем на SQL.
/// Звать только из помощника: всё, что для этого нужно, занимает мегабайты.
/// </summary>
sealed unsafe class SearchFiles : IDisposable
{
    /// <summary>Search.CollatorDSO, DBGUID_DEFAULT.</summary>
    static readonly Guid s_index = new("9E175B8B-F52A-11D8-B9A5-505054503030"), s_language = new("C8B521FB-5CF3-11CE-ADE5-00AA0044773D");
    /// <summary>
    /// Столько имён читают, новые первыми, и столько из них, лучших, уходит острову. Папок мало, и среди файлов они потерялись бы, поэтому о них спрашивают отдельно.
    /// </summary>
    const int Most = 1000, MostFolders = 200, Best = 40;
    /// <summary>За каждую папку сверх стольких — столько очков долой: то, что лежит глубоко, редко то самое.</summary>
    const int NearDepth = 5, DepthCost = 6, MostCost = 60;

    /// <summary>На столько файл отстаёт от программы, места или страницы настроек с таким же именем, даже если его меняли сегодня.</summary>
    const int Lag = 90;

    /// <summary>Сюда программы складывают своё: человек этих файлов не создавал и не ищет.</summary>
    static readonly HashSet<string> s_junk = new(StringComparer.OrdinalIgnoreCase) { "AppData", "ProgramData", "Program Files", "Program Files (x86)", "Windows", "WindowsApps", "$RECYCLE.BIN", "node_modules", "bin", "obj", "packages", "vendor", "site-packages", "__pycache__", "venv" };

    public static readonly long Never = DateTime.MaxValue.AddDays(-2).ToFileTimeUtc(); // дальше времени у файлов не бывает

    readonly IDBCreateCommand* _index;
    readonly string _elsewhere;

    public SearchFiles()
    {
        _index = Open();
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        List<string> junk = [.. ((ReadOnlySpan<Environment.SpecialFolder>)[Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.Windows]).ToArray().Select(Environment.GetFolderPath), Path.Combine(profile, "AppData")];
        try { junk.AddRange(Directory.EnumerateDirectories(profile, ".*")); } // «.cache», «.vscode»
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        _elsewhere = string.Concat(junk.Where(folder => folder.Length > 0).Select(folder => $" AND NOT SCOPE='file:{folder.Replace('\\', '/').Replace("'", "''")}'"));
    }

    static IDBCreateCommand* Open()
    {
        IDBCreateCommand* index = null;
        try
        {
            PInvoke.CoCreateInstance(in s_index, null, CLSCTX.CLSCTX_INPROC_SERVER, out IDBInitialize* source).ThrowOnFailure();
            source->Initialize();
            source->QueryInterface(out IDBCreateSession* sessions).ThrowOnFailure();
            var type = IDBCreateCommand.IID_Guid;
            sessions->CreateSession(null, &type, (IUnknown**)&index);
            sessions->Release();
            source->Release();
        }
        catch (COMException) { } // указатель выключен: останутся программы и параметры
        return index;
    }

    /// <param name="isStale">Вопрос уже сменили, и дочитывать ответ незачем.</param>
    public IEnumerable<(Found Item, int Score)> Find(SearchQuery query, Func<bool> isStale)
    {
        var found = Ask(query.Words, isStale);
        if (found.Count == 0) found = Ask(query.Swapped, isStale); // набрали не в той раскладке
        return found.DistinctBy(its => its.Launch, StringComparer.OrdinalIgnoreCase).Select(its => (Item: its, Score: query.Score(its.Name))).Where(its => its.Score > 0) // «c++» указатель понимает как «c»
            .Select(its => (its.Item, Score: its.Score - Lag - Math.Min(MostCost, DepthCost * Math.Max(0, its.Item.Path.Count(letter => letter == '\\') - NearDepth)))).GroupBy(its => its.Item.Kind).SelectMany(all => all.OrderByDescending(its => its.Score).ThenByDescending(its => its.Item.At).Take(Best));
    }

    List<Found> Ask(IReadOnlyList<string> typed, Func<bool> isStale)
    {
        // Слово из одних знаков указатель не понимает и на весь вопрос отвечает ошибкой.
        string[] words = [.. typed.Select(word => string.Concat(word.Where(char.IsLetterOrDigit))).Where(word => word.Length > 0)];
        if (_index is null || words.Length == 0) return [];
        string condition = $"FROM SYSTEMINDEX WHERE SCOPE='file:' AND CONTAINS(System.FileName,'{string.Join(" AND ", words.Select(word => $"\"{word}*\""))}')", order = $"{_elsewhere} ORDER BY System.DateModified DESC";
        const string fields = "System.ItemUrl, System.DateModified, System.Size, System.FileAttributes"; // System.ItemPathDisplay — это путь на языке Windows, и по нему ничего не открыть
        List<Found> found = [];
        try
        {
            Read($"SELECT TOP {Most} {fields} {condition}{order}", found, isStale);
            if (!isStale()) Read($"SELECT TOP {MostFolders} {fields} {condition} AND System.ItemType='Directory'{order}", found, isStale);
        }
        catch (COMException) { } // что успели прочесть, то и пригодится
        return found;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Row
    {
        public const int Length = 1024;
        public long At, Size;
        public uint PlaceStatus, AtStatus, SizeStatus, KindStatus;
        public uint Attributes;
        public fixed char Place[Length];
    }

    void Read(string question, List<Found> found, Func<bool> isStale)
    {
        const ushort text = 130, time = 64, large = 20, number = 3; // DBTYPE_WSTR, DBTYPE_FILETIME, DBTYPE_I8, DBTYPE_I4
        const int fieldCount = 4, portion = 64;
        ICommandText* command = null;
        IRowset* rows = null;
        IAccessor* access = null;
        HACCESSOR key = default;
        Row row;
        var fields = stackalloc DBBINDING[fieldCount];
        fields[0] = Field(&row, 1, text, row.Place, &row.PlaceStatus, Row.Length * sizeof(char));
        fields[1] = Field(&row, 2, time, &row.At, &row.AtStatus, sizeof(long));
        fields[2] = Field(&row, 3, large, &row.Size, &row.SizeStatus, sizeof(long));
        fields[3] = Field(&row, 4, number, &row.Attributes, &row.KindStatus, sizeof(uint));
        try
        {
            Guid commandType = ICommandText.IID_Guid, rowsType = IRowset.IID_Guid, language = s_language;
            _index->CreateCommand(null, &commandType, (IUnknown**)&command);
            fixed (char* its = question) command->SetCommandText(&language, its);
            command->Execute(null, &rowsType, null, null, (IUnknown**)&rows);
            if (rows is null) return;
            rows->QueryInterface(out access).ThrowOnFailure();
            const uint rowData = 2; // DBACCESSOR_ROWDATA
            access->CreateAccessor(rowData, fieldCount, fields, (nuint)sizeof(Row), &key, null);
            var handles = stackalloc nuint[portion];
            while (!isStale())
            {
                nuint count = 0;
                nuint* its = handles;
                rows->GetNextRows(0, 0, portion, &count, &its);
                if (count == 0) return;
                for (nuint i = 0; i < count; i++)
                {
                    rows->GetData(handles[i], key, &row);
                    if (row.PlaceStatus == 0 && Take(new(row.Place), row) is { } item) found.Add(item);
                }
                rows->ReleaseRows(count, handles, null, null, null);
            }
        }
        finally
        {
            if (key != default) access->ReleaseAccessor(key, null);
            if (access is not null) access->Release();
            if (rows is not null) rows->Release();
            if (command is not null) command->Release();
        }
    }

    /// <summary>Куда в строке положить этот столбец и отметку, удался ли он.</summary>
    static DBBINDING Field(Row* row, nuint column, ushort type, void* value, uint* status, int size) => new()
    {
        iOrdinal = column, wType = type, cbMaxLen = (nuint)size, dwPart = 1 | 4, // DBPART_VALUE, DBPART_STATUS
        obValue = (nuint)((byte*)value - (byte*)row), obStatus = (nuint)((byte*)status - (byte*)row),
    };

    static Found? Take(string address, in Row row)
    {
        const string scheme = "file:";
        if (!address.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)) return null;
        string path = address[scheme.Length..].Replace('/', '\\');
        if (IsJunk(path)) return null;
        const uint folder = 0x10; // FILE_ATTRIBUTE_DIRECTORY
        string name = Path.GetFileName(path);
        bool isFolder = row.KindStatus == 0 && (row.Attributes & folder) != 0;
        return new(isFolder ? FoundKind.Folder : FoundKinds.Of(name), name, path, path, At: row.AtStatus == 0 && row.At > 0 && row.At < Never ? DateTime.FromFileTime(row.At) : null, Size: row.SizeStatus == 0 && !isFolder ? row.Size : 0);
    }

    static bool IsJunk(string path)
    {
        string[] parts = path.Split('\\');
        string name = parts[^1];
        return name.StartsWith('.') || name.StartsWith("~$", StringComparison.Ordinal) || Path.GetExtension(name).ToLowerInvariant() is ".lnk" or ".url" || parts[..^1].Any(part => part.StartsWith('.') || s_junk.Contains(part));
    }

    public void Dispose()
    {
        if (_index is not null) _index->Release();
    }
}
