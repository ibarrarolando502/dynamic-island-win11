using Island.Core.Dock;

namespace Island.Core.Tests;

public class TaskbandTests
{
    static byte[] Record(params byte[] item) => [0, .. BitConverter.GetBytes(item.Length), .. item];

    static readonly byte[] s_one = [4, 0, 1, 2, 3, 0, 9, 0, 0], s_two = [5, 0, 7, 7, 7, 0, 0];

    [Fact]
    public void ReadsInOrder() => Assert.Equal([s_one, s_two], Taskband.Parse([.. Record(s_one), .. Record(s_two), 0xFF]));

    [Fact]
    public void NothingIsPinned()
    {
        Assert.Empty(Taskband.Parse([]));
        Assert.Empty(Taskband.Parse([0xFF]));
    }

    [Fact]
    public void AddsMissingEnd() => Assert.Equal([s_one], Taskband.Parse([.. Record(s_one[..^2]), 0xFF]));

    [Fact]
    public void DropsWhatFollowsTheEnd() => Assert.Equal([s_one, s_two], Taskband.Parse([.. Record([.. s_one, 8, 8, 8]), .. Record(s_two), 0xFF, 0, 1]));

    [Theory]
    [InlineData(new byte[] { 0, 0 })] // пустой: это рабочий стол, закрепить его нельзя
    [InlineData(new byte[] { })]
    [InlineData(new byte[] { 200, 0, 1, 2 })] // звено длиннее предмета
    [InlineData(new byte[] { 1, 0, 1, 0, 0 })] // короче собственной длины
    [InlineData(new byte[] { 4, 0, 1, 2, 5 })] // обрывок следующего
    public void SkipsBroken(byte[] item) => Assert.Equal([s_two], Taskband.Parse([.. Record(item), .. Record(s_two), 0xFF]));

    [Theory]
    [InlineData(uint.MaxValue)]
    [InlineData(100u)]
    public void StopsAtWrongSize(uint size) => Assert.Equal([s_one], Taskband.Parse([.. Record(s_one), 0, .. BitConverter.GetBytes(size), 4, 0, 1, 2]));

    [Fact]
    public void SurvivesGarbage()
    {
        byte[] whole = [.. Record(s_one), .. Record(s_two), 0xFF];
        for (int length = 0; length <= whole.Length; length++) Taskband.Parse(whole.AsSpan(0, length));
        var random = new Random(1);
        var noise = new byte[300];
        for (int i = 0; i < 5000; i++)
        {
            random.NextBytes(noise);
            noise.AsSpan(2, 3).Clear(); // иначе первая же длина почти всегда невозможна
            foreach (var item in Taskband.Parse(noise)) Assert.Equal([0, 0], item[^2..]);
        }
    }
}
