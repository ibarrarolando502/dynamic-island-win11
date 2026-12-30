namespace Island.Core.Dock;

public enum DockMode
{
    /// <summary>Панели на экране нет вовсе: на нём идёт игра. Позвать её оттуда можно только клавишей, см. <see cref="DockModel.Call"/>.</summary>
    Hidden,
    /// <summary>Панель ушла вниз за край экрана и ждёт там курсор.</summary>
    Tucked,
    Out,
}

/// <summary>
/// Решает, видна ли панель на своём экране. Пока ни одно окно не занимает экран целиком, она стоит на месте. Под развёрнутым или полноэкранным окном она уходит вниз,
/// а возвращается к курсору, который пришёл за ней к краю, и пока открыто то, что к ней относится: «Пуск», список окон, меню.
/// Время, как и у острова, передаётся снаружи; <see cref="NextChange"/> говорит, когда спросить снова.
/// </summary>
public sealed class DockModel
{
    /// <summary>Столько курсор ждёт у края: по дороге к нижней кнопке окна он проходит мимо, и панель выскакивать не должна.</summary>
    public const double RevealDelay = 0.12;
    /// <summary>А над фильмом и браузером во весь экран ждёт дольше: у самого края там кнопки плеера, и метят чаще в них.</summary>
    public const double FullscreenRevealDelay = 0.4;
    /// <summary>Столько панель ещё видна без курсора: рука могла соскользнуть.</summary>
    public const double LeaveDelay = 0.45;
    /// <summary>Столько развёрнутое окно должно простоять: между двумя окнами, которые сменяют друг друга, панель не должна дёргаться.</summary>
    public const double CoverDelay = 0.15;
    /// <summary>Столько видна панель, которую позвали не мышью.</summary>
    public const double GlanceDuration = 4;

    const double Never = double.PositiveInfinity;

    bool _isHidden, _isCovered, _isFullscreen, _isHeld, _isOut = true;
    double _revealAt = Never, _hideAt = Never;

    bool IsAway => _isHidden && !IsCalled;

    public DockMode Mode { get; private set; } = DockMode.Out;

    /// <summary>Когда режим может смениться сам по себе, без нового события.</summary>
    public double NextChange => Math.Min(_revealAt, _hideAt);

    /// <summary>Курсор над панелью или у края, за которым она спрятана.</summary>
    public bool IsPointerOver { get; private set; }

    /// <summary>Панель вышла поверх игры: в ней нажали Win.</summary>
    public bool IsCalled { get; private set; }

    /// <summary>На экране идёт игра.</summary>
    public void SetHidden(bool isHidden)
    {
        _isHidden = isHidden;
        if (!isHidden) IsCalled = false; // дальше панель на своём месте и так
        if (IsAway) (IsPointerOver, _revealAt) = (false, Never);
    }

    /// <summary>В игре нажали Win: панель выходит вместе с «Пуском» и вместе с ним уходит. Без игры звать её незачем.</summary>
    public void Call(double now)
    {
        if (!_isHidden) return;
        IsCalled = true;
        Reveal(now);
    }

    /// <summary>Игра снова впереди: панель уходит сразу, не дожидаясь курсора. Его держит игра, и сам он не уйдёт.</summary>
    public void Dismiss() => IsCalled = false;

    /// <summary>На месте панели окно, которое занимает экран целиком.</summary>
    /// <param name="isFullscreen">И показывают его во весь экран, без рамки и заголовка.</param>
    public void SetCovered(bool isCovered, double now, bool isFullscreen = false)
    {
        _isFullscreen = isFullscreen;
        if (isCovered == _isCovered) return;
        _isCovered = isCovered;
        if (isCovered) HideIn(CoverDelay, now);
        else (_isOut, _revealAt, _hideAt) = (true, Never, Never);
    }

    /// <summary>Открыто то, что относится к панели. Без неё «Пуск» или список окон висели бы ни над чем.</summary>
    public void SetHeld(bool isHeld, double now)
    {
        if (isHeld == _isHeld) return;
        _isHeld = isHeld;
        if (isHeld) (_isOut, _revealAt, _hideAt) = (true, Never, Never);
        else HideIn(LeaveDelay, now);
    }

    public void PointerEnter(double now)
    {
        if (IsAway || IsPointerOver) return;
        IsPointerOver = true;
        _hideAt = Never;
        if (!_isOut) _revealAt = now + (_isFullscreen ? FullscreenRevealDelay : RevealDelay);
    }

    public void PointerLeave(double now)
    {
        if (!IsPointerOver) return;
        (IsPointerOver, _revealAt) = (false, Never);
        HideIn(LeaveDelay, now);
    }

    /// <summary>Щёлкнули у края, за которым она спрятана, или позвали её клавишей: ждать нечего.</summary>
    public void Reveal(double now)
    {
        if (IsAway) return;
        (_isOut, _revealAt) = (true, Never);
        HideIn(GlanceDuration, now);
    }

    void HideIn(double delay, double now)
    {
        if (_isOut && _isCovered && !_isHeld && !IsPointerOver) _hideAt = now + delay;
    }

    /// <summary>Пересчитывает режим на момент <paramref name="now"/>.</summary>
    public DockMode Update(double now)
    {
        if (now >= _revealAt) (_isOut, _revealAt) = (true, Never);
        if (now >= _hideAt) (_isOut, _hideAt, IsCalled) = (false, Never, false);
        return Mode = IsAway ? DockMode.Hidden : _isOut ? DockMode.Out : DockMode.Tucked;
    }
}
