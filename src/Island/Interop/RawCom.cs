using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

[assembly: DisableRuntimeMarshalling]

namespace Island.Interop;

/// <summary>Вызовы COM напрямую через таблицу методов: без поддержки среды выполнения, поэтому совместимо с Native AOT.</summary>
static unsafe class RawCom
{
    public static void** Table(nint instance) => *(void***)instance;

    public static void Check(int hresult) => Marshal.ThrowExceptionForHR(hresult);

    public static nint Query(nint instance, in Guid iid)
    {
        Check(Marshal.QueryInterface(instance, in iid, out nint result));
        return result;
    }

    public static void Release(ref nint instance)
    {
        if (instance != 0) Marshal.Release(instance);
        instance = 0;
    }
}
