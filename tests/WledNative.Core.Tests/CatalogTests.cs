using WledNative.Core.Catalog;
using WledNative.Core.Models;

namespace WledNative.Core.Tests;

public class CatalogTests
{
    private static readonly WledCatalog Cat = WledCatalog.Instance;

    [Fact]
    public void EmbeddedCatalog_IsCompleteAndConsistent()
    {
        Assert.True(Cat.Effects.Count >= 170, $"effects: {Cat.Effects.Count}");
        Assert.True(Cat.Looks.Count >= 36, $"looks: {Cat.Looks.Count}");
        var families = Cat.Families.Select(f => f.Id).ToHashSet();
        Assert.All(Cat.Effects, kv => Assert.Contains(kv.Value.Family, families));
        Assert.All(Cat.Looks, l =>
        {
            Assert.Contains(l.Mood, WledCatalog.Moods);
            Assert.NotNull(Cat.Find(l.Effect));
        });
        foreach (var mood in WledCatalog.Moods) Assert.True(Cat.Looks.Count(l => l.Mood == mood) >= 5, mood);
        Assert.Equal("fire", Cat.Find("fire 2012")!.Family); // case-insensitive lookup
    }

    [Fact]
    public void UnknownEffects_FallBackByMetadata()
    {
        Assert.Equal("audio", Cat.FamilyOf(new EffectInfo { Id = 300, Name = "New Thing", Metadata = EffectMetadata.Parse("x@!;;!;1v") }));
        Assert.Equal("matrix", Cat.FamilyOf(new EffectInfo { Id = 301, Name = "New 2D", Metadata = EffectMetadata.Parse("x@!;;!;2") }));
        Assert.Equal("other", Cat.FamilyOf(new EffectInfo { Id = 302, Name = "New 1D", Metadata = EffectMetadata.Parse("x@!;;!;1") }));
    }

    [Fact]
    public void Capabilities_HideMatrixAndAudioWhereUnsupported()
    {
        var strip = new WledInfo { Leds = new LedInfo { Count = 60 } };
        var twoD = EffectInfoFor("@!;;!;2");
        var oneAndTwo = EffectInfoFor("@!;;!;12");
        var audio = EffectInfoFor("@!;;!;1v");
        Assert.False(strip.Supports(twoD));
        Assert.True(strip.Supports(oneAndTwo));
        Assert.False(strip.Supports(audio));
        var matrixWithMic = new WledInfo { Leds = new LedInfo { Count = 256, Matrix = new MatrixInfo { Width = 16, Height = 16 } },
            Usermods = new System.Text.Json.Nodes.JsonObject { ["AudioReactive"] = new System.Text.Json.Nodes.JsonArray() } };
        Assert.True(matrixWithMic.Supports(twoD));
        Assert.True(matrixWithMic.Supports(audio));
        Assert.True(((WledInfo?)null).Supports(twoD)); // unknown device: don't hide anything

        static EffectInfo EffectInfoFor(string md) => new() { Id = 1, Name = "x", Metadata = EffectMetadata.Parse("x" + md) };
    }

    [Theory]
    [InlineData("Lava", PaletteGroups.Warm, new[] { 0, 0, 0, 0, 80, 180, 0, 0, 160, 255, 80, 0, 255, 255, 255, 200 })]
    [InlineData("Ocean", PaletteGroups.Cool, new[] { 0, 0, 20, 80, 100, 0, 100, 200, 200, 0, 200, 220 })]
    [InlineData("Forest", PaletteGroups.Green, new[] { 0, 0, 60, 0, 128, 40, 160, 40, 255, 110, 200, 60 })]
    [InlineData("Rainbow", PaletteGroups.Rainbow, new[] { 0, 255, 0, 0, 85, 0, 255, 0, 170, 0, 0, 255, 255, 255, 0, 0 })]
    [InlineData("Pastel", PaletteGroups.Pastel, new[] { 0, 255, 220, 230, 128, 230, 240, 255, 255, 240, 255, 230 })]
    [InlineData("Sakura", PaletteGroups.Pink, new[] { 0, 200, 20, 120, 128, 255, 60, 200, 255, 220, 0, 160 })]
    public void PaletteGroups_ClassifyByColor(string name, string expected, int[] flat)
    {
        var stops = flat.Chunk(4).Select(c => new PaletteStop(c[0], new WledColor((byte)c[1], (byte)c[2], (byte)c[3]))).ToList();
        Assert.Equal(expected, PaletteGroups.Classify(new PaletteInfo { Id = 1, Name = name, Stops = stops }));
    }

    [Fact]
    public void PaletteGroups_SlotPalettesAreYourColors()
    {
        var p = new PaletteInfo { Id = 3, Name = "* Colors 1&2", Stops = [new PaletteStop(0, WledColor.Black, "c1"), new PaletteStop(255, WledColor.Black, "c2")] };
        Assert.Equal(PaletteGroups.YourColors, PaletteGroups.Classify(p));
    }

    [Fact]
    public void Look_ToPatch_ResolvesNamesToDeviceIds()
    {
        var effects = new List<EffectInfo> { Fx(0, "Solid"), Fx(66, "Fire 2012") };
        var palettes = new List<PaletteInfo> { new() { Id = 0, Name = "Default" }, new() { Id = 35, Name = "Fire" } };
        var look = new Look { Name = "Fireplace", Effect = "fire 2012", Palette = "Fire", Speed = 40, Intensity = 160, Colors = ["#FF8800", "bad", "#000000"], Brightness = 120 };
        var patch = look.ToPatch(effects, palettes, rgbw: true)!;
        var seg = patch["seg"]!.AsObject();
        Assert.Equal(66, seg["fx"]!.GetValue<int>());
        Assert.Equal(35, seg["pal"]!.GetValue<int>());
        Assert.Equal(40, seg["sx"]!.GetValue<int>());
        Assert.Equal(4, seg["col"]![0]!.AsArray().Count); // RGBW
        Assert.Empty(seg["col"]![1]!.AsArray());         // invalid hex -> leave slot unchanged
        Assert.Equal(120, patch["bri"]!.GetValue<int>());
        Assert.True(patch["on"]!.GetValue<bool>());
        Assert.Null(new Look { Effect = "Nope" }.ToPatch(effects, palettes, false));

        static EffectInfo Fx(int id, string name) => new() { Id = id, Name = name, Metadata = EffectMetadata.Parse(name) };
    }
}

public class DisplayColorTests
{
    [Fact]
    public void WhiteChannel_IsBlendedIntoDisplayColor()
    {
        Assert.Equal(new WledColor(10, 20, 30), new WledColor(10, 20, 30).Display()); // no white: unchanged
        var pureWhite = new WledColor(0, 0, 0, 255);
        var warm = pureWhite.Display(0);
        var cold = pureWhite.Display(255);
        Assert.Equal(new WledColor(255, 180, 107), warm);
        Assert.Equal(new WledColor(244, 243, 255), cold);
        Assert.True(warm.B < cold.B && warm.R > cold.R);
        var mixed = new WledColor(255, 0, 0, 128).Display(255); // red + half cold white
        Assert.Equal(255, mixed.R);
        Assert.InRange(mixed.G, 115, 125);
        Assert.InRange(mixed.B, 125, 130);
        Assert.Equal(0, mixed.W);
    }
}
