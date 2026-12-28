using Island.Core.Dock;

namespace Island.Core.Tests;

public class QuickItemsTests
{
    [Fact]
    public void Everything_usual_is_shown_and_the_rest_waits()
    {
        var choice = new QuickChoice([]);
        Assert.Equal([QuickItem.Quiet, QuickItem.Microphone], Enum.GetValues<QuickItem>().Where(item => !choice[item]));
        Assert.False(choice.IsChanged);
        Assert.Empty(choice.Lines);
    }

    [Fact]
    public void Only_changes_are_remembered()
    {
        var choice = new QuickChoice([]) { [QuickItem.Battery] = false, [QuickItem.Microphone] = true, [QuickItem.Volume] = true };
        Assert.Equal(["Microphone=1", "Battery=0"], choice.Lines);
        var again = new QuickChoice(choice.Lines);
        Assert.False(again[QuickItem.Battery]);
        Assert.True(again[QuickItem.Microphone]);
        again[QuickItem.Battery] = true; // передумал
        Assert.Equal(["Microphone=1"], again.Lines);
        again.Reset();
        Assert.False(again.IsChanged);
    }

    [Fact]
    public void Foreign_and_broken_lines_are_skipped()
    {
        var choice = new QuickChoice(["", "=", "Battery", "Battery=2", "Battery=0=0", "5=0", "Mixer=0", "Volume=1", "Wifi=0"]);
        Assert.Equal(["Wifi=0"], choice.Lines);
    }
}
