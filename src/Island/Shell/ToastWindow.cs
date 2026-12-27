using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Island.Core;
using Island.Interop;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Island.Shell;

/// <summary>
/// Окошки уведомлений самой Windows. Пока уведомления показывает остров, на экране их не бывает: окно становится прозрачным, едва Windows подаст сигнал о новом уведомлении
/// или само окно начнёт появляться. Windows этого не замечает: звук, центр уведомлений и настройки программ работают как всегда.
/// Назад на экран окошко не возвращается, даже если остров так и не узнал, что пришло: прочесть его, невидимое, можно и самому, см. <see cref="Unexplained"/>.
/// Прозрачным окно остаётся, только пока уведомления идут и ещё несколько секунд. Держать его таким всегда нельзя: остров, который оборвали из диспетчера задач,
/// оставил бы человека вовсе без уведомлений. А успеть можно: первая точка окошка видна не раньше чем через 35 мс после сигнала и через 15 мс после события самого окна.
/// </summary>
sealed unsafe class ToastWindow : IDisposable
{
    const string ClassName = "Windows.UI.Core.CoreWindow", Host = @"\ShellExperienceHost.exe";
    /// <summary>Ширина окошка в логических пикселях. У других окон того же процесса она иная, а название зависит от языка.</summary>
    const float Width = 396;
    /// <summary>Столько секунд сверх обычного срока окошко ещё может уходить. Дольше висит только то, что ждёт ответа: звонок, будильник.</summary>
    const double Patience = 3;
    /// <summary>Столько секунд после последнего уведомления окно ещё прозрачно: следующее, скорее всего, уже в пути.</summary>
    const double Quiet = 5;
    /// <summary>За столько секунд уходит окошко, на которое ответили.</summary>
    const double CheckDelay = 2;
    /// <summary>Столько секунд сверх обычного срока остров ещё смотрит, что за окошко не уходит. Дальше стоит только то, что ждёт ответа.</summary>
    const double WatchTime = 60;
    /// <summary>
    /// Уведомление опережает своё окошко на сотые доли секунды, а если процесс окошек ещё нужно запустить, то на полсекунды. Если за это время ничего не пришло,
    /// на экран вышло либо следующее в очереди, либо то, о чём Windows никому не говорит.
    /// </summary>
    static readonly TimeSpan s_lead = TimeSpan.FromSeconds(2);
    /// <summary>За столько секунд остров успевает узнать от слушателя, что за окошко вышло на экран.</summary>
    const double AnswerTime = 1.2;
    /// <summary>Через столько секунд посмотреть, не получило ли новое окно размер.</summary>
    const double GrowStep = 0.015;
    /// <summary>Дольше стольких секунд окно без размера не живёт даже сразу после включения медленного компьютера.</summary>
    const double GrowTime = 30;
    /// <summary>Столько секунд выросшему окну не верят, что оно не окошко: на экране с другим масштабом размер и масштаб приходят не разом, и ширина на мгновение бывает не та.</summary>
    const double SettleTime = 0.2;
    /// <summary>Пока окошко на экране, через столько секунд проверять, не вернул ли ему кто-нибудь прежний вид: другая программа или сама Windows.</summary>
    const double GuardStep = 0.1;
    /// <summary>Окошки Windows показывает по очереди, и о каждом остров знает заранее. Дольше стольких окошек очередь не бывает.</summary>
    const int LongestQueue = 8;
    const double Never = double.PositiveInfinity;

    /// <summary>Что за окно у процесса, который рисует окошки. Он же показывает центр уведомлений и многое другое.</summary>
    enum Kind
    {
        Other,
        /// <summary>Только что созданное: размера ещё нет, и что из него вырастет, не видно.</summary>
        Newborn,
        Toast,
    }

    /// <summary>Окно, которое вышло на экран ещё без размера.</summary>
    sealed class Newborn(Veil veil, double at)
    {
        public Veil Veil => veil;
        public double At => at;
        /// <summary>Когда у него появился размер.</summary>
        public double GrownAt { get; set; } = Never;
    }

    // Системные обработчики не принимают свой параметр, поэтому экземпляр один на приложение.
    static ToastWindow? s_instance;

