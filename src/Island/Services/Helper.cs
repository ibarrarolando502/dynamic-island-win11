using System.IO.Pipes;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;

namespace Island.Services;

/// <summary>
/// Помощник: эта же программа, запущенная ненадолго с особым параметром. Ему достаётся всё, что тянет в память чужой код или может упасть.
/// Говорят с ним через каналы: помощник пишет в свой вывод, а читает, если попросили, со входа.
/// </summary>
sealed class Helper : IDisposable
{
    static readonly Lock s_starting = new();

    readonly nint _process;

    Helper(nint process, uint id, AnonymousPipeServerStream output, AnonymousPipeServerStream? input) => (_process, Id, Output, Input) = (process, id, output, input);

    /// <summary>Номер процесса.</summary>
    public uint Id { get; }
    /// <summary>То, что помощник говорит. Кончается вместе с ним.</summary>
    public Stream Output { get; }
    /// <summary>То, что говорят ему.</summary>
    public Stream? Input { get; }

    /// <summary>Запуск занимает до сотни миллисекунд, поэтому потоку интерфейса звать его нельзя.</summary>
    /// <returns>null, если Windows запустить его не дала.</returns>
    public static unsafe Helper? Start(string arguments, bool hasInput = false)
    {
        // По одному: каналы, созданные для одного помощника, не должны достаться другому, иначе они не закрылись бы вместе с первым.
        lock (s_starting)
        {
            var output = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
            var input = hasInput ? new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable) : null;
            var command = $"\"{Environment.ProcessPath}\" {arguments}\0".ToCharArray();
            var startup = new STARTUPINFOW
            {
                cb = (uint)sizeof(STARTUPINFOW),
                // Без второго флага курсор при каждом запуске на мгновение становится «занят».
                dwFlags = STARTUPINFOW_FLAGS.STARTF_USESTDHANDLES | STARTUPINFOW_FLAGS.STARTF_FORCEOFFFEEDBACK,
                hStdOutput = (HANDLE)output.ClientSafePipeHandle.DangerousGetHandle(),
                hStdInput = input is null ? default : (HANDLE)input.ClientSafePipeHandle.DangerousGetHandle(),
            };
            PROCESS_INFORMATION process;
            bool isStarted;
            fixed (char* text = command) isStarted = PInvoke.CreateProcess(default(PCWSTR), text, null, null, true, 0, null, default(PCWSTR), &startup, &process);
            // Со своей копией канал не закрылся бы и после смерти помощника.
            output.DisposeLocalCopyOfClientHandle();
            input?.DisposeLocalCopyOfClientHandle();
            if (!isStarted)
            {
                output.Dispose();
                input?.Dispose();
                return null;
            }
            PInvoke.CloseHandle(process.hThread);
            return new(process.hProcess, process.dwProcessId, output, input);
        }
    }

    /// <summary>Обрывает помощника, который не отвечает.</summary>
    public void Kill() => PInvoke.TerminateProcess((HANDLE)_process, 1);

    public void Dispose()
    {
        Input?.Dispose();
        Output.Dispose();
        PInvoke.CloseHandle((HANDLE)_process);
    }
}
