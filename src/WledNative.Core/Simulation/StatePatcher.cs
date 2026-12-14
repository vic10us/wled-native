using System.Text.Json;
using System.Text.Json.Nodes;
using WledNative.Core.Api;
using WledNative.Core.Models;

namespace WledNative.Core.Simulation;

/// <summary>
/// Applies a WLED JSON state command to a state held in the app instead of on the light, following the firmware's
/// rules (json.cpp): a "seg" object goes to the selected segments (or its "id"), an array goes by id or position,
/// "on":"t" toggles, "ps" loads a preset's stored state, a segment with "stop":0 is removed.
/// </summary>
public static class StatePatcher
{
    private static readonly HashSet<string> Ignored = ["v", "lv", "time", "rb", "psave", "pdel", "ib", "sb", "sc", "o", "np", "pl", "playlist", "tt", "nn", "ql", "n", "win"];

    public static JsonObject ToJson(WledState state) => JsonSerializer.SerializeToNode(state, WledClient.JsonOptions)!.AsObject();

    public static WledState FromJson(JsonObject json) => json.Deserialize<WledState>(WledClient.JsonOptions)!;

    /// <summary>Applies <paramref name="patch"/> to <paramref name="state"/> in place.</summary>
    public static void Apply(JsonObject state, JsonObject patch, IReadOnlyList<Preset>? presets = null, int depth = 0)
    {
        // A preset applies its stored state first, then the rest of the command.
        if (patch["ps"] is JsonValue psv && psv.TryGetValue<int>(out var ps) && depth < 3)
        {
            var preset = presets?.FirstOrDefault(p => p.Id == ps);
            if (preset is { IsPlaylist: false, ApiCommand: null })
            {
                var stored = (JsonObject)preset.Raw.DeepClone();
                Apply(state, stored, presets, depth + 1);
            }
            state["ps"] = ps;
        }

        foreach (var (key, value) in patch)
        {
            if (key is "ps" || Ignored.Contains(key) || value is null) continue;
            switch (key)
            {
                case "on":
                    state["on"] = value is JsonValue v && v.TryGetValue<string>(out var s) && s == "t"
                        ? !(state["on"]?.GetValue<bool>() ?? false)
                        : value.DeepClone();
                    break;
                case "seg":
                    ApplySegments(state, value);
                    state["ps"] = -1;
                    break;
                default:
                    if (value is JsonObject obj && state[key] is JsonObject existing) JsonMerge.Into(existing, obj);
                    else state[key] = value.DeepClone();
                    break;
            }
        }
    }

    private static void ApplySegments(JsonObject state, JsonNode value)
    {
        if (state["seg"] is not JsonArray segs) state["seg"] = segs = [];
        if (value is JsonObject one)
        {
            if (one["id"] is JsonValue idv && idv.TryGetValue<int>(out var id)) { ApplySegment(segs, id, one); return; }
            var targets = segs.OfType<JsonObject>().Where(s => s["sel"]?.GetValue<bool>() == true).ToList();
            if (targets.Count == 0)
            {
                var main = state["mainseg"]?.GetValue<int>() ?? 0;
                targets = segs.OfType<JsonObject>().Where(s => s["id"]?.GetValue<int>() == main).Take(1).ToList();
            }
            foreach (var t in targets) MergeSegment(t, one);
        }
        else if (value is JsonArray many)
        {
            for (var i = 0; i < many.Count; i++)
            {
                if (many[i] is not JsonObject o) continue;
                var id = o["id"] is JsonValue v && v.TryGetValue<int>(out var x) ? x : i;
                ApplySegment(segs, id, o);
            }
        }
        // Keep the list ordered by id like the firmware does.
        var ordered = segs.OfType<JsonObject>().OrderBy(s => s["id"]?.GetValue<int>() ?? 0).Select(s => s.DeepClone()).ToList();
        segs.Clear();
        foreach (var s in ordered) segs.Add(s);
    }

    private static void ApplySegment(JsonArray segs, int id, JsonObject patch)
    {
        var target = segs.OfType<JsonObject>().FirstOrDefault(s => s["id"]?.GetValue<int>() == id);
        var stop = patch["stop"] is JsonValue sv && sv.TryGetValue<int>(out var st) ? st : (int?)null;
        if (stop == 0)
        {
            if (target is not null && id != 0) segs.Remove(target);
            return;
        }
        if (target is null)
        {
            if (!patch.ContainsKey("start") && !patch.ContainsKey("stop")) return; // the firmware ignores updates to missing segments
            target = new JsonObject
            {
                ["id"] = id, ["start"] = 0, ["stop"] = 0, ["grp"] = 1, ["spc"] = 0, ["of"] = 0, ["on"] = true, ["bri"] = 255,
                ["col"] = new JsonArray(new JsonArray(255, 160, 0), new JsonArray(0, 0, 0), new JsonArray(0, 0, 0)),
                ["fx"] = 0, ["sx"] = 128, ["ix"] = 128, ["c1"] = 128, ["c2"] = 128, ["c3"] = 16, ["pal"] = 0, ["sel"] = false,
            };
            segs.Add(target);
        }
        MergeSegment(target, patch);
    }

    private static void MergeSegment(JsonObject target, JsonObject patch)
    {
        foreach (var (key, value) in patch)
        {
            if (key is "id" || value is null) continue;
            if (key == "col" && value is JsonArray cols)
            {
                var existing = target["col"] as JsonArray ?? [];
                var merged = new JsonArray();
                for (var i = 0; i < Math.Max(3, Math.Max(existing.Count, cols.Count)); i++)
                {
                    var c = i < cols.Count && cols[i] is { } n && !(n is JsonArray { Count: 0 }) ? n : i < existing.Count ? existing[i] : new JsonArray(0, 0, 0);
                    merged.Add(c?.DeepClone());
                }
                target["col"] = merged;
                continue;
            }
            if (key is "on" or "frz" or "rev" or "mi" or "sel" && value is JsonValue v && v.TryGetValue<string>(out var t) && t == "t")
            {
                target[key] = !(target[key]?.GetValue<bool>() ?? false);
                continue;
            }
            if (value is JsonValue num && !num.TryGetValue<int>(out _) && !num.TryGetValue<bool>(out _) && key is "fx" or "pal" or "sx" or "ix")
                continue; // "r", "~" and other relative values need the firmware's randomness; leave them as they are
            target[key] = value.DeepClone();
        }
        if (target["start"] is JsonValue a && target["stop"] is JsonValue b) target["len"] = b.GetValue<int>() - a.GetValue<int>();
    }

    /// <summary>The command that makes a light match <paramref name="draft"/>, given what it currently has.</summary>
    public static JsonObject CommandFor(JsonObject draft, WledState? current)
    {
        var cmd = new JsonObject();
        foreach (var k in new[] { "on", "bri", "transition" })
            if (draft[k] is { } v) cmd[k] = v.DeepClone();
        var segs = new JsonArray();
        var keep = new HashSet<int>();
        foreach (var s in (draft["seg"] as JsonArray ?? []).OfType<JsonObject>())
        {
            var copy = (JsonObject)s.DeepClone();
            copy.Remove("len");
            keep.Add(copy["id"]?.GetValue<int>() ?? 0);
            segs.Add(copy);
        }
        foreach (var s in current?.Segments ?? [])
            if (!keep.Contains(s.Id)) segs.Add(new JsonObject { ["id"] = s.Id, ["stop"] = 0 });
        cmd["seg"] = segs;
        return cmd;
    }
}
