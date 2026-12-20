using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace RsDiff.App.Controls;

/// <summary>Difficulty (strain) over song time, with markers at the hardest spots.</summary>
public sealed class DifficultyGraph : Control
{
    public static readonly StyledProperty<IReadOnlyList<(double Time, double Strain)>?> PointsProperty =
        AvaloniaProperty.Register<DifficultyGraph, IReadOnlyList<(double Time, double Strain)>?>(nameof(Points));

    public static readonly StyledProperty<IReadOnlyList<double>?> MarkersProperty =
        AvaloniaProperty.Register<DifficultyGraph, IReadOnlyList<double>?>(nameof(Markers));

    static DifficultyGraph() => AffectsRender<DifficultyGraph>(PointsProperty, MarkersProperty);

    public IReadOnlyList<(double Time, double Strain)>? Points
    {
        get => GetValue(PointsProperty);
        set => SetValue(PointsProperty, value);
    }

    public IReadOnlyList<double>? Markers
    {
        get => GetValue(MarkersProperty);
        set => SetValue(MarkersProperty, value);
    }

    private static readonly IBrush Line = new SolidColorBrush(Color.Parse("#F28C28"));
    private static readonly IBrush Grid = new SolidColorBrush(Color.Parse("#2E3448"));
    private static readonly IBrush Label = new SolidColorBrush(Color.Parse("#9AA3B8"));
    private static readonly IBrush Marker = new SolidColorBrush(Color.Parse("#E0525C"));
    private static readonly Typeface Face = new(FontFamily.Default);

    public override void Render(DrawingContext ctx)
    {
        var pts = Points;
        var b = Bounds;
        if (pts is null || pts.Count < 2 || b.Width < 60 || b.Height < 40) return;

        const double left = 30, bottom = 18, top = 6, right = 16;
        double w = b.Width - left - right, h = b.Height - top - bottom;
        double t0 = pts[0].Time, t1 = pts[^1].Time + 1;
        double yMax = NiceCeiling(pts.Max(p => p.Strain));
        double X(double t) => left + (t - t0) / (t1 - t0) * w;
        double Y(double v) => top + h - v / yMax * h;

        var gridPen = new Pen(Grid, 1);
        for (int i = 0; i <= 4; i++)
        {
            double v = yMax * i / 4, y = Y(v);
            ctx.DrawLine(gridPen, new Point(left, y), new Point(left + w, y));
            Text(ctx, v.ToString(v < 10 ? "0.#" : "0", CultureInfo.InvariantCulture), new Point(2, y - 7));
        }

        double span = t1 - t0;
        double step = span > 600 ? 120 : span > 240 ? 60 : 30;
        for (double t = Math.Ceiling(t0 / step) * step; t < t1; t += step)
            Text(ctx, $"{(int)(t / 60)}:{(int)(t % 60):00}", new Point(X(t) - 12, top + h + 2));

        if (Markers is { } markers)
        {
            var mpen = new Pen(Marker, 1, new DashStyle([3, 3], 0));
            foreach (var m in markers)
                ctx.DrawLine(mpen, new Point(X(m + 0.5), top), new Point(X(m + 0.5), top + h));
        }

        var area = new StreamGeometry();
        using (var g = area.Open())
        {
            g.BeginFigure(new Point(X(pts[0].Time), Y(0)), true);
            foreach (var p in pts) g.LineTo(new Point(X(p.Time + 0.5), Y(p.Strain)));
            g.LineTo(new Point(X(pts[^1].Time + 0.5), Y(0)));
            g.EndFigure(true);
        }
        var fill = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.Parse("#99F28C28"), 0), new GradientStop(Color.Parse("#10F28C28"), 1) },
        };
        ctx.DrawGeometry(fill, null, area);

        var line = new StreamGeometry();
        using (var g = line.Open())
        {
            g.BeginFigure(new Point(X(pts[0].Time + 0.5), Y(pts[0].Strain)), false);
            foreach (var p in pts.Skip(1)) g.LineTo(new Point(X(p.Time + 0.5), Y(p.Strain)));
            g.EndFigure(false);
        }
        ctx.DrawGeometry(null, new Pen(Line, 1.5), line);
    }

    private static void Text(DrawingContext ctx, string s, Point at) =>
        ctx.DrawText(new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 10, Label), at);

    private static double NiceCeiling(double v)
    {
        if (v <= 0) return 1;
        double mag = Math.Pow(10, Math.Floor(Math.Log10(v)));
        foreach (var m in new[] { 1, 2, 4, 8, 10 })
            if (m * mag >= v) return m * mag;
        return 10 * mag;
    }
}
