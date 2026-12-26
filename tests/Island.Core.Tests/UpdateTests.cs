using System.Security.Cryptography;
using System.Text;

namespace Island.Core.Tests;

public class UpdateTests
{
    const string Hash = "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF";

    static readonly ECDsa s_key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    static readonly byte[] s_public = s_key.ExportSubjectPublicKeyInfo();

    static string Sign(string text, ECDsa? key = null) => $"{text}signature {System.Convert.ToBase64String((key ?? s_key).SignData(Encoding.UTF8.GetBytes(text), HashAlgorithmName.SHA256))}\n";

    [Fact]
    public void Reads_what_the_author_has_signed()
    {
        string note = Sign($"version 1.2\nsha256 {Hash.ToLowerInvariant()}\nТаймер стал точнее.\nИсправлены мелочи.\n");
        Assert.Equal(new Update(new(1, 2, 0), Hash, "Таймер стал точнее.\nИсправлены мелочи."), Update.Read(note, s_public));
        Assert.NotNull(Update.Read(note.Replace("\n", "\r\n"), s_public)); // по дороге могли поменяться переводы строк
        Assert.Equal("", Update.Read(Sign($"version 1.0.1\nsha256 {Hash}\n"), s_public)!.Notes);
    }

    [Fact]
    public void Believes_nobody_else()
    {
        string text = $"version 9.9\nsha256 {Hash}\n", note = Sign(text);
        using var stranger = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Assert.Null(Update.Read(Sign(text, stranger), s_public));                    // подписал чужой
        Assert.Null(Update.Read(note.Replace(Hash, Hash[1..] + "0"), s_public));    // подменили установщик
        Assert.Null(Update.Read(note.Replace("9.9", "99.9"), s_public));
        Assert.Null(Update.Read("version 100\n" + note, s_public));                 // дописали своё
        Assert.Null(Update.Read(text, s_public));                                    // подписи нет вовсе
        Assert.Null(Update.Read(text + "signature не она\n", s_public));
        Assert.Null(Update.Read("", s_public));
        Assert.Null(Update.Read("<html>Not Found</html>", s_public));
        Assert.Null(Update.Read(note, []));                                          // ключа нет
    }

    [Theory]
    [InlineData("version один\nsha256 " + Hash + "\n")]
    [InlineData("version 1.0\nsha256 1234\n")]
    [InlineData("version 1.0\n")]
    [InlineData("sha256 " + Hash + "\nversion 1.0\n")]
    public void Refuses_a_signed_nonsense(string text) => Assert.Null(Update.Read(Sign(text), s_public));

    [Fact]
    public void Knows_which_version_is_newer()
    {
        Assert.Equal(Update.Normal(new(1, 0)), Update.Normal(new(1, 0, 0, 0)));
        Assert.True(Update.Normal(new(1, 0, 1)) > Update.Normal(new(1, 0)));
        Assert.True(Update.Normal(new(1, 10)) > Update.Normal(new(1, 9, 9)));
    }

    [Fact]
    public void News_without_a_translation_is_shown_as_it_is()
    {
        Assert.Equal("Плеер стал лучше\nИ таймер", Update.InTongue("Плеер стал лучше\nИ таймер"));
        Assert.Equal("Плеер стал лучше", Update.InTongue("Плеер стал лучше\nen: The player is better"));
        Assert.Equal("The player is better", Update.InTongue("en: The player is better")); // русского нет, но сказать что-то нужно
        Assert.Equal("", Update.InTongue(""));
    }
}
