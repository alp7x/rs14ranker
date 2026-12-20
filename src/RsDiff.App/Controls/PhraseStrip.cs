using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using RsDiff.Core.Analysis;

namespace RsDiff.App.Controls;

/// <summary>Rocksmith's phrase bar: one block per phrase that has notes (DD max difficulty > 0); width = phrase
/// length, height = the phrase's DD levels (as in the game). Colour = this app's difficulty of the phrase
/// (easiest → hardest phrase of the song).
/// Hovering a block shows its name, time and difficulty.</summary>
public sealed class PhraseStrip : Control
{
    public static readonly StyledProperty<IReadOnlyList<PhraseScore>?> PhrasesProperty =
        AvaloniaProperty.Register<PhraseStrip, IReadOnlyList<PhraseScore>?>(nameof(Phrases));

    static PhraseStrip() => AffectsRender<PhraseStrip>(PhrasesProperty);

    public IReadOnlyList<PhraseScore>? Phrases
    {
        get => GetValue(PhrasesProperty);
        set => SetValue(PhrasesProperty, value);
    }

    private static readonly Color Easy = Color.Parse("#3B4A6B");
    private static readonly Color Mid = Color.Parse("#F28C28");
    private static readonly Color Hard = Color.Parse("#E0525C");
    private static readonly IBrush Back = new SolidColorBrush(Color.Parse("#1B2030"));
    private static readonly IBrush Hover = new SolidColorBrush(Color.Parse("#FFFFFF"), 0.18);
    private int _hover = -1;

    private List<(PhraseScore P, Rect R)> Layout()
    {
        var list = new List<(PhraseScore, Rect)>();
        var ps = Phrases;
        var b = Bounds;
        if (ps is null || ps.Count == 0 || b.Width < 20) return list;
        var shown = ps.Where(p => p.EndTime > p.Time && p.MaxDifficulty > 0).ToList();
        if (shown.Count == 0) shown = ps.Where(p => p.EndTime > p.Time).ToList(); // XML charts without DD
        if (shown.Count == 0) return list;
        double t0 = shown[0].Time, t1 = shown[^1].EndTime;
        double maxDd = Math.Max(1, shown.Max(p => p.MaxDifficulty));
        foreach (var p in shown)
        {
            double x0 = (p.Time - t0) / (t1 - t0) * b.Width, x1 = (p.EndTime - t0) / (t1 - t0) * b.Width;
            double h = b.Height * (0.15 + 0.85 * p.MaxDifficulty / maxDd);
            list.Add((p, new Rect(x0, b.Height - h, Math.Max(1, x1 - x0 - 1), h)));
        }
        return list;
    }

    public override void Render(DrawingContext ctx)
    {
        var b = Bounds;
        ctx.FillRectangle(Back, new Rect(0, 0, b.Width, b.Height), 3f);
        var blocks = Layout();
        if (blocks.Count == 0) return;
        var (min, max) = Range(blocks.Select(x => x.P).ToList());
        for (int i = 0; i < blocks.Count; i++)
        {
            var (p, r) = blocks[i];
            ctx.FillRectangle(new SolidColorBrush(Heat((p.Difficulty - min) / (max - min))), r, 1.5f);
            if (i == _hover) ctx.FillRectangle(Hover, r, 1.5f);
        }
    }

    // Scale from the easiest to the hardest phrase of the song (empty phrases count as 0).
    private static (double Min, double Max) Range(List<PhraseScore> ps)
    {
        double min = Math.Min(0, ps.Min(p => p.Difficulty)) , max = ps.Max(p => p.Difficulty);
        var played = ps.Where(p => p.Difficulty > 0).Select(p => p.Difficulty).ToList();
        if (played.Count > 0) min = Math.Max(0, played.Min() * 0.8);
        return (min, Math.Max(min + 0.01, max));
    }

    private static Color Heat(double v)
    {
        v = Math.Clamp(v, 0, 1);
        return v < 0.6 ? Lerp(Easy, Mid, v / 0.6) : Lerp(Mid, Hard, (v - 0.6) / 0.4);
    }

    private static Color Lerp(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var pos = e.GetPosition(this);
        var blocks = Layout();
        int hit = blocks.FindIndex(x => pos.X >= x.R.Left && pos.X <= x.R.Right + 1);
        if (hit == _hover) return;
        _hover = hit;
        if (hit >= 0)
        {
            var p = blocks[hit].P;
            ToolTip.SetTip(this, $"{(p.Section.Length > 0 ? p.Section : $"Phrase {p.Index + 1}")} · {Analyzer.FormatTime(p.Time)}–{Analyzer.FormatTime(p.EndTime)}\nDifficulty {p.Difficulty:0.00} · DD levels {p.MaxDifficulty + 1}");
            ToolTip.SetIsOpen(this, false);
            ToolTip.SetIsOpen(this, true);
        }
        else ToolTip.SetIsOpen(this, false);
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hover = -1;
        ToolTip.SetIsOpen(this, false);
        InvalidateVisual();
    }
}
