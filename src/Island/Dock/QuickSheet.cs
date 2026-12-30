using System.Numerics;
using Island.Core;
using Island.Interop;
using Island.Rendering;
using Island.Views;
using Windows.UI;
using Windows.UI.Composition;

namespace Island.Dock;

/// <summary>
/// Общее у карточки звука и сети и у страниц, которые открываются на её месте. Каждая — это полосы одна под другой: заголовок, строки, ползунки, слова внизу.
/// Полосы, которые остались, не пересоздаются, а переезжают, поэтому список растёт и раскрывается на глазах, а не мигает целиком.
/// </summary>
abstract class QuickSheet(Painter painter) : DockCard(painter)
{
    /// <summary>Сетка у всех страниц одна: середина значка, начало слов и правый край.</summary>
    public const float Width = 360, Inset = 12, IconMiddle = 35, TextLeft = 58, Side = 26, End = Width - Side;
    public const float RowHeight = 36;
    const float FirstTop = 14, Foot = 12;
    const int MoveTime = 200;

    readonly Dictionary<string, Strip> _known = [];
    readonly List<Strip> _next = [], _gone = [];
    List<Strip> _shown = [];
    float _tall; // сколько полосы занимали, когда их ставили
    float _scroll, _scrolled; // насколько страница пролистана и насколько была, когда их ставили
    Thumb? _thumb; // нужна, только если страница не поместилась
    bool _isComposing;

    /// <summary>Ставит полосы сверху вниз, см. <see cref="Put{T}"/>, и пишет на них нынешнее.</summary>
    /// <returns>Когда обновить снова.</returns>
    protected abstract double Compose(double now);

    /// <summary>Клавиатура у этой страницы: в ней печатают.</summary>
    public virtual bool IsTyping => false;

    public sealed override double Update(double now)
    {
        if (_isComposing) return now; // позвали изнутри: составят ещё раз сразу после
        _isComposing = true;
        _next.Clear();
        double next = Compose(now);
        if (!IsPressed) Settle(); // пока что-то держат, строки под пальцем не ездят
        _isComposing = false;
        return !IsPressed && Settled() ? now : next;
    }

    /// <summary>Страница встала на место: самое время взять клавиатуру.</summary>
    /// <returns>true, если после этого её нужно составить ещё раз.</returns>
    protected virtual bool Settled() => false;

    /// <summary>Следующая полоса.</summary>
    /// <param name="key">По нему она узнаётся в следующий раз.</param>
    protected T Put<T>(string key, Func<T> create) where T : Strip
    {
        if (_known.GetValueOrDefault(key) is not T strip) _known[key] = strip = create();
        _next.Add(strip);
        return strip;
    }

    /// <summary>Выше этого странице быть нельзя. На низком экране она видна не вся, и остальное листает колесо.</summary>
    protected float Limit { get; init; } = float.PositiveInfinity;
    float Full => FirstTop + _tall + Foot;
    /// <summary>Не поместилась ли страница. С высотой карточки её не сравнить: та округлена до точек экрана.</summary>
    bool IsLong => Full > Limit;

    /// <returns>false, если страница видна вся и листать нечего.</returns>
    protected bool Roll(int steps)
    {
        if (!IsLong) return false;
        if (!IsPressed) _scroll = Math.Clamp(_scroll + steps * RowHeight, 0, MathF.Max(0, Full - Size.Y));
        return true;
    }

    /// <summary>Докуда страница уже заполнена.</summary>
    protected float RoomTaken => FirstTop + _next.Sum(strip => strip.Height);
    /// <summary>Сколько места осталось странице не выше <paramref name="limit"/>, если ниже встанет ещё столько.</summary>
    protected float RoomLeft(float limit, float below = 0) => limit - RoomTaken - Foot - below;

    /// <summary>Строка ли это с таким ключом, см. <see cref="PutRow"/>.</summary>
    protected bool IsRow(Control control, string key) => _known.GetValueOrDefault("row " + key) is RowStrip strip && strip.Row == control;

    /// <summary>Полоса под этой точкой.</summary>
    protected Strip? StripAt(Vector2 point) => _shown.Find(strip => point.Y >= strip.Top && point.Y < strip.Top + strip.Height);

