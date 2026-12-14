using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using WledNative.Core.Api;
using WledNative.Core.Models;

namespace WledNative.App.Controls;

/// <summary>
/// Draws the light's LEDs installed in a drawn setting (kitchen, living room, bedroom, tree, house) at night,
/// with glow and light spilling onto nearby surfaces. Uses the device's live frames when it streams them,
/// otherwise approximates from the current colours/palette.
/// </summary>
public sealed class RoomPreview : Control
{
    public static readonly StyledProperty<LiveFrame?> FrameProperty = AvaloniaProperty.Register<RoomPreview, LiveFrame?>(nameof(Frame));
    public static readonly StyledProperty<IBrush?> FallbackProperty = AvaloniaProperty.Register<RoomPreview, IBrush?>(nameof(Fallback));
    public static readonly StyledProperty<string?> SceneProperty = AvaloniaProperty.Register<RoomPreview, string?>(nameof(Scene));
    public static readonly StyledProperty<bool> IsLitProperty = AvaloniaProperty.Register<RoomPreview, bool>(nameof(IsLit), true);
    public static readonly StyledProperty<int> BrightnessProperty = AvaloniaProperty.Register<RoomPreview, int>(nameof(Brightness), 255);

    static RoomPreview() => AffectsRender<RoomPreview>(FrameProperty, FallbackProperty, SceneProperty, IsLitProperty, BrightnessProperty);

    private readonly Action _onTick;
    private bool _subscribed;

    public RoomPreview()
    {
        _onTick = () => { if (Frame is null) InvalidateVisual(); };
        ClipToBounds = true;
    }

    public LiveFrame? Frame { get => GetValue(FrameProperty); set => SetValue(FrameProperty, value); }
    /// <summary>Brush (solid or gradient) to animate when no live frames arrive.</summary>
    public IBrush? Fallback { get => GetValue(FallbackProperty); set => SetValue(FallbackProperty, value); }
    public string? Scene { get => GetValue(SceneProperty); set => SetValue(SceneProperty, value); }
    /// <summary>False when the light is off or unreachable; only used for the approximation.</summary>
    public bool IsLit { get => GetValue(IsLitProperty); set => SetValue(IsLitProperty, value); }
    public int Brightness { get => GetValue(BrightnessProperty); set => SetValue(BrightnessProperty, value); }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (!_subscribed) { AnimationClock.Subscribe(_onTick); _subscribed = true; }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_subscribed) { AnimationClock.Unsubscribe(_onTick); _subscribed = false; }
    }

    public override void Render(DrawingContext ctx)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0) return;
        var scene = RoomScenes.Get(Scene);

        ctx.FillRectangle(new SolidColorBrush(scene.Backdrop), new Rect(Bounds.Size));
        var s = Math.Min(w / RoomScenes.Width, h / RoomScenes.Height);
        var ox = (w - RoomScenes.Width * s) / 2;
        var oy = (h - RoomScenes.Height * s) / 2;
        using var _ = ctx.PushTransform(Matrix.CreateScale(s, s) * Matrix.CreateTranslation(ox, oy));

        var leds = scene.Leds;
        var colors = Frame is { Pixels.Length: > 0 } f ? Resample(f.Pixels, leds.Length) : Approximate(leds.Length);
        scene.Draw(ctx, leds, colors);
    }

    // ---- LED colours ----

    private static Color[] Resample(WledColor[] px, int n)
    {
        var result = new Color[n];
        for (var i = 0; i < n; i++)
        {
            var a = (int)((long)i * px.Length / n);
            var b = Math.Max(a + 1, (int)((long)(i + 1) * px.Length / n));
            int r = 0, g = 0, bl = 0;
            for (var j = a; j < b; j++) { r += px[j].R; g += px[j].G; bl += px[j].B; }
            var c = b - a;
            result[i] = Color.FromRgb((byte)(r / c), (byte)(g / c), (byte)(bl / c));
        }
        return result;
    }

    private Color[] Approximate(int n)
    {
        var result = new Color[n];
        var brush = Fallback;
        if (!IsLit || brush is null) return result;
        var level = Math.Sqrt(Math.Clamp(Brightness, 0, 255) / 255.0);
        var phase = AnimationClock.Seconds * 0.06 % 1.0;
        for (var i = 0; i < n; i++)
        {
            // Mirror the gradient so the scroll has no seam, like the strip swatches.
            var u = (i / (double)n * 0.5 + phase) % 1.0;
            u = u < 0.5 ? u * 2 : 2 - u * 2;
            var c = Sample(brush, u);
            result[i] = Color.FromRgb((byte)(c.R * level), (byte)(c.G * level), (byte)(c.B * level));
        }
        return result;
    }

    internal static Color Sample(IBrush brush, double t)
    {
        switch (brush)
        {
            case ISolidColorBrush sc: return sc.Color;
            case IGradientBrush gb when gb.GradientStops.Count > 0:
                var stops = gb.GradientStops;
                if (t <= stops[0].Offset) return stops[0].Color;
                for (var i = 1; i < stops.Count; i++)
                {
                    if (t > stops[i].Offset) continue;
                    var a = stops[i - 1];
                    var b = stops[i];
                    var k = b.Offset - a.Offset <= 0 ? 0 : (t - a.Offset) / (b.Offset - a.Offset);
                    return Lerp(a.Color, b.Color, k);
                }
                return stops[^1].Color;
            default: return Colors.Black;
        }
    }

    internal static Color Lerp(Color a, Color b, double k) => Color.FromArgb(
        (byte)(a.A + (b.A - a.A) * k), (byte)(a.R + (b.R - a.R) * k), (byte)(a.G + (b.G - a.G) * k), (byte)(a.B + (b.B - a.B) * k));
}

