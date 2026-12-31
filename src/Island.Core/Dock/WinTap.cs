namespace Island.Core.Dock;

/// <summary>Что просят клавишей Win.</summary>
public enum WinWish { None, Start, Search }

/// <summary>
/// Отличает одиночное нажатие Win и сочетание Win+S от всего остального, что набирают. Самих клавиш не помнит.
/// Одиночную Win узнаёт в точности как сама Windows (xxxDoHotKeyStuff, сборка 26300): стоит ошибиться в мелочи, и вместо своего меню откроется её.
/// </summary>
public struct WinTap
{
    public const int LeftWin = 0x5B, RightWin = 0x5C, S = 0x53;
    /// <summary>Удержанная клавиша повторяется чаще, чем раз в столько миллисекунд. Пауза дольше значит, что отпускание прошло мимо: так бывает у окна, которое спрашивает разрешение администратора.</summary>
    const uint Gap = 2000;

    uint _eatenAt;
    bool _isArmed, _isEating; // отпустят Win сейчас — откроется «Пуск»; S ещё держат после Win+S

    public static bool IsWin(int key) => key is LeftWin or RightWin;

    /// <summary>S решают раньше, чем о ней узнает Windows.</summary>
    /// <param name="time">В миллисекундах, как его считает Windows: через полтора месяца работы счёт начинается заново.</param>
    /// <param name="isWinDown">Держат ли сейчас Win.</param>
    /// <param name="hasOthers">Держат ли Ctrl, Shift или Alt.</param>
    /// <returns>О чём попросили и не показывать ли это нажатие остальным: S из Win+S иначе открыла бы и поиск самой Windows.</returns>
    public (WinWish Wish, bool IsEaten) TakeS(bool isUp, uint time, bool isWinDown, bool hasOthers)
    {
        bool isSame = _isEating && unchecked(time - _eatenAt) <= Gap;
        if (isUp)
        {
            _isEating = false;
            return (WinWish.None, isSame);
        }
        bool isNew = !isSame && isWinDown && !hasOthers;
        (_isEating, _eatenAt) = (isSame || isNew, time);
        if (_isEating) _isArmed = false;
        return (isNew ? WinWish.Search : WinWish.None, _isEating);
    }

    /// <summary>S держат с сочетания, которого ловушка не слышала: повторы и отпускание показывать остальным уже незачем.</summary>
    public void HideS(uint time) => (_isEating, _eatenAt) = (true, time);

    /// <summary>
    /// Клавиша дошла до Windows. Любая другая, хоть нажатая, хоть отпущенная, «Пуск» отменяет. А удержанная Win повторяется, и каждый повтор готовит его снова:
    /// бежали в игре, нажали Win, отпустили W, а Win ещё держали — он откроется.
    /// </summary>
    /// <param name="hasOthers">Держат ли Ctrl, Shift или Alt. Нужно только при нажатии Win.</param>
    public WinWish Take(int key, bool isUp, bool hasOthers)
    {
        bool isTap = _isArmed && isUp && IsWin(key);
        _isArmed = IsWin(key) && !isUp && !hasOthers;
        return isTap ? WinWish.Start : WinWish.None;
    }
}
