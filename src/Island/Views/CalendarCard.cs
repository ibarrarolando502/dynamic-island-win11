using System.Numerics;
using Island.Core;
using Island.Core.Calendars;
using Island.Core.Phrases;
using Island.Interop;
using Island.Rendering;
using Island.Services;
using Island.Shell;
using Windows.UI.Composition;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Island.Views;

/// <summary>
/// Календарь, как на образцах concept/calendar.png и time.png: слева день и его события, справа вверху время, под ним месяц. Кнопок и полей на нём нет: дни листают стрелками и колесом,
/// месяц и год выбирают, щёлкнув по названию месяца, а чтобы записать событие, просто начинают печатать. Понятое сразу видно в самой карточке: на своём дне, рядом с остальными событиями.
/// </summary>
sealed class CalendarCard : Card
{
    const float Side = 26, HeadTop = 22, HeadHeight = 20, NumberTop = 40, NumberHeight = 42, ChipsTop = 89, ChipStep = EventChip.Height + 5, ChipWidth = 184, BottomRoom = 20;
    /// <summary>Название месяца, дни под ним и время над ними.</summary>
    const float TitleTop = 46, MonthTop = 66, MonthRight = 33, ClockRight = 28, ClockMiddle = 30, ClockHeight = 34, ClockWidth = 170;
    /// <summary>Событий дня видно не больше четырёх, а ближайшими место добирается только до трёх: так левая половина не длиннее месяца.</summary>
    const int MaxChips = 4, MaxComing = 3;
    const float LineHeight = 26, NoteHeight = 20;
    /// <summary>Столько секунд удалённое или изменённое событие можно вернуть, а о новом написано, что оно записано.</summary>
    const double RestoreTime = 10, NoticeTime = 4;
    /// <summary>Столько секунд день в набранном должен не меняться, чтобы карточка перелистнулась к нему: пока слово не дописано, он то понятен, то нет.</summary>
    const double TurnDelay = 0.25;
    /// <summary>Столько секунд закрытая карточка помнит день: курсор мог соскользнуть случайно.</summary>
    const double Memory = 10;
    static readonly float s_monthLeft = Width - MonthRight - MonthView.Dimensions.X;

    readonly ICalendarService _calendar;
    readonly IHolidayService _holidays;
    readonly TextEditor _phrase;
    readonly PhraseReader _reader;
    readonly Func<bool, bool, bool> _keyboard;
    readonly DayEvents _monthEvents, _dayEvents;
    readonly TextLabel _weekday, _number, _clock, _monthName, _empty, _note, _more;
    readonly MonthView _month;
    readonly MonthPicker _picker;
    readonly EventChip[] _chips = new EventChip[MaxChips];
    readonly TextField _line;
    readonly WordButton _restore, _back;
    readonly ClickArea _head, _title; // день слева и название месяца
    (DateTime From, DateTime To) _loaded; // за какие дни спрошены события

    DateTime _today;
    DateTime? _day;       // выбранный день
    DateTime? _dayBefore; // каким он был до правки: туда возвращаются вместе с ней
    CalendarEvent? _shown; // событие, о котором рассказано подробно
    PhraseReader.Option? _preview; // понятое, которое уже показано
    CalendarEvent? _made; // событие, которое из него выйдет: в календаре его ещё нет
    double _deletedAt = double.NegativeInfinity; // когда в последний раз нажимали Delete
    DateTime? _before; // месяц, который был на экране, пока набранное не увело его к своему дню
    DateTime? _planned;
    List<Entry> _entries = []; // всё, что относится к показанному дню, хотя видно из этого не больше четырёх
    int _first, _markedAt = -1; // с какого события начинается видимое и какое отмечено
    IReadOnlyList<CalendarEvent> _offers = [];
    int _offer; // какое из предложенных событий выбрано стрелками
    string _notice = "";
    double _doneAt = double.NegativeInfinity, _changedAt = double.NegativeInfinity, _closedAt = double.NegativeInfinity, _turnAt = Never;
    bool _isAsked; // строку открыли сами, и она ждёт, даже пустая

