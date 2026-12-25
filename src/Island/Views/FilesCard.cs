using System.Numerics;
using Island.Core;
using Island.Core.Files;
using Island.Interop;
using Island.Rendering;
using Island.Workshop;
using Windows.UI.Composition;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Island.Views;

/// <summary>Место в ряду: один файл или вся стопка, чтобы забрать её одним движением.</summary>
/// <param name="File">null — вся стопка.</param>
sealed record ShelfTile(ShelfItem? File, int Count);

/// <summary>
/// Файлы, которые лежат на острове: ряд картинок, новые первыми. Их тянут наружу, а сами они остаются, пока их не уберут.
/// Меню здесь нет: по правому щелчку карточка подрастает, и под файлами встают слова.
/// </summary>
sealed class FilesCard : Card
{
    const int Columns = 5;
    const float Side = 27, Top = 25, PictureSize = 60, PictureRadius = 12, Gap = (Width - 2 * Side - Columns * PictureSize) / (Columns - 1), Step = PictureSize + Gap;
    const float NameTop = PictureSize + 6, NameHeight = 18, TileHeight = NameTop + NameHeight, TilesBottom = Top + TileHeight;
    /// <summary>Крестик выступает за угол картинки, и списку нужно место над ней.</summary>
    const float Overhang = 9;
    const float QuietHeight = TilesBottom + 20, RowsTop = TilesBottom + 12, RowStep = 38, RowsBottom = 15;

    readonly IShelfService _shelf;
    readonly IFileJobs _jobs;
    readonly Action<IReadOnlyList<ShelfItem>> _dragOut;
    readonly Func<bool, bool, bool> _keyboard;
    readonly ListArea<ShelfTile> _list;
    readonly TextLabel _empty;
    readonly Offers _offers;
    readonly JobLine _line;
    GlyphButton? _back;
    ShelfTile? _asked;                    // о чём сейчас спрашивают, что с этим сделать
    IReadOnlyList<ShelfItem>? _offered;   // для каких файлов расставлены слова
    IReadOnlyList<ShelfItem> _removed = []; // всё, что убрали разом: пока карточка открыта, это можно вернуть

    /// <param name="dragOut">Файлы потащили; возвращается, когда их отпустят.</param>
    /// <param name="keyboard">Взять клавиатуру или вернуть; второе — сделано ли то, ради чего её брали.</param>
    public FilesCard(Painter painter, IShelfService shelf, IFileJobs jobs, Action<IReadOnlyList<ShelfItem>> dragOut, Func<bool, bool, bool> keyboard) : base(painter, QuietHeight)
    {
        (_shelf, _jobs, _dragOut, _keyboard) = (shelf, jobs, dragOut, keyboard);
        _list = new(painter, new(Side - Gap / 2, Top - Overhang), new(Columns * Step, TileHeight + Overhang), new(Step, 0), Columns,
            position => new Tile(painter, position + new Vector2(Gap / 2, Overhang), this), thumbGap: 9, thumbInset: Gap / 2);
        Add(_list.Visual);
        foreach (var cell in _list.VisibleCells) cell.Controls.ForEach(control => Register(control));
        _empty = Label(TextStyle.Body, Side, 0, Width - 2 * Side, Height, TextAlignment.Center);
        _offers = new(painter, deed =>
        {
            Fold(hasResult: true);
            deed();
        });
        _line = new(painter, Side, Width - Side, RowsTop + RowStep / 2, jobs.Cancel);
        foreach (var part in (ReadOnlySpan<Section>)[_offers, _line])
        {
            Add(part.Visual);
            Hide(part);
        }
    }

    public override void Open(double now)
    {
        _list.Rewind();
        _shelf.Load();
        _jobs.Dismiss(); // чем кончилось прошлое дело, капсула уже сказала
        Hide(_offers);
        Hide(_line);
    }

    public override void Close()
    {
        (_asked, _removed) = (null, []);
        _jobs.Dismiss();
    }

    public override void Scroll(int steps)
    {
        if (!_list.CanScroll) return;
        Fold(); // файл, о котором шла речь, уехал бы с глаз
        _list.Scroll(steps, Hovered);
    }

