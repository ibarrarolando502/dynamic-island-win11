using System.Drawing;
using System.Numerics;
using Island.Core;
using Island.Core.Dock;
using Island.Rendering;
using Island.Services;
using Island.Shell;
using Island.Views;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Island.Dock;

/// <summary>Страница, на которой бывает строка ввода: пока в ней печатают, карточка ждёт, даже если курсор ушёл.</summary>
/// <param name="keyboard">true — взять клавиатуру, false — вернуть; отвечает, у карточки ли она теперь.</param>
abstract class TypingSheet(Painter painter, DockHost host, Func<bool, bool> keyboard) : QuickSheet(painter)
{
    protected DockHost Host { get; } = host;
    protected DockServices Services => Host.Services;
    /// <summary>Строка ввода, если она сейчас есть.</summary>
    protected EntryStrip? Entry { get; private set; }
    bool _isNew; // она только что появилась, и клавиатуру ещё не брала

    public sealed override bool IsTyping => Entry?.IsTyping == true;
    public override bool KeepsOpen => IsTyping;

    /// <param name="act">Слово справа от строки: что сделать с набранным.</param>
    /// <param name="isSecret">Вместо букв точки, и рядом глаз, который их показывает.</param>
    protected EntryStrip PutEntry(string key, string act, bool isSecret, Action<string> submit)
    {
        var strip = Put("entry " + key, () => new EntryStrip(Painter, act, isSecret, keyboard, text => Clipboard.WriteText(Host.Window, text), Host.Refresh, submit));
        if (strip == Entry) return strip;
        Entry?.Forget();
        (Entry, _isNew) = (strip, true);
        return strip;
    }

    /// <summary>Клавиатуру берут, когда страница уже составлена: у прежнего хозяина её отнимает сама Windows, и по дороге всё обновляется ещё раз.</summary>
    protected override bool Settled()
    {
        if (!_isNew || Entry is not { } entry) return false;
        _isNew = false;
        entry.Start();
        return true;
    }

    /// <summary>Строка ввода больше не нужна, и клавиатура возвращается тому, у кого её взяли.</summary>
    protected void EndEntry()
    {
        Entry?.Forget();
        Entry = null;
    }

    public override void Type(char letter) => Entry?.Type(letter);

    public override bool Press(VIRTUAL_KEY key)
    {
        if (!IsTyping) return false;
        if (key == VIRTUAL_KEY.VK_ESCAPE) Cancel();
        else Entry!.Press(key);
        return true;
    }

    /// <summary>Нажали Escape, пока печатали.</summary>
    protected abstract void Cancel();

    public override void LoseKeyboard() => Entry?.Stop();
    public override void Close() => EndEntry();
}

/// <summary>Строка ввода под той, к которой относится: пароль сети или код устройства. Рядом слово, которое отправляет набранное; то же делает Enter.</summary>
sealed class EntryStrip : Strip
{
    const float Tall = 42, FieldTop = 3, FieldHeight = 32, EyeRoom = 26, Gap = 16;

    readonly TextEditor _text = new();
    readonly TextField _field;
    readonly GlyphButton? _eye;
    readonly Word _act;
    readonly string _word;
    readonly Action<string> _submit;

    public EntryStrip(Painter painter, string act, bool isSecret, Func<bool, bool> keyboard, Func<string, bool> copy, Action refresh, Action<string> submit) : base(painter, Tall)
    {
        (_word, _submit) = (act, submit);
        const float middle = FieldTop + FieldHeight / 2;
        _act = Add(new Word(painter, QuickSheet.End, middle + 1, isRight: true, Submit));
        _act.Set(act, Glass.Idle, isEnabled: false);
        float right = QuickSheet.End - _act.Width - Gap;
        _field = new(painter, new(QuickSheet.TextLeft, FieldTop), new(right - QuickSheet.TextLeft - (isSecret ? EyeRoom : 0), FieldHeight), _text, keyboard, copy, refresh) { IsSecret = isSecret, HintColor = Glass.Quiet };
        if (isSecret)
        {
            _eye = Add(new GlyphButton(painter, new(right - EyeRoom / 2 + 4, middle), new(EyeRoom, FieldHeight), 14, () =>
            {
                _field.IsSecret = !_field.IsSecret;
                refresh();
            }));
        }
        Add(_field);
        float line = MathF.Max(1, MathF.Floor(painter.Scale)) / painter.Scale;
        Add(painter.CreateSprite(painter.Compositor.CreateColorBrush(Palette.Fill), new(QuickSheet.TextLeft, FieldTop + FieldHeight), new(right - QuickSheet.TextLeft, line)));
    }