    /// <param name="phrase">Недописанное событие: карточку то и дело собирают заново, а оно должно дождаться.</param>
    /// <param name="keyboard">Взять клавиатуру или вернуть; второе — записано ли набранное: тогда результат стоит успеть увидеть. Отвечает, у острова ли она.</param>
    public CalendarCard(Painter painter, ICalendarService calendar, IHolidayService holidays, TextEditor phrase, Func<bool, bool, bool> keyboard, Func<string, bool> copy, Action refresh) : base(painter, 208)
    {
        (_calendar, _holidays, _phrase, _keyboard, _reader) = (calendar, holidays, phrase, keyboard, new(calendar, phrase));
        (_monthEvents, _dayEvents) = (new(calendar, refresh), new(calendar, refresh));
        _back = Word(L("Сегодня", "Today"), Side + ChipWidth, NumberTop + (NumberHeight - NoteHeight) / 2, () => // раньше области, в которой стоит: щелчок достаётся слову
        {
            Reset(isAnimated: true);
            _head!.Renew(); // слово тут же исчезнет, и второй щелчок двойного начал бы новое событие
        });
        Visual.Children.Remove(_back.Visual);
        _head = Add(new ClickArea(painter, new(Side - 10, HeadTop - 5), new(ChipWidth + 12, NumberTop + NumberHeight - HeadTop + 6), BeginEvent));
        Visual.Children.InsertAtTop(_back.Visual);
        _picker = Register(new MonthPicker(painter, new(s_monthLeft, TitleTop), month => TurnTo(month, isAnimated: false), () => Pick(false)));
        _title = Add(new ClickArea(painter, new(s_monthLeft - 8, TitleTop - 4), new(MonthView.Dimensions.X + 10, HeadHeight + 6), () =>
        {
            Pick(!_picker.IsOpen);
            keyboard(true, false); // месяцы и годы выбирают и стрелками
        }));
        _weekday = Label(TextStyle.Small, Side, HeadTop, Width - Side - ClockRight - ClockWidth, HeadHeight);
        _clock = Label(TextStyle.Figures(30, weight: 400), Width - ClockRight - ClockWidth, ClockMiddle - ClockHeight / 2, ClockWidth, ClockHeight, TextAlignment.Right);
        _number = Label(TextStyle.Figures(42, weight: 400), Side - 1, NumberTop, 120, NumberHeight);
        _monthName = Label(TextStyle.Small, s_monthLeft + 3, TitleTop, MonthView.Dimensions.X, HeadHeight);
        _month = Add(new MonthView(painter, new(s_monthLeft, MonthTop), day =>
        {
            if (day == _day && _shown is null) Reset(isAnimated: true);
            else Choose(day, isAnimated: true);
            keyboard(true, false); // выбрав день, дальше печатают или ходят стрелками
        }));
        _month.Visual.CenterPoint = new(MonthView.Dimensions / 2, 0);
        Add(_picker.Visual);
        for (int i = 0; i < MaxChips; i++)
        {
            _chips[i] = new(painter, new(Side, ChipsTop + i * ChipStep), ChipWidth, Click, item => Remove(item, isSeries: false));
            Add(_chips[i].Remove); // раньше самого события: щелчок по крестику достаётся ему
            Visual.Children.Remove(_chips[i].Remove.Visual);
            Add(_chips[i]);
            Visual.Children.InsertAtTop(_chips[i].Remove.Visual);
        }
        _empty = Label(TextStyle.Caption, Side, ChipsTop - 3, ChipWidth, 20);
        _line = Add(new TextField(painter, new(Side, 0), new(Width - 2 * Side, LineHeight), phrase, isTyping => isTyping && keyboard(true, false), copy, refresh));
        _line.Show(false);
        _note = Label(TextStyle.Caption, Side, 0, Width - 2 * Side, NoteHeight);
        _more = Label(TextStyle.Caption, Side, 0, Width - 2 * Side, NoteHeight);
        _restore = Word(L("Вернуть", "Undo"), Width - Side, 0, Restore);

        WordButton Word(string text, float right, float top, Action click)
        {
            float length = painter.Measure(text, TextStyle.Small);
            var word = Add(new WordButton(painter, new(right - length, top), new(length, NoteHeight), new(8, 4), TextStyle.Small, text, click));
            word.Set(Palette.Soft);
            word.Show(false);
            return word;
        }
    }

    public override bool TakesKeyboard => true;
    public override bool HasDraft => !_reader.IsEmpty;

    // ---- Что выбрано ----

    public override void Open(double now)
    {
        _today = WindowsLook.Now.Date;
        if (now - _closedAt > Memory) Reset(isAnimated: false);
        _calendar.Refresh();
        _holidays.Refresh();
    }

    public override void Close()
    {
        _line.SetTyping(false);
        Pick(false);
        (_isAsked, _closedAt) = (false, Clock.Now);
    }

