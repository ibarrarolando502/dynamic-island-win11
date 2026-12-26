using System.Numerics;
using Island.Core;
using Island.Core.Holidays;
using Island.Interop;
using Island.Rendering;
using Island.Services;
using Island.Shell;
using Island.Views;
using Windows.UI.Composition;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Island.Preferences;

/// <summary>Чьи праздники показывать. Страну ищут по первым буквам, выбирают стрелками или мышью.</summary>
sealed class CountriesPage : PreferencePage
{
    const float FieldHeight = 40, ListTop = FieldHeight + 14, ThumbInset = 8;

    /// <param name="Code">null — как в Windows.</param>
    sealed record Country(string? Code, string Name, bool IsCurrent, bool IsMarked);

    readonly Desk _desk;
    readonly Action _close;
    readonly TextEditor _search = new();
    readonly TextField _field;
    readonly ContainerVisual _window;
    readonly SpriteVisual _back;
    readonly SpriteVisual[] _lines;
    readonly TextLabel _nothing;
    readonly ListArea<Country> _list;
    readonly int _visible; // сколько строк помещается
    Country[] _countries = []; // собираются, когда список открыли, и забываются вместе с ним
    List<Country> _found = [];
    string? _foundFor;
    int _first, _marked;

    /// <param name="close">Возвращает к календарю.</param>
    public CountriesPage(Painter painter, Vector2 position, Vector2 size, Desk desk, Action close) : base(painter, position, size)
    {
        (_desk, _close) = (desk, close);
        var back = Put(new Button(painter, new(Side, 0), new(FieldHeight), TextStyle.Icon(13), ButtonLook.Soft, close));
        back.Set(Icons.Left);
        AddStop(new(new(Side - 3, 0), new(FieldHeight + 6, FieldHeight), FieldHeight / 2, close));
        float left = Side + FieldHeight + 10;
        var fieldSize = new Vector2(Side + Room - left, FieldHeight);
        _field = Put(new TextField(painter, new(left, 0), fieldSize, _search, isTyping => isTyping, text => Clipboard.WriteText(desk.Window.Hwnd, text), desk.Refresh, Icons.Search));
        AddStop(new(new(left, 0), fieldSize, FieldHeight / 2, ChooseMarked) { Focused = isHere => _field.SetTyping(isHere) });

        _visible = (int)((ViewHeight - ListTop - 20) / RowHeight);
        var corner = new Vector2(Side, ListTop);
        _window = painter.Compositor.CreateContainerVisual();
        _window.Children.InsertAtTop(_back = painter.CreateSprite(painter.Compositor.CreateColorBrush(Tones.Group), corner, default));
        _list = new(painter, corner, new(Room, _visible * RowHeight), new(0, RowHeight), _visible, at => new CountryCell(painter, at, new(Room, RowHeight), Choose), thumbGap: -ThumbInset, thumbInset: ThumbInset);
        foreach (var cell in _list.VisibleCells) cell.Controls.ForEach(control => Register(control));
        _window.Children.InsertAtTop(_list.Visual);
        _lines = [.. Enumerable.Range(1, _visible - 1).Select(i => RowGroup.CreateLine(painter, corner + new Vector2(Row.Inset, i * RowHeight), Room - Row.Inset))];
        foreach (var line in _lines) _window.Children.InsertAtTop(line);
        Put(_window);
        _nothing = new(painter, TextStyle.Body, corner, new(Room, RowHeight), TextAlignment.Center);
        Put(_nothing.Visual);
    }

    public override void Open()
    {
        base.Open();
        _countries = [.. HolidayCountries.All.Select(code => new Country(code, WindowsLook.CountryName(code), false, false)).OrderBy(country => country.Name.Replace('Ё', 'Е'), StringComparer.Ordinal)];
        _foundFor = null;
    }

    public override void Close()
    {
        _search.Forget();
        _countries = [];
    }

    void Choose(Country country)
    {
        _desk.Holidays.Chosen = country.Code;
        Desk.Tell();
        _close();
    }

    void ChooseMarked()
    {
        if (_marked < _found.Count) Choose(_found[_marked]);
    }