    public override Control? Find(Vector2 point) => _offers.Find(point) ?? _line.Find(point) ?? base.Find(point);

    public override double Update(double now)
    {
        var items = _shelf.Items;
        if (_asked is not null && !ReferenceEquals(items, _offered))
        {
            Offer();
        }
        var job = _asked is null ? _jobs.Current : null;
        _list.HidesThumb = _asked is not null || job is not null; // рядом со словами она похожа на ход дела
        var tiles = items.Reverse().Select(item => new ShelfTile(item, 1));
        _list.Update([.. items.Count > 1 ? tiles.Prepend(new(null, items.Count)) : tiles], Hovered);
        ShowEmpty(items.Count == 0);

        if (job is not null) _line.Set(job);
        Reveal(_offers, _asked is not null);
        _offers.Update(now);
        Reveal(_line, job is not null);
        int rows = _asked is not null ? _offers.Rows : job is not null ? 1 : 0;
        Height = rows == 0 ? QuietHeight : RowsTop + rows * RowStep + RowsBottom;
        return Never;
    }

    void ShowEmpty(bool isEmpty)
    {
        if (!isEmpty) _removed = [];
        bool canRestore = _removed.Count > 0;
        _empty.Set(isEmpty ? "Перетащите файлы на остров" : "", Palette.Quiet);
        _empty.Place(new(Side, canRestore ? -16 : 0));
        if (canRestore)
        {
            _back ??= Add(new GlyphButton(Painter, new(Width / 2, QuietHeight / 2 + 17), new(170, 34), TextStyle.Strong, () => _shelf.Add([.. _removed.Select(item => item.Path)])));
            _back.Set($"Вернуть {DayText.Count(_removed.Count, "файл", "файла", "файлов")}", Palette.Ink);
        }
        _back?.Show(canRestore);
    }

    void Reveal(Section part, bool isShown)
    {
        if (part.IsShown == isShown) return;
        part.Show(isShown);
        // Слова ждут, пока остров подрастёт, а исчезают сразу: им уже негде стоять.
        Painter.Compositor.Fade(part.Visual, isShown ? 1 : 0, isShown ? 180 : 90, delay: isShown ? 60 : 0);
    }

    static void Hide(Section part)
    {
        part.Show(false);
        part.Visual.StopAnimation("Opacity");
        part.Visual.Opacity = 0;
    }

    // ---- Что сделать с файлом ----

    /// <summary>Файлы, о которых сейчас речь.</summary>
    ShelfItem[] Asked => _asked is not { } tile ? [] : [.. _shelf.Items.Where(item => tile.File is null || item.Path == tile.File.Path)];

    bool IsAsked(ShelfTile tile) => _asked is { } asked && asked.File?.Path == tile.File?.Path;

    /// <summary>Правый щелчок по файлу предлагает, что с ним сделать, а второй раз по нему же или мимо — убирает слова.</summary>
    public override void RightClick(Control? control)
    {
        var tile = _list.VisibleCells.FirstOrDefault(cell => control is not null && cell.Controls.Contains(control))?.Item;
        if (tile is null ? _asked is not null : IsAsked(tile)) Fold();
        else if (tile is null) AskAll();
        else Ask(tile);
    }

    public void AskAll()
    {
        if (_shelf.Items is [var only]) Ask(new(only, 1));
        else if (_shelf.Items.Count > 0) Ask(new(null, _shelf.Items.Count));
    }

    void Ask(ShelfTile tile)
    {
        if (_jobs.Current is { IsBusy: true }) return; // дела делаются по одному, и ход этого виден на том же месте
        _jobs.Dismiss();
        (_asked, _offered) = (tile, null);
        _keyboard(true, false); // Esc уберёт слова, а щелчок в другом окне закроет карточку
    }

    /// <param name="hasResult">Слово выбрали, и чем это кончилось, стоит успеть увидеть.</param>
    void Fold(bool hasResult = false)
    {
        if (_asked is null) return;
        _asked = null;
        _keyboard(false, hasResult);
    }

