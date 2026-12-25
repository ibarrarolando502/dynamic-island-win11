using System.Diagnostics;

namespace Island.Core;

/// <summary>Единое монотонное время приложения в секундах. Перевод системных часов на него не влияет.</summary>
public static class Clock
{
    public static double Now => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;
}
