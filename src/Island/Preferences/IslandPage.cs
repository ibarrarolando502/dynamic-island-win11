using System.Numerics;
using Island.Core;
using Island.Interop;
using Island.Rendering;
using Island.Views;

namespace Island.Preferences;

/// <summary>Где остров стоит и как себя ведёт.</summary>
sealed class IslandPage : PreferencePage
{
    readonly (Placement Placement, string Name, string About)[] _places =
    [
        (Placement.Tuck, L("Прячется за край", "Hides behind the edge"), L("Пока под ним окно, от острова видна только тонкая полоска", "While a window is under it, only a thin strip is visible")),
        (Placement.Strip, L("Своя полоса", "Its own strip"), L("Развёрнутые окна начинаются под островом", "Maximized windows start below the island")),
        (Placement.Over, L("Поверх окон", "On top of windows"), L("Уступает только полноэкранным программам", "Gives way only to full-screen apps")),
    ];

    readonly Desk _desk;
    /// <summary>Языки названы на самих себе: так их найдёт и тот, кто нынешнего не понимает.</summary>
    readonly (string? Code, string Name)[] _tongues = [(null, L("Как в Windows", "Same as Windows")), ("ru", "Русский"), ("en", "English")];

    readonly List<(Row Row, TextLabel Check)> _placement = [], _language = [];
    readonly List<(Switch Switch, Func<bool> IsOn)> _switches = [];
    readonly Row _notifications;
    NotificationAccess _access;
    readonly Row? _update;
    readonly Row _test;
    string _updateNote = L("Щёлкните, чтобы проверить, нет ли новой", "Click to check for a newer one"), _testNote = L("Остров пошлёт одно сам себе и скажет, где оно пропало", "The island sends itself one and tells where it got lost");
    bool _isChecking, _isUpdateReady, _isTesting;
    bool _isAsking; // уведомления только что включили, и Windows может захотеть спросить

