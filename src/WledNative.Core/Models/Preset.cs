using System.Text.Json.Nodes;

namespace WledNative.Core.Models;

public sealed class Preset
{
    public required int Id { get; init; }
    public string Name { get; init; } = "";
    /// <summary>Quick load label (short text / emoji shown as a button).</summary>
    public string? QuickLoad { get; init; }
    public Playlist? Playlist { get; init; }
    /// <summary>Raw preset JSON as stored on the device.</summary>
    public JsonObject Raw { get; init; } = new();
    public bool IsPlaylist => Playlist is not null;
    /// <summary>Presets that only contain an API command string ("win") rather than a state.</summary>
    public string? ApiCommand => Raw["win"]?.GetValue<string>();
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? $"Preset {Id}" : Name;
    public override string ToString() => DisplayName;

    public static IReadOnlyList<Preset> ParseAll(JsonObject? root)
    {
        var result = new List<Preset>();
        if (root is null) return result;
        foreach (var (key, node) in root)
        {
            if (!int.TryParse(key, out var id) || id <= 0 || node is not JsonObject obj || obj.Count == 0) continue;
            result.Add(new Preset
            {
                Id = id,
                Name = obj["n"]?.ToString() ?? "",
                QuickLoad = obj["ql"]?.ToString(),
                Playlist = obj["playlist"] is JsonObject pl ? Playlist.Parse(pl) : null,
                Raw = obj,
            });
        }
        result.Sort((a, b) => a.Id.CompareTo(b.Id));
        return result;
    }
}

public sealed class Playlist
{
    public List<PlaylistEntry> Entries { get; set; } = [];
    /// <summary>0 = repeat forever, otherwise number of cycles.</summary>
    public int Repeat { get; set; }
    /// <summary>Preset to apply when the playlist ends; 0 none, 255 restore previous.</summary>
    public int EndPreset { get; set; }
    public bool Shuffle { get; set; }

    public static Playlist Parse(JsonObject pl)
    {
        var ps = pl["ps"] as JsonArray ?? [];
        var dur = pl["dur"];
        var tr = pl["transition"];
        var p = new Playlist
        {
            Repeat = Int(pl["repeat"]) ?? 0,
            EndPreset = Int(pl["end"]) ?? 0,
            Shuffle = pl["r"] is JsonValue r && (r.TryGetValue<bool>(out var b) ? b : (r.TryGetValue<int>(out var ri) && ri != 0)),
        };
        for (var i = 0; i < ps.Count; i++)
        {
            p.Entries.Add(new PlaylistEntry
            {
                PresetId = Int(ps[i]) ?? 0,
                Duration = At(dur, i) ?? 100,
                Transition = At(tr, i) ?? 7,
            });
        }
        return p;

        static int? At(JsonNode? n, int i) => n is JsonArray a ? (i < a.Count ? Int(a[i]) : (a.Count > 0 ? Int(a[^1]) : null)) : Int(n);
    }

    public JsonObject ToJson() => new()
    {
        ["ps"] = new JsonArray(Entries.Select(e => (JsonNode)e.PresetId).ToArray()),
        ["dur"] = new JsonArray(Entries.Select(e => (JsonNode)e.Duration).ToArray()),
        ["transition"] = new JsonArray(Entries.Select(e => (JsonNode)e.Transition).ToArray()),
        ["repeat"] = Repeat,
        ["end"] = EndPreset,
        ["r"] = Shuffle,
    };

    internal static int? Int(JsonNode? n)
    {
        if (n is not JsonValue v) return null;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<double>(out var d)) return (int)d;
        if (v.TryGetValue<string>(out var s) && int.TryParse(s, out var p)) return p;
        return null;
    }
}

public sealed class PlaylistEntry
{
    public int PresetId { get; set; }
    /// <summary>Duration in tenths of a second.</summary>
    public int Duration { get; set; } = 100;
    /// <summary>Transition in tenths of a second.</summary>
    public int Transition { get; set; } = 7;
}
