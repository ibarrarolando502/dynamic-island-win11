using System.Drawing;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Island.Interop;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.System.Ole;
using Windows.Win32.UI.Shell;

namespace Island.Shell;

/// <summary>Принимает файлы, которые тащат на остров.</summary>
[GeneratedComClass]
sealed unsafe partial class FileDropTarget : IDropHandler, IDisposable
{
    readonly SynchronizationContext _ui = SynchronizationContext.Current!;
    readonly HWND _window;
    IDropPicture? _picture; // есть, только пока над островом что-то тащат
    bool _hasFiles;
    Point _point;

    /// <param name="window">Окно, которое получает мышь.</param>
    public FileDropTarget(nint window)
    {
        _window = (HWND)window;
        PInvoke.OleInitialize();
        var handler = ComInterfaceMarshaller<IDropHandler>.ConvertToUnmanaged(this);
        PInvoke.RegisterDragDrop(_window, (IDropTarget*)handler);
        Marshal.Release((nint)handler); // дальше ссылку держит система
    }

    /// <summary>false, пока тащат с самой полки: класть файлы туда же незачем. О движении события приходят и тогда.</summary>
    public bool AcceptsDrop { get; set; } = true;

    // События приходят отдельным сообщением, уже после ответа системе: тот, кто тащит, не ждёт, пока остров перерисуется.

    /// <summary>Файлы появились над островом или сдвинулись. Точка — в пикселях экрана.</summary>
    public event Action<Point>? Moved;

    /// <summary>Файлы унесли, или перетаскивание отменили. Если упала сама программа, из которой тащили, система промолчит, и событие придёт лишь со следующим перетаскиванием. Раньше конец выдаст только обычное движение мыши над островом.</summary>
    public event Action? Left;

    /// <summary>Над островом держат то, чего он не берёт: ссылку, текст, письмо.</summary>
    public event Action? Refused;

    /// <summary>Файлы отпустили над островом. Пути полные.</summary>
    public event Action<IReadOnlyList<string>>? Dropped;

    void IDropHandler.DragEnter(nint data, uint keys, Point point, DropEffect* effect)
    {
        Finish([]); // прошлое перетаскивание могло оборваться вместе с программой, и о его конце ещё никто не знает
        var format = Files;
        // Корзина предлагает файлы только переместить: такие остров не берёт и к себе не зовёт.
        _hasFiles = (*effect & (DropEffect.Copy | DropEffect.Link)) != 0
            && ((delegate* unmanaged<nint, FORMATETC*, int>)RawCom.Table(data)[5])(data, &format) == 0; // QueryGetData
        *effect = Choose(*effect);

        Guid helper = PInvoke.CLSID_DragDropHelper, iid = new(IDropPicture.Iid);
        void* picture = null;
        PInvoke.CoCreateInstance(&helper, null, CLSCTX.CLSCTX_INPROC_SERVER, &iid, &picture);
        _picture = CoreAudio.Wrap<IDropPicture>((nint)picture);
        _picture?.DragEnter(_window, data, &point, *effect);
        if (_hasFiles) Move(point);
        else _ui.Post(_ => Refused?.Invoke(), null);
    }

    void IDropHandler.DragOver(uint keys, Point point, DropEffect* effect)
    {
        *effect = Choose(*effect);
        _picture?.DragOver(&point, *effect);
        if (_hasFiles && point != _point) Move(point); // система повторяет вызов и при неподвижной мыши
    }

    void IDropHandler.DragLeave()
    {
        _picture?.DragLeave();
        Finish([]);
    }

    void IDropHandler.Drop(nint data, uint keys, Point point, DropEffect* effect)
    {
        *effect = Choose(*effect);
        _picture?.Drop(data, &point, *effect);
        var paths = *effect == DropEffect.None ? [] : ReadPaths(data);
        if (paths.Count == 0) *effect = DropEffect.None;
        Finish(paths);
    }

    DropEffect Choose(DropEffect allowed)
    {
        if (!_hasFiles || !AcceptsDrop) return DropEffect.None;
        return (allowed & DropEffect.Copy) != 0 ? DropEffect.Copy : allowed & DropEffect.Link;
    }

    void Move(Point point)
    {
        _point = point;
        _ui.Post(_ => { if (_hasFiles) Moved?.Invoke(point); }, null); // файлы могли уже унести или отпустить
    }

    void Finish(IReadOnlyList<string> paths)
    {
        CoreAudio.Release(_picture);
        _picture = null;
        if (!_hasFiles) return;
        _hasFiles = false;
        if (paths.Count > 0) _ui.Post(_ => Dropped?.Invoke(paths), null);
        else _ui.Post(_ => Left?.Invoke(), null);
    }

    /// <summary>CF_HDROP: список путей.</summary>
    public static FORMATETC Files => new() { cfFormat = (ushort)CLIPBOARD_FORMAT.CF_HDROP, dwAspect = (uint)DVASPECT.DVASPECT_CONTENT, lindex = -1, tymed = (uint)TYMED.TYMED_HGLOBAL };

    static List<string> ReadPaths(nint data)
    {
        var format = Files;
        STGMEDIUM medium;
        // Программа, из которой тащили, могла успеть закрыться.
        if (((delegate* unmanaged<nint, FORMATETC*, STGMEDIUM*, int>)RawCom.Table(data)[3])(data, &format, &medium) != 0) return []; // GetData
        // DragQueryFile ищет каждый путь с начала списка: на десяти тысячах файлов остров замер бы на две секунды.
        var header = (DROPFILES*)PInvoke.GlobalLock(medium.u.hGlobal);
        nint start = (nint)header + (nint)header->pFiles;
        int length = (int)(PInvoke.GlobalSize(medium.u.hGlobal) - header->pFiles);
        string list = header->fWide ? Marshal.PtrToStringUni(start, length / sizeof(char)) : Marshal.PtrToStringAnsi(start, length); // по байту на букву пишут старые программы
        PInvoke.GlobalUnlock(medium.u.hGlobal);
        PInvoke.ReleaseStgMedium(&medium);
        return [.. list.Split('\0').TakeWhile(path => path.Length > 0)]; // пустой путь — конец списка
    }

    public void Dispose()
    {
        PInvoke.RevokeDragDrop(_window);
        PInvoke.OleUninitialize();
    }
}

/// <summary>DROPEFFECT: что приёмник сделает с файлами.</summary>
[Flags]
enum DropEffect : uint { None = 0, Copy = 1, Link = 4 }

/// <summary>IDropTarget: через него система рассказывает о том, что тащат над окном.</summary>
[GeneratedComInterface, Guid("00000122-0000-0000-C000-000000000046")]
unsafe partial interface IDropHandler
{
    void DragEnter(nint data, uint keys, Point point, DropEffect* effect);
    void DragOver(uint keys, Point point, DropEffect* effect);
    void DragLeave();
    void Drop(nint data, uint keys, Point point, DropEffect* effect);
}

/// <summary>IDropTargetHelper: рисует под курсором ту же картинку, что и проводник. Без неё всё работает, поэтому ошибки не проверяются.</summary>
[GeneratedComInterface, Guid(Iid)]
unsafe partial interface IDropPicture
{
    const string Iid = "4657278B-411B-11D2-839A-00C04FD918D0";

    [PreserveSig] int DragEnter(nint window, nint data, Point* point, DropEffect effect);
    [PreserveSig] int DragLeave();
    [PreserveSig] int DragOver(Point* point, DropEffect effect);
    [PreserveSig] int Drop(nint data, Point* point, DropEffect effect);
}
