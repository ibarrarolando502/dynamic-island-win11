using System.Runtime.InteropServices;
using Island.Core.Keys;
using Island.Interop;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Input.KeyboardAndMouse;

namespace Island.Shell;

/// <summary>Сочетания, на которые остров отзывается в любой программе. О нажатиях Windows сообщает его окну.</summary>
sealed class Hotkeys(nint window) : IDisposable
{
    const int VolumeKeys = 1000;
    static readonly (int Key, IslandAction Action)[] s_volume = [(0xAF, IslandAction.VolumeUp), (0xAE, IslandAction.VolumeDown), (0xAD, IslandAction.Mute)];

    readonly List<int> _taken = [];

    /// <param name="takesVolume">Взять и клавиши громкости. Windows о них тогда не узнаёт и своего окна не показывает, а громкость меняет сам остров.</param>
    public void Take(KeyBindings bindings, bool takesVolume)
    {
        Release();
        foreach (var info in ActionInfo.All)
            if (bindings[info.Action] is { } combo) Take((int)info.Action + 1, combo, info.Action);
        if (!takesVolume) return;
        foreach (var (key, action) in s_volume)
            if (new KeyCombo(KeyModifiers.None, key) is var combo && bindings.OwnerOf(combo) is null) Take(VolumeKeys + (int)action, combo, action);
    }

    /// <summary>Сочетание может держать другая программа. Тогда остров обходится без него, а настройки об этом скажут.</summary>
    void Take(int id, KeyCombo combo, IslandAction action)
    {
        // Держать имеет смысл только клавиши уровней: у остальных повтор тут же отменил бы сделанное.
        bool isRepeated = action is IslandAction.VolumeUp or IslandAction.VolumeDown or IslandAction.BrightnessUp or IslandAction.BrightnessDown;
        var modifiers = (HOT_KEY_MODIFIERS)combo.Modifiers | (isRepeated ? 0 : HOT_KEY_MODIFIERS.MOD_NOREPEAT);
        if (PInvoke.RegisterHotKey((HWND)window, id, modifiers, (uint)combo.Key)) _taken.Add(id);
        else Log.Write("клавиши", $"{action}: сочетание держит другая программа, ошибка {Marshal.GetLastPInvokeError()}");
    }

    public void Release()
    {
        foreach (int id in _taken) PInvoke.UnregisterHotKey((HWND)window, id);
        _taken.Clear();
    }

    public void Dispose() => Release();

    /// <param name="id">То, что пришло вместе с сообщением о нажатии.</param>
    public static IslandAction ActionOf(int id) => (IslandAction)(id >= VolumeKeys ? id - VolumeKeys : id - 1);
}