    public string Text => _text.Text;
    public bool IsTyping => _field.IsTyping;

    /// <param name="hint">Что написано в пустой строке.</param>
    /// <param name="isReady">Набранное похоже на правду, и его можно отправить.</param>
    /// <returns>Когда курсору пора мигнуть.</returns>
    public double Set(string hint, bool isReady, double now)
    {
        _act.Set(_word, isReady ? Palette.Ink : Glass.Idle, isReady);
        _eye?.Set(_field.IsSecret ? Icons.Eye : Icons.EyeOff, Glass.Quiet);
        return _field.Update(now, hint, []);
    }

    public void Start() => _field.SetTyping(true);
    public void Stop() => _field.SetTyping(false);
    public void Clear() => _text.Forget();

    /// <summary>Пароль не остаётся ни в строке, ни в том, что можно вернуть.</summary>
    public void Forget()
    {
        Stop();
        Clear();
    }

    public void Type(char letter) => _field.Type(letter);

    public void Press(VIRTUAL_KEY key)
    {
        if (key == VIRTUAL_KEY.VK_RETURN) Submit();
        else _field.Press(key);
    }

    void Submit()
    {
        if (_act.IsEnabled) _submit(Text);
    }
}

/// <summary>
/// Сети Wi-Fi. Щелчок по незнакомой раскрывает под ней строку пароля, по знакомой — подключает сразу, а у той, к которой подключены, открывает слова: отключиться или забыть.
/// </summary>
sealed class WifiCard : TypingSheet
{
    const float WordsHeight = 34, EntryHeight = 42;

    readonly float _room;
    readonly Action _back;
    readonly Action<Action> _leave;
    readonly Thumb _thumb;
    IReadOnlyList<WifiNetwork> _items = [];
    string? _open; // под какой сетью раскрыто
    WifiNetwork? _held; // какой её видели в последний раз
    int _heldAt;
    bool _isEntry; // раскрыт пароль, а не слова
    bool _wasKnown; // знакомой ли была сеть, к которой подключаются: новую Windows на время попытки запоминает тоже
    WifiAttempt? _seen; // какой попытку видели в прошлый раз
    int _first, _rows;

    /// <param name="room">Выше этого карточке быть нельзя.</param>
    /// <param name="leave">Закрывает карточку и делает то, что просили.</param>
    public WifiCard(Painter painter, DockHost host, float room, Action back, Action<Action> leave, Func<bool, bool> keyboard) : base(painter, host, keyboard)
    {
        (_room, _back, _leave) = (room, back, leave);
        Add((_thumb = new(painter)).Visual);
    }

    IWifiService Wifi => Services.Wifi;

    /// <summary>Пароль набрали и отправили: чем это кончится, человек ещё смотрит.</summary>
    public override bool KeepsOpen => base.KeepsOpen || _isEntry && _open is not null && Wifi.Attempt is { Trouble: null };

