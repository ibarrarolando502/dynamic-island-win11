using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;

namespace Island.Dock;

/// <summary>
/// Ждёт конца чужого процесса. Ожидание держит сама Windows: своего потока и опроса для этого не нужно.
/// Пока оно не отменено, номер процесса не достанется другому, даже если сам процесс уже закончился.
/// </summary>
sealed unsafe class ProcessEnd : IDisposable
{
    readonly Action<ProcessEnd> _ended;
    readonly GCHandle _self;
    HANDLE _process, _wait;

    /// <param name="ended">Зовётся из потока Windows, один раз.</param>
    public ProcessEnd(uint id, Action<ProcessEnd> ended)
    {
        (Id, _ended, _self) = (id, ended, GCHandle.Alloc(this));
        _process = PInvoke.OpenProcess(PROCESS_ACCESS_RIGHTS.PROCESS_SYNCHRONIZE | PROCESS_ACCESS_RIGHTS.PROCESS_TERMINATE | PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, id);
        HANDLE wait = default;
        if (!_process.IsNull) PInvoke.RegisterWaitForSingleObject(&wait, _process, &OnEnd, (void*)GCHandle.ToIntPtr(_self), PInvoke.INFINITE, WORKER_THREAD_FLAGS.WT_EXECUTEONLYONCE);
        _wait = wait;
    }

    public uint Id { get; }

    /// <summary>С чем процесс закончился; пока он работает, смысла в этом нет.</summary>
    public uint Code
    {
        get
        {
            uint code = 0;
            PInvoke.GetExitCodeProcess(_process, &code);
            return code;
        }
    }

    public void Kill() => PInvoke.TerminateProcess(_process, 0);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static void OnEnd(void* self, BOOLEAN isTimeout)
    {
        var its = (ProcessEnd)GCHandle.FromIntPtr((nint)self).Target!;
        its._ended(its);
    }

    public void Dispose()
    {
        if (_process.IsNull) return;
        if (!_wait.IsNull) PInvoke.UnregisterWaitEx(_wait, new HANDLE(-1)); // дожидается вызова, который уже начался
        PInvoke.CloseHandle(_process);
        (_process, _wait) = (default, default);
        _self.Free();
    }
}