    readonly SynchronizationContext _ui = SynchronizationContext.Current!;
    readonly MessageLoop.Alarm _restore, _await, _doubt, _grow, _guard;
    readonly List<Newborn> _newborns = [];
    volatile Veil? _toast; // null, пока окна нет: после входа в Windows его не бывает до первого уведомления. Прячет его и чужой поток
    Veil? _former; // окно, которое остров отдал, когда уведомления выключили: оно могло ещё и не ответить
    HWINEVENTHOOK _hook;
    bool _isHiding;
    bool _isExplained; // за то, что сейчас на экране, остров поручился
    int _height; // окошка на экране: сменилась — в нём уже что-то другое
    double _knownUntil = double.NegativeInfinity, _appearedAt; // до этого времени на экран выходит то, что остров показал или вот-вот покажет; когда вышло нынешнее
    DateTime _cameAt, _leftAt, _vouchedFor; // по часам: когда вышло нынешнее окошко, когда ушло прошлое и когда создано последнее уведомление, за которое остров поручился

    public ToastWindow(MessageLoop loop)
    {
        s_instance = this;
        _restore = loop.CreateAlarm(_ => ShowAgain());
        _grow = loop.CreateAlarm(Grow);
        _guard = loop.CreateAlarm(Guard);
        _doubt = loop.CreateAlarm(_ =>
        {
            if (!IsOnScreen) return;
            Log.Write("окошки", $"об этом окошке Windows ничего не сказала, остров прочтёт его сам");
            Unexplained?.Invoke();
        });
        _await = loop.CreateAlarm(now =>
        {
            if (!IsOnScreen) return;
            _toast!.Hide();
            double overdue = now - Math.Max(_knownUntil, _appearedAt);
            if (overdue < WatchTime) CheckAgain(Math.Max(Duration, overdue / 2)); // за это время могло смениться и окошко
            Awaiting?.Invoke();
        });
    }

    /// <summary>Windows показала бы окошко прямо сейчас.</summary>
    public event Action? Appeared;
    /// <summary>Окошко есть, а сигнала или ответа слушателя о нём не было. Человек его не видит, поэтому сказать, что в нём, может только остров.</summary>
    public event Action? Unexplained;
    /// <summary>Обычный срок прошёл, а окошко не уходит: в нём то, что ждёт ответа, или следующее из очереди. Повторяется, пока не станет ясно.</summary>
    public event Action? Awaiting;
    /// <summary>Окошек больше нет.</summary>
    public event Action? Gone;

    /// <summary>Прятать ли окошки: да, пока уведомления показывает остров.</summary>
    public bool IsHiding
    {
        set
        {
            if (_isHiding == value) return;
            _isHiding = value;
            Log.Write("окошки", $"прятать: {value}");
            if (!value) Leave();
            else
            {
                NotificationSignal.Raised += OnSignal;
                // По всей системе, а не в одном процессе: тот, что рисует окошки, Windows перезапускает, когда ей вздумается. Такие события случаются редко.
                _hook = PInvoke.SetWinEventHook(PInvoke.EVENT_OBJECT_CLOAKED, PInvoke.EVENT_OBJECT_UNCLOAKED, default(HMODULE), &OnWinEvent, 0, 0, PInvoke.WINEVENT_OUTOFCONTEXT | PInvoke.WINEVENT_SKIPOWNPROCESS);
                if (_hook.IsNull) Log.Write("окошки", $"события окон не подключились");
                Search();
                if (Log.IsOn && _toast is null) Log.Write("окошки", $"окно не найдено; {string.Join("; ", Candidates())}");
            }
        }
    }

    /// <summary>Есть ли сейчас окошко, пусть и прозрачное.</summary>
    public bool IsOnScreen => _toast is { } toast && IsShown(toast.Window);

    /// <summary>На экране окошко, о котором остров ничего не сказал.</summary>
    public bool IsUnexplained => IsOnScreen && !_isExplained;

    /// <summary>Когда на экран вышло последнее окошко.</summary>
    public double AppearedAt => _appearedAt;

    /// <summary>С каких пор выходят окошки, о которых остров ничего не сказал: в потоке сообщений они сменяют друг друга.</summary>
    public double UnexplainedSince { get; private set; }

