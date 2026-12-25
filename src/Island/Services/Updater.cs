using Island.Core;
using Island.Settings;
using Island.Setup;
using Island.Shell;

namespace Island.Services;

/// <summary>Раз в день узнаёт, нет ли новой версии, и ставит её, когда это никому не помешает: остров при этом на пару секунд исчезает.</summary>
sealed class Updater
{
    /// <summary>Первый раз — чуть погодя: сразу после входа в Windows и сети ещё нет, и без того всем тесно.</summary>
    const double FirstCheck = 90, Day = 24 * 3600, Retry = 3600, CalmCheck = 60;

    readonly AppSettings _settings;
    readonly Func<bool> _isCalm;
    readonly MessageLoop.Alarm _alarm;
    bool _isReady;

    /// <param name="isCalm">Никто не заметит, если остров сейчас перезапустится.</param>
    public Updater(MessageLoop loop, AppSettings settings, Func<bool> isCalm)
    {
        (_settings, _isCalm) = (settings, isCalm);
        _alarm = loop.CreateAlarm(Look);
        if (Updates.IsPossible) _alarm.Due = Clock.Now + FirstCheck;
    }

    async void Look(double now)
    {
        if (!_settings.UpdatesItself) (_isReady, _alarm.Due) = (false, now + Day);
        else if (!_isReady)
        {
            var (state, _) = await Task.Run(() => Updates.Ask(isAsked: false));
            _isReady = state == UpdateState.Ready;
            _alarm.Due = Clock.Now + (_isReady ? CalmCheck : state == UpdateState.Failed ? Retry : Day);
        }
        else if (!_isCalm()) _alarm.Due = now + CalmCheck;
        else
        {
            (_isReady, _alarm.Due) = (false, now + Day); // пригодится, только если установщику что-то помешает: иначе он сейчас закроет остров
            Updates.Install();
        }
    }
}
