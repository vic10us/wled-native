using Avalonia.VisualTree;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace WledNative.App.Controls;

/// <summary>Shared frame clock so every animated swatch moves in step with one timer.</summary>
internal static class AnimationClock
{
    private static readonly DispatcherTimer Timer = new(TimeSpan.FromMilliseconds(42), DispatcherPriority.Render, (_, _) => Tick?.Invoke());
    private static int _subscribers;
    private static event Action? Tick;

    public static double Seconds => Environment.TickCount64 / 1000.0;

    public static void Subscribe(Action a)
    {
        Tick += a;
        if (_subscribers++ == 0) Timer.Start();
    }

    public static void Unsubscribe(Action a)
    {
        Tick -= a;
        if (--_subscribers == 0) Timer.Stop();
    }
}

/// <summary>
/// Draws a gradient as a row of LEDs (rounded cells), optionally scrolling, to preview effects, palettes and looks.
/// </summary>
public sealed class StripSwatch : Control
{
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<StripSwatch, IBrush?>(nameof(Fill));
    public static readonly StyledProperty<bool> AnimateProperty = AvaloniaProperty.Register<StripSwatch, bool>(nameof(Animate));
    public static readonly StyledProperty<double> LedSizeProperty = AvaloniaProperty.Register<StripSwatch, double>(nameof(LedSize), 8);
    public static readonly StyledProperty<double> SpeedProperty = AvaloniaProperty.Register<StripSwatch, double>(nameof(Speed), 0.08);

    static StripSwatch() => AffectsRender<StripSwatch>(FillProperty, LedSizeProperty);

    private readonly Action _onTick;
    private bool _subscribed;

    public StripSwatch() => _onTick = InvalidateVisual;

    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public bool Animate { get => GetValue(AnimateProperty); set => SetValue(AnimateProperty, value); }
    public double LedSize { get => GetValue(LedSizeProperty); set => SetValue(LedSizeProperty, value); }
    /// <summary>Scroll speed in gradient-lengths per second.</summary>
    public double Speed { get => GetValue(SpeedProperty); set => SetValue(SpeedProperty, value); }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        UpdateSubscription();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_subscribed) { AnimationClock.Unsubscribe(_onTick); _subscribed = false; }
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == AnimateProperty || change.Property == FillProperty) UpdateSubscription();
    }

    private void UpdateSubscription()
    {
        var want = Animate && Fill is IGradientBrush && TopLevel.GetTopLevel(this) is not null;
        if (want == _subscribed) return;
        if (want) AnimationClock.Subscribe(_onTick); else AnimationClock.Unsubscribe(_onTick);
        _subscribed = want;
    }

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        if (w <= 0 || h <= 0) return;
        var brush = Fill;
        if (brush is null) return;

        if (brush is LinearGradientBrush lg)
        {
            // Mirror the gradient into a seamless 2W tile and scroll it in absolute coordinates.
            var phase = Animate ? (AnimationClock.Seconds * Speed) % 1.0 : 0;
            var x0 = -phase * 2 * w;
            var tile = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(x0, 0, RelativeUnit.Absolute),
                EndPoint = new RelativePoint(x0 + 2 * w, 0, RelativeUnit.Absolute),
                SpreadMethod = GradientSpreadMethod.Repeat,
            };
            foreach (var s in lg.GradientStops) tile.GradientStops.Add(new GradientStop(s.Color, s.Offset / 2));
            foreach (var s in lg.GradientStops.Reverse()) tile.GradientStops.Add(new GradientStop(s.Color, 1 - s.Offset / 2));
            brush = tile;
        }

        var size = Math.Max(3, LedSize);
        var gap = size >= 6 ? 1.5 : 1;
        var count = Math.Max(1, (int)Math.Floor((w + gap) / (size + gap)));
        var cell = (w - gap * (count - 1)) / count;
        var radius = Math.Min(cell, h) / 3;
        for (var i = 0; i < count; i++)
            context.DrawRectangle(brush, null, new Rect(i * (cell + gap), 0, cell, h), radius, radius);
    }
}