    /// <summary>Подходящие страны. Пока ничего не набрано, первой стоит та, что указана в Windows.</summary>
    List<Country> Find()
    {
        static string Plain(string text) => text.ToLowerInvariant().Replace('ё', 'е');
        string text = Plain(_search.Text.Trim());
        string? chosen = _desk.Holidays.Chosen;
        var found = _countries.Where(country => text.Length == 0 || Plain(country.Name).Contains(text) || country.Code!.Equals(text, StringComparison.OrdinalIgnoreCase))
            // Сначала те, что так начинаются: «ита» — это Италия, а не Мавритания.
            .OrderBy(country => text.Length > 0 && !Plain(country.Name).StartsWith(text, StringComparison.Ordinal))
            .Select(country => country with { IsCurrent = country.Code == chosen }).ToList();
        if (text.Length == 0) found.Insert(0, new(null, L($"{WindowsLook.CountryName(WindowsLook.Country)}, как в Windows", $"{WindowsLook.CountryName(WindowsLook.Country)}, same as Windows"), chosen is null, false));
        return found;
    }

    public override void Scroll(int steps)
    {
        int before = _first;
        _first = Math.Clamp(_first + steps, 0, Math.Max(0, _found.Count - _visible));
        if (_first != before) _list.Scroll(_first - before, Hovered);
    }

    void Mark(int index)
    {
        _marked = Math.Clamp(index, 0, Math.Max(0, _found.Count - 1));
        if (_marked < _first) Scroll(_marked - _first);
        else if (_marked >= _first + _visible) Scroll(_marked - _first - _visible + 1);
    }

    public override bool Press(VIRTUAL_KEY key)
    {
        switch (key)
        {
            case VIRTUAL_KEY.VK_ESCAPE: _close(); return true;
            case VIRTUAL_KEY.VK_UP: Mark(_marked - 1); return true;
            case VIRTUAL_KEY.VK_DOWN: Mark(_marked + 1); return true;
            case VIRTUAL_KEY.VK_PRIOR: Mark(_marked - _visible); return true;
            case VIRTUAL_KEY.VK_NEXT: Mark(_marked + _visible); return true;
        }
        if (!_field.IsTyping) return false;
        if (key == VIRTUAL_KEY.VK_RETURN) ChooseMarked();
        else _field.Press(key);
        return true;
    }

    public override void Type(char letter)
    {
        if (_field.IsTyping) _field.Type(letter);
    }

    public override double Update(double now)
    {
        if (_foundFor != _search.Text)
        {
            (_foundFor, _found, _first, _marked) = (_search.Text, Find(), 0, 0);
            _list.Rewind();
            int count = Math.Min(_visible, _found.Count);
            _back.Size = new(Room, Math.Max(1, count) * RowHeight);
            _window.Clip = Painter.Compositor.CreateRectangleClip(Side, ListTop, Side + Room, ListTop + _back.Size.Y, new(RowGroup.Radius), new(RowGroup.Radius), new(RowGroup.Radius), new(RowGroup.Radius));
            for (int i = 0; i < _lines.Length; i++) _lines[i].IsVisible = i + 1 < count;
            _nothing.Set(count > 0 ? "" : L("Такой страны нет", "No such country"), Tones.Quiet);
        }
        for (int i = 0; i < _found.Count; i++)
            if (_found[i].IsMarked != (i == _marked)) _found[i] = _found[i] with { IsMarked = i == _marked };
        _list.Update(_found, Hovered);
        return _field.Update(now, L("Найти страну", "Find a country"), []);
    }

    sealed class CountryCell : Cell<Country>
    {
        readonly Row _row;
        readonly TextLabel _check;

        public CountryCell(Painter painter, Vector2 position, Vector2 size, Action<Country> choose) : base(painter)
        {
            _row = new(painter, position, position, size, 40, () => choose(Item!));
            _check = new(painter, TextStyle.Icon(15), new(size.X - 2 * Row.Inset - 24, 0), new(24, size.Y), TextAlignment.Right);
            _row.Put(_check.Visual);
            Add(_row.Visual);
            Controls.Add(_row);
        }

        protected override bool IsSame(Country a, Country b) => a.Code == b.Code;

        protected override void Paint(Country country, bool isHovered)
        {
            _row.IsMarked = country.IsMarked;
            _row.Set(country.Name);
            _check.Set(country.IsCurrent ? Icons.Check : "", Palette.Ink);
        }
    }
}