/// <summary>One LED position in a setting: where it sits, which way its light spills, and whether it is visible.</summary>
internal readonly record struct LedSpot(Point P, Vector Spill, bool Visible, double Depth = 1);

/// <summary>A drawn setting for the room preview, on a fixed 640×260 canvas.</summary>
internal abstract class RoomScene
{
    public abstract string Name { get; }
    public virtual Color Backdrop => Color.FromRgb(13, 14, 18);
    public LedSpot[] Leds => _leds ??= BuildLeds();
    private LedSpot[]? _leds;

    protected abstract LedSpot[] BuildLeds();
    /// <summary>Walls, floor and furniture behind the light.</summary>
    protected abstract void DrawBase(DrawingContext ctx);
    /// <summary>Things in front of the LEDs that hide them (TV, headboard).</summary>
    protected virtual void DrawFront(DrawingContext ctx) { }
    protected virtual double SpillLength => 70;
    protected virtual double GlowRadius => 9;
    protected virtual Point AmbientCenter => new(320, 120);

    public void Draw(DrawingContext ctx, LedSpot[] leds, Color[] colors)
    {
        DrawBase(ctx);

        // Average light for the room wash.
        double ar = 0, ag = 0, ab = 0;
        foreach (var c in colors) { ar += c.R; ag += c.G; ab += c.B; }
        var n = Math.Max(1, colors.Length);
        var avg = Color.FromRgb((byte)(ar / n), (byte)(ag / n), (byte)(ab / n));
        var (avgHue, avgLevel) = Split(avg);

        if (avgLevel > 0.01)
        {
            var wash = new RadialGradientBrush
            {
                GradientStops =
                {
                    new GradientStop(WithAlpha(avgHue, 0.30 * avgLevel), 0),
                    new GradientStop(WithAlpha(avgHue, 0.10 * avgLevel), 0.55),
                    new GradientStop(WithAlpha(avgHue, 0), 1),
                },
            };
            var c = AmbientCenter;
            ctx.DrawEllipse(wash, null, c, 420, 230);
        }

        // Light thrown onto the surface next to each LED.
        var spacing = leds.Length > 1 ? Math.Max(4, Dist(leds[0].P, leds[1].P)) : 8;
        for (var i = 0; i < leds.Length; i++)
        {
            var spill = leds[i].Spill;
            if (spill == default) continue;
            var (hue, level) = Split(colors[i]);
            if (level < 0.01) continue;
            var p = leds[i].P;
            var d = spill * SpillLength;
            var nrm = new Vector(-spill.Y, spill.X);
            var w0 = spacing * 1.8;
            var w1 = spacing * 4.0;
            var geo = new PolylineGeometry(
            [
                p + nrm * w0, p + d + nrm * w1, p + d - nrm * w1, p - nrm * w0,
            ], true);
            var brush = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(p, RelativeUnit.Absolute),
                EndPoint = new RelativePoint(p + d, RelativeUnit.Absolute),
                GradientStops =
                {
                    new GradientStop(WithAlpha(hue, 0.34 * level * leds[i].Depth), 0),
                    new GradientStop(WithAlpha(hue, 0.11 * level * leds[i].Depth), 0.45),
                    new GradientStop(WithAlpha(hue, 0), 1),
                },
            };
            ctx.DrawGeometry(brush, null, geo);
        }

