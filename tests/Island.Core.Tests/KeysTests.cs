using Island.Core.Keys;

namespace Island.Core.Tests;

public class KeysTests
{
    const KeyModifiers Usual = KeyModifiers.Control | KeyModifiers.Alt;

    [Theory]
    [InlineData("Ctrl+Alt+P", Usual, 'P')]
    [InlineData("alt + ctrl + p", Usual, 'P')]
    [InlineData("Ctrl+Shift+Win+F12", KeyModifiers.Control | KeyModifiers.Shift | KeyModifiers.Windows, 0x7B)]
    [InlineData("VolumeUp", KeyModifiers.None, 0xAF)]
    [InlineData("Ctrl+Alt+Right", Usual, 0x27)]
    [InlineData("Alt+Num7", KeyModifiers.Alt, 0x67)]
    public void Text_becomes_keys(string text, KeyModifiers modifiers, int key) => Assert.Equal(new KeyCombo(modifiers, key), KeyCombo.Parse(text));

    [Theory]
    [InlineData("")]
    [InlineData("Ctrl+")]
    [InlineData("Ctrl+Alt")]
    [InlineData("Hyper+P")]
    [InlineData("Ctrl+Ж")]
    public void Nonsense_is_no_combo(string text) => Assert.Null(KeyCombo.Parse(text));

    [Fact]
    public void Every_key_survives_the_registry()
    {
        int known = 0;
        for (int key = 1; key < 0xFF; key++)
        {
            var combo = new KeyCombo(Usual, key);
            if (!combo.IsUsable) continue;
            known++;
            Assert.Equal(combo, KeyCombo.Parse(combo.ToString()));
            Assert.Equal(3, combo.Labels.Count);
        }
        Assert.InRange(known, 100, 140);
    }

    [Theory]
    [InlineData(KeyModifiers.None, 'P', false)]
    [InlineData(KeyModifiers.Shift, 'P', false)]
    [InlineData(KeyModifiers.None, 0x0D, false)]
    [InlineData(KeyModifiers.Alt, 'P', true)]
    [InlineData(KeyModifiers.None, 0x70, true)]
    [InlineData(KeyModifiers.Shift, 0x70, true)]
    [InlineData(KeyModifiers.None, 0xAF, true)]
    [InlineData(Usual, 0x11, false)] // сам Ctrl
    public void Typing_keys_stay_with_the_user(KeyModifiers modifiers, int key, bool isUsable) => Assert.Equal(isUsable, new KeyCombo(modifiers, key).IsUsable);

    [Fact]
    public void Defaults_are_complete_and_do_not_clash()
    {
        Assert.Equal(Enum.GetValues<IslandAction>().Order(), ActionInfo.All.Select(info => info.Action).Order());
        var combos = ActionInfo.All.Select(info => info.Default).OfType<KeyCombo>().ToList();
        Assert.Equal(combos.Count, combos.Distinct().Count());
        Assert.All(combos, combo => Assert.True(combo.IsUsable));
        Assert.DoesNotContain(new KeyCombo(Usual, 0x2E), combos); // Ctrl+Alt+Del Windows не отдаёт никому
        Assert.Empty(KeyBindings.Default.Write());
    }

    [Fact]
    public void Changes_survive_the_registry()
    {
        var combo = new KeyCombo(KeyModifiers.Alt, 'Q');
        var bindings = KeyBindings.Default.With(IslandAction.Player, combo).With(IslandAction.Files, null);
        Assert.Equal(["Player=Alt+Q", "Files="], bindings.Write());
        var read = KeyBindings.Read(bindings.Write());
        Assert.Equal((combo, null, KeyBindings.Default[IslandAction.Timer]), (read[IslandAction.Player], read[IslandAction.Files], read[IslandAction.Timer]));
    }

    [Fact]
    public void Taken_combo_leaves_its_former_owner()
    {
        var combo = KeyBindings.Default[IslandAction.Calendar]!.Value;
        var bindings = KeyBindings.Default.With(IslandAction.Player, combo);
        Assert.Equal(IslandAction.Player, bindings.OwnerOf(combo));
        Assert.Null(bindings[IslandAction.Calendar]);
        // Поменялись местами: порядок строк в реестре не должен потерять ни одного из двух.
        var swapped = bindings.With(IslandAction.Calendar, KeyBindings.Default[IslandAction.Player]);
        var read = KeyBindings.Read(swapped.Write());
        Assert.Equal(IslandAction.Player, read.OwnerOf(combo));
        Assert.Equal(IslandAction.Calendar, read.OwnerOf(KeyBindings.Default[IslandAction.Player]!.Value));
    }

    [Fact]
    public void Foreign_lines_are_skipped() =>
        Assert.Empty(KeyBindings.Read(["", "Player", "Dance=Ctrl+D", "Player=P", "Timer=Ctrl+Alt+Ы", "99=Ctrl+Alt+Q"]).Write());
}