    public IslandPage(Painter painter, Vector2 position, Vector2 size, Desk desk) : base(painter, position, size)
    {
        _desk = desk;
        _access = desk.Notifications.Access;
        var settings = desk.Settings;

        var tongues = AddGroup(L("Язык, Language", "Language"));
        foreach (var (code, name) in _tongues) _language.Add(AddChoice(tongues, RowHeight, name, "", () => settings.Language = code));

        var places = AddGroup(L("Место на экране", "Place on the screen"));
        foreach (var (placement, name, about) in _places) _placement.Add(AddChoice(places, TallRowHeight, name, about, () => settings.Placement = placement));

        (Row, TextLabel) AddChoice(RowGroup group, float height, string name, string about, Action choose)
        {
            var row = AddRow(group, height, 40, () =>
            {
                choose();
                Desk.Tell();
                if (settings.IsEnglish != IsEnglish) desk.Retell(); // окно говорит уже на другом языке
            }, choice: group);
            row.Set(name, about);
            var check = new TextLabel(painter, TextStyle.Icon(15), new(Room - Row.Inset - 24, 0), new(24, height), TextAlignment.Right);
            row.Put(check.Visual);
            return (row, check);
        }

        var behavior = AddGroup(L("Панель задач", "Taskbar"));
        AddSwitch(L("Своя панель вместо панели Windows", "Island taskbar instead of the Windows one"), L("Под развёрнутым окном уходит вниз и возвращается к курсору", "Slides away under a maximized window and returns to the pointer"), () => settings.OwnTaskbar, value => settings.OwnTaskbar = value).Tag("BETA");
        AddSwitch(L("Клавиша Win открывает «Пуск» этой панели", "The Win key opens this taskbar's Start"), L("А Win+S — её поиск. В играх на весь экран клавиши остаются как были", "And Win+S opens its search. Full-screen games keep the keys as they were"), () => settings.CatchesWin, value => settings.CatchesWin = value);

        behavior = AddGroup(L("Поведение", "Behavior"));
        AddSwitch(L("Раскрывать под курсором", "Open under the pointer"), L("Выключите, чтобы открывать только клавишами и щелчком", "Turn off to open it only with keys or a click"), () => settings.OpensOnHover, value => settings.OpensOnHover = value);
        AddSwitch(L("Прятать в полноэкранных программах", "Hide in full-screen apps"), L("Играм и фильмам остров не мешает", "The island stays out of games and movies"), () => settings.HideInFullscreen, value => settings.HideInFullscreen = value);
        AddSwitch(L("Громкость и яркость только на острове", "Volume and brightness only on the island"), L("Окно Windows больше не появляется", "The Windows pop-up no longer appears"), () => settings.ReplacesLevelWindow, value => settings.ReplacesLevelWindow = value);
        _notifications = AddSwitch(L("Уведомления на острове", "Notifications on the island"), "", () => settings.ReadNotifications && settings.ShowNotifications && desk.Notifications.Access is not (NotificationAccess.Denied or NotificationAccess.NeedsPermission), SetNotifications);
        AddSwitch(L("Запускать вместе с Windows", "Start with Windows"), L("Остров появится сразу после входа", "The island appears right after you sign in"), () => settings.StartWithWindows, value => settings.StartWithWindows = value);

        if (Setup.Updates.IsPossible)
        {
            behavior = AddGroup(L("Обновления", "Updates"));
            AddSwitch(L("Обновляться самому", "Update by itself"), L("Новая версия встаёт, пока вас нет за компьютером", "A new version installs while you are away"), () => settings.UpdatesItself, value => settings.UpdatesItself = value);
            _update = AddRow(behavior, TallRowHeight, 0, CheckUpdate);
        }

        behavior = AddGroup(L("Режим разработчика", "Developer mode"));
        AddSwitch(L("Подробный журнал", "Detailed log"), L("Что делает остров. Тексты сообщений и имена в него не попадают", "What the island does. Message texts and names are never written"), () => settings.KeepsLog, value =>
        {
            settings.KeepsLog = value;
            Log.Start("настройки"); // пишет и это окно
        });
        _test = AddRow(behavior, TallRowHeight, 0, TestNotifications);
        AddRow(behavior, TallRowHeight, 0, ShowLog).Set(L("Показать журнал", "Show the log"), L("Если что-то не работает, пришлите этот файл автору", "If something doesn't work, send this file to the author"));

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
        (_isChecking, _updateNote) = (true, _isUpdateReady ? L("Ставлю", "Installing") : L("Проверяю", "Checking"));
        _desk.Refresh();
        if (_isUpdateReady)
        {
            bool isStarted = await Task.Run(Setup.Updates.Install); // если вышло, это окно закроется вместе с островом
            (_isUpdateReady, _isChecking, _updateNote) = (false, isStarted, isStarted ? L("Ставлю", "Installing") : L("Поставить не вышло. Щёлкните, чтобы проверить ещё раз", "Couldn't install it. Click to check again"));
            _desk.Refresh();
            return;
        }
        var (state, version) = await Task.Run(() => Setup.Updates.Ask(isAsked: true));
        _isUpdateReady = state == Setup.UpdateState.Ready;
        (_isChecking, _updateNote) = (false, state switch
        {
            Setup.UpdateState.Ready => L($"Готова версия {version}. Щёлкните ещё раз, чтобы поставить", $"Version {version} is ready. Click again to install"),
            Setup.UpdateState.None => L("Новее пока нет", "You have the latest one"),
            Setup.UpdateState.Broken => L("Новая версия есть, но выложена с ошибкой. Попробуйте завтра", "There is a new version, but it was published with an error. Try tomorrow"),
            _ => L("Проверить не вышло. Возможно, нет связи", "Couldn't check. Maybe there is no connection"),
        });
        _desk.Refresh();
    }

    async void TestNotifications()
    {
        if (_isTesting) return;
        (_isTesting, _testNote) = (true, L("Проверяю", "Checking"));
        _desk.Refresh();
        (_testNote, _isTesting) = (await Services.NotificationCheck.Run(), false);
        _desk.Refresh();
    }

    void ShowLog()
    {
        if (File.Exists(Log.FilePath)) Services.Explorer.Reveal(Log.FilePath);
        else
        {
            _testNote = L("Журнала пока нет. Включите его или проверьте уведомления", "No log yet. Turn it on or check the notifications");
            _desk.Refresh();
        }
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
        foreach (var (choice, place) in _placement.Zip(_places)) Mark(choice, _desk.Settings.Placement == place.Placement);
        foreach (var (choice, tongue) in _language.Zip(_tongues)) Mark(choice, _desk.Settings.Language == tongue.Code);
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
        _update?.Set(L($"Версия {Setup.Installer.Version}", $"Version {Setup.Installer.Version}"), _updateNote);
        _test.Set(L("Проверить уведомления", "Check notifications"), _testNote);
        foreach (var (picture, isOn) in _switches) picture.Set(isOn());
        return Never;

        static void Mark((Row Row, TextLabel Check) choice, bool isChosen)
        {
            choice.Row.Stop!.IsChosen = isChosen;
            choice.Check.Set(isChosen ? Icons.Check : "", Palette.Ink);
        }
    }
}
