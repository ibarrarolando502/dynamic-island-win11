namespace Island.Core.Tests;

/// <summary>Первые строки — с настоящего компьютера, где наушники Windows звала динамиками.</summary>
public class SoundTraitsTests
{
    const string Speaker = @"%windir%\system32\mmres.dll,-3010", Headphone = @"%windir%\system32\mmres.dll,-3011", Headset = @"%windir%\system32\mmres.dll,-3015", Screen = @"%windir%\system32\mmres.dll,-3017";

    [Theory]
    [InlineData("Динамики (Realtek(R) Audio)", 1, Speaker, false, true, SoundDeviceKind.Headphones)] // сзади, но рядом воткнут и микрофон: гарнитура
    [InlineData("Динамики (Realtek(R) Audio)", 1, Speaker, false, false, SoundDeviceKind.Speakers)]
    [InlineData("Динамики (Realtek(R) Audio)", 1, Speaker, true, false, SoundDeviceKind.Headphones)] // спереди
    [InlineData("Realtek HD Audio 2nd output (Realtek(R) Audio)", 3, Headphone, false, false, SoundDeviceKind.Headphones)]
    [InlineData("Realtek Digital Output (Realtek(R) Audio)", 8, @"%windir%\system32\mmres.dll,-3013", false, true, SoundDeviceKind.Speakers)]
    [InlineData("VG259QMR5A (NVIDIA High Definition Audio)", 9, Screen, false, false, SoundDeviceKind.Monitor)]
    [InlineData("SteelSeries Sonar - Chat (SteelSeries Sonar Virtual Audio Device)", 5, Headset, false, false, SoundDeviceKind.Headphones)]
    [InlineData("Динамики (USB Audio)", 1, Headphone, false, false, SoundDeviceKind.Headphones)] // значок сменили в параметрах звука
    [InlineData("Динамики (USB Audio)", 1, Headset, false, false, SoundDeviceKind.Headphones)]
    [InlineData("Мои наушники (USB Audio)", 1, Speaker, false, false, SoundDeviceKind.Headphones)] // назвали в Windows сами
    [InlineData("Динамики (Galaxy Buds2 Pro)", 1, Speaker, false, false, SoundDeviceKind.Headphones)]
    [InlineData("Динамики (Logitech G432 Gaming Headset)", 1, Speaker, false, false, SoundDeviceKind.Headphones)]
    [InlineData("", 0, "", false, false, SoundDeviceKind.Speakers)]
    public void Tells_headphones_from_speakers(string name, uint form, string icon, bool isInFront, bool hasMicrophone, SoundDeviceKind kind) =>
        Assert.Equal(kind, new SoundTraits(name, form, icon, isInFront, hasMicrophone).Kind(hasBattery: false));

    [Fact]
    public void Speakers_of_a_laptop_are_its_own()
    {
        Assert.Equal(SoundDeviceKind.Laptop, new SoundTraits("Динамики (Realtek(R) Audio)", 1, Speaker).Kind(hasBattery: true));
        Assert.Equal(SoundDeviceKind.Headphones, new SoundTraits("Динамики (Realtek(R) Audio)", 1, Speaker, IsInFront: true).Kind(hasBattery: true));
    }

    [Theory]
    [InlineData(false, false, true, SoundDeviceKind.Headphones)] // остров ошибся: это наушники
    [InlineData(true, false, false, SoundDeviceKind.Speakers)] // колонки, а рядом отдельный микрофон
    [InlineData(true, true, false, SoundDeviceKind.Laptop)] // не наушники — значит, снова свои динамики ноутбука, а не колонки
    [InlineData(true, false, null, SoundDeviceKind.Headphones)]
    [InlineData(false, true, null, SoundDeviceKind.Laptop)]
    public void Believes_what_it_is_told(bool hasMicrophone, bool hasBattery, bool? isHeadphones, SoundDeviceKind kind) =>
        Assert.Equal(kind, new SoundTraits("Динамики (Realtek(R) Audio)", 1, Speaker, HasMicrophone: hasMicrophone).Kind(hasBattery, isHeadphones));

    [Theory]
    [InlineData("Динамики (Realtek(R) Audio)", SoundDeviceKind.Headphones, "Наушники (Realtek(R) Audio)")]
    [InlineData("Speakers (USB Audio)", SoundDeviceKind.Headphones, "Наушники (USB Audio)")]
    [InlineData("Динамики", SoundDeviceKind.Headphones, "Наушники")]
    [InlineData("Мои Динамики (USB Audio)", SoundDeviceKind.Headphones, "Мои Динамики (USB Audio)")] // своё имя остаётся
    [InlineData("Динамики (Realtek(R) Audio)", SoundDeviceKind.Speakers, "Динамики (Realtek(R) Audio)")]
    [InlineData("Наушники (Realtek(R) Audio)", SoundDeviceKind.Speakers, "Динамики (Realtek(R) Audio)")] // сказали, что это не наушники
    [InlineData("Наушники (WH-1000XM5)", SoundDeviceKind.Headphones, "Наушники (WH-1000XM5)")]
    public void Names_it_for_what_it_is(string name, SoundDeviceKind kind, string expected) => Assert.Equal(expected, new SoundTraits(name, 1).NameAs(kind));

    [Theory]
    [InlineData("Динамики (Steam Streaming Speakers)", true)]
    [InlineData("Динамики (Steam Streaming Microphone)", true)]
    [InlineData("Динамики (Realtek(R) Audio)", false)]
    [InlineData("CABLE Input (VB-Audio Virtual Cable)", false)] // этот поставили нарочно
    public void Knows_outputs_nobody_hears(string name, bool isTechnical) => Assert.Equal(isTechnical, new SoundTraits(name, 1).IsTechnical);
}
