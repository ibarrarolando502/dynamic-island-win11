namespace Island.Core.Tests;

public class AccentColorTests
{
    static byte[] Picture(params (Rgb Color, int Count)[] areas) =>
        [.. areas.SelectMany(area => Enumerable.Repeat(area.Color, area.Count)).SelectMany(c => new byte[] { c.B, c.G, c.R, 255 })];

    static double Contrast(Rgb color)
    {
        static double Luminance(Rgb c) => 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
        static double Linear(byte v) => v / 255.0 is var x && x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
        return (Luminance(color) + 0.05) / (Luminance(new(0x0B, 0x0B, 0x0D)) + 0.05);
    }

    static int Spread(Rgb c) => Math.Max(c.R, Math.Max(c.G, c.B)) - Math.Min(c.R, Math.Min(c.G, c.B));

    static void AssertNeutral(Rgb color)
    {
        Assert.Equal(0, Spread(color));
        Assert.InRange(color.R, 190, 240);
    }

    [Fact]
    public void Black_and_white_cover_gives_light_grey()
    {
        AssertNeutral(AccentColor.From(Picture((new(0, 0, 0), 50), (new(128, 128, 128), 50), (new(255, 255, 255), 50))));
        AssertNeutral(AccentColor.From(Picture((new(0, 0, 0), 100))));
    }

    [Fact]
    public void Compression_noise_does_not_colour_a_grey_cover() =>
        AssertNeutral(AccentColor.From(Picture((new(120, 124, 121), 100), (new(60, 57, 60), 100))));

    [Fact]
    public void Nothing_visible_gives_light_grey()
    {
        AssertNeutral(AccentColor.From([]));
        AssertNeutral(AccentColor.From(new byte[400]));
    }

    [Theory]
    [InlineData(200, 20, 20)]
    [InlineData(20, 20, 200)]
    [InlineData(0, 0, 255)]
    [InlineData(20, 60, 20)]
    [InlineData(40, 0, 60)]
    [InlineData(255, 255, 0)]
    [InlineData(0, 255, 255)]
    [InlineData(70, 40, 10)]
    public void Any_colour_is_readable_on_black_and_stays_a_colour(byte r, byte g, byte b)
    {
        var accent = AccentColor.From(Picture((new(r, g, b), 100)));
        Assert.True(Contrast(accent) >= 7, $"{accent}: {Contrast(accent):0.0}");
        Assert.True(Spread(accent) >= 50, $"{accent}");
    }

    [Fact]
    public void Hue_is_preserved()
    {
        var red = AccentColor.From(Picture((new(150, 10, 10), 100)));
        Assert.True(red.R > red.G + 50 && red.R > red.B + 50, $"{red}");
        var blue = AccentColor.From(Picture((new(10, 10, 150), 100)));
        Assert.True(blue.B > blue.R + 50 && blue.B > blue.G + 30, $"{blue}");
        var green = AccentColor.From(Picture((new(10, 110, 20), 100)));
        Assert.True(green.G > green.R + 50 && green.G > green.B + 50, $"{green}");
    }

    [Fact]
    public void Vivid_spot_wins_over_pale_background()
    {
        var accent = AccentColor.From(Picture((new(150, 165, 185), 850), (new(230, 40, 30), 150)));
        Assert.True(accent.R > accent.B + 50, $"{accent}");
    }

    [Fact]
    public void A_few_stray_pixels_do_not_decide() =>
        AssertNeutral(AccentColor.From(Picture((new(20, 20, 20), 995), (new(255, 0, 0), 5))));

    [Fact]
    public void Different_hues_are_not_mixed_into_mud()
    {
        var accent = AccentColor.From(Picture((new(220, 30, 30), 600), (new(30, 180, 60), 400)));
        Assert.True(accent.R > accent.G + 50, $"{accent}");
    }

    [Fact]
    public void Half_transparent_pixels_count_with_their_real_colour()
    {
        byte[] half = [.. Enumerable.Repeat(new byte[] { 0, 0, 100, 128 }, 100).SelectMany(p => p)];
        var accent = AccentColor.From(half);
        Assert.True(accent.R > accent.G + 50 && accent.R > accent.B + 50, $"{accent}");
    }
}
