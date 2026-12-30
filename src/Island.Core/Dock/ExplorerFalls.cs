namespace Island.Core.Dock;

/// <summary>
/// Падения проводника, пока остров прячет его панель. Одно случается у каждого, а два подряд — повод думать на себя: тогда лучше отступить, чем оставить человека без рабочего стола.
/// </summary>
public sealed class ExplorerFalls
{
    /// <summary>Столько секунд между падениями — ещё подряд.</summary>
    public const double Near = 60;

    double _last = double.NegativeInfinity;

    /// <summary>Коды ошибок Windows начинаются отсюда. Перезапуск из диспетчера задач оставляет единицу, обычный выход — ноль, а команды PowerShell и программы на .NET — минус один.</summary>
    const uint Error = 0x80000000, Killed = uint.MaxValue;

    /// <param name="code">С чем процесс закончился.</param>
    /// <returns>true, если пора отступить.</returns>
    public bool Add(uint code, double now)
    {
        if (code is < Error or Killed) return false;
        bool isAgain = now - _last <= Near;
        _last = isAgain ? double.NegativeInfinity : now; // отступив, счёт начинают заново: панель могут включить снова
        return isAgain;
    }
}