        DrawFront(ctx);

        // Soft light over everything, front pieces included.
        if (avgLevel > 0.01)
            ctx.FillRectangle(new SolidColorBrush(WithAlpha(avgHue, 0.06 * avgLevel)), RoomScenes.Wide);

        // The LEDs themselves: a halo and a bright core; unlit ones show as dim dots.
        var off = new SolidColorBrush(Color.FromRgb(46, 48, 56));
        for (var i = 0; i < leds.Length; i++)
        {
            var led = leds[i];
            if (!led.Visible) continue;
            var (hue, level) = Split(colors[i]);
            var r = GlowRadius * (0.6 + 0.4 * led.Depth);
            if (level < 0.02)
            {
                ctx.DrawEllipse(off, null, led.P, 1.6 * led.Depth, 1.6 * led.Depth);
                continue;
            }
            var halo = new RadialGradientBrush
            {
                GradientStops =
                {
                    new GradientStop(WithAlpha(hue, 0.75 * level * led.Depth), 0),
                    new GradientStop(WithAlpha(hue, 0.22 * level * led.Depth), 0.35),
                    new GradientStop(WithAlpha(hue, 0), 1),
                },
            };
            ctx.DrawEllipse(halo, null, led.P, r, r);
            var core = RoomPreview.Lerp(hue, Colors.White, 0.45 * level);
            ctx.DrawEllipse(new SolidColorBrush(WithAlpha(core, Math.Min(1, 0.35 + level) * led.Depth)), null, led.P, 2.1, 2.1);
        }
    }

    /// <summary>Splits a colour into its full-brightness hue and how bright it is (0..1).</summary>
    protected static (Color Hue, double Level) Split(Color c)
    {
        var max = Math.Max(c.R, Math.Max(c.G, c.B));
        if (max == 0) return (Colors.Black, 0);
        var k = 255.0 / max;
        return (Color.FromRgb((byte)(c.R * k), (byte)(c.G * k), (byte)(c.B * k)), max / 255.0);
    }

    protected static Color WithAlpha(Color c, double a) => Color.FromArgb((byte)Math.Clamp(a * 255, 0, 255), c.R, c.G, c.B);
    protected static double Dist(Point a, Point b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));
    protected static IBrush B(byte r, byte g, byte b) => new SolidColorBrush(Color.FromRgb(r, g, b));

    /// <summary>Spreads <paramref name="n"/> points evenly along a path.</summary>
    protected static List<(Point P, Vector Dir)> Along(IReadOnlyList<Point> path, int n, bool closed = false)
    {
        var pts = closed ? [.. path, path[0]] : path.ToList();
        var lengths = new double[pts.Count - 1];
        for (var i = 0; i < lengths.Length; i++) lengths[i] = Dist(pts[i], pts[i + 1]);
        var total = lengths.Sum();
        var result = new List<(Point, Vector)>(n);
        for (var k = 0; k < n; k++)
        {
            var at = total * (k + 0.5) / n;
            var seg = 0;
            while (seg < lengths.Length - 1 && at > lengths[seg]) at -= lengths[seg++];
            var a = pts[seg];
            var b = pts[seg + 1];
            var t = lengths[seg] == 0 ? 0 : at / lengths[seg];
            var dir = (b - a) / Math.Max(1e-6, lengths[seg]);
            result.Add((a + (b - a) * t, dir));
        }
        return result;
    }

    protected static void Floor(DrawingContext ctx, double y, Color top, Color bottom)
    {
        ctx.FillRectangle(new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(top, 0), new GradientStop(bottom, 1) },
        }, new Rect(RoomScenes.Wide.X, y, RoomScenes.Wide.Width, RoomScenes.Height - y + 200));
    }
}