    /// <summary>
    /// В центре уведомлений что-то изменилось. Зовёт это чужой поток, и окно становится прозрачным прямо в нём: слушатель ответит только через двадцать миллисекунд,
    /// а поток интерфейса бывает и занят. Остальное подождёт.
    /// </summary>
    void OnSignal()
    {
        _toast?.Dim();
        _ui.Post(static self => ((ToastWindow)self!).Notice(), this);
    }

    /// <summary>Окошко вот-вот появится, и к этому времени оно уже должно быть прозрачным.</summary>
    public void Notice()
    {
        if (!_isHiding) return;
        if (_toast is not { } known || !PInvoke.IsWindow(known.Window)) Search();
        if (IsOnScreen)
        {
            _toast!.Hide();
            _await.Due = Math.Min(_await.Due, Clock.Now + Duration + Patience); // звонок не должен ждать, пока кто-то допишет
        }
        else
        {
            _toast?.Dim();
            _restore.Due = Clock.Now + Quiet;
        }
    }

    /// <summary>Уведомление остров покажет сам. Выйти окошко с ним может и нескоро: впереди бывают другие.</summary>
    /// <param name="createdAt">Когда оно создано. Если на экране уже стоит то, что вышло раньше, это не о нём.</param>
    public void Vouch(DateTime createdAt)
    {
        double its = Duration + Patience;
        _knownUntil = Math.Min(Math.Max(_knownUntil, Clock.Now) + its, Clock.Now + LongestQueue * its);
        if (createdAt > _vouchedFor) _vouchedFor = createdAt;
        if (IsAbout(createdAt)) Settle();
    }

    /// <summary>О том ли уведомлении нынешнее окошко, которое создано в это время. Созданное, пока стояло прошлое, показать могли ещё вместе с ним, и тут уверенности нет.</summary>
    bool IsAbout(DateTime createdAt) => createdAt > _leftAt && _cameAt - createdAt is var lead && lead >= TimeSpan.Zero && lead < s_lead;

    /// <summary>О том, что на экране, остров уже сказал.</summary>
    public void Settle() => (_isExplained, _doubt.Due) = (true, Never);

    /// <summary>С одним уведомлением разобрались. Окошко на всех одно, и ждать ответа в нём может ещё что-то.</summary>
    /// <param name="delay">Через сколько секунд проверить.</param>
    public void CheckAgain(double delay = CheckDelay) => _await.Due = Clock.Now + delay;

    void Search()
    {
        if (Find(Kind.Toast) is { IsNull: false } window) Take(VeilOf(window));
        else if (Find(Kind.Newborn) is { IsNull: false } newborn && IsShown(newborn)) Adopt(newborn);
    }

    /// <summary>У одного окна хозяин один: двое спорили бы, каким ему быть, и окошко мелькнуло бы.</summary>
    Veil VeilOf(HWND window) => Array.Find([_toast, _former, .. _newborns.Select(its => its.Veil)], veil => veil?.Window == window) ?? new(window);

    void Take(Veil veil)
    {
        _newborns.RemoveAll(its => its.Veil == veil);
        if (_toast != veil) _toast?.Return(); // прежнего окна, скорее всего, уже нет
        _toast = veil;
        if (Log.IsOn) Log.Write("окошки", $"окно {Describe(veil.Window)}");
        if (IsShown(veil.Window)) Appear();
        else veil.Prepare();
    }

    /// <summary>
    /// Первое окошко в новом процессе Windows выпускает на экран пустым, без размера, и лишь через полторы сотни миллисекунд оно вырастает. Больше событий не будет,
    /// поэтому прятать его нужно уже сейчас, а если вырастет что-то другое, сразу вернуть.
    /// </summary>
    void Adopt(HWND window)
    {
        if (_newborns.Exists(its => its.Veil.Window == window)) return;
        Log.Write("окошки", $"новое окно, ещё без размера");
        var veil = new Veil(window);
        veil.Hide();
        double now = Clock.Now;
        _newborns.Add(new(veil, now));
        _grow.Due = now + GrowStep;
    }

