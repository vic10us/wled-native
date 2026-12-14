namespace WledNative.Core.Models;

/// <summary>
/// Parsed effect metadata from <c>/json/fxdata</c>.
/// Format: <c>[Name@]sx,ix,c1,c2,c3,o1,o2,o3;col1,col2,col3;pal;flags;defaults</c>.
/// See https://kno.wled.ge/interfaces/json-api/#effect-metadata
/// </summary>
public sealed class EffectMetadata
{
    public static readonly string[] DefaultSliderLabels = ["Effect speed", "Effect intensity", "Custom 1", "Custom 2", "Custom 3"];
    public static readonly string[] DefaultOptionLabels = ["Option 1", "Option 2", "Option 3"];
    public static readonly string[] DefaultColorLabels = ["Fx", "Bg", "Cs"];

    /// <summary>Labels for sx, ix, c1, c2, c3. Null means the control is hidden.</summary>
    public string?[] Sliders { get; } = new string?[5];
    /// <summary>Labels for o1, o2, o3. Null means hidden.</summary>
    public string?[] Options { get; } = new string?[3];
    /// <summary>Labels for color slots 1-3. Null means hidden.</summary>
    public string?[] Colors { get; } = new string?[3];
    public bool UsesPalette { get; private set; } = true;
    public bool Is1D { get; private set; } = true;
    public bool Is2D { get; private set; }
    public bool VolumeReactive { get; private set; }
    public bool FrequencyReactive { get; private set; }
    /// <summary>Defaults applied when the effect is selected, e.g. <c>sx=24</c>, <c>pal=50</c>.</summary>
    public IReadOnlyDictionary<string, int> Defaults { get; private set; } = new Dictionary<string, int>();

    public static EffectMetadata Parse(string? raw)
    {
        var m = new EffectMetadata();
        var s = raw ?? "";
        var at = s.IndexOf('@');
        if (at >= 0) s = s[(at + 1)..];
        else if (s.Length > 0 && !s.Contains(';') && !s.Contains(',') && !s.Contains('!'))
            s = ""; // a bare name, no metadata

        if (s.Length == 0)
        {
            // No metadata: WLED UI shows speed + intensity, all colors, palette.
            m.Sliders[0] = DefaultSliderLabels[0];
            m.Sliders[1] = DefaultSliderLabels[1];
            DefaultColorLabels.CopyTo(m.Colors, 0);
            return m;
        }

        var parts = s.Split(';');

        // 1: sliders + checkboxes
        var controls = parts[0].Split(',');
        for (var i = 0; i < controls.Length && i < 8; i++)
        {
            var label = Label(controls[i], i < 5 ? DefaultSliderLabels[i] : DefaultOptionLabels[i - 5]);
            if (i < 5) m.Sliders[i] = label; else m.Options[i - 5] = label;
        }

        // 2: colors (omitted section => default colors shown)
        if (parts.Length > 1)
        {
            var cols = parts[1].Split(',');
            for (var i = 0; i < cols.Length && i < 3; i++)
                m.Colors[i] = Label(cols[i], DefaultColorLabels[i]);
        }
        else DefaultColorLabels.CopyTo(m.Colors, 0);

        // 3: palette
        if (parts.Length > 2) m.UsesPalette = parts[2].Trim().Length > 0;

        // 4: flags
        if (parts.Length > 3 && parts[3].Length > 0)
        {
            var f = parts[3];
            m.Is1D = f.Contains('1') || !f.Contains('2');
            m.Is2D = f.Contains('2');
            m.VolumeReactive = f.Contains('v');
            m.FrequencyReactive = f.Contains('f');
        }

        // 5: defaults
        if (parts.Length > 4 && parts[4].Length > 0)
        {
            var d = new Dictionary<string, int>();
            foreach (var kv in parts[4].Split(','))
            {
                var eq = kv.IndexOf('=');
                if (eq > 0 && int.TryParse(kv[(eq + 1)..], out var v)) d[kv[..eq].Trim()] = v;
            }
            m.Defaults = d;
        }
        return m;

        static string? Label(string token, string fallback)
        {
            var t = token.Trim();
            if (t.Length == 0) return null;
            if (t == "!") return fallback;
            // Strip optional per-control default value syntax "Label=123"
            var eq = t.IndexOf('=');
            return eq > 0 ? t[..eq] : t;
        }
    }
}

public sealed class EffectInfo
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public required EffectMetadata Metadata { get; init; }
    /// <summary>WLED marks unused slots with names like "RSVD" or "-".</summary>
    public bool IsReserved => Name is "RSVD" or "-" or "";
    public override string ToString() => Name;
}

/// <summary>A palette with optional gradient preview stops.</summary>
public sealed class PaletteInfo
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public IReadOnlyList<PaletteStop> Stops { get; set; } = [];
    public override string ToString() => Name;
}

/// <summary>
/// A gradient stop from <c>/json/palx</c>. Position is 0-255. When <see cref="Reference"/> is set the color
/// is dynamic: "r" random, "c1"/"c2"/"c3" segment color slots.
/// </summary>
public readonly record struct PaletteStop(int Position, WledColor Color, string? Reference = null);