/// <summary>The available settings and how to pick one for a room.</summary>
public static class RoomScenes
{
    public const double Width = 640;
    public const double Height = 260;
    /// <summary>Walls and floors extend past the canvas so wide previews show more room, not empty bars.</summary>
    internal static readonly Rect Wide = new(-1400, -200, 3440, 660);

    private static readonly RoomScene[] All = [new KitchenScene(), new LivingRoomScene(), new BedroomScene(), new TreeScene(), new HouseScene()];

    public static IReadOnlyList<string> Names { get; } = All.Select(s => s.Name).ToArray();

    internal static RoomScene Get(string? name) => All.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? All[1];

    /// <summary>Picks a setting from a room name ("Kitchen", "Master bedroom", "Porch"...); living room otherwise.</summary>
    public static string Guess(string? room)
    {
        var r = room?.ToLowerInvariant() ?? "";
        if (r.Contains("kitchen")) return "Kitchen";
        if (r.Contains("bed")) return "Bedroom";
        if (r.Contains("tree") || r.Contains("christmas") || r.Contains("xmas") || r.Contains("holiday")) return "Christmas tree";
        if (new[] { "outside", "outdoor", "porch", "roof", "garden", "yard", "patio", "house", "front", "garage", "deck" }.Any(r.Contains)) return "House";
        return "Living room";
    }
}

// ---- Settings ----

internal sealed class KitchenScene : RoomScene
{
    public override string Name => "Kitchen";
    protected override double SpillLength => 74;
    protected override Point AmbientCenter => new(320, 140);

    protected override LedSpot[] BuildLeds() =>
        Along([new Point(46, 99), new Point(594, 99)], 90).Select(p => new LedSpot(p.P, new Vector(0, 1), true, 0.9)).ToArray();

    protected override void DrawBase(DrawingContext ctx)
    {
        ctx.FillRectangle(B(22, 24, 30), RoomScenes.Wide);
        // Backsplash tiles.
        ctx.FillRectangle(B(30, 32, 38), new Rect(36, 100, 568, 72));
        var grout = new Pen(new SolidColorBrush(Color.FromArgb(70, 10, 10, 12)), 1);
        for (var y = 112.0; y < 172; y += 12) ctx.DrawLine(grout, new Point(36, y), new Point(604, y));
        for (var row = 0; row < 6; row++)
            for (var x = 36.0 + (row % 2) * 12; x < 604; x += 24)
                ctx.DrawLine(grout, new Point(x, 100 + row * 12), new Point(x, 112 + row * 12));
        // Upper cabinets.
        var door = B(36, 38, 46);
        var edge = new Pen(B(20, 21, 26), 2);
        for (var i = 0; i < 5; i++)
        {
            var r = new Rect(40 + i * 112, 14, 108, 84);
            ctx.DrawRectangle(door, edge, r, 3, 3);
            ctx.DrawRectangle(B(55, 57, 66), null, new Rect(r.X + (i % 2 == 0 ? r.Width - 14 : 8), r.Bottom - 26, 5, 16), 2, 2);
        }
        // Counter and lower cabinets.
        ctx.FillRectangle(B(46, 48, 54), new Rect(26, 170, 588, 10));
        ctx.FillRectangle(B(64, 66, 74), new Rect(26, 170, 588, 2));
        for (var i = 0; i < 5; i++)
            ctx.DrawRectangle(B(28, 30, 36), edge, new Rect(40 + i * 112, 182, 108, 78), 3, 3);
        // Faucet and a plant for scale.
        var metal = new Pen(B(70, 74, 84), 4) { LineCap = PenLineCap.Round };
        ctx.DrawLine(metal, new Point(300, 170), new Point(300, 138));
        ctx.DrawLine(metal, new Point(300, 138), new Point(322, 138));
        ctx.DrawLine(metal, new Point(322, 138), new Point(322, 146));
        ctx.DrawRectangle(B(34, 36, 42), null, new Rect(470, 148, 26, 22), 3, 3);
        ctx.DrawEllipse(B(24, 40, 30), null, new Point(483, 140), 16, 12);
    }
}

