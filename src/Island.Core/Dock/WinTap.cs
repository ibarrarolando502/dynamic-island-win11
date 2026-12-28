namespace Island.Core.Dock;

/// <summary>Что просят клавишей Win.</summary>
public enum WinWish { None, Start, Search }

/// <summary>
/// Отличает одиночное нажатие Win и сочетание Win+S от всего остального, что набирают. Самих клавиш не помнит: только держат ли Win и нажимали ли при этом что-нибудь ещё.
/// </summary>
public struct WinTap
{
    public const int LeftWin = 0x5B, RightWin = 0x5C, S = 0x53;
    /// <summary>Удержанная клавиша повторяется чаще, чем раз в столько миллисекунд. Пауза дольше значит, что отпускание прошло мимо: так бывает у Win+L и у окна, которое спрашивает разрешение администратора.</summary>
    const uint Gap = 2000;

    int _held;
    uint _heldAt, _eatenAt;
    bool _isAlone, _isEating;

    /// <summary>О каких клавишах нужно знать ещё что-то, кроме того, что их нажали.</summary>
    public static bool Matters(int key) => key is LeftWin or RightWin or S;

    /// <param name="time">В миллисекундах, как его считает Windows: через полтора месяца работы счёт начинается заново.</param>
    /// <param name="wasDown">Была ли эта клавиша нажата до события.</param>
    /// <param name="isWinDown">Держат ли сейчас Win.</param>
    /// <param name="hasOthers">Держат ли Ctrl, Shift или Alt.</param>
    /// <returns>О чём попросили и не показывать ли это нажатие остальным: S из Win+S иначе открыла бы и поиск самой Windows.</returns>
    public (WinWish Wish, bool IsEaten) Take(int key, bool isUp, uint time, bool wasDown, bool isWinDown, bool hasOthers)
    {
        if (key == S)
        {
            _isAlone = false;
            bool isSame = _isEating && unchecked(time - _eatenAt) <= Gap; // её ещё держат после прошлого Win+S
            if (isUp)
            {
                _isEating = false;
                return (WinWish.None, isSame);
            }
            bool isNew = !isSame && isWinDown && !hasOthers;
            (_isEating, _eatenAt) = (isSame || isNew, time);
            return (isNew ? WinWish.Search : WinWish.None, _isEating);
        }
        if (key is not (LeftWin or RightWin))
        {
            _isAlone = false;
            return default;
        }
        if (isUp)
        {
            bool isTap = _held == key && _isAlone && isWinDown; // нажатие могло и не дойти до Windows: его забрала себе, например, виртуальная машина
            (_held, _isAlone) = (0, false);
            return (isTap ? WinWish.Start : WinWish.None, false);
        }
        bool isFresh = _held == 0 || !wasDown && _held == key || unchecked(time - _heldAt) > Gap;
        if (isFresh) (_held, _isAlone) = (key, !hasOthers);
        else if (_held != key) _isAlone = false; // обе Win сразу
        _heldAt = time;
        return default;
    }
}
