using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace WledNative.Core.Models;

/// <summary>An RGB(W) color slot as used in segment <c>col</c> arrays.</summary>
public readonly record struct WledColor(byte R, byte G, byte B, byte W = 0)
{
    public static readonly WledColor Black = new(0, 0, 0);

    public JsonArray ToJson(bool includeWhite) =>
        includeWhite ? new JsonArray(R, G, B, W) : new JsonArray(R, G, B);

    public string ToHex() => $"#{R:X2}{G:X2}{B:X2}";

    /// <summary>
    /// What the LEDs look like: the white channel added on top of RGB, tinted by the white balance
    /// (CCT 0 = warm, 255 = cold; null = neutral). W is 0 in the result.
    /// </summary>
    public WledColor Display(int? cct = null)
    {
        if (W == 0) return this with { W = 0 };
        var t = Math.Clamp(cct ?? 160, 0, 255) / 255.0;
        // Warm white ~2700K (255,180,107) to cold ~6500K (244,243,255).
        double wr = 255 + (244 - 255) * t, wg = 180 + (243 - 180) * t, wb = 107 + (255 - 107) * t;
        var w = W;
        byte Add(byte c, double tint) => (byte)Math.Min(255, c + w * tint / 255.0);
        return new WledColor(Add(R, wr), Add(G, wg), Add(B, wb));
    }

    public static WledColor FromHex(string hex)
    {
        var s = hex.TrimStart('#');
        if (s.Length is not (6 or 8)) throw new FormatException($"Invalid color '{hex}'");
        byte P(int i) => byte.Parse(s.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        // WLED hex strings are RRGGBB or WWRRGGBB.
        return s.Length == 6 ? new WledColor(P(0), P(2), P(4)) : new WledColor(P(2), P(4), P(6), P(0));
    }
}

/// <summary>Reads segment colors which may be arrays of <c>[r,g,b(,w)]</c> or hex strings.</summary>
public sealed class SegmentColorsConverter : JsonConverter<List<WledColor>>
{
    public override List<WledColor> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        var list = new List<WledColor>();
        Span<int> c = stackalloc int[4];
        if (reader.TokenType != JsonTokenType.StartArray)
        {
            reader.Skip();
            return list;
        }

        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.String:
                    try { list.Add(WledColor.FromHex(reader.GetString() ?? "")); }
                    catch (FormatException) { list.Add(WledColor.Black); }
                    break;
                case JsonTokenType.StartArray:
                    c.Clear();
                    var n = 0;
                    while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
                    {
                        if (reader.TokenType == JsonTokenType.Number && n < 4) c[n++] = reader.GetInt32();
                        else if (reader.TokenType is JsonTokenType.StartArray or JsonTokenType.StartObject) reader.Skip();
                    }
                    list.Add(new WledColor(B(c[0]), B(c[1]), B(c[2]), B(c[3])));
                    break;
                default:
                    reader.Skip();
                    list.Add(WledColor.Black);
                    break;
            }
        }
        return list;

        static byte B(int v) => (byte)Math.Clamp(v, 0, 255);
    }

    public override void Write(Utf8JsonWriter writer, List<WledColor> value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        foreach (var c in value)
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(c.R);
            writer.WriteNumberValue(c.G);
            writer.WriteNumberValue(c.B);
            writer.WriteNumberValue(c.W);
            writer.WriteEndArray();
        }
        writer.WriteEndArray();
    }
}
