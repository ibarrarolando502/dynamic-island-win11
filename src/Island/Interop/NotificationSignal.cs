using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Island.Interop;

/// <summary>
/// «В центре уведомлений что-то изменилось»: тот же сигнал, по которому живёт счётчик на панели задач (WNF).
/// Событие самого слушателя Windows даёт только программам с пакетом, а пакет без подписи ставится лишь в режиме разработчика.
/// Сигнал не документирован. Если он пропадёт, новое остров заметит по окошку самой Windows, а остальное прочтёт, когда откроют карточку.
/// </summary>
static unsafe partial class NotificationSignal
{
    /// <summary>WNF_SHEL_NOTIFICATION_COUNT, сколько их в центре уведомлений Windows 11, и WNF_SHEL_NOTIFICATIONS, сколько непрочитанных: по нему то же узнают в Windows 10.</summary>
    static readonly ulong[] s_states = [0x0D83063EA3B8D035, 0x0D83063EA3BC1035];

    static volatile Action? s_changed;
    static readonly nint[] s_subscriptions = new nint[s_states.Length];

    [LibraryImport("ntdll.dll")]
    private static partial int RtlSubscribeWnfStateChangeNotification(out nint subscription, ulong stateName, uint changeStamp,
        delegate* unmanaged[Stdcall]<ulong, uint, void*, void*, void*, uint, int> callback, void* context, void* typeId, uint serializationGroup, uint flags);

    [LibraryImport("ntdll.dll")]
    private static partial int RtlUnsubscribeWnfNotificationWaitForCompletion(nint subscription);

    /// <param name="changed">Вызывается в чужом потоке.</param>
    public static void Start(Action changed)
    {
        s_changed = changed;
        if (s_subscriptions[0] != 0) return;
        try
        {
            for (int i = 0; i < s_states.Length; i++)
            {
                int status = RtlSubscribeWnfStateChangeNotification(out s_subscriptions[i], s_states[i], 0, &OnChanged, null, null, 0, 0);
                Log.Write("сигнал", $"подписка {i + 1}, ответ {status:x8}");
            }
        }
        catch (EntryPointNotFoundException) { Log.Write("сигнал", $"такой функции в этой Windows нет"); } // остров обойдётся без сигнала: см. ToastWindow
    }

    public static void Stop()
    {
        s_changed = null;
        foreach (nint subscription in s_subscriptions)
            if (subscription != 0) RtlUnsubscribeWnfNotificationWaitForCompletion(subscription);
        Array.Clear(s_subscriptions);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static int OnChanged(ulong stateName, uint changeStamp, void* typeId, void* context, void* data, uint length)
    {
        Log.Write("сигнал", $"{Array.IndexOf(s_states, stateName) + 1}: в центре уведомлений что-то изменилось, штамп {changeStamp}, число {(data != null && length >= 4 ? *(uint*)data : 0)}");
        s_changed?.Invoke();
        return 0;
    }
}
