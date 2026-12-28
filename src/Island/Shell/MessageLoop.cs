using Island.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Island.Shell;

/// <summary>Цикл сообщений с точными будильниками. Пока ни один не заведён, поток спит и не тратит процессор.</summary>
sealed unsafe class MessageLoop
{
    readonly List<Alarm> _alarms = [];
    // Обычные таймеры окон идут с шагом 15,6 мс, для 60 обновлений в секунду этого мало.
    readonly HANDLE _timer = PInvoke.CreateWaitableTimerEx(null, default(PCWSTR), PInvoke.CREATE_WAITABLE_TIMER_HIGH_RESOLUTION, 0x1F0003 /* TIMER_ALL_ACCESS */);
    bool _running;

    /// <summary>Одноразовый вызов в назначенное время. Чтобы повторить, действие заводит будильник снова.</summary>
    public sealed class Alarm(Action<double> action)
    {
        public double Due { get; set; } = double.PositiveInfinity;

        internal void Run(double now)
        {
            Due = double.PositiveInfinity;
            action(now);
        }
    }

    public Alarm CreateAlarm(Action<double> action)
    {
        var alarm = new Alarm(action);
        _alarms.Add(alarm);
        return alarm;
    }

    /// <summary>Тот, кто завёл будильник, закрывается раньше самой программы.</summary>
    public void Remove(params ReadOnlySpan<Alarm> alarms)
    {
        foreach (var alarm in alarms)
        {
            alarm.Due = double.PositiveInfinity;
            _alarms.Remove(alarm);
        }
    }

    public void Quit() => _running = false;

    public void Run()
    {
        _running = true;
        while (_running)
        {
            double due = double.PositiveInfinity;
            foreach (var alarm in _alarms) due = Math.Min(due, alarm.Due);

            bool hasDue = !double.IsPositiveInfinity(due);
            if (hasDue)
            {
                // Каждый раз заново: во сне компьютера таймер стоит, а Clock идёт. Проснувшись, система шлёт окнам сообщение, и срок поправится.
                long relative = -Math.Max(1, (long)((due - Clock.Now) * 1e7)); // отрицательное — «через столько», в сотнях наносекунд
                PInvoke.SetWaitableTimer(_timer, &relative, 0, null, null, false);
            }
            HANDLE timer = _timer;
            PInvoke.MsgWaitForMultipleObjectsEx(hasDue ? 1u : 0, &timer, uint.MaxValue, QUEUE_STATUS_FLAGS.QS_ALLINPUT, MSG_WAIT_FOR_MULTIPLE_OBJECTS_EX_FLAGS.MWMO_INPUTAVAILABLE);

            while (_running && PInvoke.PeekMessage(out var message, default, 0, 0, PEEK_MESSAGE_REMOVE_TYPE.PM_REMOVE))
            {
                PInvoke.TranslateMessage(in message); // из нажатий клавиш получаются буквы
                PInvoke.DispatchMessage(in message);
            }

            RunDueAlarms();
        }
    }

    /// <summary>Вызывается и снаружи, пока сообщения разбирает чужой цикл — например, открытое меню.</summary>
    public void RunDueAlarms()
    {
        double now = Clock.Now;
        // Точно в срок таймер может разбудить на доли миллисекунды раньше.
        for (int i = 0; i < _alarms.Count; i++)
            if (_alarms[i].Due <= now + 0.0005) _alarms[i].Run(Math.Max(now, _alarms[i].Due));
    }
}