    void Settle()
    {
        // Полоса могла появиться и пропасть, пока что-то держали нажатым: на страницу она так и не попала.
        foreach (string key in _known.Where(its => !_next.Contains(its.Value) && !_shown.Contains(its.Value)).Select(its => its.Key).ToArray()) _known.Remove(key);
        float tall = _next.Sum(strip => strip.Height);
        if (_next.SequenceEqual(_shown) && tall == _tall && _scroll == _scrolled) return;
        _tall = tall;
        bool isFirst = _shown.Count == 0;
        float before = Size.Y;
        Fit(new(Width, MathF.Min(Full, Limit)));
        _scrolled = _scroll = IsLong ? Math.Clamp(_scroll, 0, MathF.Max(0, Full - Size.Y)) : 0;
        if (IsLong && _thumb is null) Add((_thumb = new(Painter)).Visual);
        _thumb?.Show(IsLong ? FirstTop : null, Size.Y - FirstTop - Foot, (int)_scroll, (int)Size.Y, (int)Full);
        float grown = isFirst ? 0 : Size.Y - before;

        foreach (var strip in _gone) Visual.Children.Remove(strip.Visual);
        _gone.Clear();
        foreach (var strip in _shown.Except(_next)) Drop(strip, grown);
        float top = FirstTop - _scroll;
        foreach (var strip in _next)
        {
            if (!strip.IsPlaced) Insert(strip, top, isFirst);
            else Move(strip, top, grown);
            strip.MoveTo(top);
            top += strip.Height;
        }
        _shown = [.. _next];
        foreach (string key in _known.Where(its => !_shown.Contains(its.Value)).Select(its => its.Key).ToArray()) _known.Remove(key);
        HasMoved = !isFirst;
    }

    float Align(float top) => Painter.Align(new(0, top)).Y;

    void Insert(Strip strip, float top, bool isFirst)
    {
        strip.Visual.Offset = new(0, Align(top), 0);
        Visual.Children.InsertAtTop(strip.Visual);
        foreach (var control in strip.Controls) Register(control);
        if (isFirst) return; // карточка появляется вся целиком
        strip.Visual.Opacity = 0;
        Painter.Compositor.Fade(strip.Visual, 1, 160, delay: 50);
    }

    /// <summary>
    /// Растёт карточка вверх, а отсчёт в ней идёт сверху. Поэтому то, что ниже раскрывшейся строки, на экране стоит на месте, а то, что выше, поднимается вместе с верхним краем, той же пружиной.
    /// </summary>
    void Move(Strip strip, float top, float grown)
    {
        const float small = 0.05f;
        var compositor = Painter.Compositor;
        float from = Align(strip.Top), to = Align(top);
        bool isStill = MathF.Abs(to - from) < small;
        if (isStill && grown == 0) return;
        if (isStill && Frame is { } frame) frame.Bind(strip.Visual, "Offset", $"Vector3(0, {to + Size.Y} - s.Size.Y, 0)");
        else if (MathF.Abs(to - from - grown) < small) compositor.Ease(strip.Visual, "Offset", new(0, to, 0), 1);
        else compositor.Ease(strip.Visual, "Offset", new(0, from + grown, 0), new(0, to, 0), 0, MoveTime);
    }

    void Drop(Strip strip, float grown)
    {
        foreach (var control in strip.Controls) Unregister(control);
        Painter.Compositor.Ease(strip.Visual, "Offset", new(0, Align(strip.Top) + grown, 0), 1);
        Painter.Compositor.Fade(strip.Visual, 0, 80);
        _gone.Add(strip);
    }

    // ---- Полосы, из которых страницы и состоят ----

    /// <summary>Заголовок страницы: стрелка назад и название.</summary>
    /// <param name="act">Что делает слово справа, см. <see cref="HeadStrip.Set"/>.</param>
    protected HeadStrip PutHead(string title, Action back, Action? act = null) => Put("head", () => new HeadStrip(Painter, title, back, act));
    /// <param name="key">Что отделяют.</param>
    protected void PutLine(string key) => Put("line " + key, () => new LineStrip(Painter));
    protected SheetRow PutRow(string key, Action click) => Put("row " + key, () => new RowStrip(Painter, click)).Row;
    /// <summary>Пояснение серым. С новыми словами это уже другая полоса: и высота у неё другая.</summary>
    /// <param name="word">Слово под пояснением, которое нажимают; null — его нет.</param>
    protected void PutNote(string text, string? word = null, Action? act = null) => Put("note " + text, () => new NoteStrip(Painter, text, word, act));
    protected WordsStrip PutWords(string key, float height, params (string Text, Action Act)[] words) => Put("words " + key, () => new WordsStrip(Painter, height, words));
}

