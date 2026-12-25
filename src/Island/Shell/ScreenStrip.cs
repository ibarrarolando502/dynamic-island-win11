using System.Drawing;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Shell;

namespace Island.Shell;

/// <summary>
/// Полоса у верхнего края экрана, которую развёрнутые окна не занимают. Для Windows остров становится ещё одной панелью, вроде панели задач;
/// в macOS такое же место под чёлку держит строка меню.
/// </summary>
/// <param name="window">Окно, от имени которого занято место. Если оно исчезнет, проводник сам вернёт место окнам.</param>
sealed unsafe class ScreenStrip(nint window) : IDisposable
{
    Task _told = Task.CompletedTask;
    Rectangle _place;
    int _attempts;

    /// <summary>Занимает полосу; пустая возвращает место окнам.</summary>
    public void Set(Rectangle place)
    {
        if (place == _place) return;
        _attempts = 0;
        if (place.IsEmpty || _place.IsEmpty) Replace(place);
        else Tell(PInvoke.ABM_SETPOS, _place = place); // сдвигается, не освобождая место: иначе развёрнутые окна прыгали бы к краю и обратно
    }

    /// <summary>Проводник перезапустился и забыл все панели.</summary>
    public void Restore() => Replace(_place);

    /// <summary>
    /// Проводник мог и не расслышать: при входе в систему он сам ещё запускается, а после смены экранов путается. Тогда просим ещё раз,
    /// но не без конца: каждая просьба переставляет все развёрнутые окна.
    /// </summary>
    /// <param name="workTop">Где на экране сейчас начинается место для окон.</param>
    public void Check(int workTop)
    {
        if (_place.IsEmpty || workTop >= _place.Bottom) _attempts = 0;
        else if (_told.IsCompleted && _attempts++ < 3) Restore(); // прошлую просьбу проводник мог ещё и не прочитать
    }

    /// <summary>Занимает место заново: просьбу поставить полосу туда, где она и так числится, проводник пропускает мимо ушей.</summary>
    void Replace(Rectangle place)
    {
        if (!_place.IsEmpty) Tell(PInvoke.ABM_REMOVE, _place);
        _place = place;
        if (place.IsEmpty) return;
        Tell(PInvoke.ABM_NEW, place);
        Tell(PInvoke.ABM_SETPOS, place);
    }

    /// <summary>По очереди и не в потоке интерфейса: проводник отвечает, только когда сам свободен.</summary>
    void Tell(uint message, Rectangle place) => _told = _told.ContinueWith(_ =>
    {
        var data = new APPBARDATA
        {
            cbSize = (uint)sizeof(APPBARDATA),
            hWnd = (HWND)window,
            uEdge = PInvoke.ABE_TOP,
            rc = new() { left = place.Left, top = place.Top, right = place.Right, bottom = place.Bottom },
        };
        PInvoke.SHAppBarMessage(message, &data);
    }, TaskScheduler.Default);

    public void Dispose()
    {
        Set(default);
        _told.Wait(1000);
    }
}