    /// <summary>На месте дней встают месяцы и годы, а потом возвращаются дни.</summary>
    void Pick(bool isPicking)
    {
        if (_picker.IsOpen == isPicking) return;
        _picker.Open(isPicking);
        _month.IsAway = isPicking;
        if (!isPicking) _month.Renew(); // второй щелчок двойного по месяцу выбрал бы ещё и день
        var compositor = Painter.Compositor;
        foreach (var part in (ReadOnlySpan<Visual>)[_month.Visual, _monthName.Visual]) compositor.Fade(part, isPicking ? 0 : 1, isPicking ? 90 : 160, delay: isPicking ? 0 : 40);
        compositor.Spring(_month.Visual, "Scale", new(isPicking ? 0.92f : 1), new(0.35, 0.85)); // дни будто отъезжают вглубь
    }

    /// <summary>Месяц выбрали сами. Когда набранное сотрут, к прежнему месяцу календарь уже не вернётся.</summary>
    void TurnTo(DateTime month, bool isAnimated)
    {
        _before = null;
        _month.Go(month, isAnimated);
    }

    /// <summary>К сегодняшнему дню.</summary>
    public void Reset(bool isAnimated)
    {
        Pick(false);
        (_day, _shown, _before, _first) = (null, null, null, 0);
        _month.Go(_today, isAnimated);
    }

    /// <summary>Выбирает день. У выбранного сегодняшнего видно и то, что уже прошло, а у показанного само собой — только то, что впереди.</summary>
    public void Choose(DateTime day, bool isAnimated)
    {
        Pick(false);
        (_day, _shown, _before, _first) = (day.Date, null, null, 0);
        _month.Go(day, isAnimated);
    }

    /// <summary>Открывает строку для нового события.</summary>
    public void BeginEvent()
    {
        Pick(false);
        _isAsked = true;
        _line.SetTyping(true);
    }

    void Click(CalendarEvent item)
    {
        if (Offers.Contains(item)) _reader.Pick(item);
        else if (item != _made) _shown = _shown == item ? null : item; // то, чего ещё нет в календаре, выбрать нельзя
        _keyboard(true, false); // «удали» и клавиша Delete относятся уже к нему, а не к файлу, выбранному в проводнике
    }

    /// <summary>Над событиями колесо листает их, если они не поместились, а в остальных местах — месяцы. Когда выбирают месяц — годы.</summary>
    public override void Scroll(int steps)
    {
        if (_picker.IsOpen) TurnTo(_month.Month.AddYears(steps), isAnimated: false);
        else if (_entries.Count > MaxChips && Array.Exists(_chips, chip => Hovered == chip || Hovered == chip.Remove)) _first = Math.Clamp(_first + steps, 0, _entries.Count - MaxChips);
        else TurnTo(_month.Month.AddMonths(steps), isAnimated: true);
    }

    // ---- Клавиши ----

    /// <summary>Строка на виду: в ней печатают или в ней осталось недописанное.</summary>
    bool HasLine => _line.IsTyping || !_reader.IsEmpty;

    /// <summary>Событие, о котором остров переспрашивает: какое именно, он уже понял. О событии чужого календаря известно только имя, показать его негде.</summary>
    CalendarEvent? Asked => !_reader.IsEmpty && Offers.Count == 0 && _reader.Question is { Targets: [var asked, ..] } && asked.Start != default ? asked : null;

    /// <summary>Из чего остров просит выбрать.</summary>
    IReadOnlyList<CalendarEvent> Offers => !_reader.IsEmpty && _reader.Question is { Question: EditQuestion.What or EditQuestion.Which or EditQuestion.Missing or EditQuestion.OtherDay } question ? question.Targets : [];

    public override void Type(char letter)
    {
        if (!_line.IsTyping && char.IsWhiteSpace(letter)) return;
        Pick(false);
        _line.SetTyping(true);
        _line.Type(letter);
    }