    /// <summary>Файлы на острове сменились. Если тех, о которых шла речь, больше нет, разговор окончен.</summary>
    public void Settle()
    {
        if (Asked.Length == 0) Fold();
    }

    void Offer()
    {
        _offered = _shelf.Items;
        var items = Asked;
        string[] paths = [.. items.Select(item => item.Path)];
        _offers.Set(
        [
            ("В архив", () => _jobs.Zip(paths)),
            ("В папку", () => _jobs.Move(paths, null)),
            ("Убрать", () =>
            {
                _shelf.Remove(items);
                if (items.Length > 1) _removed = items;
            }),
        ],
        [.. FileFormats.Common(paths, Browser.Find() is not null).Select(format => (FileFormats.NameOf(format), (Action)(() => _jobs.Convert(paths, format))))]);
    }

    /// <summary>Пока открыт разговор об одном файле, щелчок по другому переводит его туда. А у всей стопки открывать нечего, и о ней остров сразу спрашивает.</summary>
    void Click(ShelfTile tile)
    {
        if (tile.File is { } file && (_asked is null || IsAsked(tile)))
        {
            Fold();
            _shelf.Open(file);
        }
        else if (!IsAsked(tile)) Ask(tile);
    }

    void Carry(ShelfTile tile)
    {
        IReadOnlyList<ShelfItem> files = tile.File is { } file ? [file] : _shelf.Items;
        Fold(); // со словами карточка ждала бы ответа и висела над тем местом, куда файл несут
        _dragOut(files);
    }

    // Приходят, только пока слова на виду.
    public override bool Press(VIRTUAL_KEY key)
    {
        if (_asked is null) return false;
        if (key != VIRTUAL_KEY.VK_ESCAPE) return _offers.Press(key);
        Fold();
        return true;
    }

    sealed class Tile : Cell<ShelfTile>
    {
        readonly Painter _painter;
        readonly FilesCard _card;
        readonly Cross _remove;
        readonly PictureView _picture;
        readonly TextLabel _name;
        (string Name, string Text) _fitted = ("", "");
        float _opacity = 1;

        public Tile(Painter painter, Vector2 position, FilesCard card) : base(painter)
        {
            (_painter, _card) = (painter, card);
            _picture = new(painter, position, PictureSize, PictureRadius, inset: 10);
            _name = new(painter, TextStyle.Caption, position + new Vector2(-Gap / 2, NameTop), new(Step, NameHeight), TextAlignment.Center);
            var body = painter.Compositor.CreateContainerVisual();
            body.Children.InsertAtTop(_picture.Visual);
            body.Children.InsertAtTop(_name.Visual);
            var grip = new Grip(position - new Vector2(Gap / 2, 0), new(Step, TileHeight), body,
                () => { if (Item is { } tile) card.Click(tile); },
                () => { if (Item is { } tile) card.Carry(tile); });
            // Середина крестика — на скруглённом углу картинки.
            const float corner = PictureRadius * (1 - 0.7071f);
            _remove = new(painter, position + new Vector2(PictureSize - corner, corner), Palette.Paper, hasBelt: true, () => { if (Item?.File is { } file) card._shelf.Remove([file]); });
            _remove.Reveal(false);
            Add(body);
            Add(_remove.Visual);
            Controls.AddRange([_remove, grip]);
        }

        protected override bool IsSame(ShelfTile a, ShelfTile b) => a.File?.Path == b.File?.Path;

        protected override void Paint(ShelfTile item, bool isHovered)
        {
            bool isAsked = _card.IsAsked(item), isLit = isHovered || isAsked, isAside = _card._asked is { File: not null } && !isAsked;
            _remove.Show(item.File is not null && !isAside);
            _remove.Reveal(isHovered && !isAside);
            _picture.Set(item.File?.Icon, item.File is not { } file ? Icons.Files : file.IsFolder ? Icons.Folder : Icons.File, isLit ? Palette.FillLit : Palette.Hover);
            _name.Set(item.File is { } its ? Fit(its.Name) : $"Все {item.Count}", isLit ? Palette.Ink : Palette.Quiet);

            // Пока речь об одном файле, остальные притихают.
            float opacity = !isAside ? 1 : isHovered ? 0.7f : 0.35f;
            if (_opacity == opacity) return;
            _opacity = opacity;
            _painter.Compositor.Fade(Visual, opacity, 160);
        }

