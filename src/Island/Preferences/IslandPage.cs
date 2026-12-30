using System.Numerics;
using Island.Core;
using Island.Rendering;

namespace Island.Preferences;

/// <summary>Сам остров: где он стоит, как себя ведёт и что на нём показывать.</summary>
sealed class IslandPage : PreferencePage
{
    readonly Desk _desk;
    readonly Row _notifications, _test;
    NotificationAccess _access;
    string _testNote = L("Остров пошлёт одно сам себе и скажет, где оно пропало", "The island sends itself one and tells where it got lost");
    bool _isTesting;
    bool _isAsking; // уведомления только что включили, и Windows может захотеть спросить

    public IslandPage(Painter painter, Vector2 position, Vector2 size, Desk desk) : base(painter, position, size)
    {
        (_desk, _access) = (desk, desk.Notifications.Access);
        var settings = desk.Settings;

        var places = AddGroup(L("Место на экране", "Place on the screen"));
        AddPlace(Placement.Tuck, L("Прячется за край", "Hides behind the edge"), L("Пока под ним окно, от острова видна только тонкая полоска", "While a window is under it, only a thin strip is visible"));
        AddPlace(Placement.Strip, L("Своя полоса", "Its own strip"), L("Развёрнутые окна начинаются под островом", "Maximized windows start below the island"));
        AddPlace(Placement.Over, L("Поверх окон", "On top of windows"), L("Уступает только полноэкранным программам", "Gives way only to full-screen apps"));

        var behavior = AddGroup(L("Поведение", "Behavior"));
        AddSwitch(behavior, L("Раскрывать под курсором", "Open under the pointer"), L("Выключите, чтобы открывать только клавишами и щелчком", "Turn off to open it only with keys or a click"), () => settings.OpensOnHover, value => settings.OpensOnHover = value);
        AddSwitch(behavior, L("Прятать в полноэкранных программах", "Hide in full-screen apps"), L("Играм и фильмам остров не мешает", "The island stays out of games and movies"), () => settings.HideInFullscreen, value => settings.HideInFullscreen = value);
        AddSwitch(behavior, L("Громкость и яркость только на острове", "Volume and brightness only on the island"), L("Окно Windows больше не появляется", "The Windows pop-up no longer appears"), () => settings.ReplacesLevelWindow, value => settings.ReplacesLevelWindow = value);

        var messages = AddGroup(L("Уведомления", "Notifications"));
        _notifications = AddSwitch(messages, L("Уведомления на острове", "Notifications on the island"), "", () => settings.ReadNotifications && settings.ShowNotifications && desk.Notifications.Access is not (NotificationAccess.Denied or NotificationAccess.NeedsPermission), SetNotifications);
        _test = AddRow(messages, TallRowHeight, 0, TestNotifications);

        void AddPlace(Placement placement, string name, string about) => AddChoice(places, name, about, () => settings.Placement == placement, () => settings.Placement = placement);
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

    async void TestNotifications()
    {
        if (_isTesting) return;
        (_isTesting, _testNote) = (true, L("Проверяю", "Checking"));
        _desk.Refresh();
        (_testNote, _isTesting) = (await Services.NotificationCheck.Run(), false);
        _desk.Refresh();
    }

    public override double Update(double now)
    {
        var access = _desk.Notifications.Access;
        if (access != _access)
        {
            _access = access;
            Desk.Tell(); // разрешение дали или отобрали: острову пора прочитать уведомления заново
            if (_isAsking && access == NotificationAccess.NeedsPermission) _desk.Notifications.RequestAccess();
            _isAsking &= access == NotificationAccess.NeedsSetup;
        }
        _notifications.Set(L("Уведомления на острове", "Notifications on the island"), access switch
        {
            NotificationAccess.NeedsPermission => L("Windows спросит, можно ли острову их читать", "Windows will ask if the island may read them"),
            NotificationAccess.Denied => L("Доступ закрыт. Щёлкните, чтобы открыть параметры Windows", "Access is closed. Click to open Windows Settings"),
            _ => L("Никуда их не отправляет, историю за неделю хранит зашифрованной", "Never sends them anywhere, keeps a week of history encrypted"),
        });
        _test.Set(L("Проверить уведомления", "Check notifications"), _testNote);
        ShowChosen();
        return Never;
    }
}