    public override bool Press(VIRTUAL_KEY key)
    {
        // Delete держат, чтобы стереть строку. Когда она кончится, та же клавиша не должна приняться за сами события.
        double now = Clock.Now;
        bool isHeld = key == VIRTUAL_KEY.VK_DELETE && now - _deletedAt < 0.3;
        if (key == VIRTUAL_KEY.VK_DELETE) _deletedAt = now;
        if (_picker.IsOpen && !(HasLine && key == VIRTUAL_KEY.VK_RETURN) && WalkMonths(key)) return true; // под строкой написано, что Enter её запишет
        if (!HasLine) return isHeld || Walk(key);
        _line.SetTyping(true); // недописанная фраза ждала, пока к ней вернутся
        switch (key)
        {
            case VIRTUAL_KEY.VK_RETURN: Accept(); break;
            case VIRTUAL_KEY.VK_TAB when Offers is { Count: > 0 } offers: _offer = Place(_offer + 1, offers.Count); break;
            case VIRTUAL_KEY.VK_TAB: _reader.Switch(); break;
            case VIRTUAL_KEY.VK_ESCAPE when !_reader.IsEmpty: _reader.Forget(); break;
            case VIRTUAL_KEY.VK_ESCAPE: return false;
            case VIRTUAL_KEY.VK_UP when Offers is { Count: > 0 } offers: _offer = Place(_offer - 1, offers.Count); break;
            case VIRTUAL_KEY.VK_DOWN when Offers is { Count: > 0 } offers: _offer = Place(_offer + 1, offers.Count); break;
            default: _line.Press(key); break;
        }
        return true;
    }

    /// <summary>Пока не печатают, стрелки ходят по дням, а Tab — по событиям.</summary>
    bool Walk(VIRTUAL_KEY key)
    {
        bool isShift = Keyboard.IsDown(VIRTUAL_KEY.VK_SHIFT);
        switch (key)
        {
            case VIRTUAL_KEY.VK_UP when Keyboard.IsDown(VIRTUAL_KEY.VK_CONTROL): Pick(true); return true; // как в календаре самой Windows
            case VIRTUAL_KEY.VK_LEFT: Go(-1); return true;
            case VIRTUAL_KEY.VK_RIGHT: Go(1); return true;
            case VIRTUAL_KEY.VK_UP: Go(-7); return true;
            case VIRTUAL_KEY.VK_DOWN: Go(7); return true;
            case VIRTUAL_KEY.VK_PRIOR: Choose((_day ?? _today).AddMonths(-1), isAnimated: true); return true;
            case VIRTUAL_KEY.VK_NEXT: Choose((_day ?? _today).AddMonths(1), isAnimated: true); return true;
            case VIRTUAL_KEY.VK_HOME: Reset(isAnimated: true); return true;
            case VIRTUAL_KEY.VK_RETURN: BeginEvent(); return true;
            case VIRTUAL_KEY.VK_TAB:
                int at = _entries.FindIndex(entry => entry.Event == _shown);
                if (_entries.Count > 0) _shown = _entries[Place(at < 0 ? isShift ? -1 : 0 : at + (isShift ? -1 : 1), _entries.Count)].Event;
                return true;
            case VIRTUAL_KEY.VK_DELETE when _shown is { Own: not null } item: Remove(item, isShift); return true;
            case VIRTUAL_KEY.VK_Z when Keyboard.IsDown(VIRTUAL_KEY.VK_CONTROL) && CanRestore(Clock.Now): Restore(); return true;
            case VIRTUAL_KEY.VK_ESCAPE when _shown is not null: _shown = null; return true;
            default: return false;
        }

        void Go(int days) => Choose((_day ?? _today).AddDays(days), isAnimated: true);
    }

    /// <summary>Стрелки ходят по месяцам, PgUp и PgDn — по годам, Enter и Esc возвращают дни.</summary>
    /// <returns>false, если клавиша к выбору месяца не относится.</returns>
    bool WalkMonths(VIRTUAL_KEY key)
    {
        if (key == VIRTUAL_KEY.VK_HOME) Reset(isAnimated: true);
        else if (key is VIRTUAL_KEY.VK_RETURN or VIRTUAL_KEY.VK_ESCAPE) Pick(false);
        else if (key switch { VIRTUAL_KEY.VK_LEFT => -1, VIRTUAL_KEY.VK_RIGHT => 1, VIRTUAL_KEY.VK_UP => -3, VIRTUAL_KEY.VK_DOWN => 3, VIRTUAL_KEY.VK_PRIOR => -12, VIRTUAL_KEY.VK_NEXT => 12, _ => 0 } is not 0 and var months)
            TurnTo(_month.Month.AddMonths(months), isAnimated: false);
        else return false;
        return true;
    }

    // ---- Что сделать ----

    void Accept()
    {
        if (Offers is { Count: > 0 } offers)
        {
            _reader.Pick(offers[_offer]);
            return;
        }
        if (_reader.Accept(WindowsLook.Now, _day, _shown) is not { } option) return;
        if (option.Plan is { } plan)
        {
            _calendar.Add(plan);
            Finish(L("Записано", "Saved"), plan);
            _keyboard(false, true);
        }
        else
        {
            // Клавиатура остаётся у острова: правку или удаление отменяет Ctrl+Z, а Esc отпускает сразу.
            _calendar.Apply(option.Edit!);
            (_changedAt, _dayBefore) = (Clock.Now, _day);
            Finish(option.Edit!.Kind == EditKind.Delete ? L("Удалено", "Deleted") : L("Изменено", "Changed"), option.Edit.After);
        }
    }

