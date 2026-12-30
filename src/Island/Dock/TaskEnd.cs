using Island.Interop;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Diagnostics.ToolHelp;
using Windows.Win32.System.Threading;

namespace Island.Dock;

/// <summary>
/// Завершает программу, по значку которой выбрали «Завершить задачу». Окна сначала просят закрыться, как крестиком: здоровая программа успевает закончить сама и записать своё.
/// Кто не успел, кто спрятался в значок у часов или завис, того обрывают вместе с его подсобными процессами: иначе они открыли бы окно заново, как у Steam.
/// Не обрывают оболочку Windows и процесс, у которого открыты ещё и окна другой программы: проводник, рамку приложений из магазина, браузер, в окне которого живёт установленный сайт. У них закрывают только сами окна.
/// </summary>
static unsafe class TaskEnd
{
    /// <summary>Столько миллисекунд программе дают закончить самой; зависшую не ждут вовсе. И столько ждут, пока Windows уберёт оборванную.</summary>
    const int Patience = 2000, Farewell = 1000, Step = 40;
    /// <summary>Окно консоли переходит от одной программы к другой, пока жива хоть одна из запущенных в ней, и обрывать их приходится по очереди.</summary>
    const int Rounds = 6;

    /// <summary>Ждать ей приходится, поэтому зовут её в фоне.</summary>
    /// <param name="windows">Все её окна, и те, что на других рабочих столах.</param>
    /// <param name="id">Имя программы (AppUserModelID).</param>
    /// <param name="file">Файл, которым программу запускают, если окна показывает не он; иначе пусто.</param>
    /// <param name="others">Окна всех остальных программ, где бы они ни были.</param>
    /// <returns>false, если какие-то окна остались: Windows не дала.</returns>
    public static bool Run(nint[] windows, string id, string file, nint[] others)
    {
        nint[] hung = [.. windows.Where(window => PInvoke.IsHungAppWindow((HWND)window))];
        HashSet<uint> spared = [0, (uint)Environment.ProcessId, WindowOwner.ProcessOf(PInvoke.GetShellWindow())];
        // Зависшее окно общего процесса — это зависший процесс, и остальные его окна мертвы тоже. А здорового соседа не трогают, что бы ни случилось с этой программой.
        spared.UnionWith(others.Select(ProcessOf).Except(hung.Select(ProcessOf)));

        List<Victim> victims = [];
        var roots = new HashSet<uint>();
        // Зависшее окно просьбы не услышит, и ждать его незачем. Зависли все — обрывают сразу всю программу, а если только часть, то лишь те процессы, что ими владеют: главному, у которого есть и здоровое окно, ещё нужно время.
        if (hung.Length == windows.Length) Take(windows, id);
        else foreach (uint process in hung.Select(ProcessOf).Distinct().Except(spared).Where(process => !IsFrame(process))) victims.Add(new(process));
        foreach (var victim in victims) victim.Kill();
        Take(windows, id);
        foreach (nint window in windows) PInvoke.PostMessage((HWND)window, PInvoke.WM_SYSCOMMAND, PInvoke.SC_CLOSE, 0);
        Wait(Patience, IsOver);
        for (int round = 0; round < Rounds; round++)
        {
            int before = victims.Count;
            Take([.. windows.Where(IsAlive)], ""); // у окна мог найтись другой хозяин, а главный процесс — завести новых помощников. По имени больше не ищут: приложение из магазина могли тем временем открыть снова
            if (victims.Count == 0) break; // обрывать некого: процесс не только её
            foreach (var victim in victims) victim.Kill();
            if (Wait(Farewell, IsOver) || victims.Exists(victim => victim.IsRefused) || round > 0 && victims.Count == before) break;
        }

        uint[] refused = [.. victims.Where(victim => victim is { IsRefused: true, IsGone: false }).Select(victim => victim.Id)];
        if (refused.Length > 0)
        {
            // Программу с правами администратора обрывает только администратор, и Windows об этом спросит. Путь назван целиком: иначе она искала бы файл сначала в текущей папке, а туда могли подложить чужой. Процессы всё это время держат за руку: пока человек думает, номер любого из них не достанется другому.
            var asking = new Thread(() => Services.Explorer.Execute(Path.Combine(Environment.SystemDirectory, "taskkill.exe"), $"/f {string.Join(' ', refused.Select(process => $"/pid {process}"))}", null, isElevated: true));
            asking.SetApartmentState(ApartmentState.STA);
            asking.Start();
            asking.Join();
            Wait(Farewell, IsOver);
        }
        bool isDone = !Array.Exists(windows, IsAlive);
        Log.Write("панель", $"завершить: окон {windows.Length}, зависло {hung.Length}, процессов {victims.Count}, отказано {refused.Length}, {(isDone ? "готово" : "окна остались")}");
        foreach (var victim in victims) victim.Dispose();
        return isDone;

        bool IsOver() => victims.TrueForAll(victim => victim.IsGone) && !Array.Exists(windows, IsAlive);

        void Take(nint[] left, string package)
        {
            if (left.Length + roots.Count == 0) return;
            var all = ProcessTree.Read();
            roots.UnionWith(Owners(all, left, package, file, spared));
            foreach (uint process in roots.SelectMany(root => all.Below(root, spared).Prepend(root)).Distinct().ToArray()) // главный раньше помощников: иначе он успел бы завести новых
                if (all.Has(process) && !victims.Exists(victim => victim.Id == process)) victims.Add(new(process));
        }
    }