/// <summary>Полоса страницы: то, что стоит на одной высоте и переезжает вместе. Отсчёт внутри неё — от её верхнего края.</summary>
class Strip(Painter painter, float height)
{
    protected Painter Painter { get; } = painter;
    public ContainerVisual Visual { get; } = painter.Compositor.CreateContainerVisual();
    /// <summary>Меняется разве что у плиток: их ряды прибавляются и убывают.</summary>
    public float Height { get; protected set; } = height;
    public List<Control> Controls { get; } = [];
    /// <summary>Где полоса стоит на странице; NaN, пока её там нет.</summary>
    public float Top { get; private set; } = float.NaN;
    public bool IsPlaced => !float.IsNaN(Top);

    protected void Add(Visual visual) => Visual.Children.InsertAtTop(visual);

    protected T Add<T>(T control) where T : Control
    {
        Controls.Add(control);
        Add(control.Visual);
        return control;
    }

    /// <summary>Мышь ищет её элементы на новом месте; картинку двигает сама страница.</summary>
    public void MoveTo(float top)
    {
        foreach (var control in Controls) control.Shift(top - (IsPlaced ? Top : 0));
        Top = top;
    }
}

/// <summary>Стрелка назад, название страницы и слово справа.</summary>
sealed class HeadStrip : Strip
{
    const float Tall = QuickSheet.RowHeight + 4, Axis = QuickSheet.RowHeight / 2;

    readonly Word? _word;

    public HeadStrip(Painter painter, string title, Action back, Action? act) : base(painter, Tall)
    {
        Add(new Back(painter, title, back));
        if (act is not null) _word = Add(new Word(painter, QuickSheet.End, Axis, isRight: true, act));
    }

    /// <param name="word">Слово справа; пусто — его нет.</param>
    /// <param name="isPressed">false — это не то, что нажимают, а пояснение.</param>
    public void Set(string word, bool isPressed = true) => _word?.Set(word, isPressed ? Glass.Soft : Glass.Quiet, isPressed);

    /// <summary>Назад ведёт и сама стрелка, и название рядом с ней.</summary>
    sealed class Back : Control
    {
        const float Room = 200, Glyph = 26;

        readonly ContainerVisual _container;
        readonly GlyphPart _arrow;
        readonly Action _click;

        public Back(Painter painter, string title, Action click) : base(new(QuickSheet.Inset, 0), new(Room, QuickSheet.RowHeight))
        {
            _click = click;
            _container = painter.Compositor.CreateContainerVisual();
            _arrow = new(painter, new(QuickSheet.IconMiddle, Axis), Glyph, 16);
            _arrow.Set(Icons.Back, Glass.Soft);
            _container.Children.InsertAtTop(_arrow.Visual);
            var label = new TextLabel(painter, TextStyle.Strong, new(QuickSheet.TextLeft, -1), new(Room, QuickSheet.RowHeight));
            label.Set(title, Palette.Ink);
            _container.Children.InsertAtTop(label.Visual);
        }

        public override Visual Visual => _container;
        protected override Vector2 Padding => Vector2.Zero;

        public override void Hover(bool isOver)
        {
            _arrow.Set(Icons.Back, isOver ? Palette.Ink : Glass.Soft);
            _arrow.Grow(isOver);
        }

        public override void Release(Vector2? point)
        {
            if (point is { } at && Contains(at)) _click();
        }
    }
}

/// <summary>Черта между частями страницы.</summary>
sealed class LineStrip : Strip
{
    public LineStrip(Painter painter) : base(painter, 17) =>
        Add(painter.CreateSprite(painter.Compositor.CreateColorBrush(Palette.Line), new(QuickSheet.TextLeft, 8), new(QuickSheet.End - QuickSheet.TextLeft, MathF.Max(1, MathF.Floor(painter.Scale)) / painter.Scale)));
}

/// <summary>Слова, которые нажимают: внизу страницы или под строкой, к которой относятся.</summary>
sealed class WordsStrip : Strip
{
    const float Gap = 22;

    readonly Word[] _words;