    /// <param name="plan">Событие, которое стоит показать: новое или изменённое.</param>
    void Finish(string notice, EventPlan? plan)
    {
        _reader.Forget();
        (_notice, _doneAt, _shown, _isAsked) = (notice, Clock.Now, null, false);
        _line.SetTyping(false);
        if (plan is not null) Choose(plan.Start, isAnimated: true);
    }

    void Remove(CalendarEvent item, bool isSeries)
    {
        bool isPart = item.Own?.Rule is not null && !isSeries;
        _calendar.Remove(item, isSeries);
        (_shown, _changedAt, _dayBefore, _notice, _doneAt) = (null, Clock.Now, _day, isPart ? L("Удалено только это повторение", "Only this occurrence deleted") : L("Удалено", "Deleted"), Clock.Now);
        _keyboard(true, false); // чтобы Ctrl+Z достался острову
    }

    bool CanRestore(double now) => _calendar.CanRestore && now < _changedAt + RestoreTime;

    /// <summary>Возвращает всё, как было до последней правки или удаления, и показывает то же место календаря.</summary>
    void Restore()
    {
        _calendar.Restore();
        if (_dayBefore is { } day) Choose(day, isAnimated: true);
        else Reset(isAnimated: true);
        (_notice, _doneAt, _changedAt) = (L("Возвращено", "Restored"), Clock.Now, double.NegativeInfinity);
    }

    static int Place(int index, int count) => (index % count + count) % count;

    // ---- Картинка ----

    /// <param name="Detail">Когда: часы, а у события другого дня и день.</param>
    readonly record struct Entry(CalendarEvent Event, string Detail, ChipLook Look);