    protected override double Compose(double now)
    {
        double next = Never;
        var radio = Services.Radios.StatusOf(RadioKind.Wifi);
        PutHead("Wi-Fi", _back, () => Services.Radios.Toggle(RadioKind.Wifi)).Set(radio.IsBusy ? "" : radio.IsOn ? L("Выключить", "Turn off") : L("Включить", "Turn on"));
        _thumb.Show(null, 0, 0, 0, 0);
        if (!radio.IsOn || radio.IsBusy)
        {
            Fold();
            (_items, _rows) = ([], 0);
            PutNote(!radio.IsBusy ? L("Wi-Fi выключен", "Wi-Fi is off") : radio.IsOn ? L("Включается…", "Turning on…") : L("Выключается…", "Turning off…"));
            return next;
        }

        _items = Wifi.Items;
        Notice(Wifi.Attempt);
        var items = _items = Networks();
        if (items.Count == 0 && Wifi.CanLook) PutNote(Wifi.IsReady ? L("Сетей рядом не слышно", "No networks nearby") : L("Ищу сети…", "Looking for networks…"));

        const float line = 17;
        string why = L("Какие сети рядом, Windows говорит только программам с доступом к местоположению, а он выключен", "Windows names nearby networks only to apps that may use your location, and that is off");
        float below = (_open is null ? 0 : _isEntry ? EntryHeight : WordsHeight) + (Wifi.CanLook ? 0 : line + NoteStrip.TallOf(Painter, why) + WordsHeight);
        _rows = Math.Min(items.Count, Math.Max(2, (int)(RoomLeft(_room, below) / RowHeight)));
        ScrollTo(_first);
        float top = RoomTaken;
        foreach (var its in items.Skip(_first).Take(_rows))
        {
            PutRow(its.Id, () => Click(its.Id)).Set(LookOf(its));
            if (its.Id != _open) continue;
            if (_isEntry) next = Math.Min(next, ComposeEntry(its, now));
            else PutWords($"{its.Id} {its.IsConnected}", WordsHeight, (L("Забыть", "Forget"), () => Do(its.Id, Wifi.Forget)), its.IsConnected ? (L("Отключиться", "Disconnect"), () => Do(its.Id, _ => Wifi.Disconnect())) : (L("Подключиться", "Connect"), () => Do(its.Id, network => Connect(network, null))));
        }
        _thumb.Show(items.Count > _rows ? top : null, RoomTaken - top, _first, _rows, items.Count);

        if (Wifi.CanLook) return next;
        if (items.Count > 0) PutLine("look");
        PutNote(why);
        PutWords("look", WordsHeight, (L("Список Windows", "Windows list"), () => _leave(Services.Actions.OpenNetworks)), (L("Включить доступ", "Turn it on"), () => _leave(Wifi.AskToLook)));
        return next;
    }

    double ComposeEntry(WifiNetwork its, double now)
    {
        var entry = PutEntry(its.Id, L("Подключить", "Connect"), isSecret: true, password =>
        {
            if (Find(its.Id) is { } network) Connect(network, password);
        });
        bool isTrying = Wifi.Attempt is { Trouble: null };
        return entry.Set(L("Пароль", "Password"), !isTrying && WifiList.IsPassword(entry.Text), now);
    }

    RowLook LookOf(WifiNetwork its)
    {
        bool isTried = Wifi.Attempt?.Id == its.Id, isTrying = isTried && Wifi.Attempt!.Value.Trouble is null;
        string detail = isTrying ? L("подключается…", "connecting…")
            : isTried ? Wifi.Attempt!.Value.Trouble switch { WifiTrouble.Password => L("пароль не подошёл", "wrong password"), WifiTrouble.Silence => L("не отвечает", "not responding"), _ => L("не вышло", "couldn't connect") }
            : _open == its.Id && _isEntry && Entry?.Text.Any(letter => letter > '~') == true ? L("пароль пишут латиницей", "use Latin letters")
            : its.IsConnected ? L("подключено", "connected")
            : its.IsKnown ? Wifi.CanLook ? L("сохранена", "saved") : ""
            : its.Lock switch { WifiLock.Open => L("без пароля", "open"), WifiLock.Windows => L("через параметры Windows", "via Windows settings"), _ => "" };
        var mark = its.IsConnected ? RowMark.Check : its.Lock == WifiLock.Open || its.Bars == 0 ? RowMark.None : RowMark.Lock;
        return new(Icons.Wireless(its.Bars == 0 ? 4 : its.Bars), its.Name, detail, its.IsConnected || isTrying || its.Id == _open, mark, IsBusy: isTrying, Under: its.Bars is > 0 and < 4 ? Icons.Wireless(4) : "", IsUrgent: isTried || its.Id == _open);
    }

    WifiNetwork? Find(string? id) => _items.FirstOrDefault(its => its.Id == id);

