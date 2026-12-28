using System.Text;
using System.Xml.Linq;
using Island.Core.Dock;

namespace Island.Core.Tests;

public class WifiTests
{
    const int Open = 1, Enterprise = 6, Wpa2 = 7, Wpa3 = 9, Owe = 10, Aes = 4;

    static string Hex(string name) => System.Convert.ToHexString(Encoding.UTF8.GetBytes(name));
    static SeenNetwork Seen(string name, int quality = 80, int auth = Wpa2, string profile = "", bool isConnected = false) => new(Hex(name), quality, auth, auth == Open ? 0 : Aes, profile, isConnected);
    static string Names(IEnumerable<WifiNetwork> items) => string.Join(' ', items.Select(its => its.Name));

    [Fact]
    public void One_network_is_one_row_however_often_Windows_names_it()
    {
        var all = WifiList.Arrange([Seen("Дом", 40), Seen("Дом", 90, profile: "Дом 2", isConnected: true), Seen("Дом", 10)], ["Дом 2"], "Дом 2", []);
        var its = Assert.Single(all);
        Assert.Equal(("Дом", 4, WifiLock.Password, true, true), (its.Name, its.Bars, its.Lock, its.IsKnown, its.IsConnected));
    }

    [Fact]
    public void Same_name_with_another_lock_is_another_network() => Assert.Equal(2, WifiList.Arrange([Seen("Cafe", auth: Open), Seen("Cafe")], [], "", []).Count);

    [Fact]
    public void Hidden_networks_have_nothing_to_show() => Assert.Empty(WifiList.Arrange([Seen(""), Seen("  ")], [], "", []));

    [Fact]
    public void Connected_goes_first_then_known_then_strong() =>
        Assert.Equal("on known loud quiet", Names(WifiList.Arrange([Seen("quiet", 20), Seen("loud", 95), Seen("known", 5, profile: "known"), Seen("on", 1, profile: "on", isConnected: true)], [], "", [])));

    [Fact]
    public void Rows_stay_where_they_were_while_the_page_is_open()
    {
        var first = WifiList.Arrange([Seen("a", 90), Seen("b", 60)], [], "", []);
        string[] order = [.. first.Select(its => its.Id)];
        Assert.Equal("a b c", Names(WifiList.Arrange([Seen("c", 99), Seen("b", 95), Seen("a", 10)], [], "", order)));
        Assert.Equal("b a", Names(WifiList.Arrange([Seen("b", 95, profile: "b", isConnected: true), Seen("a", 10)], [], "", order))); // к которой подключились, та и сверху
    }

    [Fact]
    public void Without_permission_only_known_networks_are_left()
    {
        var all = WifiList.Arrange(null, ["Дача", "Дом"], "Дом", []);
        Assert.Equal("Дом Дача", Names(all));
        Assert.All(all, its => Assert.Equal((0, true), (its.Bars, its.IsKnown)));
        Assert.True(all[0].IsConnected);
    }

    [Theory]
    [InlineData("1234567", false)]
    [InlineData("12345678", true)]
    [InlineData("пароль123", false)]
    [InlineData("with space and ~", true)]
    [InlineData("0123456789abcdefABCDEF0123456789abcdefABCDEF0123456789abcdef0123", true)]
    [InlineData("0123456789abcdefABCDEF0123456789abcdefABCDEF0123456789abcdef012g", false)]
    public void Password_is_checked_before_Windows_sees_it(string text, bool isGood) => Assert.Equal(isGood, WifiList.IsPassword(text));

    static string Value(string profile, string name) => XDocument.Parse(profile).Descendants().FirstOrDefault(its => its.Name.LocalName == name)?.Value ?? "";

    [Theory]
    [InlineData(Wpa2, "WPA2PSK", "AES", "auto", "")]
    [InlineData(Wpa3, "WPA3SAE", "AES", "auto", "true")]
    [InlineData(4, "WPAPSK", "AES", "auto", "")]
    public void Profile_with_a_password(int auth, string name, string cipher, string mode, string isMixed)
    {
        string profile = WifiList.ProfileOf(Seen("Дом & <сад>", auth: auth), "a<b&c\"d'e", "Дом & <сад> 2")!;
        Assert.Equal(("Дом & <сад> 2", name, cipher, mode, isMixed, "passPhrase", "a<b&c\"d'e", Hex("Дом & <сад>")),
            (Value(profile, "name"), Value(profile, "authentication"), Value(profile, "encryption"), Value(profile, "connectionMode"), Value(profile, "transitionMode"), Value(profile, "keyType"), Value(profile, "keyMaterial"), Value(profile, "hex")));
    }

