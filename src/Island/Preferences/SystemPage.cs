using System.Numerics;
using Island.Interop;
using Island.Rendering;
using Island.Setup;

namespace Island.Preferences;

/// <summary>То, что относится ко всей программе: язык, запуск, обновления и журнал.</summary>
sealed class SystemPage : PreferencePage
{
    /// <summary>Языки названы на самих себе: так их найдёт и тот, кто нынешнего не понимает.</summary>
    readonly (string? Code, string Name)[] _tongues = [(null, L("Как в Windows", "Same as Windows")), ("ru", "Русский"), ("en", "English")];

    readonly Desk _desk;
    readonly Row? _update;
    readonly Row _log;
    string _updateNote = L("Щёлкните, чтобы проверить, нет ли новой", "Click to check for a newer one"), _logNote = LogHint;
    bool _isChecking, _isUpdateReady;

    static string LogHint => L("Если что-то не работает, пришлите этот файл автору", "If something doesn't work, send this file to the author");

    public SystemPage(Painter painter, Vector2 position, Vector2 size, Desk desk) : base(painter, position, size)
    {
        _desk = desk;
        var settings = desk.Settings;

        var tongues = AddGroup(L("Язык, Language", "Language"));
        foreach (var (code, name) in _tongues) AddChoice(tongues, name, "", () => settings.Language == code, () =>
        {
            settings.Language = code;
            if (settings.IsEnglish != IsEnglish) desk.Retell(); // окно говорит уже на другом языке
        });

        AddSwitch(AddGroup(L("Запуск", "Startup")), L("Запускать вместе с Windows", "Start with Windows"), L("Остров появится сразу после входа", "The island appears right after you sign in"), () => settings.StartWithWindows, value => settings.StartWithWindows = value);

        if (Updates.IsPossible)
        {
            var updates = AddGroup(L("Обновления", "Updates"));
            AddSwitch(updates, L("Обновляться самому", "Update by itself"), L("Новая версия встаёт, пока вас нет за компьютером", "A new version installs while you are away"), () => settings.UpdatesItself, value => settings.UpdatesItself = value);
            _update = AddRow(updates, TallRowHeight, 0, CheckUpdate);
        }

        var workshop = AddGroup(L("Режим разработчика", "Developer mode"));
        AddSwitch(workshop, L("Подробный журнал", "Detailed log"), L("Что делает остров. Тексты сообщений и имена в него не попадают", "What the island does. Message texts and names are never written"), () => settings.KeepsLog, value =>
        {
            (settings.KeepsLog, _logNote) = (value, LogHint);
            Log.Start("настройки"); // пишет и это окно
        });
        _log = AddRow(workshop, TallRowHeight, 0, ShowLog);
    }

    /// <summary>Первый щелчок проверяет, а если новая версия нашлась, второй её ставит.</summary>
    async void CheckUpdate()
    {
        if (_isChecking) return;
        (_isChecking, _updateNote) = (true, _isUpdateReady ? L("Ставлю", "Installing") : L("Проверяю", "Checking"));
        _desk.Refresh();
        if (_isUpdateReady)
        {
            bool isStarted = await Task.Run(Updates.Install); // если вышло, это окно закроется вместе с островом
            (_isUpdateReady, _isChecking, _updateNote) = (false, isStarted, isStarted ? L("Ставлю", "Installing") : L("Поставить не вышло. Щёлкните, чтобы проверить ещё раз", "Couldn't install it. Click to check again"));
            _desk.Refresh();
            return;
        }
        var (state, version) = await Task.Run(() => Updates.Ask(isAsked: true));
        _isUpdateReady = state == UpdateState.Ready;
        (_isChecking, _updateNote) = (false, state switch
        {
            UpdateState.Ready => L($"Готова версия {version}. Щёлкните ещё раз, чтобы поставить", $"Version {version} is ready. Click again to install"),
            UpdateState.None => L("Новее пока нет", "You have the latest one"),
            UpdateState.Broken => L("Новая версия есть, но выложена с ошибкой. Попробуйте завтра", "There is a new version, but it was published with an error. Try tomorrow"),
            _ => L("Проверить не вышло. Возможно, нет связи", "Couldn't check. Maybe there is no connection"),
        });
        _desk.Refresh();
    }

    void ShowLog()
    {
        bool isThere = File.Exists(Log.FilePath);
        _logNote = isThere ? LogHint : L("Журнала пока нет. Включите его или проверьте уведомления на странице «Остров»", "No log yet. Turn it on, or check the notifications on the Island page");
        _desk.Refresh();
        if (isThere) Services.Explorer.Reveal(Log.FilePath);
    }

    public override double Update(double now)
    {
        _update?.Set(L($"Версия {Installer.Version}", $"Version {Installer.Version}"), _updateNote);
        _log.Set(L("Показать журнал", "Show the log"), _logNote);
        ShowChosen();
        return Never;
    }
}
