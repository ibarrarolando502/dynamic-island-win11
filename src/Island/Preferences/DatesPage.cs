using System.Numerics;
using Island.Core;
using Island.Interop;
using Island.Rendering;
using Island.Services;
using Island.Shell;
using Island.Views;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Island.Preferences;

/// <summary>Праздники, страна, чьи они, и чужой календарь по ссылке.</summary>
sealed class DatesPage : PreferencePage
{
    const float ButtonWidth = 122, ButtonHeight = 34, FieldHeight = 38, FieldGap = 10, FieldRow = FieldHeight + 20;

    readonly Desk _desk;
    readonly Row _holidays, _country, _link;
    readonly Switch _areShown;
    readonly TextLabel _countryName;
    readonly RowGroup _linkGroup;
    readonly TextEditor _text = new();
    readonly TextField _field;
    readonly Button _connect, _disconnect;
    readonly Stop _fieldStop, _connectStop, _disconnectStop;
    bool _isBadLink;

    /// <param name="chooseCountry">Открывает список стран.</param>
    public DatesPage(Painter painter, Vector2 position, Vector2 size, Desk desk, Action chooseCountry) : base(painter, position, size)
    {
        _desk = desk;
        var group = AddGroup(L("Праздники страны", "Public holidays"));
        _holidays = AddRow(group, TallRowHeight, Switch.Dimensions.X + 16, () =>
        {
            desk.Holidays.IsEnabled = !desk.Holidays.IsEnabled;
            Desk.Tell();
        });
        _areShown = new(painter, new(Room - Row.Inset - Switch.Dimensions.X, (TallRowHeight - Switch.Dimensions.Y) / 2), _ => { });
        _holidays.Put(_areShown.Visual);

        const float arrow = 14;
        _country = AddRow(group, RowHeight, 380, chooseCountry);
        _country.Set(L("Страна", "Country"));
        _countryName = new(painter, TextStyle.Body, new(Room - Row.Inset - arrow - 8 - 360, 12), new(360, 20), TextAlignment.Right);
        var sign = new TextLabel(painter, TextStyle.Icon(12), new(Room - Row.Inset - arrow, 0), new(arrow, RowHeight), TextAlignment.Right);
        sign.Set(Icons.Right, Tones.Quiet);
        _country.Put(_countryName.Visual);
        _country.Put(sign.Visual);

        _linkGroup = AddGroup(L("Чужой календарь", "Another calendar"));
        _link = AddRow(_linkGroup, TallRowHeight, ButtonWidth + 16, act: null);
        AddRow(_linkGroup, FieldRow, 0, act: null);
        float right = Side + Room - 14, bottom = End;
        var buttonSize = new Vector2(ButtonWidth, ButtonHeight);

        var field = new Vector2(Side + 14, bottom - (FieldRow + FieldHeight) / 2);
        var fieldSize = new Vector2(right - ButtonWidth - FieldGap - field.X, FieldHeight);
        _field = Put(new TextField(painter, field, fieldSize, _text, isTyping => isTyping, text => Clipboard.WriteText(desk.Window.Hwnd, text), desk.Refresh, Icons.Link));
        _fieldStop = AddStop(new(field - new Vector2(1), fieldSize + new Vector2(2), FieldHeight / 2 + 1, Connect) { Focused = isHere => _field.SetTyping(isHere) });

        var place = new Vector2(right - ButtonWidth, field.Y + (FieldHeight - ButtonHeight) / 2);
        _connect = AddButton(place, L("Подключить", "Connect"), Connect, out _connectStop);
        _disconnect = AddButton(new(right - ButtonWidth, bottom - FieldRow - (TallRowHeight + ButtonHeight) / 2), L("Отключить", "Disconnect"), Disconnect, out _disconnectStop);

        Button AddButton(Vector2 corner, string name, Action act, out Stop stop)
        {
            var button = Put(new Button(painter, corner, buttonSize, TextStyle.Strong, ButtonLook.Soft, act));
            button.Set(name);
            stop = AddStop(new(corner - new Vector2(3), buttonSize + new Vector2(6), ButtonHeight / 2 + 3, act));
            return button;
        }
    }

    public override void Open()
    {
        base.Open();
        _desk.Holidays.Refresh();
    }

    public override void Close()
    {
        _text.Forget(); // ссылка тайная
        _isBadLink = false;
    }

    void Connect()
    {
        if (_text.Text.Trim().Length == 0) return;
        _isBadLink = !_desk.Calendar.Connect(_text.Text);
        if (_isBadLink) return;
        _text.Forget();
        Desk.Tell();
    }

    void Disconnect()
    {
        _desk.Calendar.Disconnect();
        Desk.Tell();
    }

    public override bool Press(VIRTUAL_KEY key)
    {
        if (!_field.IsTyping) return false;
        switch (key)
        {
            case VIRTUAL_KEY.VK_RETURN: Connect(); break;
            case VIRTUAL_KEY.VK_ESCAPE when _text.Text.Length > 0: _text.Clear(); break;
            case VIRTUAL_KEY.VK_ESCAPE or VIRTUAL_KEY.VK_UP or VIRTUAL_KEY.VK_DOWN: return false;
            default: _field.Press(key); break;
        }
        _isBadLink &= key == VIRTUAL_KEY.VK_RETURN; // ссылку уже правят
        return true;
    }

    public override void Type(char letter)
    {
        if (!_field.IsTyping) return;
        _isBadLink = false;
        _field.Type(letter);
    }

    public override double Update(double now)
    {
        var holidays = _desk.Holidays;
        _areShown.Set(holidays.IsEnabled);
        _holidays.Set(L("Праздники", "Holidays"), holidays.State switch
        {
            HolidayState.Off => L("Не показываются", "Not shown"),
            HolidayState.Loading => L("Загружаются…", "Loading…"),
            HolidayState.Offline => L("Нет связи. Появятся, когда она будет", "No connection. They'll appear once there is one"),
            HolidayState.Unknown => L("Для этой страны их нет, выберите другую", "There are none for this country, choose another"),
            _ => L($"Отмечены красным, известны по {holidays.LastYear} год", $"Marked in red, known through {holidays.LastYear}"),
        });
        string name = WindowsLook.CountryName(holidays.Country);
        _countryName.Set(holidays.Chosen is null ? L($"{name}, как в Windows", $"{name}, same as Windows") : name, Tones.Quiet);

        var calendar = _desk.Calendar;
        bool isConnected = calendar.IsConnected;
        _link.Set(L("Календарь по ссылке", "Calendar by link"), _isBadLink ? L("Это не похоже на ссылку", "That doesn't look like a link") : !isConnected ? L("Google, Яндекс, Outlook или iCloud, по ссылке iCal", "Google, Yandex, Outlook or iCloud, by an iCal link")
            : calendar.Problem ?? (calendar.IsLoaded ? L("Подключён, его события рядом с вашими", "Connected, its events are next to yours") : L("Подключается…", "Connecting…")), _isBadLink || calendar.Problem is not null ? Palette.Red : null);
        _linkGroup.Show(isConnected ? 1 : 2);
        End = _linkGroup.Bottom;
        _field.Show(!isConnected);
        _connect.Show(!isConnected);
        _disconnect.Show(isConnected);
        _fieldStop.IsShown = _connectStop.IsShown = !isConnected;
        _disconnectStop.IsShown = isConnected;
        return isConnected ? Never : _field.Update(now, L("Ссылка iCal", "iCal link"), []);
    }
}