    static uint ProcessOf(nint window) => WindowOwner.ProcessOf((HWND)window);
    static bool IsAlive(nint window) => PInvoke.IsWindow((HWND)window) && PInvoke.IsWindowVisible((HWND)window);

    static bool Wait(int patience, Func<bool> isDone)
    {
        for (int passed = 0; passed < patience; passed += Step)
        {
            if (isDone()) return true;
            Thread.Sleep(Step);
        }
        return isDone();
    }

    /// <summary>Главные процессы программы: те, без которых её не станет.</summary>
    static IEnumerable<uint> Owners(ProcessTree all, nint[] windows, string id, string file, HashSet<uint> spared)
    {
        var found = new HashSet<uint>();
        if (windows.Length > 0 && id.Contains('!')) found.UnionWith(all.Ids.Where(process => WindowOwner.PackageOf(process) == id)); // из магазина: рамка окна принадлежит не ей
        foreach (uint owner in windows.Select(ProcessOf).Where(owner => !IsFrame(owner)))
        {
            uint top = all.Above(owner, file);
            found.Add(spared.Contains(top) ? owner : top);
        }
        return found.Except(spared);
    }

    /// <summary>ApplicationFrameHost рисует рамки всем приложениям из магазина сразу.</summary>
    static bool IsFrame(uint process) => Path.GetFileName(WindowOwner.PathOf(process))?.Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>Процесс, который обрывают. Пока его держат, номер не достанется другому, даже если сам он уже закончился: иначе за пару секунд ожидания под удар попал бы случайный.</summary>
    sealed class Victim : IDisposable
    {
        readonly HANDLE _process;
        bool _isKilled;

        public Victim(uint id)
        {
            Id = id;
            _process = PInvoke.OpenProcess(PROCESS_ACCESS_RIGHTS.PROCESS_SYNCHRONIZE | PROCESS_ACCESS_RIGHTS.PROCESS_TERMINATE, false, id);
            if (!_process.IsNull) return;
            _process = PInvoke.OpenProcess(PROCESS_ACCESS_RIGHTS.PROCESS_SYNCHRONIZE, false, id); // у него больше прав: оборвать нельзя, но конца дождаться можно
        }

        public uint Id { get; }
        public bool IsGone => _process.IsNull ? !IsRunning(Id) : PInvoke.WaitForSingleObject(_process, 0) == WAIT_EVENT.WAIT_OBJECT_0;
        /// <summary>Оборвать его Windows не дала. Тот, кого она обрывает, но ещё не убрала, сюда не относится.</summary>
        public bool IsRefused { get; private set; }