    public override double Update(double now)
    {
        var time = WindowsLook.Now;
        if (time.Date != _today)
        {
            // Наступила полночь. Кто смотрел на текущий месяц, продолжает смотреть на текущий.
            bool wasCurrent = _day is null && _month.Grid.IsOwn(_today);
            _today = time.Date;
            if (wasCurrent) _month.Go(_today, isAnimated: true);
        }
        if (_line.IsTyping && _reader.IsEmpty && !_isAsked) _line.SetTyping(false); // стёрли всё: стрелки снова ходят по дням
        _reader.Read(time, _day, _shown);
        double turnAt = Turn(now);

        var grid = _month.Grid;
        _picker.Update(_today, _month.Month);
        if (!_picker.IsOpen) _loaded = (grid.First.AddMonths(-1), grid.End.AddMonths(1)); // с соседними: их события уже на месте, когда месяц перелистнут. А месяцы, которые мелькают при выборе, не в счёт
        _monthEvents.Ask(_loaded.From, _loaded.To);
        var day = _preview?.Day ?? (Asked?.Start.Date ?? _day ?? _today);
        _dayEvents.Ask(day, day.AddDays(1));
        if (!_picker.IsOpen) _month.Update(time, _preview?.Day ?? _day, date => _monthEvents.On(date)?.Count ?? 0, _holidays.IsDayOff);
        // Месяц справа могли перелистнуть, и тогда число слева осталось бы без своего.
        _weekday.Set((grid.IsOwn(day) ? WindowsLook.Weekday(day) : $"{WindowsLook.Weekday(day)}, {WindowsLook.Month(day)}").ToUpperInvariant(), _head.IsOver ? Palette.Red.Lit() : Palette.Red);
        _number.Set($"{day.Day}", Palette.Ink);
        _clock.Set(WindowsLook.Time(time), Palette.Ink);
        _monthName.Set(WindowsLook.Month(_month.Month).ToUpperInvariant(), _title.IsOver ? Palette.Red.Lit() : Palette.Red);
        _back.Show(!HasLine && (day != _today || !grid.IsOwn(_today)));

        if (!Offers.SequenceEqual(_offers)) (_offers, _offer, _first) = (Offers, 0, 0);
        var entries = _entries = Entries(day, time);
        // Событие перенесли или отменили. Пока о нём печатают, в списке вместо него то, каким оно станет, и забывать его нельзя.
        if (_shown is { } shown && _reader.IsEmpty && !entries.Exists(entry => entry.Event == shown)) _shown = null;
        int marked = entries.FindIndex(entry => entry.Look == ChipLook.Marked);
        if (marked >= 0 && marked != _markedAt) _first = Math.Clamp(_first, marked - MaxChips + 1, marked); // за выбранным клавишами видимое едет следом
        (_first, _markedAt) = (Math.Clamp(_first, 0, Math.Max(0, entries.Count - MaxChips)), marked);
        for (int i = 0; i < MaxChips; i++)
        {
            Entry? entry = _first + i < entries.Count ? entries[_first + i] : null;
            _chips[i].Set(entry?.Event, entry?.Detail ?? "", entry?.Look ?? default, !HasLine && (Hovered == _chips[i] || Hovered == _chips[i].Remove)); // пока на виду строка, крестика нет: вернуть удалённое было бы нечем
        }
        int hidden = Math.Max(0, entries.Count - MaxChips), count = Math.Min(entries.Count, MaxChips);
        _empty.Set(hidden > 0 ? L($"и ещё {hidden}", $"{hidden} more") : count == 0 ? DescribeEmpty(day) : "", Palette.Quiet);
        _empty.Place(new(Side, ChipsTop - 3 + count * ChipStep));

        // Под днём и месяцем — строка, в которой печатают, и слова о том, что выйдет.
        float bottom = MathF.Max(_picker.IsOpen ? TitleTop + MonthPicker.Height : MonthTop + _month.Bottom, ChipsTop + count * ChipStep - 5 + (hidden > 0 ? 18 : 0));
        double next = Math.Min(turnAt, TimeText.NextMinute(now, time));
        bool hasLine = HasLine;
        _line.Show(hasLine);
        if (hasLine)
        {
            _line.Place(new(Side, bottom + 10));
            next = Math.Min(next, _line.Update(now, _day is { } on ? L($"Событие на {WindowsLook.LongDay(on)}", $"Event on {WindowsLook.LongDay(on)}") : L("Например, завтра в 10 к врачу", "For example, doctor tomorrow at 10"), _reader.Current?.Marks ?? []));
            bottom += 10 + LineHeight;
        }
        bool canRestore = !hasLine && CanRestore(now);
        string note = hasLine ? DescribeEnter(time)
            : !_calendar.IsSaved ? L("Записать на диск не получилось", "Couldn't save to disk")
            : canRestore ? L($"{_notice}. Ctrl+Z вернёт как было", $"{_notice}. Ctrl+Z undoes it")
            : now < _doneAt + NoticeTime ? _notice
            : _shown is { } item ? Describe(item, time)
            : DescribeProblem(CalendarLink.Calendar, L("Календарь по ссылке", "Calendar by link")) ?? DescribeProblem(CalendarLink.Tasks, L("Задачи Google", "Google Tasks")) ?? "";
        // Подробности стоят в той же строке, а если не помещаются, переходят на следующую: обрезанное «Каждый понедел…» хуже, чем лишняя строка.
        string more = hasLine ? _details : "";
        if (more.Length > 0 && Painter.Measure($"{note}. {more}", TextStyle.Caption) <= Width - 2 * Side) (note, more) = ($"{note}. {more}", "");
        _note.Set(note, Palette.Quiet);
        _more.Set(more, Palette.Quiet);
        _restore.Show(canRestore);
        if (note.Length > 0)
        {
            float top = bottom + (hasLine ? 1 : 9);
            _note.Place(new(Side, top));
            _restore.Place(new(Width - Side - _restore.Width, top));
            bottom = top + NoteHeight;
            if (more.Length > 0) _more.Place(new(Side, (bottom += NoteHeight - 2) - NoteHeight));
        }
        Height = bottom + BottomRoom;
        foreach (double end in (ReadOnlySpan<double>)[_doneAt + NoticeTime, _changedAt + RestoreTime])
            if (end > now) next = Math.Min(next, end);
        return next;
    }

    /// <summary>Показывает день, о котором пишут, а когда передумали, возвращает прежний.</summary>
    /// <returns>Когда вернуться к этому; Never, если всё уже на месте.</returns>
    double Turn(double now)
    {
        var option = _reader.IsEmpty ? null : _reader.Current;
        if (option?.Day != _planned) (_planned, _turnAt) = (option?.Day, _reader.IsEmpty ? now : now + TurnDelay);
        if ((_turnAt == Never || now >= _turnAt || _preview?.Day == _planned) && option != _preview) (_preview, _first) = (option, 0); // то, о чём речь, стоит в списке первым
        if (now < _turnAt) return _turnAt;
        _turnAt = Never;
        if (_planned is { } day)
        {
            _before ??= _month.Month;
            _month.Go(day, isAnimated: true);
        }
        else if (_before is { } month)
        {
            _before = null;
            _month.Go(month, isAnimated: true);
        }
        return Never;
    }

