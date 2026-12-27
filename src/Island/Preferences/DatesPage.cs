using System.Numerics;
using Island.Core;
using Island.Interop;
using Island.Rendering;
using Island.Services;
using Island.Setup;
using Island.Shell;
using Island.Views;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Island.Preferences;

/// <summary>Праздники, страна, чьи они, и чужое по ссылкам: календарь и задачи.</summary>
sealed class DatesPage : PreferencePage
{
    const float ButtonWidth = 122, ButtonHeight = 34, FieldHeight = 38, FieldGap = 10, FieldRow = FieldHeight + 20;
    /// <summary>Здесь рассказано, откуда взять ссылку на задачи.</summary>
    static string Guide => $"{Updates.Site}/blob/main/docs/google-tasks.md{L("", "#google-tasks-on-the-island")}";

    readonly Desk _desk;
    readonly Row _holidays, _country, _calendar, _tasks;
    readonly Switch _areShown;
    readonly TextLabel _countryName;
    readonly RowGroup _linkGroup;
    readonly TextEditor _text = new();
    readonly TextField _field;
    readonly (Button Button, Stop Stop) _dropCalendar, _dropTasks, _guide, _connect;
    readonly Stop _fieldStop;
    LinkAnswer _answer; // чем кончилась последняя попытка подключить; пока жаловаться не на что — Connected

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

        _linkGroup = AddGroup(L("По ссылке", "By link"));
        _calendar = AddRow(_linkGroup, TallRowHeight, ButtonWidth + 16, act: null);
        _tasks = AddRow(_linkGroup, TallRowHeight, ButtonWidth + 16, act: null);
        AddRow(_linkGroup, FieldRow, 0, act: null);
        float right = Side + Room - 14, bottom = End;
        _dropCalendar = AddButton(_calendar.Corner.Y, TallRowHeight, L("Отключить", "Disconnect"), () => Disconnect(CalendarLink.Calendar));
        _dropTasks = AddButton(_tasks.Corner.Y, TallRowHeight, L("Отключить", "Disconnect"), () => Disconnect(CalendarLink.Tasks));
        _guide = AddButton(_tasks.Corner.Y, TallRowHeight, L("Инструкция", "How to"), () =>
        {
            _guide.Button.Renew(); // двойной щелчок открыл бы две вкладки
            Explorer.Run(Guide, null, null);
        });

        var field = new Vector2(Side + 14, bottom - (FieldRow + FieldHeight) / 2);
        var fieldSize = new Vector2(right - ButtonWidth - FieldGap - field.X, FieldHeight);
        _field = Put(new TextField(painter, field, fieldSize, _text, isTyping => isTyping, text => Clipboard.WriteText(desk.Window.Hwnd, text), desk.Refresh, Icons.Link));
        _fieldStop = AddStop(new(field - new Vector2(1), fieldSize + new Vector2(2), FieldHeight / 2 + 1, Connect) { Focused = isHere => _field.SetTyping(isHere) });

        _connect = AddButton(bottom - FieldRow, FieldRow, L("Подключить", "Connect"), Connect);

        // Кнопка у правого края, посередине строки.
        (Button, Stop) AddButton(float top, float height, string name, Action act)
        {
            var (corner, extent) = (new Vector2(right - ButtonWidth, top + (height - ButtonHeight) / 2), new Vector2(ButtonWidth, ButtonHeight));
            var button = Put(new Button(painter, corner, extent, TextStyle.Strong, ButtonLook.Soft, act));
            button.Set(name);
            return (button, AddStop(new(corner - new Vector2(3), extent + new Vector2(6), ButtonHeight / 2 + 3, act)));
        }
    }

    public override void Open()
    {
        base.Open();
        _desk.Holidays.Refresh();
        _desk.Calendar.Refresh();
    }

    /// <summary>Возвращаются сюда и из браузера, где только что исправили сценарий.</summary>
    public override void Activate() => _desk.Calendar.Refresh();

    public override void Close()
    {
        _text.Forget(); // ссылка тайная
        _answer = LinkAnswer.Connected;
    }

    void Connect()
    {
        if (_text.Text.Trim().Length == 0) return;
        _answer = _desk.Calendar.Connect(_text.Text);
        if (_answer != LinkAnswer.Connected) return;
        _text.Forget();
        Desk.Tell();
    }

    void Disconnect(CalendarLink link)
    {
        _answer = LinkAnswer.Connected;
        _desk.Calendar.Disconnect(link);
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
        if (key != VIRTUAL_KEY.VK_RETURN) _answer = LinkAnswer.Connected; // ссылку уже правят
        return true;
    }

    public override void Type(char letter)
    {
        if (!_field.IsTyping) return;
        _answer = LinkAnswer.Connected;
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

        var (calendar, tasks) = (_desk.Calendar.StateOf(CalendarLink.Calendar), _desk.Calendar.StateOf(CalendarLink.Tasks));
        bool hasRoom = calendar is null || tasks is null;
        // Строка ввода одна на обе ссылки, а жалоба стоит у той, о которой речь.
        string? wrongCalendar = _answer switch
        {
            LinkAnswer.NotLink when calendar is null => NotLink(),
            _ => calendar?.Problem,
        };
        string? wrongTasks = _answer switch
        {
            LinkAnswer.NotLink when calendar is not null => NotLink(),
            LinkAnswer.NotTasks => L("Нужна ссылка, которая кончается на /exec", "The right link ends in /exec"),
            _ => tasks?.Problem,
        };
        _calendar.Set(L("Чужой календарь", "Another calendar"), wrongCalendar ?? calendar switch
        {
            null => L("Google, Яндекс, Outlook или iCloud, по ссылке iCal", "Google, Yandex, Outlook or iCloud, by an iCal link"),
            { IsLoaded: false } => L("Подключается…", "Connecting…"),
            { IsEmpty: true } => L("Подключён, но на два месяца вперёд в нём пусто", "Connected, but it has nothing for the next two months"),
            _ => L("Подключён, его события рядом с вашими", "Connected, its events are next to yours"),
        }, wrongCalendar is null ? null : Palette.Red);
        _tasks.Set(L("Задачи Google", "Google Tasks"), wrongTasks ?? tasks switch
        {
            null => L("В ссылку на календарь Google их не включает", "Google leaves them out of the calendar link"),
            { IsLoaded: false } => L("Подключаются…", "Connecting…"),
            { IsEmpty: true } => L("Подключены, но на два месяца вперёд их нет", "Connected, but there are none for the next two months"),
            _ => L("Подключены, стоят на своих днях", "Connected, shown on their days"),
        }, wrongTasks is null ? null : Palette.Red);

        _linkGroup.Show(hasRoom ? 3 : 2);
        End = _linkGroup.Bottom;
        _field.Show(hasRoom);
        _fieldStop.IsShown = hasRoom;
        Show(_connect, hasRoom);
        Show(_dropCalendar, calendar is not null);
        Show(_dropTasks, tasks is not null);
        Show(_guide, tasks is null);
        return !hasRoom ? Never : _field.Update(now, tasks is not null ? L("Ссылка iCal", "iCal link") : calendar is not null ? L("Ссылка на задачи", "Link to the tasks") : L("Ссылка на календарь или на задачи", "Link to a calendar or to tasks"), []);

        static string NotLink() => L("Это не похоже на ссылку", "That doesn't look like a link");

        static void Show((Button Button, Stop Stop) item, bool isShown)
        {
            item.Button.Show(isShown);
            item.Stop.IsShown = isShown;
        }
    }
}