    /// <param name="words">Последнее стоит у правого края, остальные перед ним.</param>
    public WordsStrip(Painter painter, float height, (string Text, Action Act)[] words) : base(painter, height)
    {
        _words = new Word[words.Length];
        float right = QuickSheet.End;
        for (int i = words.Length - 1; i >= 0; i--)
        {
            _words[i] = Add(new Word(painter, right, height / 2, isRight: true, words[i].Act));
            _words[i].Set(words[i].Text, Glass.Soft);
            right -= _words[i].Width + Gap;
        }
    }

    public Word this[int index] => _words[index];

    /// <summary>Слово у левого края: подробность, а не действие.</summary>
    public Word AddLeft(Action act) => Add(new Word(Painter, QuickSheet.Side, Height / 2, isRight: false, act));
}

/// <summary>Пояснение в одну-две строки и слово под ним.</summary>
sealed class NoteStrip : Strip
{
    const float Line = 18, WordHeight = 30, Room = QuickSheet.End - QuickSheet.TextLeft;
    static readonly TextStyle s_style = TextStyle.Caption with { IsWrapped = true };

    /// <summary>Сколько места займёт такое пояснение без слова под ним.</summary>
    public static float TallOf(Painter painter, string text) => HeightOf(painter, text) + 8;

    public NoteStrip(Painter painter, string text, string? word, Action? act) : base(painter, TallOf(painter, text) + (word is null ? 0 : WordHeight))
    {
        var label = new TextLabel(painter, s_style, new(QuickSheet.TextLeft, 4), new(Room, HeightOf(painter, text) + 4));
        label.Set(text, Glass.Quiet);
        Add(label.Visual);
        if (word is null) return;
        var button = Add(new Word(painter, QuickSheet.End, Height - WordHeight / 2, isRight: true, act!));
        button.Set(word, Glass.Soft);
    }

    static float HeightOf(Painter painter, string text)
    {
        using var layout = painter.Layout(text, s_style, new(Room, 200), TextAlignment.Left);
        return MathF.Max(Line, MathF.Ceiling(layout.Size.Y));
    }
}

sealed class RowStrip : Strip
{
    public RowStrip(Painter painter, Action click) : base(painter, QuickSheet.RowHeight) => Row = Add(new SheetRow(painter, click));

    public SheetRow Row { get; }
}

/// <summary>Слово, которое нажимают. В отличие от <see cref="WordButton"/>, его меняют на ходу.</summary>
class Word : Control
{
    const float Line = 20;

    readonly Painter _painter;
    readonly ContainerVisual _container;
    readonly TextLabel _label;
    readonly float _edge;
    readonly bool _isRight;
    readonly Action _click;
    string _text = "";
    Color _color;
    bool _isOver;

    /// <param name="edge">Край, к которому слово прижато.</param>
    /// <param name="middle">Середина строки.</param>
    /// <param name="room">Длиннее слово не бывает.</param>
    public Word(Painter painter, float edge, float middle, bool isRight, Action click, float room = 200) : base(new(edge, middle - Line / 2 - 1), new(0, Line))
    {
        (_painter, _edge, _isRight, _click) = (painter, edge, isRight, click);
        _container = painter.Compositor.CreateContainerVisual();
        _label = new(painter, TextStyle.Small, new(isRight ? edge - room : edge, middle - Line / 2 - 1), new(room, Line), isRight ? TextAlignment.Right : TextAlignment.Left);
        _container.Children.InsertAtTop(_label.Visual);
    }

    public override Visual Visual => _container;
    protected override Vector2 Padding => new(10, 8);
    public float Width => Size.X;

    /// <param name="isEnabled">false — слово сейчас просто подпись.</param>
    public void Set(string text, Color color, bool isEnabled = true)
    {
        (_color, IsEnabled) = (color, isEnabled);
        if (text != _text)
        {
            _text = text;
            Size = new(text.Length > 0 ? _painter.Measure(text, TextStyle.Small) : 0, Line);
            Position = new(_isRight ? _edge - Size.X : _edge, Position.Y);
        }
        Paint();
    }

    void Paint() => _label.Set(_text, _isOver && IsEnabled ? Palette.Ink : _color);

    public override bool Contains(Vector2 point) => _text.Length > 0 && base.Contains(point);

    public override void Hover(bool isOver)
    {
        _isOver = isOver;
        Paint();
    }

