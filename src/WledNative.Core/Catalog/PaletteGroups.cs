using WledNative.Core.Models;

namespace WledNative.Core.Catalog;

/// <summary>Sorts palettes into color groups from their actual gradient stops, so no manual tagging is needed.</summary>
public static class PaletteGroups
{
    public const string YourColors = "From your colors";
    public const string Warm = "Warm & fire";
    public const string Cool = "Cool & ocean";
    public const string Green = "Green & nature";
    public const string Rainbow = "Rainbow & vivid";
    public const string Pastel = "Pastel & soft";
    public const string Pink = "Pink & purple";
    public const string Other = "Other";

    public static readonly string[] Order = [YourColors, Warm, Cool, Green, Pink, Rainbow, Pastel, Other];

    public static string Classify(PaletteInfo p)
    {
        if (p.Stops.Any(s => s.Reference is "c1" or "c2" or "c3") || p.Name.StartsWith("* Color", StringComparison.Ordinal))
            return YourColors;
        if (p.Stops.Any(s => s.Reference == "r")) return Rainbow;
        var colors = p.Stops.Where(s => s.Reference is null).Select(s => Hsv(s.Color)).Where(c => c.v > 0.08).ToList();
        if (colors.Count == 0) return Other;

        var saturated = colors.Where(c => c.s > 0.35).ToList();
        if (saturated.Count == 0) return Pastel;
        var avgSat = colors.Average(c => c.s);
        var avgVal = colors.Average(c => c.v);
        if (avgSat < 0.45 && avgVal > 0.7) return Pastel;

        // Hue spread: a palette that covers most of the wheel is a rainbow.
        var hues = saturated.Select(c => c.h).OrderBy(h => h).ToList();
        var maxGap = hues.Zip(hues.Skip(1).Append(hues[0] + 360), (a, b) => b - a).Max();
        if (360 - maxGap > 200) return Rainbow;

        var mean = CircularMean(hues);
        return mean switch
        {
            < 50 or >= 345 => Warm,
            < 75 => Warm,
            < 165 => Green,
            < 260 => Cool,
            < 345 => Pink,
            _ => Other,
        };
    }

    private static double CircularMean(IEnumerable<double> hues)
    {
        double x = 0, y = 0;
        foreach (var h in hues) { x += Math.Cos(h * Math.PI / 180); y += Math.Sin(h * Math.PI / 180); }
        var a = Math.Atan2(y, x) * 180 / Math.PI;
        return a < 0 ? a + 360 : a;
    }

    internal static (double h, double s, double v) Hsv(WledColor c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var d = max - min;
        double h = 0;
        if (d > 0)
        {
            if (max == r) h = 60 * (((g - b) / d) % 6);
            else if (max == g) h = 60 * ((b - r) / d + 2);
            else h = 60 * ((r - g) / d + 4);
        }
        if (h < 0) h += 360;
        return (h, max == 0 ? 0 : d / max, max);
    }
}
