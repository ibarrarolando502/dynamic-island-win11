namespace Island.Core.Tests;

public class FavoriteTests
{
    [Theory]
    [InlineData("Кино — Группа крови", "Группа крови", "Кино")]
    [InlineData("  Kavinsky — Nightcall ", "Nightcall", "Kavinsky")]
    [InlineData("AC/DC — Highway to Hell — Live", "Highway to Hell — Live", "AC/DC")]
    [InlineData("Просто название", "Просто название", "")]
    [InlineData("Дефис-в-названии - не разделитель", "Дефис-в-названии - не разделитель", "")]
    public void Reads_a_line_of_the_file(string line, string title, string artist)
    {
        var track = Favorite.Parse(line);
        Assert.Equal(new Favorite(title, artist), track);
        Assert.Equal(track, Favorite.Parse(track!.ToString())); // записанное читается тем же
    }

    [Fact]
    public void Skips_blank_lines()
    {
        Assert.Null(Favorite.Parse(""));
        Assert.Null(Favorite.Parse("   "));
    }

    [Fact]
    public void Names_the_track_in_one_line() =>
        Assert.Equal(new Favorite("Две строки", "Исполнитель"), Favorite.Of(new() { Title = "Две\nстроки", Artist = " Исполнитель " }));

    /// <summary>Плеер мог назвать трек как угодно, но, отмеченный и прочитанный из файла, он должен остаться собой: иначе звезда погасла бы, а второй щелчок записал бы его ещё раз.</summary>
    [Theory]
    [InlineData("Кино — Группа крови", "")]
    [InlineData("Концерт", "Оркестр — Дирижёр")]
    [InlineData("Группа крови", "Кино")]
    [InlineData("— без начала", "")]
    [InlineData("Просто название", "")]
    public void Knows_a_saved_track_again(string title, string artist)
    {
        var track = Favorite.Of(new() { Title = title, Artist = artist });
        Assert.Equal(track, Favorite.Parse(track.ToString()));
    }
}