internal sealed class LivingRoomScene : RoomScene
{
    public override string Name => "Living room";
    private static readonly Rect Tv = new(196, 38, 248, 140);
    protected override double SpillLength => 62;
    protected override Point AmbientCenter => new(320, 108);

    protected override LedSpot[] BuildLeds()
    {
        var inset = Tv.Deflate(8);
        var c = Tv.Center;
        return Along([inset.BottomLeft, inset.TopLeft, inset.TopRight, inset.BottomRight], 84, closed: true)
            .Select(p =>
            {
                var v = (Vector)(p.P - c);
                v = new Vector(v.X / Tv.Width, v.Y / Tv.Height); // push outward evenly on all sides
                return new LedSpot(p.P, v / Math.Max(1e-6, v.Length), false);
            }).ToArray();
    }

    protected override void DrawBase(DrawingContext ctx)
    {
        ctx.FillRectangle(B(24, 25, 31), RoomScenes.Wide);
        Floor(ctx, 214, Color.FromRgb(20, 18, 18), Color.FromRgb(12, 11, 12));
        // Media console.
        ctx.DrawRectangle(B(34, 30, 28), null, new Rect(150, 190, 340, 26), 3, 3);
        ctx.FillRectangle(B(24, 21, 20), new Rect(160, 216, 8, 6));
        ctx.FillRectangle(B(24, 21, 20), new Rect(472, 216, 8, 6));
        // Plant and lamp.
        ctx.DrawRectangle(B(30, 30, 34), null, new Rect(540, 178, 30, 38), 4, 4);
        ctx.DrawEllipse(B(22, 38, 28), null, new Point(555, 158), 26, 30);
        ctx.FillRectangle(B(40, 40, 46), new Rect(84, 120, 3, 96));
        ctx.DrawGeometry(B(44, 42, 40), null, new PolylineGeometry([new Point(68, 122), new Point(104, 122), new Point(96, 96), new Point(76, 96)], true));
    }

    protected override void DrawFront(DrawingContext ctx)
    {
        ctx.DrawRectangle(B(8, 8, 10), new Pen(B(30, 31, 36), 2), Tv, 4, 4);
        ctx.FillRectangle(new SolidColorBrush(Color.FromArgb(22, 120, 130, 160)), new Rect(Tv.X + 6, Tv.Y + 6, Tv.Width * 0.45, Tv.Height - 12));
        // Sofa back in the foreground.
        ctx.DrawRectangle(B(18, 19, 24), null, new Rect(40, 228, 560, 50), 16, 16);
        ctx.DrawRectangle(B(22, 23, 29), null, new Rect(56, 222, 260, 40), 14, 14);
        ctx.DrawRectangle(B(22, 23, 29), null, new Rect(324, 222, 260, 40), 14, 14);
    }
}

internal sealed class BedroomScene : RoomScene
{
    public override string Name => "Bedroom";
    protected override double SpillLength => 92;
    protected override Point AmbientCenter => new(320, 90);