        /// <summary>Имя одной строкой. Если оно длиннее, пропадает середина: у снимков экрана и копий различаются только концы имён.</summary>
        string Fit(string name)
        {
            if (name == _fitted.Name) return _fitted.Text;
            string text = name;
            for (int length = name.Length; length > 6 && _painter.Measure(text, TextStyle.Caption) > Step - 4; length--) text = FileNames.Short(name, length);
            _fitted = (name, text);
            return text;
        }
    }

    /// <summary>
    /// Что сделать с файлом, словами: сначала куда его деть, строкой ниже — во что превратить. Стоят они в тех же столбцах, что и картинки,
    /// а под курсором светлеют, как кнопки плеера.
    /// </summary>
    /// <param name="run">Слово выбрали.</param>
    sealed class Offers(Painter painter, Action<Action> run) : Section(painter, default)
    {
        static readonly Vector2 s_word = new(Step - 5, RowStep - 4);

        readonly GlyphButton?[] _words = new GlyphButton?[2 * Columns];
        readonly Action?[] _deeds = new Action?[2 * Columns];
        int _pointed = -1, _over = -1; // слово, которое выберет Enter; слово под курсором

        public int Rows { get; private set; }

        public override double Update(double now)
        {
            // Светится всегда одно слово: мышь забирает выбор у стрелок.
            int over = Hovered is null ? -1 : Array.FindIndex(_words, word => word == Hovered);
            if (over == _over) return Never;
            _over = over;
            Point(over);
            return Never;
        }

        public void Set((string Name, Action Do)[] places, (string Name, Action Do)[] formats)
        {
            Point(-1);
            _over = -1;
            Rows = formats.Length > 0 ? 2 : 1;
            for (int i = 0; i < _words.Length; i++)
            {
                var row = i < Columns ? places : formats;
                int column = i % Columns, index = i;
                _deeds[i] = column < row.Length ? row[column].Do : null;
                if (_deeds[i] is not null)
                {
                    _words[i] ??= Add(new GlyphButton(Painter, new(Side + PictureSize / 2 + column * Step, RowsTop + (i / Columns + 0.5f) * RowStep), s_word, TextStyle.Strong, () => Choose(index)));
                    _words[i]!.Set(row[column].Name, Palette.Ink);
                }
                _words[i]?.Show(_deeds[i] is not null);
            }
        }

        void Choose(int index)
        {
            if (_deeds[index] is { } deed) run(deed);
        }

        void Point(int index)
        {
            if (_pointed >= 0) _words[_pointed]?.Hover(false);
            _pointed = index;
            if (index >= 0) _words[index]!.Hover(true);
        }

        /// <summary>Стрелки ходят по словам, Enter выбирает.</summary>
        public bool Press(VIRTUAL_KEY key)
        {
            if (key is VIRTUAL_KEY.VK_RETURN or VIRTUAL_KEY.VK_SPACE)
            {
                if (_pointed >= 0) Choose(_pointed);
                return true;
            }
            int by = key switch { VIRTUAL_KEY.VK_RIGHT => 1, VIRTUAL_KEY.VK_LEFT => -1, VIRTUAL_KEY.VK_DOWN => Columns, VIRTUAL_KEY.VK_UP => -Columns, _ => 0 };
            if (by == 0) return false;
            int next = _pointed < 0 ? 0 : _pointed + by, first = next / Columns * Columns;
            if (next < 0 || next >= _words.Length || Math.Abs(by) == 1 && _pointed >= 0 && first != _pointed / Columns * Columns) return true;
            while (next >= first && _deeds[next] is null) next--; // эта строка короче
            if (next >= first) Point(next);
            return true;
        }
    }
}