    void Grow(double now)
    {
        foreach (var its in _newborns.ToArray())
        {
            var window = its.Veil.Window;
            var kind = KindOf(window);
            if (kind == Kind.Toast)
            {
                Take(its.Veil);
                continue;
            }
            if (kind == Kind.Other) its.GrownAt = Math.Min(its.GrownAt, now);
            if (IsShown(window) && (kind == Kind.Newborn ? now < its.At + GrowTime : IsRescaling(window) && now < its.GrownAt + SettleTime)) continue;
            Log.Write("окошки", $"это не окошко: {Describe(window)}");
            _newborns.Remove(its);
            its.Veil.Return();
        }
        if (_newborns.Count > 0) _grow.Due = now + GrowStep;
    }

    void Appear()
    {
        double now = Clock.Now;
        bool isKnown = now < _knownUntil;
        _cameAt = DateTime.UtcNow;
        if (_isExplained || now > _appearedAt + Duration) UnexplainedSince = now;
        (_appearedAt, _isExplained) = (now, isKnown);
        if (Log.IsOn) Log.Write("окошки", $"на экране; спрятано заранее: {_toast!.IsInvisible}, остров о нём знает: {isKnown}");
        _toast!.Hide();
        (_restore.Due, _await.Due, _guard.Due, _height) = (Never, now + Duration + Patience, now + GuardStep, 0);
        _doubt.Due = isKnown && IsAbout(_vouchedFor) ? Never : now + AnswerTime;
        Appeared?.Invoke();
    }

    void Guard(double now)
    {
        if (!IsOnScreen) return;
        if (!_toast!.IsInvisible)
        {
            Log.Write("окошки", $"прежний вид окошку вернул кто-то другой, прячем снова");
            _toast.Hide();
        }
        // Рядом с напоминанием, которое висит часами, может выйти и то, о чём Windows не скажет. Выходя, окошко растёт, и первую секунду высота ещё не та.
        RECT place;
        if (now > _appearedAt + 1 && PInvoke.GetWindowRect(_toast!.Window, &place) && place.bottom - place.top is var height && height != _height)
        {
            if (_height != 0) _await.Due = Math.Min(_await.Due, now + CheckDelay / 4);
            _height = height;
        }
        _guard.Due = now + Math.Clamp((now - _appearedAt) / 50, GuardStep, 1); // напоминание может стоять и часами
    }

    void ShowAgain()
    {
        if (!IsOnScreen) _toast?.Prepare(); // а если окошко ещё стоит, вернём, когда уйдёт
    }

    /// <summary>Отдаёт окошки Windows.</summary>
    void Leave()
    {
        NotificationSignal.Raised -= OnSignal;
        if (!_hook.IsNull) PInvoke.UnhookWinEvent(_hook);
        (_hook, _restore.Due, _await.Due, _doubt.Due, _grow.Due, _guard.Due) = (default, Never, Never, Never, Never, Never);
        foreach (var veil in Veils) veil.Return();
        (_former, _toast) = (_toast ?? _former, null);
        _newborns.Clear();
    }

    Veil[] Veils => [.. _newborns.Select(its => its.Veil), .. _toast is { } toast ? [toast] : Array.Empty<Veil>()];

    /// <summary>Последнее, что остров делает перед падением: иначе окошки остались бы невидимыми. Видны они сразу, а пропускают ли щелчки, зависит от чужого процесса: Windows могла его и усыпить.</summary>
    public static void Restore()
    {
        if (s_instance is not { } self) return;
        foreach (var veil in self.Veils) veil.Return();
        foreach (var veil in self.Veils) veil.Wait(400);
    }

    /// <summary>Столько секунд обычное окошко проводит на экране вместе с выходом и уходом.</summary>
    public static double Lifetime => Duration + 1.6;

    /// <summary>Сколько секунд Windows держит уведомление на экране; это настраивают в её параметрах.</summary>
    static double Duration
    {
        get
        {
            uint seconds = 0;
            return PInvoke.SystemParametersInfo(SYSTEM_PARAMETERS_INFO_ACTION.SPI_GETMESSAGEDURATION, 0, &seconds, 0) && seconds > 0 ? seconds : 5;
        }
    }

    /// <summary>Видно ли сейчас хоть одно окошко, пусть и прозрачное.</summary>
    public static bool IsAnyOnScreen => Find() is { IsNull: false } window && IsShown(window);

    public static HWND Find() => Find(Kind.Toast);

    static HWND Find(Kind kind)
    {
        HWND window = default;
        while (true)
        {
            window = PInvoke.FindWindowEx(default, window, ClassName, null);
            if (window.IsNull || KindOf(window) == kind) return window;
        }
    }

