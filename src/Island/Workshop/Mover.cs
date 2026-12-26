using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Island.Convert;
using Island.Core.Files;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.UI.Shell;

namespace Island.Workshop;

/// <summary>
/// Перемещает файлы так же, как проводник: тем же кодом Windows и с теми же окнами. Если в папке уже есть такое имя, спросит, заменить, пропустить или оставить оба;
/// если не хватает прав, предложит подтвердить от имени администратора; если файл занят — повторить. А Ctrl+Z в проводнике всё вернёт.
/// </summary>
static unsafe class Mover
{
    /// <param name="folder">Куда; пустая строка — спросить.</param>
    public static void Move(List<string> paths, string folder)
    {
        PInvoke.OleInitialize();
        if (folder.Length == 0)
        {
            Job.IsAsking = true;
            folder = Ask(Path.GetDirectoryName(paths[0])) ?? throw new OperationCanceledException();
            Job.IsAsking = false;
            Job.Say("folder", folder);
        }
        else if (!Directory.Exists(folder)) throw new WorkException(L("этой папки больше нет", "this folder is gone"));

        var moving = new List<string>();
        foreach (string path in paths)
        {
            string its = Path.TrimEndingDirectorySeparator(path);
            if (!Path.Exists(its)) Job.Say("failed", FileNames.NameOf(path), L("файла больше нет на прежнем месте", "the file is no longer there"));
            else if (string.Equals(Path.GetDirectoryName(its), Path.TrimEndingDirectorySeparator(folder), StringComparison.OrdinalIgnoreCase)) Job.Say("failed", FileNames.NameOf(path), L("уже лежит в этой папке", "it is already in this folder"));
            else moving.Add(its);
        }
        if (moving.Count == 0) return;
        // То, что лежит внутри другой папки из списка, переедет вместе с ней.
        string[] nested = [.. moving.Where(path => moving.Exists(other => FileNames.IsInside(path, other)))];
        moving.RemoveAll(nested.Contains);

        PInvoke.CoCreateInstance(typeof(FileOperation).GUID, null, CLSCTX.CLSCTX_ALL, out IFileOperation* operation).ThrowOnFailure();
        // Ход дела показывает остров, а окна с вопросами остаются за проводником.
        operation->SetOperationFlags(FILEOPERATION_FLAGS.FOF_SILENT | FILEOPERATION_FLAGS.FOF_NOCONFIRMMKDIR | FILEOPERATION_FLAGS.FOFX_ADDUNDORECORD);
        PInvoke.SHCreateItemFromParsingName(folder, null, out IShellItem* target).ThrowOnFailure();
        var progress = new Progress(moving);
        var sink = ComInterfaceMarshaller<IMoveProgress>.ConvertToUnmanaged(progress);
        uint cookie;
        operation->Advise((IFileOperationProgressSink*)sink, &cookie);
        foreach (string path in moving)
        {
            if (PInvoke.SHCreateItemFromParsingName(path, null, out IShellItem* item).Failed) continue;
            operation->MoveItem(item, target, default, null);
            item->Release();
        }
        Exception? failure = null;
        try { operation->PerformOperations(); }
        catch (Exception e) { failure = e; } // отказались посреди дела: что успело, то переехало
        operation->Unadvise(cookie);
        operation->Release();
        target->Release();

        progress.Finish(folder);
        foreach (string path in nested)
        {
            string root = moving.Find(other => FileNames.IsInside(path, other))!;
            progress.Tell(path, Path.Combine(folder, FileNames.NameOf(root)) + path[root.Length..]);
        }
        const uint canceled = 0x800704C7, stopped = 0x80270000; // отказ в окне вопроса; остановил сам остров
        if (failure is not null && (uint)failure.HResult is not (canceled or stopped) && moving.Any(Path.Exists)) Job.Say("failed", "", Job.Reason(failure));
        PInvoke.OleUninitialize();
    }

    /// <summary>Обычное окно Windows для выбора папки: в нём есть и быстрый доступ, и кнопка «Создать папку».</summary>
    static string? Ask(string? start)
    {
        PInvoke.CoCreateInstance(typeof(FileOpenDialog).GUID, null, CLSCTX.CLSCTX_INPROC_SERVER, out IFileOpenDialog* dialog).ThrowOnFailure();
        var id = new Guid("5B1E0E0C-6C0F-4B58-9C0B-8B6C6B0A7D11"); // у окна острова своя память о последней папке
        dialog->SetClientGuid(&id);
        dialog->SetOptions(FILEOPENDIALOGOPTIONS.FOS_PICKFOLDERS | FILEOPENDIALOGOPTIONS.FOS_FORCEFILESYSTEM | FILEOPENDIALOGOPTIONS.FOS_NOCHANGEDIR);
        fixed (char* title = L("Куда переместить", "Move to"), button = L("Переместить", "Move"))
        {
            dialog->SetTitle(title);
            dialog->SetOkButtonLabel(button);
        }
        if (start is not null && PInvoke.SHCreateItemFromParsingName(start, null, out IShellItem* usual).Succeeded)
        {
            dialog->SetDefaultFolder(usual);
            usual->Release();
        }
        string? path = null;
        try
        {
            dialog->Show(default);
            IShellItem* folder;
            dialog->GetResult(&folder);
            PWSTR name;
            folder->GetDisplayName(SIGDN.SIGDN_FILESYSPATH, &name);
            path = name.ToString();
            PInvoke.CoTaskMemFree(name.Value);
            folder->Release();
        }
        catch (COMException e) when ((uint)e.HResult == 0x800704C7) { } // окно закрыли
        dialog->Release();
        return path;
    }
}