        /// <summary>Есть ли такой процесс, пусть Windows и не говорит о нём ничего: «отказано» значит, что есть.</summary>
        static bool IsRunning(uint id)
        {
            var process = PInvoke.OpenProcess(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, id);
            if (process.IsNull) return System.Runtime.InteropServices.Marshal.GetLastPInvokeError() != (int)WIN32_ERROR.ERROR_INVALID_PARAMETER;
            PInvoke.CloseHandle(process);
            return true;
        }

        /// <summary>Второй раз не зовут: тому, кого Windows уже обрывает, она отвечает отказом, а большая программа уходит не сразу.</summary>
        public void Kill()
        {
            if (_isKilled || IsGone) return;
            _isKilled = PInvoke.TerminateProcess(_process, 1);
            IsRefused = !_isKilled && !IsGone;
        }

        public void Dispose()
        {
            if (!_process.IsNull) PInvoke.CloseHandle(_process);
        }
    }
}

/// <summary>Кто кого запустил: снимок всех процессов.</summary>
sealed class ProcessTree
{
    readonly Dictionary<uint, uint> _parents = [];
    readonly Dictionary<uint, string> _files = []; // спрашивают не о каждом

    public IEnumerable<uint> Ids => _parents.Keys;
    public bool Has(uint process) => _parents.ContainsKey(process);

    public static unsafe ProcessTree Read()
    {
        var tree = new ProcessTree();
        var snapshot = PInvoke.CreateToolhelp32Snapshot(CREATE_TOOLHELP_SNAPSHOT_FLAGS.TH32CS_SNAPPROCESS, 0);
        if ((nint)snapshot.Value == -1) return tree;
        var entry = new PROCESSENTRY32W { dwSize = (uint)sizeof(PROCESSENTRY32W) };
        for (bool isRead = PInvoke.Process32FirstW(snapshot, &entry); isRead; isRead = PInvoke.Process32NextW(snapshot, &entry)) tree._parents[entry.th32ProcessID] = entry.th32ParentProcessID;
        PInvoke.CloseHandle(snapshot);
        return tree;
    }

    string FileOf(uint process) => _files.TryGetValue(process, out string? file) ? file : _files[process] = WindowOwner.PathOf(process) ?? "";

    /// <summary>Номер запустившего помнится и после его конца, а достаться мог уже другому: настоящий родитель старше.</summary>
    uint ParentOf(uint process) => _parents.TryGetValue(process, out uint parent) && parent != process && _parents.ContainsKey(parent) && WindowOwner.StartOf(parent) is { } its && WindowOwner.StartOf(process) is { } own && its <= own ? parent : 0;

    /// <summary>Сама программа, если окно показывает её подсобный процесс, как у Steam; иначе он же.</summary>
    /// <param name="file">Файл, которым программу запускают.</param>
    public uint Above(uint process, string file)
    {
        if (file.Length == 0) return process;
        for (uint its = process; its != 0; its = ParentOf(its)) if (FileOf(its).Equals(file, StringComparison.OrdinalIgnoreCase)) return its;
        return process;
    }

    /// <summary>Её подсобные процессы: те, кого она запустила из своей же папки. Игра, открытая из Steam, лежит там же, но у неё есть свои окна, и она к ним не относится.</summary>
    /// <param name="spared">Их не трогают вместе со всеми, кого запустили они.</param>
    public IReadOnlyList<uint> Below(uint process, IReadOnlySet<uint> spared)
    {
        string folder = Path.GetDirectoryName(FileOf(process)) ?? "";
        if (folder.Length == 0 || Path.GetPathRoot(folder) == folder || Core.Dock.AppCategories.IsInside(folder + '\\')) return []; // в папке Windows все соседи друг другу чужие
        var found = new List<uint>();
        Add(process);
        return found;

        void Add(uint parent)
        {
            foreach (uint child in _parents.Where(its => its.Value == parent).Select(its => its.Key))
            {
                if (spared.Contains(child) || found.Contains(child) || ParentOf(child) != parent || !FileOf(child).StartsWith(folder + '\\', StringComparison.OrdinalIgnoreCase)) continue;
                found.Add(child);
                Add(child);
            }
        }
    }
}
