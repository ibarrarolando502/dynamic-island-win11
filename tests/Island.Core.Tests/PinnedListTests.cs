using Island.Core.Dock;

namespace Island.Core.Tests;

public class PinnedListTests
{
    static string Read(string json) => string.Join('|', PinnedList.Parse(json).Select(its => its.IsLink ? $"[{its.Name}]" : its.Name));

    [Fact]
    public void Windows_pins_are_read_in_order() => Assert.Equal(
        @"[%ALLUSERSPROFILE%\Microsoft\Windows\Start Menu\Programs\Microsoft Edge.lnk]|Microsoft.WindowsStore_8wekyb3d8bbwe!App|Microsoft.Windows.Explorer",
        Read("""{"pinnedList":[{"desktopAppLink":"%ALLUSERSPROFILE%\\Microsoft\\Windows\\Start Menu\\Programs\\Microsoft Edge.lnk"},{"packagedAppId":"Microsoft.WindowsStore_8wekyb3d8bbwe!App"},{"desktopAppId":"Microsoft.Windows.Explorer"}]}"""));

    [Fact]
    public void Letters_of_any_alphabet_survive() => Assert.Equal(@"[C:\Игры\Кафе ""У моря"".lnk]", Read("""{ "pinnedList" : [ { "desktopAppLink" : "C:\\\u0418\u0433\u0440\u044b\\Кафе \"У моря\".lnk" } ] }"""));

    [Fact]
    public void Unknown_fields_are_skipped() => Assert.Equal("A!App|B!App", Read("""{"applyOnce":true,"pinnedList":[{"packagedAppId":"A!App","size":"packagedAppId"},{"secondaryTile":{"tileId":"T","packagedAppId":""}},{"note":"packagedAppId","packagedAppId":"B!App"}],"source":"x"}"""));

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("{\"pinnedList\":[]}")]
    [InlineData("не то")]
    [InlineData("{\"pinnedList\":[{\"packagedAppId\"")]
    [InlineData("\"")]
    [InlineData("\"\\")]
    [InlineData("\"packagedAppId\":\"\\u12")]
    public void Broken_text_is_not_an_error(string json) => Assert.True(PinnedList.Parse(json).Count <= 1);
}