/// <summary>IFileOperationProgressSink: проводник рассказывает, как идёт дело. Остров слушает только общий счёт.</summary>
[GeneratedComInterface, Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2")]
partial interface IMoveProgress
{
    [PreserveSig] int StartOperations();
    [PreserveSig] int FinishOperations(int result);
    [PreserveSig] int PreRenameItem(uint flags, nint item, nint name);
    [PreserveSig] int PostRenameItem(uint flags, nint item, nint name, int result, nint made);
    [PreserveSig] int PreMoveItem(uint flags, nint item, nint folder, nint name);
    [PreserveSig] int PostMoveItem(uint flags, nint item, nint folder, nint name, int result, nint made);
    [PreserveSig] int PreCopyItem(uint flags, nint item, nint folder, nint name);
    [PreserveSig] int PostCopyItem(uint flags, nint item, nint folder, nint name, int result, nint made);
    [PreserveSig] int PreDeleteItem(uint flags, nint item);
    [PreserveSig] int PostDeleteItem(uint flags, nint item, int result, nint made);
    [PreserveSig] int PreNewItem(uint flags, nint folder, nint name);
    [PreserveSig] int PostNewItem(uint flags, nint folder, nint name, nint template, uint attributes, int result, nint made);
    [PreserveSig] int UpdateProgress(uint total, uint done);
    [PreserveSig] int ResetTimer();
    [PreserveSig] int PauseTimer();
    [PreserveSig] int ResumeTimer();
}

/// <param name="moving">Что перемещают; то, что внутри папок, проводник называет тоже, но острову до этого дела нет.</param>
[GeneratedComClass]
sealed partial class Progress(IEnumerable<string> moving) : IMoveProgress
{
    /// <summary>О чём ещё не сказано: полный путь и тот, под которым файл знает остров. Короткое имя вида 1AAC~1.DOC после переезда уже не раскрыть.</summary>
    readonly Dictionary<string, string> _left = moving.ToDictionary(Path.GetFullPath, path => path, StringComparer.OrdinalIgnoreCase);

    /// <summary>Если папка с таким именем там уже была, проводник сливает их и о новом месте молчит. Оно известно и так.</summary>
    public void Finish(string folder)
    {
        foreach (var (name, path) in _left) Tell(path, Path.Combine(folder, FileNames.NameOf(name)));
    }

    /// <summary>Говорит острову, что файл переехал, если его и правда нет на прежнем месте.</summary>
    /// <param name="place">Где он должен быть теперь.</param>
    public void Tell(string path, string place)
    {
        if (!Path.Exists(path)) Job.Say("moved", path, Path.Exists(place) ? place : "");
    }

    static unsafe string? PathOf(nint item)
    {
        if (item == 0) return null;
        try
        {
            PWSTR name;
            ((IShellItem*)item)->GetDisplayName(SIGDN.SIGDN_FILESYSPATH, &name);
            string path = name.ToString();
            PInvoke.CoTaskMemFree(name.Value);
            return path;
        }
        catch (COMException) { return null; }
    }

    /// <summary>Любая ошибка из обработчика останавливает всю работу.</summary>
    static int Go => Job.Cancel.IsCancellationRequested ? unchecked((int)0x80270000) : 0;

    public int StartOperations() => 0;
    public int FinishOperations(int result) => 0;
    public int PreRenameItem(uint flags, nint item, nint name) => Go;
    public int PostRenameItem(uint flags, nint item, nint name, int result, nint made) => Go;
    public int PreMoveItem(uint flags, nint item, nint folder, nint name) => Go;

    public int PostMoveItem(uint flags, nint item, nint folder, nint name, int result, nint made)
    {
        // Сразу, а не в конце: помощника могут остановить, а имя могло и смениться — занятое проводник, если попросить, дополняет номером.
        if (result >= 0 && PathOf(item) is { } from && PathOf(made) is { } to && _left.Remove(from, out string? path)) Job.Say("moved", path, to);
        return Go;
    }

    public int PreCopyItem(uint flags, nint item, nint folder, nint name) => Go;
    public int PostCopyItem(uint flags, nint item, nint folder, nint name, int result, nint made) => Go;
    public int PreDeleteItem(uint flags, nint item) => Go;
    public int PostDeleteItem(uint flags, nint item, int result, nint made) => Go;
    public int PreNewItem(uint flags, nint folder, nint name) => Go;
    public int PostNewItem(uint flags, nint folder, nint name, nint template, uint attributes, int result, nint made) => Go;

    public int UpdateProgress(uint total, uint done)
    {
        if (total > 0) Job.Report((double)done / total, "");
        return Go;
    }

    public int ResetTimer() => 0;
    public int PauseTimer() => 0;
    public int ResumeTimer() => 0;
}
