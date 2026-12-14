using System.Text.Json;
using System.Text.Json.Nodes;
using WledNative.Core.Api;
using WledNative.Core.Models;

namespace WledNative.Core.Tests;

public class ParsingTests
{
    [Fact]
    public void EffectMetadata_Empty_ShowsSpeedIntensityAndAllColors()
    {
        var m = EffectMetadata.Parse("");
        Assert.Equal("Effect speed", m.Sliders[0]);
        Assert.Equal("Effect intensity", m.Sliders[1]);
        Assert.Null(m.Sliders[2]);
        Assert.All(m.Colors, Assert.NotNull);
        Assert.True(m.UsesPalette);
    }

    [Fact]
    public void EffectMetadata_ParsesLabelsColorsPaletteFlagsDefaults()
    {
        var m = EffectMetadata.Parse("Fire 2012@!,Spark rate,,,,Boost;;!;1;sx=64,ix=160,m12=1");
        Assert.Equal("Effect speed", m.Sliders[0]);
        Assert.Equal("Spark rate", m.Sliders[1]);
        Assert.Null(m.Sliders[2]);
        Assert.Equal("Boost", m.Options[0]);
        Assert.Null(m.Options[1]);
        Assert.All(m.Colors, Assert.Null);
        Assert.True(m.UsesPalette);
        Assert.True(m.Is1D);
        Assert.False(m.Is2D);
        Assert.Equal(64, m.Defaults["sx"]);
        Assert.Equal(1, m.Defaults["m12"]);
    }

    [Fact]
    public void EffectMetadata_2DAndAudioFlags_NoPalette()
    {
        var m = EffectMetadata.Parse("@Fade rate,Outer Y freq.;!,!;;2v");
        Assert.True(m.Is2D);
        Assert.False(m.Is1D);
        Assert.True(m.VolumeReactive);
        Assert.False(m.UsesPalette);
        Assert.Equal("Fx", m.Colors[0]);
        Assert.Equal("Bg", m.Colors[1]);
        Assert.Null(m.Colors[2]);
    }

    [Fact]
    public void SegmentColors_ReadArraysRgbwAndHex()
    {
        var seg = JsonSerializer.Deserialize<Segment>("""{"id":1,"col":[[255,0,0],[1,2,3,4],"00FF00"]}""", WledClient.JsonOptions)!;
        Assert.Equal(new WledColor(255, 0, 0), seg.Colors[0]);
        Assert.Equal(new WledColor(1, 2, 3, 4), seg.Colors[1]);
        Assert.Equal(new WledColor(0, 255, 0), seg.Colors[2]);
    }

    [Fact]
    public void Presets_ParseRegularAndPlaylist_SkipsEmptyAndZero()
    {
        var root = JsonNode.Parse("""
        {"0":{},"3":{"n":"Party","ql":"P","on":true,"seg":[{"id":0,"fx":9}]},
         "7":{"n":"Loop","playlist":{"ps":[3,4],"dur":50,"transition":[7,10],"repeat":2,"end":3,"r":1}},
         "9":{}}
        """)!.AsObject();
        var presets = Preset.ParseAll(root);
        Assert.Equal([3, 7], presets.Select(p => p.Id));
        Assert.Equal("P", presets[0].QuickLoad);
        var pl = presets[1].Playlist!;
        Assert.Equal([3, 4], pl.Entries.Select(e => e.PresetId));
        Assert.Equal([50, 50], pl.Entries.Select(e => e.Duration));
        Assert.Equal([7, 10], pl.Entries.Select(e => e.Transition));
        Assert.Equal(2, pl.Repeat);
        Assert.Equal(3, pl.EndPreset);
        Assert.True(pl.Shuffle);
        Assert.Equal("""{"ps":[3,4],"dur":[50,50],"transition":[7,10],"repeat":2,"end":3,"r":true}""", pl.ToJson().ToJsonString());
    }

    [Fact]
    public void LiveFrame_ParsesStripAndMatrix()
    {
        var strip = LiveFrame.Parse([(byte)'L', 1, 10, 20, 30, 40, 50, 60])!;
        Assert.Equal(2, strip.Pixels.Length);
        Assert.Equal(new WledColor(40, 50, 60), strip.Pixels[1]);
        Assert.Equal(0, strip.Width);

        var matrix = LiveFrame.Parse([(byte)'L', 2, 2, 1, 1, 2, 3, 4, 5, 6])!;
        Assert.Equal(2, matrix.Width);
        Assert.Equal(1, matrix.Height);
        Assert.Equal(2, matrix.Pixels.Length);

        Assert.Null(LiveFrame.Parse([1, 2, 3]));
    }

    [Fact]
    public void JsonMerge_DeepMergesObjectsReplacesArrays()
    {
        var a = JsonNode.Parse("""{"bri":1,"seg":{"sx":5,"col":[[1,1,1]]}}""")!.AsObject();
        JsonMerge.Into(a, JsonNode.Parse("""{"on":true,"seg":{"ix":7,"col":[[2,2,2]]}}""")!.AsObject());
        Assert.Equal("""{"bri":1,"seg":{"sx":5,"col":[[2,2,2]],"ix":7},"on":true}""", a.ToJsonString());
    }

    [Fact]
    public void PaletteStops_ParseFixedAndDynamic()
    {
        var fixedStops = WledClient.ParsePaletteStops(JsonNode.Parse("[[0,255,0,0],[255,0,0,255]]"));
        Assert.Equal(2, fixedStops.Count);
        Assert.Equal(255, fixedStops[1].Position);
        Assert.Equal(new WledColor(0, 0, 255), fixedStops[1].Color);

        var dyn = WledClient.ParsePaletteStops(JsonNode.Parse("""["c1","c2","c3"]"""));
        Assert.Equal([0, 128, 255], dyn.Select(s => s.Position));
        Assert.Equal("c2", dyn[1].Reference);
    }

    [Fact]
    public void Info_CapabilityBits()
    {
        var info = JsonSerializer.Deserialize<WledInfo>("""{"leds":{"count":30,"lc":7,"matrix":{"w":16,"h":8}},"name":"x"}""", WledClient.JsonOptions)!;
        Assert.True(info.Leds.HasRgb && info.Leds.HasWhite && info.Leds.HasCct);
        Assert.True(info.Is2D);
    }
}
