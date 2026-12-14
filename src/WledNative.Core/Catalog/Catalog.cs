using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using WledNative.Core.Models;

namespace WledNative.Core.Catalog;

public sealed class EffectFamily
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("name")] public string Name { get; set; } = "";
}

public sealed class EffectEntry
{
    [JsonPropertyName("family")] public string Family { get; set; } = "other";
    [JsonPropertyName("desc")] public string Description { get; set; } = "";
    [JsonPropertyName("palettes")] public List<string> Palettes { get; set; } = [];
}

/// <summary>A curated combination of effect, palette and settings, grouped by mood.</summary>
public sealed class Look
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("mood")] public string Mood { get; set; } = "";
    [JsonPropertyName("desc")] public string Description { get; set; } = "";
    [JsonPropertyName("effect")] public string Effect { get; set; } = "Solid";
    [JsonPropertyName("palette")] public string? Palette { get; set; }
    [JsonPropertyName("sx")] public int? Speed { get; set; }
    [JsonPropertyName("ix")] public int? Intensity { get; set; }
    [JsonPropertyName("c1")] public int? Custom1 { get; set; }
    [JsonPropertyName("c2")] public int? Custom2 { get; set; }
    [JsonPropertyName("c3")] public int? Custom3 { get; set; }
    [JsonPropertyName("o1")] public bool? Option1 { get; set; }
    [JsonPropertyName("colors")] public List<string>? Colors { get; set; }
    [JsonPropertyName("bri")] public int? Brightness { get; set; }

    public string Recipe => Palette is null ? Effect : $"{Effect} · {Palette}";

    /// <summary>Builds the state patch for this look, resolving effect/palette names against a device's catalog.</summary>
    public JsonObject? ToPatch(IReadOnlyList<EffectInfo> effects, IReadOnlyList<PaletteInfo> palettes, bool rgbw)
    {
        var fx = effects.FirstOrDefault(e => string.Equals(e.Name, Effect, StringComparison.OrdinalIgnoreCase));
        if (fx is null) return null;
        var seg = new JsonObject { ["fx"] = fx.Id };
        if (Palette is not null && palettes.FirstOrDefault(p => string.Equals(p.Name, Palette, StringComparison.OrdinalIgnoreCase)) is { } pal)
            seg["pal"] = pal.Id;
        if (Speed is { } sx) seg["sx"] = sx;
        if (Intensity is { } ix) seg["ix"] = ix;
        if (Custom1 is { } c1) seg["c1"] = c1;
        if (Custom2 is { } c2) seg["c2"] = c2;
        if (Custom3 is { } c3) seg["c3"] = c3;
        if (Option1 is { } o1) seg["o1"] = o1;
        if (Colors is { Count: > 0 })
        {
            var col = new JsonArray();
            foreach (var hex in Colors.Take(3))
            {
                try { col.Add(WledColor.FromHex(hex).ToJson(rgbw)); }
                catch (FormatException) { col.Add(new JsonArray()); }
            }
            seg["col"] = col;
        }
        var patch = new JsonObject { ["on"] = true, ["seg"] = seg };
        if (Brightness is { } bri) patch["bri"] = bri;
        return patch;
    }
}

public sealed class EffectCatalogData
{
    [JsonPropertyName("families")] public List<EffectFamily> Families { get; set; } = [];
    [JsonPropertyName("effects")] public Dictionary<string, EffectEntry> Effects { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Curated, hand-maintained knowledge about WLED effects (families, descriptions, palette pairings) and looks.</summary>
public sealed class WledCatalog
{
    public static readonly string[] Moods = ["Cozy", "Calm", "Focus", "Nature", "Party", "Seasonal"];

    private static readonly Lazy<WledCatalog> Default = new(LoadEmbedded);
    public static WledCatalog Instance => Default.Value;

    public IReadOnlyList<EffectFamily> Families { get; init; } = [];
    public IReadOnlyDictionary<string, EffectEntry> Effects { get; init; } = new Dictionary<string, EffectEntry>();
    public IReadOnlyList<Look> Looks { get; init; } = [];

    public EffectEntry? Find(string effectName) =>
        Effects.TryGetValue(effectName, out var e) ? e : null;

    /// <summary>Family for an effect, falling back to its metadata (2D/audio) and then "other".</summary>
    public string FamilyOf(EffectInfo fx)
    {
        if (Find(fx.Name) is { } e) return e.Family;
        if (fx.Metadata.VolumeReactive || fx.Metadata.FrequencyReactive) return "audio";
        if (fx.Metadata.Is2D && !fx.Metadata.Is1D) return "matrix";
        return "other";
    }

    public static WledCatalog Parse(string effectsJson, string looksJson)
    {
        var opts = new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };
        var data = JsonSerializer.Deserialize<EffectCatalogData>(effectsJson, opts) ?? new EffectCatalogData();
        var looks = JsonSerializer.Deserialize<List<Look>>(looksJson, opts) ?? [];
        var dict = new Dictionary<string, EffectEntry>(data.Effects, StringComparer.OrdinalIgnoreCase);
        var families = data.Families.Count > 0 ? data.Families : [new EffectFamily { Id = "other", Name = "Other" }];
        return new WledCatalog { Families = families, Effects = dict, Looks = looks };
    }

    private static WledCatalog LoadEmbedded()
    {
        var asm = typeof(WledCatalog).Assembly;
        return Parse(Read(asm, "effects.json") ?? "{}", Read(asm, "looks.json") ?? "[]");

        static string? Read(Assembly asm, string file)
        {
            var name = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("Catalog." + file, StringComparison.Ordinal));
            if (name is null) return null;
            using var s = asm.GetManifestResourceStream(name)!;
            using var r = new StreamReader(s);
            return r.ReadToEnd();
        }
    }
}
