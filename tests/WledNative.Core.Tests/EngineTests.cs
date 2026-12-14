using WledNative.Core.Models;
using WledNative.Core.Simulation;

namespace WledNative.Core.Tests;

public class EngineTests
{
    private static WledEngine Engine => WledEngine.Instance ?? throw new InvalidOperationException("native/wledfx not built: run native/wledfx/build.sh");

    private static WledState State(string effect, int bri = 255, bool on = true, params Segment[] segs) => new()
    {
        On = on, Brightness = bri,
        Segments = segs.Length > 0 ? [.. segs] : [new Segment { Start = 0, Stop = 60, Effect = Engine.EffectNames.ToList().IndexOf(effect), Colors = [new(255, 136, 0), new(0, 0, 255), new(0, 255, 0)] }],
    };

    [Fact]
    public void Knows_all_WLED_effects()
    {
        Assert.True(Engine.EffectNames.Count >= 180);
        Assert.Equal("Solid", Engine.EffectNames[0]);
        Assert.Contains("Fire 2012", Engine.EffectNames);
        Assert.Contains("Pacifica", Engine.EffectNames);
    }

    [Fact]
    public void Solid_fills_the_strip_with_colour_1_scaled_by_brightness()
    {
        var owner = new object();
        var px = Engine.Render(owner, 60, 1, State("Solid"), 1000);
        Assert.Equal(60, px.Length);
        Assert.All(px, p => Assert.Equal(new WledColor(255, 136, 0), p));
        px = Engine.Render(owner, 60, 1, State("Solid", bri: 128), 1100);
        Assert.InRange(px[0].R, 120, 135);
        px = Engine.Render(owner, 60, 1, State("Solid", on: false), 1200);
        Assert.All(px, p => Assert.Equal(default, p));
    }

    [Fact]
    public void Effects_animate_and_segments_are_independent()
    {
        var owner = new object();
        var fire = Engine.EffectNames.ToList().IndexOf("Fire 2012");
        var state = State("Solid", 255, true,
            new Segment { Id = 0, Start = 0, Stop = 30, Effect = fire, Speed = 128, Intensity = 160 },
            new Segment { Id = 1, Start = 30, Stop = 60, Effect = 0, Colors = [new(0, 0, 255)] });
        var frames = Enumerable.Range(0, 40).Select(f => Engine.Render(owner, 60, 1, state, (uint)(1000 + f * 25))).ToList();
        Assert.All(frames[^1].Skip(30), p => Assert.Equal(new WledColor(0, 0, 255), p));
        Assert.Contains(frames[^1].Take(30), p => p.R > 100);                       // fire is lit near the start
        Assert.NotEqual(frames[^2].Take(30).ToArray(), frames[^1].Take(30).ToArray()); // and moving
    }

    [Fact]
    public void Matrix_effects_render_on_2D()
    {
        var owner = new object();
        var octopus = Engine.EffectNames.ToList().IndexOf("Octopus");
        var state = State("Solid", 255, true, new Segment { Start = 0, Stop = 16, StartY = 0, StopY = 16, Effect = octopus });
        WledColor[] px = [];
        for (var f = 0; f < 30; f++) px = Engine.Render(owner, 16, 16, state, (uint)(1000 + f * 25));
        Assert.Equal(256, px.Length);
        Assert.True(px.Count(p => p != default) > 100);
    }

    [Fact]
    public void Keeps_animating_when_the_clock_goes_backwards()
    {
        // WLED waits until "now" passes each segment's next frame time; a clock that jumps back must not freeze it.
        var owner = new object();
        var state = State("Rainbow");
        for (var f = 0; f < 10; f++) Engine.Render(owner, 60, 1, state, (uint)(500_000 + f * 25));
        var a = Engine.Render(owner, 60, 1, state, 1000);
        var b = Engine.Render(owner, 60, 1, state, 1500);
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void Switching_between_lights_of_different_sizes_keeps_working()
    {
        var rainbow = State("Solid", 255, true, new Segment { Start = 0, Stop = 120, Effect = Engine.EffectNames.ToList().IndexOf("Rainbow") });
        var strip = new object();
        var first = Engine.Render(strip, 120, 1, rainbow, 1000);
        var octopus = Engine.EffectNames.ToList().IndexOf("Octopus");
        var matrix = new object();
        for (var f = 0; f < 5; f++)
            Engine.Render(matrix, 16, 16, State("Solid", 255, true, new Segment { Start = 0, Stop = 16, StartY = 0, StopY = 16, Effect = octopus }), (uint)(2000 + f * 25));
        var small = new object();
        Engine.Render(small, 30, 1, State("Solid", 255, true, new Segment { Start = 0, Stop = 30, Effect = 0, Colors = [new(0, 0, 255)] }), 3000);
        var again = Engine.Render(strip, 120, 1, rainbow, 4000);
        Assert.Equal(120, again.Length);
        Assert.True(again.Count(p => p != default) >= 115, $"only {again.Count(p => p != default)} of 120 LEDs lit after switching");
        Assert.True(again.Skip(60).Count(p => p != default) >= 55);
    }
}