    public override void Release(Vector2? point)
    {
        if (IsEnabled && point is { } at && Contains(at)) _click();
    }
}

/// <summary>Значок из шрифта, который подрастает, пока курсор над его хозяином, и мерцает, пока тот чем-то занят.</summary>
sealed class GlyphPart
{
    const float Grown = 1.14f, Dimmed = 0.4f;
    const double Period = 0.9;

    readonly Compositor _compositor;
    readonly TextLabel _label;
    TextLabel? _under;
    readonly Painter _painter;
    readonly float _room, _size;
    bool _isBusy;

    public GlyphPart(Painter painter, Vector2 middle, float room, float size)
    {
        (_painter, _compositor, _room, _size) = (painter, painter.Compositor, room, size);
        Visual = _compositor.CreateContainerVisual();
        (Visual.Size, Visual.Offset, Visual.CenterPoint) = (new(room), new(painter.Align(middle - new Vector2(room / 2)), 0), new(room / 2, room / 2, 0));
        _label = new(painter, TextStyle.Icon(size), default, new(room), TextAlignment.Center);
        Visual.Children.InsertAtTop(_label.Visual);
    }

    public ContainerVisual Visual { get; }

    /// <param name="under">Что лежит под ним бледным: у слабой сети под одной дугой видны и остальные.</param>
    public void Set(string glyph, Color color, string under = "")
    {
        _label.Set(glyph, color);
        if (under.Length == 0 && _under is null) return;
        if (_under is null)
        {
            _under = new(_painter, TextStyle.Icon(_size), default, new(_room), TextAlignment.Center);
            Visual.Children.InsertAtBottom(_under.Visual);
        }
        _under.Set(under, Glass.Faint);
    }

    public void Grow(bool isGrown) => _compositor.Ease(Visual, "Scale", new(isGrown ? Grown : 1), 150);

    public void SetBusy(bool isBusy)
    {
        if (_isBusy == isBusy) return;
        _isBusy = isBusy;
        if (!isBusy)
        {
            _compositor.Fade(Visual, 1, 150);
            return;
        }
        var pulse = _compositor.CreateScalarKeyFrameAnimation();
        pulse.InsertKeyFrame(0.5f, Dimmed);
        pulse.InsertKeyFrame(1, 1);
        pulse.Duration = TimeSpan.FromSeconds(Period);
        pulse.IterationBehavior = AnimationIterationBehavior.Forever;
        Visual.StartAnimation("Opacity", pulse);
    }
}

enum RowMark
{
    None,
    /// <summary>Выбрано, подключено, показано.</summary>
    Check,
    Lock,
    /// <summary>Ведёт дальше.</summary>
    Further,
    /// <summary>Щелчок по строке это уберёт или добавит.</summary>
    Remove, Add,
}

/// <summary>Что написано в строке.</summary>
/// <param name="Under">Бледный значок под главным, см. <see cref="GlyphPart.Set"/>.</param>
/// <param name="Detail">Подробность вслед за именем, серым.</param>
/// <param name="Note">Короткое у правого края, перед отметкой: заряд.</param>
/// <param name="IsLit">Белым: выбрано или относится к тому, что сейчас делают.</param>
/// <param name="IsBusy">Ждёт ответа.</param>
/// <param name="IsUrgent">Подробность важнее конца имени: «пароль не подошёл» не должно пропасть у сети с длинным.</param>
readonly record struct RowLook(string Icon, string Name, string Detail = "", bool IsLit = false, RowMark Mark = RowMark.None, string Note = "", bool IsBusy = false, string Under = "", bool IsUrgent = false);

/// <summary>
/// Строка: значок, имя, подробность и отметка у правого края. Одна и та же для сетей, устройств, выходов звука и всего остального, что выбирают. Как в плеере острова, белым написано выбранное и то, что под курсором.
/// </summary>
sealed class SheetRow : Control
{
    const float IconRoom = 26, Gap = 8, MarkRoom = 28, Least = 34, Left = QuickSheet.Inset, Text = QuickSheet.TextLeft - Left, Edge = QuickSheet.End - Left;

    readonly Painter _painter;
    readonly ContainerVisual _container;
    readonly GlyphPart _icon;
    readonly TextLabel _name, _detail, _note, _mark;
    readonly Action _click;
    RowLook _look;
    bool _isOver;

