using System.Text.Json.Nodes;
using WledNative.Core.Models;
using WledNative.Core.Simulation;

namespace WledNative.Core.Tests;

public class StatePatcherTests
{
    private static JsonObject Draft() => StatePatcher.ToJson(new WledState
    {
        On = true, Brightness = 128, MainSegment = 0,
        Segments =
        [
            new Segment { Id = 0, Start = 0, Stop = 30, Selected = true, Effect = 0, Colors = [new(255, 0, 0)] },
            new Segment { Id = 1, Start = 30, Stop = 60, Selected = false, Effect = 0, Colors = [new(0, 0, 255)] },
        ],
    });

    [Fact]
    public void Segment_object_goes_to_selected_segments_and_array_by_id()
    {
        var d = Draft();
        StatePatcher.Apply(d, JsonNode.Parse("""{"seg":{"fx":66,"sx":200}}""")!.AsObject());
        StatePatcher.Apply(d, JsonNode.Parse("""{"seg":[{"id":1,"col":[[0,255,0]]}]}""")!.AsObject());
        var s = StatePatcher.FromJson(d);
        Assert.Equal(66, s.Segments[0].Effect);
        Assert.Equal(200, s.Segments[0].Speed);
        Assert.Equal(0, s.Segments[1].Effect);
        Assert.Equal(new WledColor(0, 255, 0), s.Segments[1].Colors[0]);
    }

    [Fact]
    public void Toggle_brightness_add_and_remove_segments()
    {
        var d = Draft();
        StatePatcher.Apply(d, JsonNode.Parse("""{"on":"t","bri":40,"seg":[{"id":2,"start":60,"stop":90},{"id":1,"stop":0}]}""")!.AsObject());
        var s = StatePatcher.FromJson(d);
        Assert.False(s.On);
        Assert.Equal(40, s.Brightness);
        Assert.Equal([0, 2], s.Segments.Select(x => x.Id));
        Assert.Equal(30, s.Segments[1].Length);
    }

    [Fact]
    public void Preset_loads_its_stored_state()
    {
        var d = Draft();
        var presets = Preset.ParseAll(JsonNode.Parse("""{"3":{"n":"Fire","on":true,"bri":200,"seg":[{"id":0,"fx":66,"pal":35}]}}""")!.AsObject());
        StatePatcher.Apply(d, new JsonObject { ["ps"] = 3 }, presets);
        var s = StatePatcher.FromJson(d);
        Assert.Equal(200, s.Brightness);
        Assert.Equal(66, s.Segments[0].Effect);
        Assert.Equal(35, s.Segments[0].Palette);
        Assert.Equal(3, s.PresetId);
    }

    [Fact]
    public void Command_for_draft_sets_everything_and_removes_extra_segments()
    {
        var d = Draft();
        StatePatcher.Apply(d, JsonNode.Parse("""{"seg":[{"id":1,"stop":0}]}""")!.AsObject());
        var current = StatePatcher.FromJson(Draft());
        var cmd = StatePatcher.CommandFor(d, current);
        Assert.True(cmd["on"]!.GetValue<bool>());
        var segs = cmd["seg"]!.AsArray();
        Assert.Equal(2, segs.Count);
        Assert.Null(segs[0]!["len"]);
        Assert.Equal(1, segs[1]!["id"]!.GetValue<int>());
        Assert.Equal(0, segs[1]!["stop"]!.GetValue<int>());
    }
}
