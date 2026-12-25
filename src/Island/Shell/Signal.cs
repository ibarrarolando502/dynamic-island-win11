using Windows.Win32;

namespace Island.Shell;

/// <summary>Что говорят работающему острову другие процессы этой же программы: вторая копия и окно настроек.</summary>
enum Signal : uint
{
    /// <summary>Показать остров, если его спрятали.</summary>
    Show,
    /// <summary>В реестре новые настройки.</summary>
    SettingsChanged,
    /// <summary>В настройках выбирают сочетание: пока остров держит свои клавиши, до окна настроек они не доходят.</summary>
    ReleaseKeys,
    TakeKeys,
}

static class Signals
{
    /// <summary>Класс скрытого окна, которому шлют сигналы. Имя программы в нём затем, чтобы пробная копия не говорила с настоящим островом.</summary>
    public const string WindowClass = Program.Name + ".Tray";
    public const uint Message = PInvoke.WM_APP + 2;

    public static bool IsIslandRunning => !PInvoke.FindWindow(WindowClass, null).IsNull;

    /// <summary>Если остров не запущен, сигнал пропадает: настройки он всё равно прочтёт при запуске.</summary>
    public static void Send(Signal signal)
    {
        var window = PInvoke.FindWindow(WindowClass, null);
        if (!window.IsNull) PInvoke.PostMessage(window, Message, (nuint)signal, default);
    }
}