    protected override LedSpot[] BuildLeds() =>
        Along([new Point(160, 108), new Point(480, 108)], 64).Select(p => new LedSpot(p.P, new Vector(0, -1), false)).ToArray();

    protected override void DrawBase(DrawingContext ctx)
    {
        ctx.FillRectangle(B(23, 23, 30), RoomScenes.Wide);
        Floor(ctx, 226, Color.FromRgb(18, 16, 16), Color.FromRgb(11, 10, 11));
        // Framed picture and window curtain edge.
        ctx.DrawRectangle(null, new Pen(B(36, 36, 44), 3), new Rect(560, 40, 50, 64), 2, 2);
        ctx.FillRectangle(B(19, 19, 25), new Rect(0, 0, 44, 226));
    }

    protected override void DrawFront(DrawingContext ctx)
    {
        ctx.DrawRectangle(B(32, 30, 34), new Pen(B(20, 19, 22), 2), new Rect(150, 104, 340, 92), 8, 8);
        for (var x = 190.0; x < 480; x += 40) ctx.DrawLine(new Pen(B(26, 25, 29), 1), new Point(x, 112), new Point(x, 190));
        // Mattress, duvet and pillows.
        ctx.DrawRectangle(B(44, 46, 54), null, new Rect(130, 176, 380, 22), 6, 6);
        ctx.DrawRectangle(B(36, 40, 52), null, new Rect(126, 194, 388, 46), 8, 8);
        ctx.DrawRectangle(B(62, 64, 72), null, new Rect(176, 160, 124, 28), 10, 10);
        ctx.DrawRectangle(B(62, 64, 72), null, new Rect(340, 160, 124, 28), 10, 10);
        // Nightstands with small lamps.
        foreach (var x in new[] { 72.0, 520.0 })
        {
            ctx.DrawRectangle(B(30, 27, 26), null, new Rect(x, 182, 48, 52), 3, 3);
            ctx.DrawLine(new Pen(B(22, 20, 20), 1), new Point(x + 4, 206), new Point(x + 44, 206));
            ctx.FillRectangle(B(44, 44, 50), new Rect(x + 22, 166, 4, 16));
            ctx.DrawGeometry(B(48, 46, 46), null, new PolylineGeometry([new Point(x + 12, 168), new Point(x + 36, 168), new Point(x + 31, 150), new Point(x + 17, 150)], true));
        }
    }
}

internal sealed class TreeScene : RoomScene
{
    public override string Name => "Christmas tree";
    private const double Top = 26, Base = 222, HalfBase = 112, Cx = 320;
    protected override double GlowRadius => 11;
    protected override Point AmbientCenter => new(320, 140);

    protected override LedSpot[] BuildLeds()
    {
        const int n = 120;
        const double turns = 7.5;
        var leds = new LedSpot[n];
        for (var i = 0; i < n; i++)
        {
            var t = (i + 0.5) / n;                    // 0 at the bottom, 1 at the top
            var y = Base - 8 - t * (Base - Top - 22);
            var half = HalfBase * (y - Top) / (Base - Top) * 0.92;
            var a = turns * 2 * Math.PI * t;
            var depth = (Math.Cos(a) + 1) / 2;         // 1 = facing us, 0 = behind the tree
            leds[i] = new LedSpot(new Point(Cx + half * Math.Sin(a), y + 4 * Math.Cos(a) * 0.5), default, depth > 0.25, 0.35 + 0.65 * depth);
        }
        return leds;
    }