    /// <summary>
    /// Слабая сеть из ответа Windows то пропадает, то возвращается. Пока к ней набирают пароль или подключаются, строка её остаётся: иначе клавиатура вернулась бы прежнему окну, и остаток пароля ушёл бы туда.
    /// </summary>
    IReadOnlyList<WifiNetwork> Networks()
    {
        var items = Wifi.Items;
        if (_open is null) return items;
        int at = items.TakeWhile(its => its.Id != _open).Count();
        if (at < items.Count)
        {
            (_held, _heldAt) = (items[at], at);
            if (_isEntry ? items[at].IsConnected : !items[at].IsConnected && !items[at].IsKnown) Fold(); // подключилась сама, и пароль больше не нужен; или её уже забыли, и слова тоже ни к чему
            return items;
        }
        if (_isEntry && _held is { } held)
        {
            at = Math.Min(_heldAt, items.Count);
            return [.. items.Take(at), held with { Bars = 1 }, .. items.Skip(at)];
        }
        Fold();
        return items;
    }

    void Fold()
    {
        if (_isEntry) EndEntry();
        (_open, _isEntry) = (null, false);
    }

    void Unfold(string id, bool isEntry)
    {
        Fold();
        (_open, _isEntry) = (id, isEntry);
    }

    /// <summary>Попытка кончилась: подошедший пароль больше не нужен, а неподошедший спрашивают снова.</summary>
    void Notice(WifiAttempt? attempt)
    {
        if (attempt == _seen) return;
        var before = _seen;
        _seen = attempt;
        if (attempt is null)
        {
            if (before is { Trouble: null }) Fold();
        }
        else if (attempt is { Trouble: { } trouble } its)
        {
            if (_open == its.Id && _isEntry)
            {
                if (trouble == WifiTrouble.Password) Entry?.Clear();
            }
            else if (Find(its.Id) is not { } network) return;
            else if (trouble == WifiTrouble.Password && network.Lock == WifiLock.Password && Wifi.CanLook) Unfold(its.Id, isEntry: true); // без разрешения Windows не скажет, чем сеть защищена, и новый пароль не записать
            else if (network.IsKnown && _wasKnown) Unfold(its.Id, isEntry: false); // может, её давно нет: тогда её и забывают
        }
    }

    void Click(string id)
    {
        if (Find(id) is not { } its || Wifi.Attempt is { Trouble: null }) return;
        bool isOpen = _open == id, wasEntry = _isEntry;
        Fold();
        Wifi.Forgive();
        if (isOpen && wasEntry) return; // строку пароля свернули
        if (its.IsConnected)
        {
            if (!isOpen) Unfold(id, isEntry: false);
        }
        else if (isOpen) return;
        else if (its.IsKnown || its.Lock == WifiLock.Open) Connect(its, null);
        else if (its.Lock == WifiLock.Windows) _leave(() => Services.Actions.OpenWindowsSettings("network-wifi"));
        else Unfold(id, isEntry: true);
    }

    /// <summary>Правый щелчок по знакомой сети: её можно и забыть, не подключаясь.</summary>
    public override void Click(Control control, MouseButton button, Point point)
    {
        if (button != MouseButton.Right || Wifi.Attempt is { Trouble: null } || _items.FirstOrDefault(its => IsRow(control, its.Id)) is not { IsKnown: true } its) return;
        bool isOpen = _open == its.Id && !_isEntry;
        Fold();
        if (!isOpen) Unfold(its.Id, isEntry: false);
    }

    void Connect(WifiNetwork its, string? password)
    {
        _wasKnown = its.IsKnown;
        Wifi.Connect(its, password);
    }

    /// <param name="id">Под чьей строкой стояло слово.</param>
    void Do(string id, Action<WifiNetwork> act)
    {
        var its = Find(id);
        Fold();
        Wifi.Forgive();
        if (its is not null) act(its);
    }

    protected override void Cancel()
    {
        Wifi.Forgive();
        Fold();
    }

    /// <summary>Длинный список листает колесо. Если он весь на виду, оно, как и везде, меняет громкость.</summary>
    public override bool Scroll(int steps, Vector2 point)
    {
        if (_items.Count <= _rows || IsPressed) return false;
        ScrollTo(_first + steps);
        return true;
    }

    /// <summary>Раскрытая строка за край не уходит: в ней печатают.</summary>
    void ScrollTo(int first)
    {
        _first = Math.Clamp(first, 0, Math.Max(0, _items.Count - _rows));
        if (_open is null) return;
        int at = _items.TakeWhile(its => its.Id != _open).Count();
        if (at < _items.Count) _first = Math.Clamp(_first, Math.Max(0, at - _rows + 1), at);
    }
}
