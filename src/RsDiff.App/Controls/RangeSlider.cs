using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;

namespace RsDiff.App.Controls;

/// <summary>A slider with two thumbs (lower and upper value). Drag either thumb; a click on the track moves the
/// nearer thumb there. With <see cref="EdgeStep"/> set, the first slot after each end is Minimum + EdgeStep /
/// Maximum − EdgeStep (Mastery: 0.01% and 99.99%, to leave out unplayed charts / full combos, R49).</summary>
public sealed class RangeSlider : Control
{
    public static readonly StyledProperty<double> MinimumProperty = AvaloniaProperty.Register<RangeSlider, double>(nameof(Minimum));
    public static readonly StyledProperty<double> MaximumProperty = AvaloniaProperty.Register<RangeSlider, double>(nameof(Maximum), 1);
    public static readonly StyledProperty<double> LowerValueProperty =
        AvaloniaProperty.Register<RangeSlider, double>(nameof(LowerValue), defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<double> UpperValueProperty =
        AvaloniaProperty.Register<RangeSlider, double>(nameof(UpperValue), 1, defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<double> StepProperty = AvaloniaProperty.Register<RangeSlider, double>(nameof(Step), 0.1);
    public static readonly StyledProperty<double> EdgeStepProperty = AvaloniaProperty.Register<RangeSlider, double>(nameof(EdgeStep));
    public static readonly StyledProperty<IBrush?> RangeBrushProperty =
        AvaloniaProperty.Register<RangeSlider, IBrush?>(nameof(RangeBrush), new SolidColorBrush(Color.Parse("#F07830")));

    static RangeSlider() => AffectsRender<RangeSlider>(MinimumProperty, MaximumProperty, LowerValueProperty, UpperValueProperty, RangeBrushProperty);

    public double Minimum { get => GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public double Maximum { get => GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public double LowerValue { get => GetValue(LowerValueProperty); set => SetValue(LowerValueProperty, value); }
    public double UpperValue { get => GetValue(UpperValueProperty); set => SetValue(UpperValueProperty, value); }
    public double Step { get => GetValue(StepProperty); set => SetValue(StepProperty, value); }
    public double EdgeStep { get => GetValue(EdgeStepProperty); set => SetValue(EdgeStepProperty, value); }
    public IBrush? RangeBrush { get => GetValue(RangeBrushProperty); set => SetValue(RangeBrushProperty, value); }

    private static readonly IBrush Track = new SolidColorBrush(Color.Parse("#22344F"));
    private static readonly IBrush Thumb = new SolidColorBrush(Color.Parse("#E8EEF8"));
    private static readonly IBrush ThumbHover = new SolidColorBrush(Color.Parse("#FFFFFF"));
    private const double R = 7; // thumb radius
    private int _drag = -1;     // 0 lower, 1 upper
    private int _hover = -1;

    public RangeSlider()
    {
        Height = 22;
        MinWidth = 80;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    private double TrackWidth => Math.Max(1, Bounds.Width - 2 * R);

    // Edge slots: Minimum at 0, Minimum + EdgeStep at z, Minimum + Step at 2z, … the same mirrored at the top end;
    // the steps in between share the rest of the track. z = one step's width, at least 8 px so it can be hit.
    private bool HasEdges => EdgeStep > 0 && Step > EdgeStep && Maximum - Minimum > 3 * Step && TrackWidth > 40;
    private double EdgeWidth => Math.Max(8, TrackWidth * Step / (Maximum - Minimum));

    private double X(double v)
    {
        if (Maximum <= Minimum) return R;
        double w = TrackWidth;
        if (!HasEdges) return R + (v - Minimum) / (Maximum - Minimum) * w;
        double z = EdgeWidth;
        if (v <= Minimum) return R;
        if (v < Minimum + Step) return R + z;
        if (v >= Maximum) return R + w;
        if (v > Maximum - Step) return R + w - z;
        return R + 2 * z + (v - Minimum - Step) / (Maximum - Minimum - 2 * Step) * (w - 4 * z);
    }

    private double Value(double x)
    {
        double w = TrackWidth, d = Math.Clamp(x - R, 0, w);
        if (HasEdges)
        {
            double z = EdgeWidth;
            if (d < z / 2) return Minimum;
            if (d < 1.5 * z) return Minimum + EdgeStep;
            if (d > w - z / 2) return Maximum;
            if (d > w - 1.5 * z) return Maximum - EdgeStep;
            double inner = Minimum + Step + Math.Clamp((d - 2 * z) / (w - 4 * z), 0, 1) * (Maximum - Minimum - 2 * Step);
            return Math.Clamp(Math.Round(inner / Step) * Step, Minimum + Step, Maximum - Step);
        }
        double v = Minimum + d / w * (Maximum - Minimum);
        return Step > 0 ? Math.Round(v / Step) * Step : v;
    }

    public override void Render(DrawingContext ctx)
    {
        double y = Bounds.Height / 2;
        ctx.FillRectangle(Track, new Rect(R, y - 2, Math.Max(0, Bounds.Width - 2 * R), 4), 2f);
        double a = X(LowerValue), b = X(UpperValue);
        ctx.FillRectangle(RangeBrush ?? Track, new Rect(a, y - 2, Math.Max(0, b - a), 4), 2f);
        ctx.DrawEllipse(_hover == 0 || _drag == 0 ? ThumbHover : Thumb, null, new Point(a, y), R, R);
        ctx.DrawEllipse(_hover == 1 || _drag == 1 ? ThumbHover : Thumb, null, new Point(b, y), R, R);
    }

    private int Nearest(double x)
    {
        double a = X(LowerValue), b = X(UpperValue);
        if (Math.Abs(a - b) < 1) return x < a ? 0 : 1; // thumbs on top of each other: pick by direction
        return Math.Abs(x - a) <= Math.Abs(x - b) ? 0 : 1;
    }

    private void Move(int thumb, double x)
    {
        double v = Value(x);
        if (thumb == 0) LowerValue = Math.Min(v, UpperValue);
        else UpperValue = Math.Max(v, LowerValue);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;   // right-click resets; it mustn't move a thumb
        double x = e.GetPosition(this).X;
        _drag = Nearest(x);
        Move(_drag, x);
        e.Pointer.Capture(this);
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        double x = e.GetPosition(this).X;
        if (_drag >= 0) Move(_drag, x);
        else
        {
            int h = Nearest(x);
            if (h != _hover) { _hover = h; InvalidateVisual(); }
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        _drag = -1;
        e.Pointer.Capture(null);
        InvalidateVisual();
    }

    /// <summary>The drag ends too when the pointer is taken away (Alt+Tab, a window opening): the thumb used to go on
    /// following the mouse (R81).</summary>
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _drag = -1;
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = -1;
        InvalidateVisual();
    }
}
