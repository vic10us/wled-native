using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using WledNative.Core.Api;

namespace WledNative.App.Controls;

/// <summary>Renders a WLED live frame as a strip (1D) or grid (2D).</summary>
public sealed class LedPreview : Control
{
    public static readonly StyledProperty<LiveFrame?> FrameProperty =
        AvaloniaProperty.Register<LedPreview, LiveFrame?>(nameof(Frame));

    static LedPreview() => AffectsRender<LedPreview>(FrameProperty);

    public LiveFrame? Frame
    {
        get => GetValue(FrameProperty);
        set => SetValue(FrameProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        context.FillRectangle(new SolidColorBrush(Color.FromRgb(16, 16, 20)), bounds, 4);
        var f = Frame;
        if (f is null || f.Pixels.Length == 0) return;

        int cols, rows;
        if (f.Width > 0 && f.Height > 0) { cols = f.Width; rows = f.Height; }
        else { cols = f.Pixels.Length; rows = 1; }

        var cw = bounds.Width / cols;
        var ch = bounds.Height / rows;
        var gap = cw > 4 && ch > 4 ? 1.0 : 0.0;
        for (var i = 0; i < f.Pixels.Length && i < cols * rows; i++)
        {
            var p = f.Pixels[i];
            var x = i % cols;
            var y = i / cols;
            var brush = new SolidColorBrush(Color.FromRgb(p.R, p.G, p.B));
            context.FillRectangle(brush, new Rect(x * cw, y * ch, Math.Max(1, cw - gap), Math.Max(1, ch - gap)));
        }
    }
}