    public SheetRow(Painter painter, Action click) : base(new(Left, 0), new(QuickSheet.Width - 2 * Left, QuickSheet.RowHeight))
    {
        (_painter, _click) = (painter, click);
        _container = painter.Compositor.CreateContainerVisual();
        _container.Offset = new(painter.Align(Position), 0);
        const float tall = QuickSheet.RowHeight, room = Edge - Text;
        _icon = new(painter, new(QuickSheet.IconMiddle - Left, tall / 2), IconRoom, 17);
        _name = new(painter, TextStyle.Strong, new(Text, -1), new(room, tall));
        _detail = new(painter, TextStyle.Caption, default, new(room, tall));
        _note = new(painter, TextStyle.Caption, new(Edge - MarkRoom - room, 0), new(room, tall), TextAlignment.Right);
        _mark = new(painter, TextStyle.Icon(13), new(Edge - MarkRoom, 0), new(MarkRoom, tall), TextAlignment.Right);
        _container.Children.InsertAtTop(_icon.Visual);
        foreach (var label in (ReadOnlySpan<TextLabel>)[_name, _detail, _note, _mark]) _container.Children.InsertAtTop(label.Visual);
    }

    public override Visual Visual => _container;
    protected override Vector2 Padding => Vector2.Zero;

    public void Set(RowLook look)
    {
        if (look == _look) return;
        _look = look;
        Paint();
        _icon.SetBusy(look.IsBusy);
    }

    void Paint()
    {
        var ink = _look.IsLit || _isOver ? Palette.Ink : Glass.Quiet;
        _icon.Set(_look.Icon, ink, _look.Under);
        float note = _look.Note.Length > 0 ? _painter.Measure(_look.Note, TextStyle.Caption) + Gap : 0;
        float room = Edge - Text - note - (_look.Mark == RowMark.None && note == 0 ? 0 : MarkRoom);
        const float share = 0.35f; // столько от места остаётся имени при любой подробности
        string name = _painter.Shorten(_look.Name, TextStyle.Strong, _look.IsUrgent && _look.Detail.Length > 0 ? MathF.Max(room * share, room - Gap - _painter.Measure(_look.Detail, TextStyle.Caption)) : room);
        _name.Set(name, ink);
        float left = _painter.Measure(name, TextStyle.Strong) + Gap;
        _detail.Place(new(Text + left, 0));
        _detail.Set(_look.Detail.Length > 0 && room - left >= Least ? _painter.Shorten(_look.Detail, TextStyle.Caption, room - left) : "", Glass.Quiet);
        _note.Set(_look.Note, Glass.Quiet);
        _mark.Set(_look.Mark switch { RowMark.Check => Icons.Check, RowMark.Lock => Icons.Lock, RowMark.Further => Icons.Right, RowMark.Remove => Icons.Close, RowMark.Add => Icons.Add, _ => "" }, _look.Mark == RowMark.Check || _look.Mark is not RowMark.Lock && _isOver ? Palette.Ink : Glass.Quiet);
    }

    public override void Hover(bool isOver)
    {
        _isOver = isOver;
        Paint();
        _icon.Grow(isOver);
    }

    public override void Release(Vector2? point)
    {
        if (point is { } at && Contains(at)) _click();
    }
}

/// <summary>Полоса уровня, за которую тянут: край идёт точно за рукой. Под курсором она толще.</summary>
sealed class LevelSlider : GaugeControl
{
    public const float Height = 8;
    const float Grown = 1.5f;
    /// <summary>Столько секунд полоса стоит там, где её отпустили: новый уровень Windows называет чуть погодя, и край иначе прыгал бы назад.</summary>
    const double Patience = 0.4;

    readonly Compositor _compositor;
    readonly Action<float> _change;
    readonly float _reach;
    readonly bool _isCalm;
    bool _isOver, _isSet, _isOff;
    double _heldUntil = double.NegativeInfinity;

    /// <param name="reach">На сколько выше и ниже себя полоса ещё отвечает.</param>
    /// <param name="isCalm">Белеет она только под курсором: когда полос много, белые все сразу кричали бы.</param>
    public LevelSlider(Painter painter, Vector2 position, float width, Action<float> change, float reach = 14, bool isCalm = false) : base(painter, position, new(width, Height))
    {
        (_compositor, _change, _reach, _isCalm) = (painter.Compositor, change, reach, isCalm);
        Visual.CenterPoint = new(0, Height / 2, 0);
    }

