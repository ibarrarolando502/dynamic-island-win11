namespace Island.Core.Tests;

public class PictureTests
{
    /// <summary>Одноцветный квадрат, у которого точки, где <paramref name="isEmpty"/>, прозрачные.</summary>
    static Picture Square(int size, byte shade, Func<int, int, bool>? isEmpty = null)
    {
        var pixels = new byte[size * size * 4];
        for (int i = 0; i < size * size; i++)
            if (isEmpty?.Invoke(i % size, i / size) != true) (pixels[4 * i], pixels[4 * i + 1], pixels[4 * i + 2], pixels[4 * i + 3]) = (shade, shade, shade, 255);
        return new(pixels, size);
    }

    static byte Alpha(Picture picture, int x, int y) => picture.Pixels[4 * (y * picture.Size + x) + 3];

    [Fact]
    public void Photo_becomes_a_circle()
    {
        var photo = Square(48, 200);
        Assert.True(photo.IsFull);
        var circle = photo.ToCircle();
        Assert.False(circle.IsFull);
        Assert.True(photo.IsFull); // сама она прежняя
        Assert.Equal([0, 0, 0, 0], new[] { Alpha(circle, 0, 0), Alpha(circle, 47, 0), Alpha(circle, 0, 47), Alpha(circle, 47, 47) });
        Assert.Equal([255, 255, 255], new[] { Alpha(circle, 24, 24), Alpha(circle, 24, 1), Alpha(circle, 46, 24) });
        for (int y = 0; y < 48; y++)
            for (int x = 0; x < 48; x++)
            {
                Assert.Equal(Alpha(circle, x, y), Alpha(circle, 47 - x, y)); // ровный
                Assert.Equal(Alpha(circle, x, y), Alpha(circle, y, x));
                Assert.True(circle.Pixels[4 * (y * 48 + x)] <= Alpha(circle, x, y)); // альфа умножена
            }
    }

    [Fact]
    public void Same_drawing_is_recognised_and_another_is_not()
    {
        static bool Outside(int x, int y) => (x - 23.5f) * (x - 23.5f) + (y - 23.5f) * (y - 23.5f) > 24 * 24;
        static bool Smaller(int x, int y) => (x - 23.5f) * (x - 23.5f) + (y - 23.5f) * (y - 23.5f) > 23 * 23; // тот же значок, но с полями
        var logo = Square(48, 160, Outside);
        Assert.True(logo.LooksLike(logo));
        Assert.True(logo.LooksLike(Square(48, 160, Smaller)));
        Assert.False(logo.LooksLike(Square(48, 60, Outside)));
        Assert.False(logo.LooksLike(Square(48, 160, (x, y) => !Outside(x, y))));
        Assert.True(logo.LooksLike(Square(76, 160)));               // значок другого размера и без прозрачных углов
        Assert.True(Square(48, 250).LooksLike(Square(48, 250).ToCircle())); // картинку отправителя уже обрезали
        Assert.False(Square(48, 160, (x, _) => x < 24).LooksLike(Square(48, 160, (x, _) => x >= 24)));
        Assert.True(Square(1, 9).LooksLike(Square(48, 9)));
    }

    [Fact]
    public void Face_stands_with_a_badge_and_a_logo_stands_alone()
    {
        var (icon, face) = (Square(8, 200), Square(8, 40));
        var item = new AppNotification(1, "Telegram", "бро", "231", default, icon, Face: face);
        Assert.Equal((face, icon), item.Pictures);
        Assert.Equal((face, null), (item with { Icon = null }).Pictures);
        Assert.Equal((icon, null), (item with { Face = null }).Pictures);
        Assert.Equal((icon, null), (item with { Face = Square(48, 201).ToCircle() }).Pictures); // вместо фотографии программа прислала свой же значок
    }
}
