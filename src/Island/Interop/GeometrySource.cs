using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Windows.Graphics;
using Windows.UI.Composition;
using WinRT;

namespace Island.Interop;

/// <summary>Передаёт контур Direct2D в композицию. Готового способа без Win2D нет: система ждёт объект с двумя интерфейсами ниже.</summary>
[GeneratedComClass]
sealed partial class GeometrySource : IGeometrySource, IGeometrySourceInterop
{
    static readonly nint s_factory = CreateFactory();

    readonly nint _geometry;

    GeometrySource(nint geometry) => _geometry = geometry;

    ~GeometrySource() => Marshal.Release(_geometry);

    [LibraryImport("d2d1.dll")]
    private static partial int D2D1CreateFactory(int type, in Guid iid, nint options, out nint factory);

    static nint CreateFactory()
    {
        const int multiThreaded = 1; // контуры освобождает сборщик мусора в своём потоке
        RawCom.Check(D2D1CreateFactory(multiThreaded, new Guid("06152247-6f50-465a-9245-118bfd3b6007"), 0, out nint factory));
        return factory;
    }

    /// <summary>
    /// Замкнутый контур из чередующихся отрезков и кривых: первая точка — начало, дальше группы по десять точек.
    /// Первая точка группы — конец отрезка, остальные девять — три кривые Безье. Последняя точка массива — конец завершающего отрезка.
    /// </summary>
    public static unsafe CompositionPath CreatePath(ReadOnlySpan<Vector2> points)
    {
        nint geometry, sink;
        RawCom.Check(((delegate* unmanaged<nint, nint*, int>)RawCom.Table(s_factory)[10])(s_factory, &geometry)); // CreatePathGeometry
        RawCom.Check(((delegate* unmanaged<nint, nint*, int>)RawCom.Table(geometry)[17])(geometry, &sink)); // Open
        fixed (Vector2* p = points)
        {
            const int filled = 0, closed = 1;
            ((delegate* unmanaged<nint, long, int, void>)RawCom.Table(sink)[5])(sink, Unsafe.BitCast<Vector2, long>(p[0]), filled); // BeginFigure
            int i = 1;
            for (; i + 10 <= points.Length; i += 10)
            {
                ((delegate* unmanaged<nint, Vector2*, int, void>)RawCom.Table(sink)[6])(sink, p + i, 1); // AddLines
                ((delegate* unmanaged<nint, Vector2*, int, void>)RawCom.Table(sink)[7])(sink, p + i + 1, 3); // AddBeziers
            }
            ((delegate* unmanaged<nint, Vector2*, int, void>)RawCom.Table(sink)[6])(sink, p + i, points.Length - i);
            ((delegate* unmanaged<nint, int, void>)RawCom.Table(sink)[8])(sink, closed); // EndFigure
        }
        RawCom.Check(((delegate* unmanaged<nint, int>)RawCom.Table(sink)[9])(sink)); // Close
        RawCom.Release(ref sink);

        nint source = (nint)ComInterfaceMarshaller<IGeometrySource>.ConvertToUnmanaged(new GeometrySource(geometry));
        try { return new CompositionPath(MarshalInterface<IGeometrySource2D>.FromAbi(source)); }
        finally { RawCom.Release(ref source); }
    }

    public void GetIids(out int count, out nint iids) => (count, iids) = (0, 0);
    public nint GetRuntimeClassName() => 0;
    public int GetTrustLevel() => 0;

    public nint GetGeometry()
    {
        Marshal.AddRef(_geometry);
        return _geometry;
    }

    public nint TryGetGeometryUsingFactory(nint factory) => 0;
}

[GeneratedComInterface, Guid("af86e2e0-b12d-4c6a-9c5a-d7aa65101e90")]
partial interface IInspectableInterface
{
    void GetIids(out int count, out nint iids);
    nint GetRuntimeClassName();
    int GetTrustLevel();
}

/// <summary>Windows.Graphics.IGeometrySource2D: собственных методов у него нет.</summary>
[GeneratedComInterface, Guid("caff7902-670c-4181-a624-da977203b845")]
partial interface IGeometrySource : IInspectableInterface;

[GeneratedComInterface, Guid("0657af73-53fd-47cf-84ff-c8492d2a80a3")]
partial interface IGeometrySourceInterop
{
    nint GetGeometry();
    nint TryGetGeometryUsingFactory(nint factory);
}
