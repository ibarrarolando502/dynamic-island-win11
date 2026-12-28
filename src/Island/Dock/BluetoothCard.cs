using System.Drawing;
using System.Numerics;
using Island.Core;
using Island.Core.Dock;
using Island.Interop;
using Island.Rendering;
using Island.Views;

namespace Island.Dock;

/// <summary>
/// Свои устройства Bluetooth. Наушники и колонки щелчок подключает, у подключённого открывает слова: отключить или удалить. Мышь, клавиатура и геймпад подключаются сами, когда их включают.
/// </summary>
sealed class BluetoothCard : QuickSheet
{
    const float WordsHeight = 34, FootHeight = 34;

    readonly DockHost _host;
    readonly float _room;
    readonly Action _back, _add;
    readonly Thumb _thumb;
    string? _open;
    string? _tried, _silent; // кого подключают по щелчку и кто на это не ответил
    int _first, _rows, _count;

    /// <param name="room">Выше этого карточке быть нельзя.</param>
    /// <param name="add">Открывает поиск новых устройств.</param>
    public BluetoothCard(Painter painter, DockHost host, float room, Action back, Action add) : base(painter)
    {
        (_host, _room, _back, _add) = (host, room, back, add);
        Add((_thumb = new(painter)).Visual);
    }

    DockServices Services => _host.Services;
    IBluetoothService Bluetooth => Services.Bluetooth;

    public static string IconOf(GadgetKind kind) => kind switch
    {
        GadgetKind.Headphones => Icons.Headphones,
        GadgetKind.Speaker => Icons.Speakers,
        GadgetKind.Mouse => Icons.Mouse,
        GadgetKind.Keyboard => Icons.Keyboard,
        GadgetKind.Gamepad => Icons.Gamepad,
        GadgetKind.Phone => Icons.Phone,
        GadgetKind.Computer => Icons.Computer,
        GadgetKind.Watch => Icons.Watch,
        _ => Icons.Bluetooth,
    };

    protected override double Compose(double now)
    {
        var radio = Services.Radios.StatusOf(RadioKind.Bluetooth);
        PutHead("Bluetooth", _back, () => Services.Radios.Toggle(RadioKind.Bluetooth)).Set(radio.IsBusy ? "" : radio.IsOn ? L("Выключить", "Turn off") : L("Включить", "Turn on"));
        _thumb.Show(null, 0, 0, 0, 0);
        if (!radio.IsOn || radio.IsBusy)
        {
            (_open, _tried, _silent, _rows, _count) = (null, null, null, 0, 0);
            PutNote(!radio.IsBusy ? L("Bluetooth выключен", "Bluetooth is off") : radio.IsOn ? L("Включается…", "Turning on…") : L("Выключается…", "Turning off…"));
            return Never;
        }

        var items = Bluetooth.Items;
        if (_open is not null && !items.Any(its => its.Id == _open)) _open = null;
        if (items.FirstOrDefault(its => its.Id == _tried) is { IsBusy: false } tried)
        {
            // Не ответило: может быть, выключено, а может, его давно нет. Тогда его и удаляют.
            if (!tried.IsConnected)
            {
                _silent = _tried;
                if (!IsPressed) _open ??= _tried; // под другой строкой слова уже открыты, и к ним, может быть, тянутся
            }
            _tried = null;
        }
        if (items.Any(its => its.Id == _silent && its.IsConnected)) _silent = null;
        if (items.Count == 0 && Bluetooth.IsReady) PutNote(L("Своих устройств пока нет", "No devices yet"));
        _rows = Math.Min(items.Count, Math.Max(2, (int)(RoomLeft(_room, FootHeight + (_open is null ? 0 : WordsHeight)) / RowHeight)));
        _count = items.Count;
        ScrollTo(_first);
        float top = RoomTaken;
        foreach (var its in items.Skip(_first).Take(_rows))
        {
            PutRow(its.Id, () => Click(its.Id)).Set(LookOf(its));
            if (its.Id == _open) PutWords($"{its.Id} {its.IsConnected}", WordsHeight, [(L("Удалить", "Remove"), () => Do(its.Id, Bluetooth.Forget)), .. LinkOf(its)]);
        }
        _thumb.Show(items.Count > _rows ? top : null, RoomTaken - top, _first, _rows, items.Count);
        PutWords("foot", FootHeight, (L("Добавить устройство", "Add a device"), _add));
        return Never;
    }

