using System.Numerics;
using Island.Core.Keys;
using Island.Rendering;
using Island.Shell;
using Island.Views;

namespace Island.Preferences;

/// <summary>Какие клавиши что делают. Щелчок по строке начинает запись, и следующее нажатое сочетание достаётся ей.</summary>
sealed class KeysPage : PreferencePage
{
    const double NoteTime = 4;
    /// <summary>Просьбу отдать клавиши остров выполняет не мгновенно: неудавшиеся сочетания пробуют ещё раз.</summary>
    const double FirstCheck = 0.06, NextCheck = 0.15;
    const int Checks = 3;
    const float CapsWidth = 240, ButtonHeight = 34;

    readonly Desk _desk;
    readonly KeyRecorder _recorder;
    readonly List<Line> _lines = [];
    readonly Button _reset;
    readonly Stop _resetStop;
    readonly float _linesEnd;
    Line? _recording;
    KeyModifiers _held;
    bool _areKeysFree; // остров отдал свои сочетания
    double _checkAt = Never;
    int _checksLeft;

    sealed class Line(ActionInfo info, Row row, KeyCaps caps)
    {
        public ActionInfo Info => info;
        public Row Row => row;
        public KeyCaps Caps => caps;
        public string Note = "";
        public bool IsAlarming; // отказ, а не просто сообщение
        public double NoteUntil;
        public bool IsBroken; // сочетание держит другая программа
    }

    public KeysPage(Painter painter, Vector2 position, Vector2 size, Desk desk) : base(painter, position, size)
    {
        (_desk, _recorder) = (desk, new(desk.Window.Hwnd));
        foreach (var actions in ActionInfo.All.GroupBy(info => info.Group))
        {
            var group = AddGroup(ActionInfo.NameOf(actions.Key));
            foreach (var info in actions)
            {
                Line line = null!;
                var row = AddRow(group, RowHeight, 200, () => Toggle(line));
                var caps = new KeyCaps(painter, Room - Row.Inset, RowHeight / 2, CapsWidth);
                foreach (var visual in caps.Visuals) row.Put(visual);
                row.LitChanged = isLit => caps.IsLit = isLit;
                _lines.Add(line = new(info, row, caps));
            }
        }
        _linesEnd = End;

        string name = L("Вернуть исходные", "Restore defaults");
        var button = new Vector2(painter.Measure(name, TextStyle.Strong) + 36, ButtonHeight);
        var corner = new Vector2(MathF.Round((size.X - button.X) / 2), End + 22);
        _reset = Put(new Button(painter, corner, button, TextStyle.Strong, ButtonLook.Soft, Reset));
        _reset.Set(name);
        _resetStop = AddStop(new(corner - new Vector2(4), button + new Vector2(8), ButtonHeight / 2 + 4, Reset));
    }

    public override void Open()
    {
        base.Open();
        StartCheck();
    }

    public override void Close()
    {
        Cancel();
        _recorder.Abort();
        _checkAt = Never;
        TakeKeys();
    }

    public override void Deactivate()
    {
        Cancel();
        _recorder.Abort();
    }

    public override void Focus(Stop? stop)
    {
        if (stop != _recording?.Row.Stop) Cancel();
    }

    // ---- Клавиши острова ----

    void FreeKeys()
    {
        if (!_areKeysFree) Signals.Send(Signal.ReleaseKeys);
        _areKeysFree = true;
    }

    void TakeKeys()
    {
        if (_areKeysFree) Signals.Send(Signal.TakeKeys);
        _areKeysFree = false;
    }

    /// <summary>Ищет сочетания, которые Windows острову не отдаст.</summary>
    void StartCheck()
    {
        FreeKeys();
        (_checkAt, _checksLeft) = (Core.Clock.Now + FirstCheck, Checks);
    }

    void Check(double now)
    {
        var keys = _desk.Settings.Keys;
        Line[] broken = [.. _lines.Where(line => keys[line.Info.Action] is { } combo && !_desk.Window.CanRegister(combo))];
        if (broken.Length > 0 && --_checksLeft > 0)
        {
            _checkAt = now + NextCheck;
            return;
        }
        _checkAt = Never;
        foreach (var line in _lines) line.IsBroken = broken.Contains(line);
        TakeKeys();
    }

    // ---- Запись ----