    protected override void DrawBase(DrawingContext ctx)
    {
        ctx.FillRectangle(B(20, 20, 26), RoomScenes.Wide);
        Floor(ctx, 232, Color.FromRgb(17, 15, 15), Color.FromRgb(10, 9, 10));
        // Trunk, tiers and presents.
        ctx.FillRectangle(B(36, 26, 20), new Rect(310, 218, 20, 18));
        var tiers = new[] { (Top + 0.0, 92.0, 0.42), (Top + 40, 150.0, 0.7), (Top + 88, Base + 0.0, 1.0) };
        foreach (var (top, bottom, width) in tiers)
        {
            var half = HalfBase * width;
            ctx.DrawGeometry(B(12, 30, 20), null, new PolylineGeometry([new Point(Cx, top), new Point(Cx + half, bottom), new Point(Cx - half, bottom)], true));
            ctx.DrawGeometry(B(16, 38, 26), null, new PolylineGeometry([new Point(Cx, top), new Point(Cx + half * 0.35, bottom - 4), new Point(Cx - half * 0.55, bottom - 4)], true));
        }
        ctx.DrawRectangle(B(46, 22, 26), null, new Rect(248, 216, 38, 26), 2, 2);
        ctx.FillRectangle(B(70, 60, 30), new Rect(264, 216, 5, 26));
        ctx.DrawRectangle(B(22, 36, 52), null, new Rect(352, 222, 46, 20), 2, 2);
        ctx.FillRectangle(B(70, 60, 30), new Rect(352, 230, 46, 4));
        // Star.
        var star = new List<Point>();
        for (var i = 0; i < 10; i++)
        {
            var r = i % 2 == 0 ? 11 : 4.5;
            var a = -Math.PI / 2 + i * Math.PI / 5;
            star.Add(new Point(Cx + r * Math.Cos(a), Top - 4 + r * Math.Sin(a)));
        }
        ctx.DrawGeometry(B(120, 100, 52), null, new PolylineGeometry(star, true));
    }
}

internal sealed class HouseScene : RoomScene
{
    public override string Name => "House";
    public override Color Backdrop => Color.FromRgb(7, 9, 18);
    protected override double SpillLength => 40;
    protected override Point AmbientCenter => new(320, 110);

    protected override LedSpot[] BuildLeds() =>
        Along([new Point(108, 127), new Point(320, 42), new Point(532, 127)], 80)
            .Select(p => new LedSpot(p.P, new Vector(0, 1), true, 0.9)).ToArray();

    protected override void DrawBase(DrawingContext ctx)
    {
        ctx.FillRectangle(new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.FromRgb(6, 8, 18), 0), new GradientStop(Color.FromRgb(16, 20, 34), 1) },
        }, RoomScenes.Wide);
        var starPen = new SolidColorBrush(Color.FromArgb(150, 200, 210, 240));
        foreach (var (x, y) in new[] { (40, 30), (90, 70), (150, 22), (470, 26), (560, 60), (610, 18), (520, 96), (30, 110) })
            ctx.DrawEllipse(starPen, null, new Point(x, y), 0.9, 0.9);
        // Ground, house and roof.
        Floor(ctx, 238, Color.FromRgb(12, 16, 14), Color.FromRgb(8, 10, 9));
        ctx.FillRectangle(B(24, 25, 31), new Rect(134, 126, 372, 114));
        ctx.DrawGeometry(B(14, 14, 18), null, new PolylineGeometry([new Point(104, 128), new Point(320, 40), new Point(536, 128)], true));
        ctx.FillRectangle(B(18, 18, 22), new Rect(400, 54, 26, 40));
        // Windows (curtained, faintly lit) and door.
        foreach (var x in new[] { 170.0, 420.0 })
        {
            ctx.DrawRectangle(B(46, 38, 26), new Pen(B(16, 16, 20), 3), new Rect(x, 150, 50, 44), 1, 1);
            ctx.DrawLine(new Pen(B(16, 16, 20), 2), new Point(x + 25, 150), new Point(x + 25, 194));
        }
        ctx.DrawRectangle(B(30, 24, 22), null, new Rect(296, 176, 48, 64), 2, 2);
        ctx.DrawEllipse(B(60, 56, 44), null, new Point(334, 210), 2, 2);
        // Bushes.
        ctx.DrawEllipse(B(14, 26, 18), null, new Point(150, 238), 34, 16);
        ctx.DrawEllipse(B(14, 26, 18), null, new Point(492, 238), 40, 18);
    }
}