    IEnumerable<(string, Action)> LinkOf(Gadget its)
    {
        if (its.IsConnected && its.CanDisconnect) yield return (L("Отключить", "Disconnect"), () => Do(its.Id, Bluetooth.Disconnect));
        else if (!its.IsConnected && its.CanConnect) yield return (L("Подключить", "Connect"), () => Do(its.Id, Connect));
    }

    RowLook LookOf(Gadget its)
    {
        string detail = its.IsBusy ? its.IsConnected ? L("отключается…", "disconnecting…") : L("подключается…", "connecting…")
            : its.IsConnected ? "" : its.Id == _silent ? L("не отвечает", "not responding")
            : its.Id == _open && !its.CanConnect ? L("подключится само", "connects by itself") : "";
        return new(IconOf(its.Kind), its.Name, detail, its.IsConnected || its.IsBusy || its.Id == _open, its.IsConnected ? RowMark.Check : RowMark.None, its.Battery is { } charge ? L($"{charge} %", $"{charge}%") : "", its.IsBusy, IsUrgent: true);
    }

    void Click(string id)
    {
        if (Bluetooth.Items.FirstOrDefault(its => its.Id == id) is not { IsBusy: false } its) return;
        bool isOpen = _open == id;
        _open = null;
        if (!its.IsConnected && its.CanConnect && !isOpen) Connect(its);
        else if (!isOpen) _open = id;
    }

    void Connect(Gadget its)
    {
        (_tried, _silent) = (its.Id, null);
        Bluetooth.Connect(its);
    }

    /// <summary>Правый щелчок: наушники можно и удалить, не подключаясь.</summary>
    public override void Click(Control control, MouseButton button, Point point)
    {
        if (button == MouseButton.Right && Bluetooth.Items.FirstOrDefault(its => IsRow(control, its.Id)) is { } its) _open = _open == its.Id ? null : its.Id;
    }

    /// <param name="id">Под чьей строкой стояло слово.</param>
    void Do(string id, Action<Gadget> act)
    {
        var its = Bluetooth.Items.FirstOrDefault(its => its.Id == id);
        _open = null;
        if (its is not null) act(its);
    }

    public override bool Scroll(int steps, Vector2 point)
    {
        if (_count <= _rows || IsPressed) return false;
        ScrollTo(_first + steps);
        return true;
    }

    /// <summary>Строка, под которой раскрыты слова, остаётся на виду.</summary>
    void ScrollTo(int first)
    {
        _first = Math.Clamp(first, 0, Math.Max(0, _count - _rows));
        int at = _open is null ? _count : Bluetooth.Items.TakeWhile(its => its.Id != _open).Count();
        if (at < _count) _first = Math.Clamp(_first, Math.Max(0, at - _rows + 1), at);
    }
}

/// <summary>Поиск новых устройств и знакомство с ними. Ищут, только пока эта страница открыта.</summary>
sealed class NewGadgetCard : TypingSheet
{
    const float WordsHeight = 34;

    readonly SynchronizationContext _ui = SynchronizationContext.Current!;
    readonly float _room;
    readonly Action _back;
    readonly Thumb _thumb;
    int _first, _rows, _count;
    bool _isDone;

    /// <param name="room">Выше этого карточке быть нельзя.</param>
    /// <param name="back">Возвращает к своим устройствам.</param>
    public NewGadgetCard(Painter painter, DockHost host, float room, Action back, Func<bool, bool> keyboard) : base(painter, host, keyboard)
    {
        (_room, _back) = (room, back);
        Add((_thumb = new(painter)).Visual);
    }

    IBluetoothService Bluetooth => Services.Bluetooth;

    /// <summary>Пока знакомятся, на устройстве ждут ответа, а руки человека на нём.</summary>
    public override bool KeepsOpen => base.KeepsOpen || Bluetooth.Pairing is { Stage: not (PairStage.Failed or PairStage.Done) };

    public override void Close()
    {
        _isDone = true; // возвращать уже некуда
        base.Close();
    }

