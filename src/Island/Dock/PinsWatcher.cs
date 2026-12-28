using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Registry;
using Windows.Win32.System.Threading;

namespace Island.Dock;

/// <summary>Следит, не изменилось ли закреплённое: пока панель Windows не видна, программу можно закрепить и из меню «Пуск». Опроса нет, Windows сообщает сама.</summary>
sealed class PinsWatcher : IDisposable
{
    /// <summary>Одно закрепление проводник записывает в несколько приёмов.</summary>
    static readonly TimeSpan Calm = TimeSpan.FromMilliseconds(300);

    // Windows может отозваться и во время отключения, поэтому обработчик ищет службу здесь.
    static volatile PinsWatcher? s_instance;

    readonly SynchronizationContext _ui = SynchronizationContext.Current!;
    readonly HANDLE _changed;
    readonly PTP_WAIT _wait;
    RegistryKey? _key;
    bool _isWaiting;

    public unsafe PinsWatcher()
    {
        s_instance = this;
        _changed = PInvoke.CreateEvent(null, false, false, default(PCWSTR));
        _wait = PInvoke.CreateThreadpoolWait(&OnSignal, null, (TP_CALLBACK_ENVIRON_V3*)null);
        Listen();
    }

    /// <summary>Закрепили, открепили или переставили. Приходит в потоке интерфейса, одно на пачку изменений.</summary>
    public event Action? Changed;

    /// <summary>Windows сообщает только об одном изменении, дальше её просят заново. Изменения между просьбами она не теряет.</summary>
    unsafe void Listen()
    {
        PInvoke.SetThreadpoolWait(_wait, _changed, null);
        // Последний флаг: просит поток интерфейса, но с его жизнью просьба не связана.
        const REG_NOTIFY_FILTER what = REG_NOTIFY_FILTER.REG_NOTIFY_CHANGE_LAST_SET | REG_NOTIFY_FILTER.REG_NOTIFY_THREAD_AGNOSTIC;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            _key ??= Registry.CurrentUser.OpenSubKey(ShellApps.PinsKey);
            if (_key is null || PInvoke.RegNotifyChangeKeyValue((HKEY)_key.Handle.DangerousGetHandle(), false, what, _changed, true) == WIN32_ERROR.ERROR_SUCCESS) return;
            // Раздел удалили и создали заново: так сбрасывают панель задач.
            _key.Dispose();
            _key = null;
        }
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static unsafe void OnSignal(PTP_CALLBACK_INSTANCE instance, void* context, PTP_WAIT wait, uint result)
    {
        if (s_instance is { } its) its._ui.Post(_ => its.Tell(), null);
    }

    async void Tell()
    {
        if (s_instance != this) return;
        Listen();
        if (_isWaiting) return;
        _isWaiting = true;
        await Task.Delay(Calm);
        _isWaiting = false;
        if (s_instance != this) return;
        if (_key is null) Listen(); // в тот миг раздела ещё не было
        Changed?.Invoke();
    }

    public unsafe void Dispose()
    {
        s_instance = null;
        PInvoke.SetThreadpoolWait(_wait, default, null);
        PInvoke.WaitForThreadpoolWaitCallbacks(_wait, true);
        PInvoke.CloseThreadpoolWait(_wait);
        _key?.Dispose();
        PInvoke.CloseHandle(_changed);
    }
}
