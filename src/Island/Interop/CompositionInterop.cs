using System.Numerics;
using System.Runtime.InteropServices;
using Windows.UI.Composition;
using Windows.UI.Composition.Desktop;
using WinRT;

namespace Island.Interop;

/// <summary>Мосты между Windows.UI.Composition и миром окон и Direct2D, которых нет в проекции WinRT.</summary>
static unsafe partial class CompositionInterop
{
    static readonly Guid IidDesktopInterop = new("29e691fa-4567-4dca-b319-d0f207eb6807");
    static readonly Guid IidCompositorInterop = new("25297d5c-3ad4-4c9c-b5cf-e36a38512330");
    static readonly Guid IidSurfaceInterop = new("fd04e6e3-fe0c-4c3c-ab19-a07601a576ee");
    static readonly Guid IidDeviceContext = new("e8f7fe7a-191c-466d-ad95-975678bda998");

    readonly record struct DispatcherQueueOptions(int Size, int ThreadType, int ApartmentType);

    [LibraryImport("CoreMessaging.dll")]
    private static partial int CreateDispatcherQueueController(DispatcherQueueOptions options, out nint controller);

    /// <summary>Очередь диспетчера текущего потока: без неё не создать Compositor. Живёт до конца процесса.</summary>
    public static void CreateDispatcherQueue()
    {
        const int currentThread = 2;
        RawCom.Check(CreateDispatcherQueueController(new(sizeof(DispatcherQueueOptions), currentThread, 0), out _));
    }

    public static DesktopWindowTarget CreateWindowTarget(Compositor compositor, nint window)
    {
        nint interop = RawCom.Query(Pointer(compositor), IidDesktopInterop), target;
        int result = ((delegate* unmanaged<nint, nint, int, nint*, int>)RawCom.Table(interop)[3])(interop, window, 1, &target);
        RawCom.Release(ref interop);
        RawCom.Check(result);
        var managed = MarshalInspectable<DesktopWindowTarget>.FromAbi(target);
        RawCom.Release(ref target);
        return managed;
    }

    public static CompositionGraphicsDevice CreateGraphicsDevice(Compositor compositor, nint direct2DDevice)
    {
        nint interop = RawCom.Query(Pointer(compositor), IidCompositorInterop), device;
        int result = ((delegate* unmanaged<nint, nint, nint*, int>)RawCom.Table(interop)[5])(interop, direct2DDevice, &device);
        RawCom.Release(ref interop);
        RawCom.Check(result);
        var managed = MarshalInspectable<CompositionGraphicsDevice>.FromAbi(device);
        RawCom.Release(ref device);
        return managed;
    }

    /// <summary>Перерисовывает поверхность целиком; координаты внутри <paramref name="paint"/> умножаются на <paramref name="scale"/>.</summary>
    public static void Draw(CompositionDrawingSurface surface, float scale, Action<DrawingContext> paint)
    {
        nint interop = RawCom.Query(Pointer(surface), IidSurfaceInterop), context;
        try
        {
            Guid iid = IidDeviceContext;
            long offset; // POINT: поверхность — часть общего атласа, рисовать нужно со сдвигом
            RawCom.Check(((delegate* unmanaged<nint, void*, Guid*, nint*, long*, int>)RawCom.Table(interop)[3])(interop, null, &iid, &context, &offset)); // BeginDraw
            try
            {
                var drawing = new DrawingContext(context);
                drawing.Begin(Matrix3x2.CreateScale(scale) * Matrix3x2.CreateTranslation((int)offset, (int)(offset >> 32)));
                paint(drawing);
            }
            finally
            {
                RawCom.Release(ref context);
                RawCom.Check(((delegate* unmanaged<nint, int>)RawCom.Table(interop)[4])(interop)); // EndDraw
            }
        }
        finally { RawCom.Release(ref interop); }
    }

    static nint Pointer(object projected) => ((IWinRTObject)projected).NativeObject.ThisPtr;
}