    void Toggle(Line line)
    {
        bool isStarting = _recording != line;
        Cancel();
        if (!isStarting) return;
        _checkAt = Never;
        FreeKeys();
        (_recording, _held, line.Note) = (line, KeyModifiers.None, "");
        line.Row.IsMarked = true;
        _recorder.Start();
    }

    void Cancel()
    {
        if (_recording is null) return;
        _recording.Row.IsMarked = false;
        _recording = null;
        _recorder.Stop();
        TakeKeys();
    }

    /// <param name="key">0, если изменилось только то, что держат.</param>
    public void Record(int key, KeyModifiers modifiers)
    {
        if (_recording is not { } line) return;
        _held = modifiers;
        if (key == 0) return;
        const int back = 0x08, escape = 0x1B, delete = 0x2E;
        var combo = new KeyCombo(modifiers, key);
        if (modifiers == KeyModifiers.None && key == escape) Cancel();
        else if (modifiers == KeyModifiers.None && key is back or delete) Assign(line, null);
        else if (!combo.IsUsable) Say(line, (modifiers & ~KeyModifiers.Shift) == 0 ? L("Добавьте Ctrl, Alt или Win", "Add Ctrl, Alt or Win") : L("Эта клавиша не подходит", "This key won't do"), isAlarming: true);
        else Assign(line, combo);
    }

    void Assign(Line line, KeyCombo? combo)
    {
        var keys = _desk.Settings.Keys;
        var owner = combo is { } its ? keys.OwnerOf(its) : null;
        bool isBusy = combo is { } wanted && owner is null && !_desk.Window.CanRegister(wanted);
        if (isBusy) Say(line, L("Занято Windows или другой программой", "Taken by Windows or another app"), isAlarming: true);
        else if (combo != keys[line.Info.Action])
        {
            _desk.Settings.Keys = keys.With(line.Info.Action, combo);
            Desk.Tell();
            line.IsBroken = false;
            if (owner is { } other)
            {
                var robbed = _lines.Find(its => its.Info.Action == other)!;
                (line.IsBroken, robbed.IsBroken) = (robbed.IsBroken, false);
                Say(line, L($"Забрано у „{robbed.Info.Name}“", $"Taken from “{robbed.Info.Name}”"), isAlarming: false);
            }
        }
        Cancel();
    }

    void Reset()
    {
        Cancel();
        _desk.Settings.Keys = KeyBindings.Default;
        foreach (var line in _lines) (line.Note, line.IsBroken) = ("", false);
        Desk.Tell();
        StartCheck();
    }

    static void Say(Line line, string note, bool isAlarming) => (line.Note, line.IsAlarming, line.NoteUntil) = (note, isAlarming, Core.Clock.Now + NoteTime);

    // ---- Картинка ----

    public override double Update(double now)
    {
        if (_checkAt <= now) Check(now);
        double next = _checkAt;
        var keys = _desk.Settings.Keys;
        foreach (var line in _lines)
        {
            if (line.Note.Length > 0 && line.NoteUntil <= now) line.Note = "";
            bool isRecording = line == _recording;
            string name = line.Info.Name;
            if (line.Note.Length > 0)
            {
                line.Row.Set(name, line.Note, line.IsAlarming ? Palette.Red : Tones.Quiet);
                next = Math.Min(next, line.NoteUntil);
            }
            else if (isRecording) line.Row.Set(name, L("Esc — отмена, Backspace — без клавиш", "Esc cancels, Backspace clears"));
            else if (line.IsBroken) line.Row.Set(name, L("Не работает: занято другой программой", "Not working: taken by another app"), Palette.Red);
            else line.Row.Set(name);

            if (isRecording && _held == KeyModifiers.None) line.Caps.Say(L("Нажмите сочетание", "Press a shortcut"), isQuiet: false);
            else if (isRecording) line.Caps.Set([.. new KeyCombo(_held, 0).Labels.SkipLast(1)]); // последней стоит сама клавиша, а её ещё нет
            else if (keys[line.Info.Action] is { } combo) line.Caps.Set(combo.Labels);
            else line.Caps.Say(L("Не назначено", "Not set"), isQuiet: true);
        }
        bool canReset = keys.Write().Length > 0;
        _reset.Show(canReset);
        _resetStop.IsShown = canReset;
        float end = canReset ? _linesEnd + 22 + ButtonHeight : _linesEnd;
        if (end != End)
        {
            End = end;
            Scroll(0); // страница стала короче или длиннее, а прокручена по-прежнему
        }
        return next;
    }
}