    /// <summary>Что стоит под числом: события дня, а у сегодняшнего ещё и ближайшие. Пока печатают, среди них и то, что получится.</summary>
    List<Entry> Entries(DateTime day, DateTime time)
    {
        if (Offers is { Count: > 0 } offers)
            return [.. offers.Select((item, i) => new Entry(item, Coming(item, time), i == _offer ? ChipLook.Marked : ChipLook.Usual))];
        if (Asked is { } asked) return [new(asked, Coming(asked, time), ChipLook.Marked)]; // известно, о каком событии речь, но не что с ним сделать

        _made = null;
        var entries = new List<Entry>();
        foreach (var holiday in _holidays.On(day)) entries.Add(new(new(holiday.Name, holiday.Note, holiday.Day, holiday.Day.AddDays(1), IsAllDay: true), holiday.IsDayOff ? L("Выходной", "Day off") : L("Праздник", "Holiday"), ChipLook.Usual));
        bool isToday = day == _today;
        foreach (var item in _monthEvents.On(day) ?? _dayEvents.On(day) ?? [])
        {
            bool isOver = !item.IsTask && CalendarFile.LeavesAt(item) <= time; // задачу, которую не сделали, ждут и после срока
            if (isOver && isToday && _day is null && _preview is null) continue; // сегодня важнее то, что впереди
            entries.Add(new(item, OnDay(item, day), item == _shown ? ChipLook.Marked : isOver ? ChipLook.Faded : ChipLook.Usual));
        }
        if (_preview is { } option)
        {
            if (option.Edit is { } edit)
            {
                entries.RemoveAll(entry => edit.Targets.Contains(entry.Event));
                if (edit.Kind == EditKind.Delete) entries.InsertRange(0, edit.Targets.Select(item => new Entry(item, edit.Targets.Count > 1 ? Coming(item, time) : L("Будет удалено", "Will be deleted"), ChipLook.Doomed)));
            }
            if ((option.Plan ?? option.Edit?.After) is { } plan)
            {
                var made = _made = new CalendarEvent(plan.Title, "", plan.Start, plan.End, plan.IsAllDay);
                string detail = OnDay(made, day);
                // О переносе сказано и то, откуда: старое время видно рядом с новым.
                if (option.Edit?.Targets is [var old] && old.Start != plan.Start) detail += L(", было ", ", was ") + $"{(old.Start.Date != plan.Start.Date || old.IsAllDay ? WindowsLook.Day(old.Start) is var was && IsEnglish ? was : was.ToLowerInvariant() : WindowsLook.Time(old.Start))}";
                else if (option.Edit?.Targets is [var same] && same.End != plan.End && !plan.IsAllDay) detail += L(", было до ", ", was until ") + WindowsLook.Time(same.End);
                entries.Insert(0, new(made, detail, ChipLook.Marked));
            }
        }
        else if (isToday && _day is null)
        {
            int near = entries.Count(entry => !entry.Event.IsTask); // события сегодня пройдут, а задачи простоят весь день и заслонили бы завтрашнее
            foreach (var item in _calendar.Events)
                if (item.Start.Date > day && near++ < MaxComing) Add(item);
            // Пропущенное стоит последним: старых задач бывает много, а важнее то, что впереди.
            foreach (var item in _calendar.Overdue) Add(item);

            void Add(CalendarEvent item) => entries.Add(new(item, Coming(item, time), item == _shown ? ChipLook.Marked : ChipLook.Usual));
        }
        return entries;
    }

    static string OnDay(CalendarEvent item, DateTime day) => EventTimes.Sentence(EventTimes.OnDay(item, day), hasDay: false);
    static string Coming(CalendarEvent item, DateTime now) => EventTimes.Sentence(EventTimes.Coming(item, isRunning: item.Start <= now && item.End > now && !item.IsAllDay, now), hasDay: true);

    string DescribeEmpty(DateTime day) =>
        _calendar.Knows(day) ? L("Событий нет", "No events")
        : _calendar.Knows(_today) ? L("Так далеко не загружено", "Not loaded that far")
        : Array.Exists(Enum.GetValues<CalendarLink>(), link => _calendar.StateOf(link) is { IsLoaded: false }) ? L("Загружаю события", "Loading events")
        : L("Не загружено", "Not loaded");

    /// <summary>Что не так с чужим; null, если всё в порядке.</summary>
    string? DescribeProblem(CalendarLink link, string name) => _calendar.StateOf(link)?.Problem is { } problem ? $"{name}: {char.ToLower(problem[0])}{problem[1..]}" : null;

