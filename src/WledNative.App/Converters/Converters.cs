using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using WledNative.Core.Api;
using WledNative.Core.Models;

namespace WledNative.App.Converters;

public static class ColorUtil
{
    /// <summary>Raw RGB (for editing). Use <see cref="ToDisplay"/> for anything that shows the strip.</summary>
    public static Color ToAvalonia(this WledColor c) => Color.FromRgb(c.R, c.G, c.B);
    /// <summary>How the LED looks, with the white channel blended in.</summary>
    public static Color ToDisplay(this WledColor c, int? cct = null) => c.Display(cct).ToAvalonia();
    public static WledColor ToWled(this Color c, byte white = 0) => new(c.R, c.G, c.B, white);

    public static IBrush GradientFor(IReadOnlyList<PaletteStop> stops, IReadOnlyList<WledColor> slotColors, int? cct = null)
    {
        if (stops.Count == 0) return Brushes.Transparent;
        var brush = new LinearGradientBrush
        {
            StartPoint = new Avalonia.RelativePoint(0, 0.5, Avalonia.RelativeUnit.Relative),
            EndPoint = new Avalonia.RelativePoint(1, 0.5, Avalonia.RelativeUnit.Relative),
        };
        var rnd = new Random(stops.Count);
        foreach (var s in stops)
        {
            var c = s.Reference switch
            {
                "c1" => Slot(0),
                "c2" => Slot(1),
                "c3" => Slot(2),
                "r" => new HsvColor(1, rnd.Next(360), 1, 1).ToRgb(),
                _ => s.Color.ToAvalonia(),
            };
            brush.GradientStops.Add(new GradientStop(c, s.Position / 255.0));
        }
        return brush;

        Color Slot(int i) => i < slotColors.Count ? slotColors[i].ToDisplay(cct) : Colors.Black;
    }
}

public static class PreviewBrushes
{
    private static readonly Dictionary<string, string[]> Family = new()
    {
        ["solid"] = ["#FF7A1A", "#FF7A1A"],
        ["breathe"] = ["#3a1a00", "#FFB46B", "#3a1a00"],
        ["fire"] = ["#3a0000", "#ff3a00", "#ffb224", "#ff3a00", "#3a0000"],
        ["water"] = ["#001a33", "#0066cc", "#3dd9ff", "#0066cc", "#001a33"],
        ["rainbow"] = ["#ff5a5a", "#ffb224", "#3ddc97", "#3da9fc", "#b57cff", "#ff5a5a"],
        ["sparkle"] = ["#0a0c0f", "#ffffff", "#0a0c0f", "#ffd27a", "#0a0c0f", "#ffffff", "#0a0c0f"],
        ["chase"] = ["#0a0c0f", "#3da9fc", "#0a0c0f", "#ff4fa3", "#0a0c0f"],
        ["noise"] = ["#1a0a3d", "#2a7cff", "#3ddc97", "#b57cff", "#1a0a3d"],
        ["physics"] = ["#0a0c0f", "#ff5a5a", "#0a0c0f", "#3ddc97", "#0a0c0f", "#3da9fc"],
        ["holiday"] = ["#c40000", "#0f7a2a", "#ffd27a", "#c40000", "#0f7a2a"],
        ["audio"] = ["#2bd9ff", "#0a0c0f", "#ff2bd6", "#0a0c0f", "#2bd9ff"],
        ["matrix"] = ["#ff5a5a", "#ffb224", "#3ddc97", "#3da9fc", "#b57cff"],
        ["other"] = ["#3da9fc", "#b57cff", "#ff4fa3", "#ffb224"],
    };

    public static IBrush ForFamily(string family) => Gradient(Family.TryGetValue(family, out var c) ? c : Family["other"]);

    public static IBrush Gradient(IReadOnlyList<string> hex)
    {
        if (hex.Count == 1) return new SolidColorBrush(Color.Parse(hex[0]));
        var b = new LinearGradientBrush
        {
            StartPoint = new Avalonia.RelativePoint(0, 0.5, Avalonia.RelativeUnit.Relative),
            EndPoint = new Avalonia.RelativePoint(1, 0.5, Avalonia.RelativeUnit.Relative),
        };
        for (var i = 0; i < hex.Count; i++) b.GradientStops.Add(new GradientStop(Color.Parse(hex[i]), i / (double)(hex.Count - 1)));
        return b;
    }

    public static IBrush FromColors(IEnumerable<WledColor> colors, int? cct = null)
    {
        var list = colors.Select(c => c.Display(cct).ToHex()).ToList();
        if (list.Count == 0) return Brushes.Black;
        // Fade between slot colors with dark gaps so multi-color looks read as patterns.
        return list.Count == 1 ? new SolidColorBrush(Color.Parse(list[0])) : Gradient(list.Concat([list[0]]).ToList());
    }
}

public sealed class WledColorToBrushConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value switch
        {
            WledColor c => new SolidColorBrush(c.ToDisplay()),
            Color c => new SolidColorBrush(c),
            _ => Brushes.Transparent,
        };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class StatusToBrushConverter : IValueConverter
{
    private static readonly IBrush Online = new SolidColorBrush(Color.Parse("#2ECC71"));
    private static readonly IBrush Polling = new SolidColorBrush(Color.Parse("#F1C40F"));
    private static readonly IBrush Connecting = new SolidColorBrush(Color.Parse("#3498DB"));
    private static readonly IBrush Offline = new SolidColorBrush(Color.Parse("#7F8C8D"));

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value switch
        {
            ConnectionStatus.Online => Online,
            ConnectionStatus.Polling => Polling,
            ConnectionStatus.Connecting => Connecting,
            _ => Offline,
        };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
