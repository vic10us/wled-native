using System.Collections.Specialized;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using WledNative.App.ViewModels;

namespace WledNative.App.Controls;

/// <summary>
/// Pro-mode strip layout: segments drawn to scale along the LED strip. Click selects (Ctrl+click adds),
/// dragging a segment's edge moves its start/stop and applies the layout on release.
/// </summary>
public sealed class SegmentTimeline : Control
{
    public static readonly StyledProperty<IEnumerable<SegmentViewModel>?> SegmentsProperty =
        AvaloniaProperty.Register<SegmentTimeline, IEnumerable<SegmentViewModel>?>(nameof(Segments));
    public static readonly StyledProperty<int> LedCountProperty = AvaloniaProperty.Register<SegmentTimeline, int>(nameof(LedCount));

    private const double EdgeGrab = 7;
    private static readonly IBrush Track = new SolidColorBrush(Color.Parse("#22808080"));
    private static readonly IPen SelectedPen = new Pen(new SolidColorBrush(Color.Parse("#FFB224")), 2);
    private static readonly IPen EdgePen = new Pen(new SolidColorBrush(Color.Parse("#AAFFFFFF")), 2);
    private readonly Typeface _font = new("Inter", FontStyle.Normal, FontWeight.SemiBold);

    private SegmentViewModel? _drag;
    private bool _dragStart;
    private int _dragValue;

    static SegmentTimeline() => AffectsRender<SegmentTimeline>(LedCountProperty);

    public SegmentTimeline()
    {
        Height = 46;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    public IEnumerable<SegmentViewModel>? Segments { get => GetValue(SegmentsProperty); set => SetValue(SegmentsProperty, value); }
    public int LedCount { get => GetValue(LedCountProperty); set => SetValue(LedCountProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != SegmentsProperty) return;
        if (change.OldValue is INotifyCollectionChanged o) o.CollectionChanged -= OnCollectionChanged;
        if (change.NewValue is INotifyCollectionChanged n) n.CollectionChanged += OnCollectionChanged;
        Rewire(change.OldValue as IEnumerable<SegmentViewModel>, change.NewValue as IEnumerable<SegmentViewModel>);
        InvalidateVisual();
    }

    private void OnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        Rewire(e.OldItems?.OfType<SegmentViewModel>(), e.NewItems?.OfType<SegmentViewModel>());
        if (e.Action == NotifyCollectionChangedAction.Reset) Rewire(null, Segments);
        InvalidateVisual();
    }

    private void Rewire(IEnumerable<SegmentViewModel>? old, IEnumerable<SegmentViewModel>? @new)
    {
        foreach (var s in old ?? []) s.PropertyChanged -= OnSegChanged;
        foreach (var s in @new ?? []) { s.PropertyChanged -= OnSegChanged; s.PropertyChanged += OnSegChanged; }
    }

    private void OnSegChanged(object? sender, PropertyChangedEventArgs e) => InvalidateVisual();

    private double Scale => LedCount <= 0 ? 0 : Bounds.Width / LedCount;
    private Rect BarRect => new(0, 0, Bounds.Width, Bounds.Height - 14);

    private (int start, int stop) Range(SegmentViewModel s) =>
        s == _drag ? (_dragStart ? _dragValue : s.Start, _dragStart ? s.Stop : _dragValue) : (s.Start, s.Stop);

    public override void Render(DrawingContext ctx)
    {
        var bar = BarRect;
        ctx.DrawRectangle(Track, null, bar, 8, 8);
        if (LedCount <= 0 || Segments is null) return;
        var k = Scale;
        foreach (var s in Segments)
        {
            var (a, b) = Range(s);
            if (b <= a) continue;
            var r = new Rect(a * k + 1, bar.Y + 1, Math.Max(2, (b - a) * k - 2), bar.Height - 2);
            ctx.DrawRectangle(s.Swatch ?? Brushes.Gray, s.Selected ? SelectedPen : null, r, 6, 6);
            if (!s.On) ctx.DrawRectangle(new SolidColorBrush(Color.FromArgb(150, 0, 0, 0)), null, r, 6, 6);
            ctx.DrawLine(EdgePen, new Point(r.Left + 4, r.Top + 8), new Point(r.Left + 4, r.Bottom - 8));
            ctx.DrawLine(EdgePen, new Point(r.Right - 4, r.Top + 8), new Point(r.Right - 4, r.Bottom - 8));
            var label = string.IsNullOrEmpty(s.Name) ? $"Segment {s.Id}" : s.Name;
            var ft = new FormattedText(label, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, _font, 11, Brushes.White)
            { MaxTextWidth = Math.Max(1, r.Width - 16), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
            ctx.DrawText(ft, new Point(r.Left + 10, r.Top + (r.Height - ft.Height) / 2));
            var cap = new FormattedText($"{a}", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 10, Brushes.Gray);
            ctx.DrawText(cap, new Point(r.Left, bar.Bottom + 1));
        }
        var end = new FormattedText($"{LedCount}", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 10, Brushes.Gray);
        ctx.DrawText(end, new Point(bar.Right - end.Width, bar.Bottom + 1));
    }

    private (SegmentViewModel? seg, bool? startEdge) HitTest(Point p)
    {
        if (Segments is null || LedCount <= 0) return (null, null);
        var k = Scale;
        foreach (var s in Segments)
        {
            double l = s.Start * k, r = s.Stop * k;
            if (Math.Abs(p.X - l) <= EdgeGrab) return (s, true);
            if (Math.Abs(p.X - r) <= EdgeGrab) return (s, false);
        }
        var hit = Segments.FirstOrDefault(s => p.X >= s.Start * k && p.X < s.Stop * k);
        return (hit, null);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (_drag is null)
        {
            var (_, edge) = HitTest(p);
            Cursor = new Cursor(edge is null ? StandardCursorType.Hand : StandardCursorType.SizeWestEast);
            return;
        }
        var led = (int)Math.Round(Math.Clamp(p.X / Math.Max(Scale, 1e-9), 0, LedCount));
        _dragValue = _dragStart ? Math.Min(led, _drag.Stop - 1) : Math.Max(led, _drag.Start + 1);
        ToolTip.SetTip(this, $"LED {_dragValue}");
        InvalidateVisual();
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        var (seg, edge) = HitTest(e.GetPosition(this));
        if (seg is null) return;
        if (edge is { } start)
        {
            _drag = seg;
            _dragStart = start;
            _dragValue = start ? seg.Start : seg.Stop;
            e.Pointer.Capture(this);
        }
        else if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
            seg.Selected = !seg.Selected;
        else if (Segments is not null)
            foreach (var s in Segments) s.Selected = s == seg;
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_drag is null) return;
        var seg = _drag;
        _drag = null;
        e.Pointer.Capture(null);
        ToolTip.SetTip(this, null);
        if (_dragStart) seg.Start = _dragValue; else seg.Stop = _dragValue;
        seg.ApplyLayoutCommand.Execute(null);
        InvalidateVisual();
    }
}