    string _details = ""; // что ещё стоит знать о том, что случится по Enter: повторение, напоминание

    /// <summary>Что случится по Enter, а если остров не понял, чего не хватает.</summary>
    string DescribeEnter(DateTime time)
    {
        _details = "";
        if (_reader.IsEmpty) return L("Печатайте обычными словами", "Just type in plain words");
        string tab = _reader.Alternative is { } other ? $", Tab — {other.Other}" : "";
        if (_reader.Question is { } question && _reader.Current is null) return question.Question switch
        {
            EditQuestion.What => question.Targets.Count > 0 ? L("Какое событие? Выберите стрелками и нажмите Enter", "Which event? Choose with the arrows and press Enter") : L("Записанных событий пока нет", "No events saved yet"),
            EditQuestion.Which => L("Какое из них? Выберите стрелками и нажмите Enter", "Which of them? Choose with the arrows and press Enter"),
            EditQuestion.OtherDay => question.Targets.Count > 0 ? L("В этот день такого нет. Может быть, это?", "Nothing like that on this day. Maybe this one?") : L($"В этот день такого нет{tab}", $"Nothing like that on this day{tab}"),
            EditQuestion.Foreign => L("Это из чужого календаря или задач: остров их только читает", "This is from another calendar or tasks: the island only reads them"),
            EditQuestion.How => L("Что изменить? Например: на завтра в 15, на час позже", "What should change? For example: to tomorrow at 3pm, an hour later"),
            _ => question.Targets.Count > 0 ? L("Такого нет. Может быть, одно из этих?", "No such event. Maybe one of these?") : L($"Такого события нет{tab}", $"No such event{tab}"),
        };
        if (_reader.Current is not { } option)
            return _phrase.Text.Contains("://") ? L("Календарь по ссылке подключают в настройках острова", "Calendars by link are added in the island settings") : L("Допишите день или время: «завтра в 10»", "Add a day or a time: “tomorrow at 10”");
        string text = option.Edit is { Kind: EditKind.Delete, Targets.Count: > 1 and var many } ? L("Enter — удалить ", "Enter — delete ") + DayText.Count(many, "событие", "события", "событий", "event", "events") : $"Enter — {option.Verb}{tab}";
        if (option.Plan is { } plan) _details = plan.Rule is { } rule ? EventText.Repeat(rule, isShort: true) : Reminder(plan.Leads, plan.Start, plan.End, plan.IsAllDay, null, time);
        else if (option.Edit is { After: { } after, Targets: [var before] })
        {
            // Время и день видны в самом событии, а остальное — только из слов.
            if (after.Title != before.Title) _details = L($"Было «{before.Title}»", $"Was “{before.Title}”");
            else if (after.Rule != before.Own?.Rule) _details = after.Rule is { } its ? EventText.Repeat(its, isShort: true) : L("Больше не повторяется", "No longer repeats");
            else if (!after.Leads.SequenceEqual(before.Leads)) _details = Reminder(after.Leads, after.Start, after.End, after.IsAllDay, after.Rule, time);
        }
        return text;
    }

    /// <summary>Подробности выбранного события одной строкой.</summary>
    string Describe(CalendarEvent item, DateTime time)
    {
        List<string> parts = [];
        if (!_chips[0].Fits(item.Title)) parts.Add(item.Title); // в самом событии название обрезано
        if (item.Place.Length > 0) parts.Add(item.Place);
        if (item.Own?.Rule is { } rule) parts.Add(EventText.Repeat(rule, isShort: true));
        if (item.Own is not null && item.Start > time) parts.Add(Reminder(item.Leads, item.Start, item.End, item.IsAllDay, item.Own.Rule, time));
        if (parts.Count == 0) parts.Add(DayText.Distance(item.Start, time));
        return string.Join(". ", parts);
    }

    /// <summary>Когда остров напомнит. О том, чего уже не будет, не обещает.</summary>
    static string Reminder(IReadOnlyList<int> leads, DateTime start, DateTime end, bool isAllDay, string? rule, DateTime now)
    {
        int[] ahead = rule is not null ? [.. leads] : [.. leads.Where(lead => start.AddMinutes(-lead) > now)];
        return leads.Count > 0 && ahead.Length == 0 ? L("Напомнить уже не получится", "Too late for a reminder") : EventText.Reminder(ahead, isAllDay, end > start, WindowsLook.Time(now.Date.AddHours(9)));
    }
}
