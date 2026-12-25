using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Island.Interop;

/// <summary>
/// «В центре уведомлений что-то изменилось»: тот же сигнал, по которому живёт счётчик на панели задач (WNF).
/// Событие самого слушателя Windows даёт только программам с пакетом, а пакет без подписи ставится лишь в режиме разработчика.
/// Сигнал не документирован. Если он пропадёт, список будет обновляться только при открытии страницы.
/// </summary>
static unsafe partial class NotificationSignal
{
    const ulong StateName = 0x0D83063EA3B8D035; // WNF_SHEL_NOTIFICATION_COUNT

    static volatile Action? s_changed;
    static nint s_subscription;

    [LibraryImport("ntdll.dll")]
    private static partial int RtlSubscribeWnfStateChangeNotification(out nint subscription, ulong stateName, uint changeStamp,
        delegate* unmanaged[Stdcall]<ulong, uint, void*, void*, void*, uint, int> callback, void* context, void* typeId, uint serializationGroup, uint flags);

    [LibraryImport("ntdll.dll")]
    private static partial int RtlUnsubscribeWnfNotificationWaitForCompletion(nint subscription);

    /// <param name="changed">Вызывается в чужом потоке.</param>
    public static void Start(Action changed)
    {
        s_changed = changed;
        if (s_subscription != 0) return;
        try { RtlSubscribeWnfStateChangeNotification(out s_subscription, StateName, 0, &OnChanged, null, null, 0, 0); }
        catch (EntryPointNotFoundException) { } // функцию убрали из Windows: остров обойдётся без сигнала
    }

    public static void Stop()
    {
        s_changed = null;
        if (s_subscription != 0) RtlUnsubscribeWnfNotificationWaitForCompletion(s_subscription);
        s_subscription = 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int OnChanged(ulong stateName, uint changeStamp, void* typeId, void* context, void* data, uint length)
    {
        s_changed?.Invoke();
        return 0;
    }
}