    [Theory]
    [InlineData(Open, "open", "none")]
    [InlineData(Owe, "OWE", "AES")]
    public void Open_network_is_not_joined_by_itself(int auth, string name, string cipher)
    {
        string profile = WifiList.ProfileOf(Seen("Cafe", auth: auth), null, "Cafe")!;
        Assert.Equal((name, cipher, "manual", ""), (Value(profile, "authentication"), Value(profile, "encryption"), Value(profile, "connectionMode"), Value(profile, "sharedKey")));
    }

    [Fact]
    public void Work_network_and_forgotten_password_are_not_ours()
    {
        Assert.Null(WifiList.ProfileOf(Seen("Work", auth: Enterprise), "12345678", "Work"));
        Assert.Null(WifiList.ProfileOf(Seen("Home"), null, "Home")); // без ключа пароль спросило бы окошко самой Windows
        Assert.Equal(WifiLock.Windows, WifiList.LockOf(Seen("Work", auth: Enterprise)));
        var wep = Seen("Old", auth: Open) with { Cipher = 0x101 }; // «открытая», но с шифром
        Assert.Equal(WifiLock.Windows, WifiList.LockOf(wep));
        Assert.Null(WifiList.ProfileOf(wep, null, "Old"));
    }

    [Fact]
    public void New_network_never_takes_the_name_of_a_known_one()
    {
        Assert.Equal("Cafe", WifiList.FreeName("Cafe", ["Home"]));
        Assert.Equal("Cafe 3", WifiList.FreeName("Cafe", ["Cafe", "Cafe 2"]));
    }

    [Theory]
    [InlineData(100, 4)]
    [InlineData(74, 3)]
    [InlineData(49, 2)]
    [InlineData(0, 1)]
    public void Bars(int quality, int bars) => Assert.Equal(bars, WifiList.BarsOf(quality));
}

public class GadgetsTests
{
    [Theory]
    [InlineData(4, 6, GadgetKind.Headphones)]
    [InlineData(4, 1, GadgetKind.Headphones)]
    [InlineData(4, 5, GadgetKind.Speaker)]
    [InlineData(5, 2, GadgetKind.Gamepad)]
    [InlineData(5, 0x10, GadgetKind.Keyboard)]
    [InlineData(5, 0x20, GadgetKind.Mouse)]
    [InlineData(2, 3, GadgetKind.Phone)]
    [InlineData(7, 1, GadgetKind.Watch)]
    [InlineData(6, 1, GadgetKind.Other)]
    public void Kind_by_class(int major, int minor, GadgetKind kind) => Assert.Equal(kind, Gadgets.KindOf([], major, minor, null));

    [Theory]
    [InlineData(961, GadgetKind.Keyboard)]
    [InlineData(962, GadgetKind.Mouse)]
    [InlineData(964, GadgetKind.Gamepad)]
    [InlineData(0x0941, GadgetKind.Headphones)]
    [InlineData(0x0841, GadgetKind.Speaker)]
    [InlineData(193, GadgetKind.Watch)]
    [InlineData(0, GadgetKind.Other)]
    public void Kind_by_appearance(int look, GadgetKind kind) => Assert.Equal(kind, Gadgets.KindOf([], null, null, look));

    [Fact]
    public void Category_helps_when_numbers_do_not()
    {
        Assert.Equal(GadgetKind.Gamepad, Gadgets.KindOf(["Input.Gaming"], null, null, null));
        Assert.Equal(GadgetKind.Headphones, Gadgets.KindOf(["Communication", "Audio.Headphone"], 0, 0, 0));
        Assert.Equal(GadgetKind.Other, Gadgets.KindOf([], null, null, null));
    }

    [Fact]
    public void Connected_go_first_and_rows_do_not_jump_afterwards()
    {
        Gadget[] items = [new("1", "b", GadgetKind.Mouse), new("2", "a", GadgetKind.Mouse), new("3", "z", GadgetKind.Headphones, IsConnected: true)];
        var first = Gadgets.Arrange(items, []);
        Assert.Equal("3 2 1", string.Join(' ', first.Select(its => its.Id)));
        items[0] = items[0] with { IsConnected = true };
        Assert.Equal("3 2 1 4", string.Join(' ', Gadgets.Arrange([.. items, new("4", "0", GadgetKind.Phone, IsConnected: true)], [.. first.Select(its => its.Id)]).Select(its => its.Id)));
    }
}
