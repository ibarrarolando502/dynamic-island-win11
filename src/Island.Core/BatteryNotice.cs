namespace Island.Core;

/// <summary>Когда о батарее стоит сказать: подключили или отключили зарядку либо заряд опустился до очередного порога.</summary>
public static class BatteryNotice
{
    public const int Low = 20;

    public static bool IsNeeded(PowerStatus? before, PowerStatus? after)
    {
        if (before is not { } old || after is not { } now) return false;
        if (old.IsPluggedIn != now.IsPluggedIn) return true;
        if (now.IsPluggedIn) return false;
        foreach (int threshold in (ReadOnlySpan<int>)[Low, 10, 5])
            if (old.Percent > threshold && now.Percent <= threshold) return true;
        return false;
    }
}
