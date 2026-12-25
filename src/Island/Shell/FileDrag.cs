using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Island.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.System.Memory;
using Windows.Win32.System.Ole;
using Windows.Win32.UI.Input.KeyboardAndMouse;
using Windows.Win32.UI.Shell;

namespace Island.Shell;

/// <summary>
/// Отдаёт файлы перетаскиванием. Получателю достаётся список путей: проводнику, браузерам и почте этого хватает.
/// Объекты оболочки вместо путей обращались бы к диску из потока интерфейса и оставляли бы в процессе лишние 2,5 МБ.
/// </summary>
static unsafe class FileDrag
{
    /// <summary>Система округляет срок вверх до шага своих часов: 10 мс превращаются в 16, а 16 превратились бы в 31.</summary>
    const uint TimerInterval = 10;

    static readonly int* s_threadUses = (int*)NativeMemory.AllocZeroed(sizeof(int));
    static MessageLoop? s_loop; // у обработчика таймера своих параметров нет

    /// <summary>
    /// Вызывается, пока нажата кнопка мыши, и возвращается, когда её отпустят. Остров тем временем живёт, но только если вызов идёт
    /// прямо из сообщения мыши: внутри продолжения await очередь диспетчера занята, и события служб ждали бы конца перетаскивания.
    /// </summary>
    /// <param name="pictures">Что показать под курсором.</param>
    public static void Run(IEnumerable<string> paths, Picture[] pictures, MessageLoop loop)
    {
        // Кнопку уже отпустили: файлы сразу упали бы на то, что сейчас под курсором.
        if (PInvoke.GetKeyState((int)VIRTUAL_KEY.VK_LBUTTON) >= 0) return;

        PInvoke.OleInitialize();
        var data = CreateData(paths);
        if (pictures.Length > 0) SetPicture(data, pictures);

        s_loop = loop;
        nuint timer = PInvoke.SetTimer(default, 0, TimerInterval, &OnTimer);
        // Перемещение не предлагается: оригиналы остаются на своих местах.
        PInvoke.SHDoDragDrop(default, data, null, DROPEFFECT.DROPEFFECT_COPY | DROPEFFECT.DROPEFFECT_LINK, out _);
        PInvoke.KillTimer(default, timer);
        data->Release();
        PInvoke.OleUninitialize();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static void OnTimer(HWND window, uint message, nuint id, uint time)
    {
        s_loop!.RunDueAlarms();
        // Остров не забирает фокус, и клавиатура до него не доходит. Чтобы Esc отменял перетаскивание, он передаётся вручную.
        if (PInvoke.GetAsyncKeyState((int)VIRTUAL_KEY.VK_ESCAPE) < 0)
            PInvoke.PostThreadMessage(PInvoke.GetCurrentThreadId(), PInvoke.WM_KEYDOWN, (nuint)VIRTUAL_KEY.VK_ESCAPE, default);
    }

    static IDataObject* CreateData(IEnumerable<string> paths)
    {
        PromiseToKeepThread();
        var iid = IDataObject.IID_Guid;
        IDataObject* data;
        PInvoke.SHCreateDataObject(null, 0, null, null, &iid, (void**)&data).ThrowOnFailure();

        // CF_HDROP: заголовок, пути с нулём после каждого и ещё один ноль в конце.
        string list = string.Concat(paths.Select(path => path + '\0')) + '\0';
        var memory = PInvoke.GlobalAlloc(GLOBAL_ALLOC_FLAGS.GMEM_MOVEABLE, (nuint)(sizeof(DROPFILES) + list.Length * sizeof(char)));
        var header = (DROPFILES*)PInvoke.GlobalLock(memory);
        *header = new() { pFiles = (uint)sizeof(DROPFILES), fWide = true };
        list.CopyTo(new Span<char>(header + 1, list.Length));
        PInvoke.GlobalUnlock(memory);

        var format = FileDropTarget.Files;
        var medium = new STGMEDIUM { tymed = TYMED.TYMED_HGLOBAL };
        medium.u.hGlobal = memory;
        data->SetData(&format, &medium, true); // памятью теперь владеет объект

        // Без этого проводник не отпустил бы остров, пока не скопирует всё до конца.
        if (data->QueryInterface(out IDataObjectAsyncCapability* background).Succeeded)
        {
            background->SetAsyncMode(true);
            background->Release();
        }
        return data;
    }

    /// <summary>Работать в фоне объект данных соглашается, только если создан в потоке с такой ссылкой: она обещает, что поток доживёт до конца.</summary>
    static void PromiseToKeepThread()
    {
        IUnknown* reference;
        if (PInvoke.SHGetThreadRef(&reference).Succeeded) reference->Release();
        else if (PInvoke.SHCreateThreadRef(s_threadUses, &reference).Succeeded) PInvoke.SHSetThreadRef(reference);
    }

    /// <summary>Несколько файлов ложатся стопкой: первый сверху, остальные выглядывают из-за него.</summary>
    static void SetPicture(IDataObject* data, Picture[] pictures)
    {
        const int step = 12;
        int size = pictures[0].Size + step * (pictures.Length - 1);
        var pile = new byte[size * size * 4];
        for (int n = pictures.Length - 1; n >= 0; n--)
        {
            var (pixels, side) = pictures[n];
            int left = step * n, top = step * (pictures.Length - 1 - n);
            for (int i = 0; i < pixels.Length; i++)
            {
                ref byte under = ref pile[4 * ((top + i / 4 / side) * size + left + i / 4 % side) + i % 4];
                under = (byte)(pixels[i] + under * (255 - pixels[i | 3]) / 255);
            }
        }

        if (PInvoke.CoCreateInstance(PInvoke.CLSID_DragDropHelper, null, CLSCTX.CLSCTX_INPROC_SERVER, out IDragSourceHelper2* helper).Failed) return;
        helper->SetFlags((uint)DSH_FLAGS.DSH_ALLOWDROPDESCRIPTIONTEXT); // подпись вроде «Копировать в «Документы»»
        fixed (byte* pixels = pile)
        {
            var image = new SHDRAGIMAGE
            {
                sizeDragImage = new(size, size),
                ptOffset = new(pictures[0].Size / 2, size - step), // над курсором, как в проводнике: видно, куда целишься
                hbmpDragImage = PInvoke.CreateBitmap(size, size, 1, 32, pixels),
                crColorKey = (COLORREF)uint.MaxValue, // CLR_NONE
            };
            helper->InitializeFromBitmap(&image, data); // битмапом теперь владеет система
        }
        helper->Release();
    }
}