    protected override double Compose(double now)
    {
        double next = Never;
        if (Services.Radios.StatusOf(RadioKind.Bluetooth) is { IsOn: false } or { IsBusy: true })
        {
            EndEntry();
            (_rows, _count) = (0, 0);
            _thumb.Show(null, 0, 0, 0, 0);
            PutHead(L("Новое устройство", "New device"), _back, () => { }).Set("");
            PutNote(L("Bluetooth выключен", "Bluetooth is off"));
            return next;
        }
        var (items, pairing) = (Bluetooth.Found, Bluetooth.Pairing);
        _count = items.Count;
        PutHead(L("Новое устройство", "New device"), _back, () => { }).Set(pairing is { Stage: not PairStage.Failed } ? "" : L("ищу…", "searching…"), isPressed: false);
        if (pairing is { Stage: PairStage.Done })
        {
            _ui.Post(_ => // оно теперь среди своих
            {
                if (!_isDone) _back();
            }, null);
        }
        if (pairing is not { Stage: PairStage.Enter }) EndEntry();

        float below = pairing?.Stage switch { PairStage.Compare or PairStage.Show => CodeStrip.Tall + WordsHeight, PairStage.Enter => 42, _ => 0 };
        _rows = Math.Min(items.Count, Math.Max(2, (int)(RoomLeft(_room, below) / RowHeight)));
        ScrollTo(_first);
        float top = RoomTaken;
        foreach (var its in items.Skip(_first).Take(_rows))
        {
            bool isHere = pairing?.Id == its.Id, isWaiting = isHere && pairing!.Value.Stage != PairStage.Failed;
            string detail = !isHere ? "" : pairing!.Value.Stage switch
            {
                PairStage.Failed => L("не вышло, попробуйте ещё раз", "didn't work, try again"),
                PairStage.Compare => L("сверьте код", "compare the code"),
                PairStage.Show => L("наберите на нём код", "type this code on it"),
                PairStage.Enter => L("нужен код", "needs a code"),
                _ => L("подключается…", "connecting…"),
            };
            PutRow(its.Id, () => Click(its.Id)).Set(new(BluetoothCard.IconOf(its.Kind), its.Name, detail, isWaiting, IsBusy: isWaiting && pairing!.Value.Stage == PairStage.Waiting, IsUrgent: true));
            if (!isHere) continue;
            switch (pairing!.Value.Stage)
            {
                case PairStage.Compare:
                    Put("code " + pairing.Value.Code, () => new CodeStrip(Painter, pairing.Value.Code));
                    PutWords("compare", WordsHeight, (L("Не совпадает", "Doesn't match"), () => Bluetooth.Answer(null)), (L("Совпадает", "It matches"), () => Bluetooth.Answer("")));
                    break;
                case PairStage.Show:
                    Put("code " + pairing.Value.Code, () => new CodeStrip(Painter, pairing.Value.Code));
                    break;
                case PairStage.Enter:
                    var entry = PutEntry(its.Id, L("Готово", "Done"), isSecret: false, code => Bluetooth.Answer(code));
                    next = Math.Min(next, entry.Set(L("Код, часто 0000", "Code, often 0000"), entry.Text.Length > 0, now));
                    break;
            }
        }
        _thumb.Show(items.Count > _rows ? top : null, RoomTaken - top, _first, _rows, items.Count);
        if (items.Count == 0) PutNote(L("Включите на устройстве режим подключения, и оно появится здесь", "Put the device in pairing mode and it will appear here"));
        return next;
    }

    void Click(string id)
    {
        if (Bluetooth.Found.FirstOrDefault(its => its.Id == id) is { } its) Bluetooth.Pair(its);
    }

    protected override void Cancel()
    {
        EndEntry();
        Bluetooth.Answer(null);
    }

    public override bool Scroll(int steps, Vector2 point)
    {
        if (_count <= _rows || IsPressed) return false;
        ScrollTo(_first + steps);
        return true;
    }

    /// <summary>То, с которым знакомятся, остаётся на виду.</summary>
    void ScrollTo(int first)
    {
        var items = Bluetooth.Found;
        _first = Math.Clamp(first, 0, Math.Max(0, items.Count - _rows));
        int at = Bluetooth.Pairing is { } pairing ? items.TakeWhile(its => its.Id != pairing.Id).Count() : items.Count;
        if (at < items.Count) _first = Math.Clamp(_first, Math.Max(0, at - _rows + 1), at);
    }
}

/// <summary>Код, который сверяют или набирают на устройстве. Крупный и тонкий, как время у таймера.</summary>
sealed class CodeStrip : Strip
{
    public const float Tall = 50;

    public CodeStrip(Painter painter, string code) : base(painter, Tall)
    {
        const float size = 34;
        var label = new TextLabel(painter, TextStyle.Counter(size, weight: 300), new(QuickSheet.TextLeft - 1, 2), new(QuickSheet.End - QuickSheet.TextLeft, Tall - 4));
        label.Set(code.Length == 6 ? $"{code[..3]} {code[3..]}" : code, Palette.Ink);
        Add(label.Visual);
    }
}