    protected override Vector2 Padding => new(8, _reach);

    public bool IsHeld { get; private set; }
    /// <summary>Уровень, который сейчас на экране.</summary>
    public float Shown { get; private set; }

    /// <returns>Когда посмотреть снова.</returns>
    public double Set(float level, bool isOff, double now)
    {
        bool isOwn = IsHeld || now < _heldUntil;
        if (!isOwn) Shown = level;
        _isOff = isOff;
        Paint();
        Gauge.Set(Shown, animate: _isSet && !isOwn);
        _isSet = true;
        return isOwn && !IsHeld ? _heldUntil : double.PositiveInfinity;
    }

    public override void Hover(bool isOver)
    {
        _isOver = isOver;
        Settle();
    }

    void Paint() => Gauge.SetColor(_isOff ? Glass.Still : _isCalm && !_isOver && !IsHeld ? Glass.Level : Palette.Ink);

    void Settle()
    {
        Paint();
        _compositor.Ease(Visual, "Scale", new(1, _isOver || IsHeld ? Grown : 1, 1), 150);
    }

    public override void Press(Vector2 point)
    {
        IsHeld = true;
        Drag(point);
    }

    public override void Drag(Vector2 point)
    {
        if (!IsHeld) return;
        float level = MathF.Round(FractionAt(point) * 100) / 100;
        if (level == Shown && _isSet) return;
        Shown = level;
        Gauge.Set(level, animate: false);
        _change(level);
    }

    public override void Release(Vector2? point)
    {
        if (!IsHeld) return;
        (IsHeld, _heldUntil) = (false, Clock.Now + Patience);
        Settle();
    }
}

/// <summary>Громкость или яркость: значок, полоса и число. Число то, которое выбирают, даже если Windows ещё не ответила.</summary>
sealed class LevelStrip : Strip
{
    const float NumberRoom = 34, IconRoom = 30, Middle = QuickSheet.RowHeight / 2;
    /// <summary>Справа от числа место под уголок. У яркости его нет, но полосы и числа стоят одно под другим.</summary>
    const float ArrowRoom = 22, NumberRight = QuickSheet.End - ArrowRoom, Bar = NumberRight - NumberRoom - 6 - QuickSheet.TextLeft;

    readonly GlyphButton? _button;
    readonly TextLabel? _icon;
    readonly LevelSlider _slider;
    readonly TextLabel _number;

    /// <param name="press">Что делает щелчок по значку; null — ничего.</param>
    /// <param name="lead">Что открывает уголок справа; null — его нет.</param>
    public LevelStrip(Painter painter, Action<float> change, Action? press, Action? lead = null) : base(painter, QuickSheet.RowHeight)
    {
        var place = new Vector2(QuickSheet.IconMiddle, Middle);
        if (press is not null) _button = Add(new GlyphButton(painter, place, new(IconRoom), 18, press));
        else Add((_icon = new(painter, TextStyle.Icon(18), place - new Vector2(IconRoom / 2), new(IconRoom), TextAlignment.Center)).Visual);
        _slider = Add(new LevelSlider(painter, new(QuickSheet.TextLeft, Middle - LevelSlider.Height / 2), Bar, change));
        Add((_number = new(painter, TextStyle.Counter(14), new(NumberRight - NumberRoom, Middle - 11), new(NumberRoom, 22), TextAlignment.Right)).Visual);
        const float reach = 18; // попасть в уголок должно быть легко: отвечает всё место от числа до края
        if (lead is not null) Add(new GlyphButton(painter, new(QuickSheet.End - 5, Middle), new(2 * reach, QuickSheet.RowHeight), 12, lead)).Set(Icons.Right, Glass.Soft);
    }

    public bool IsHeld => _slider.IsHeld;
    public float Shown => _slider.Shown;

    /// <returns>Когда посмотреть снова.</returns>
    public double Set(string icon, float level, bool isOff, double now)
    {
        double next = _slider.Set(level, isOff, now);
        _button?.Set(icon, isOff ? Glass.Quiet : Palette.Ink);
        _icon?.Set(icon, Palette.Ink);
        _number.Set($"{MathF.Round(_slider.Shown * 100)}", isOff ? Glass.Quiet : Palette.Ink);
        return next;
    }
}
