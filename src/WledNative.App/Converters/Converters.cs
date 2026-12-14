using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using WledNative.Core.Api;
using WledNative.Core.Models;

namespace WledNative.App.Converters;

public static class ColorUtil
{
    public static Color ToAvalonia(this WledColor c) => Color.FromRgb(c.R, c.G, c.B);
    public static WledColor ToWled(this Color c, byte white = 0) => new(c.R, c.G, c.B, white);

    public static IBrush GradientFor(IReadOnlyList<PaletteStop> stops, IReadOnlyList<WledColor> slotColors)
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

        Color Slot(int i) => i < slotColors.Count ? slotColors[i].ToAvalonia() : Colors.Black;
    }
}

public sealed class WledColorToBrushConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value switch
        {
            WledColor c => new SolidColorBrush(c.ToAvalonia()),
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