    static Kind KindOf(HWND window)
    {
        RECT place;
        if (!PInvoke.GetWindowRect(window, &place)) return Kind.Other;
        bool isToast = MathF.Abs((place.right - place.left) * 96f / PInvoke.GetDpiForWindow(window) - Width) <= 4;
        if (!isToast && place.right > place.left) return Kind.Other;
        const int length = 64; // без размера бывают и служебные окна, и не только у этого процесса
        char* name = stackalloc char[length];
        if (!new ReadOnlySpan<char>(name, PInvoke.GetClassName(window, name, length)).SequenceEqual(ClassName)) return Kind.Other;
        return WindowOwner.PathOf(window)?.EndsWith(Host, StringComparison.OrdinalIgnoreCase) != true ? Kind.Other : isToast ? Kind.Toast : Kind.Newborn;
    }

    /// <summary>Масштабы, которые предлагает сама Windows.</summary>
    static ReadOnlySpan<float> Scales => [1, 1.25f, 1.5f, 1.75f, 2, 2.25f, 2.5f, 3, 3.5f, 4, 4.5f, 5];

    /// <summary>Ширина как у окошка, но при другом масштабе: у окна она уже новая, а масштаб ещё прежний, или наоборот.</summary>
    static bool IsRescaling(HWND window)
    {
        RECT place;
        if (!PInvoke.GetWindowRect(window, &place)) return false;
        foreach (float scale in Scales)
            if (MathF.Abs(place.right - place.left - Width * scale) <= 4) return true;
        return false;
    }

    static string Describe(HWND window)
    {
        RECT place;
        PInvoke.GetWindowRect(window, &place);
        return $"{(nint)window.Value:x}, {place.right - place.left}×{place.bottom - place.top} при {PInvoke.GetDpiForWindow(window)} точках на дюйм, на экране: {IsShown(window)}";
    }

    /// <summary>Похожие окна: в другой Windows уведомления может рисовать другое.</summary>
    static IEnumerable<string> Candidates()
    {
        var found = new List<string>();
        for (HWND window = default; found.Count < 20 && (window = PInvoke.FindWindowEx(default, window, ClassName, null)) is { IsNull: false };) found.Add(Describe(window));
        return found;
    }

    /// <summary>Не скрыто ли окно самой Windows: так она прячет уснувшие программы и то, что на другом рабочем столе.</summary>
    public static bool IsShown(HWND window)
    {
        uint cloaked = 0;
        return PInvoke.DwmGetWindowAttribute(window, DWMWINDOWATTRIBUTE.DWMWA_CLOAKED, &cloaked, sizeof(uint)).Succeeded && cloaked == 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    static void OnWinEvent(HWINEVENTHOOK hook, uint type, HWND window, int objectId, int childId, uint thread, uint time)
    {
        if (s_instance is not { _isHiding: true } self || objectId != (int)OBJECT_IDENTIFIER.OBJID_WINDOW) return;
        if (self._toast is { } toast && window == toast.Window)
        {
            if (type == PInvoke.EVENT_OBJECT_UNCLOAKED) self.Appear();
            else
            {
                Log.Write("окошки", $"ушло с экрана");
                self._leftAt = DateTime.UtcNow;
                (self._restore.Due, self._await.Due, self._doubt.Due) = (Clock.Now + Quiet, Never, Never);
                if (self._knownUntil > self._appearedAt) self._knownUntil += Math.Max(0, Clock.Now - self._appearedAt - Duration - Patience); // задержалось и задержало остальных
                self.Gone?.Invoke();
            }
        }
        else if (type == PInvoke.EVENT_OBJECT_UNCLOAKED)
        {
            var kind = KindOf(window);
            if (kind == Kind.Toast) self.Take(self.VeilOf(window));
            else if (kind == Kind.Newborn && (self._toast is not { } known || !PInvoke.IsWindow(known.Window))) self.Adopt(window); // пока окошко живо, новое окно — точно не оно, а, например, центр уведомлений
        }
    }

    public void Dispose()
    {
        var veils = Veils;
        IsHiding = false;
        foreach (var veil in veils) veil.Wait(500); // дольше ждать нельзя: Windows могла усыпить процесс с этим окном
        s_instance = null;
    }
}
