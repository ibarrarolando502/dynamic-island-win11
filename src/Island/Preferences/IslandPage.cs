using System.Numerics;
using Island.Core;
using Island.Interop;
using Island.Rendering;
using Island.Views;

namespace Island.Preferences;

/// <summary>Где остров стоит и как себя ведёт.</summary>
sealed class IslandPage : PreferencePage
{
    static readonly (Placement Placement, string Name, string About)[] s_places =
    [
        (Placement.Tuck, "Прячется за край", "Пока под ним окно, от острова видна только тонкая полоска"),
        (Placement.Strip, "Своя полоса", "Развёрнутые окна начинаются под островом"),
        (Placement.Over, "Поверх окон", "Уступает только полноэкранным программам"),
    ];

    readonly Desk _desk;
    readonly List<(Row Row, TextLabel Check)> _placement = [];
    readonly List<(Switch Switch, Func<bool> IsOn)> _switches = [];
    readonly Row _notifications;
    NotificationAccess _access;
    readonly Row? _update;
    string _updateNote = "Щёлкните, чтобы проверить, нет ли новой";
    bool _isChecking, _isUpdateReady;
    bool _isAsking; // уведомления только что включили, и Windows может захотеть спросить

    public IslandPage(Painter painter, Vector2 position, Vector2 size, Desk desk) : base(painter, position, size)
    {
        _desk = desk;
        _access = desk.Notifications.Access;
        var settings = desk.Settings;

        var places = AddGroup("Место на экране");
        foreach (var (placement, name, about) in s_places)
        {
            var row = AddRow(places, TallRowHeight, 40, () =>
            {
                settings.Placement = placement;
                Desk.Tell();
            }, choice: places);
            row.Set(name, about);
            var check = new TextLabel(painter, TextStyle.Icon(15), new(Room - Row.Inset - 24, 0), new(24, TallRowHeight), TextAlignment.Right);
            row.Put(check.Visual);
            _placement.Add((row, check));
        }

        var behavior = AddGroup("Поведение");
        AddSwitch("Раскрывать под курсором", "Выключите, чтобы открывать только клавишами и щелчком", () => settings.OpensOnHover, value => settings.OpensOnHover = value);
        AddSwitch("Прятать в полноэкранных программах", "Играм и фильмам остров не мешает", () => settings.HideInFullscreen, value => settings.HideInFullscreen = value);
        AddSwitch("Громкость и яркость только на острове", "Окно Windows больше не появляется", () => settings.ReplacesLevelWindow, value => settings.ReplacesLevelWindow = value);
        _notifications = AddSwitch("Уведомления на острове", "", () => settings.ReadNotifications && settings.ShowNotifications && desk.Notifications.Access is not (NotificationAccess.Denied or NotificationAccess.NeedsPermission), SetNotifications);
        AddSwitch("Запускать вместе с Windows", "Остров появится сразу после входа", () => settings.StartWithWindows, value => settings.StartWithWindows = value);

        if (Setup.Updates.IsPossible)
        {
            behavior = AddGroup("Обновления");
            AddSwitch("Обновляться самому", "Новая версия встаёт, пока вас нет за компьютером", () => settings.UpdatesItself, value => settings.UpdatesItself = value);
            _update = AddRow(behavior, TallRowHeight, 0, CheckUpdate);
        }

        Row AddSwitch(string name, string about, Func<bool> isOn, Action<bool> change)
        {
            var row = AddRow(behavior, TallRowHeight, Switch.Dimensions.X + 16, () =>
            {
                change(!isOn());
                Desk.Tell();
            });
            row.Set(name, about);
            // Щёлкают по всей строке, поэтому сам переключатель здесь только картинка.
            var picture = new Switch(painter, new(Room - Row.Inset - Switch.Dimensions.X, (TallRowHeight - Switch.Dimensions.Y) / 2), _ => { });
            row.Put(picture.Visual);
            _switches.Add((picture, isOn));
            return row;
        }
    }

    /// <summary>Первый щелчок проверяет, а если новая версия нашлась, второй её ставит.</summary>
    async void CheckUpdate()
    {
        if (_isChecking) return;
        (_isChecking, _updateNote) = (true, _isUpdateReady ? "Ставлю" : "Проверяю");
        _desk.Refresh();
        if (_isUpdateReady)
        {
            bool isStarted = await Task.Run(Setup.Updates.Install); // если вышло, это окно закроется вместе с островом
            (_isUpdateReady, _isChecking, _updateNote) = (false, isStarted, isStarted ? "Ставлю" : "Поставить не вышло. Щёлкните, чтобы проверить ещё раз");
            _desk.Refresh();
            return;
        }
        var (state, version) = await Task.Run(() => Setup.Updates.Ask(isAsked: true));
        _isUpdateReady = state == Setup.UpdateState.Ready;
        (_isChecking, _updateNote) = (false, state switch
        {
            Setup.UpdateState.Ready => $"Готова версия {version}. Щёлкните ещё раз, чтобы поставить",
            Setup.UpdateState.None => "Новее пока нет",
            Setup.UpdateState.Broken => "Новая версия есть, но выложена с ошибкой. Попробуйте завтра",
            _ => "Проверить не вышло. Возможно, нет связи",
        });
        _desk.Refresh();
    }

    void SetNotifications(bool isOn)
    {
        _isAsking = isOn;
        if (isOn)
        {
            _desk.Settings.ShowNotifications = true;
            _desk.Notifications.RequestAccess();
        }
        else _desk.Notifications.Disconnect();
    }

    public override double Update(double now)
    {
        foreach (var ((row, check), place) in _placement.Zip(s_places))
        {
            bool isChosen = _desk.Settings.Placement == place.Placement;
            row.Stop!.IsChosen = isChosen;
            check.Set(isChosen ? Icons.Check : "", Palette.Ink);
        }
        var access = _desk.Notifications.Access;
        if (access != _access)
        {
            _access = access;
            Desk.Tell(); // разрешение дали или отобрали: острову пора прочитать уведомления заново
            if (_isAsking && access == NotificationAccess.NeedsPermission) _desk.Notifications.RequestAccess();
            _isAsking &= access == NotificationAccess.NeedsSetup;
        }
        _notifications.Set("Уведомления на острове", access switch
        {
            NotificationAccess.NeedsPermission => "Windows спросит, можно ли острову их читать",
            NotificationAccess.Denied => "Доступ закрыт. Щёлкните, чтобы открыть параметры Windows",
            _ => "Вместо окошек Windows. Остров читает их сам и никуда не отправляет",
        });
        _update?.Set($"Версия {Setup.Installer.Version}", _updateNote);
        foreach (var (picture, isOn) in _switches) picture.Set(isOn());
        return Never;
    }
}
