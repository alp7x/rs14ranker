using System.Text.RegularExpressions;

namespace RsDiff.Core.Analysis;

/// <summary>Readable section labels ("Verse 2", "Pre-chorus") from the chart's section names ("verse2",
/// "prechorus"). Repeats are numbered in song order; a section that occurs once gets no number.</summary>
public static partial class SectionNames
{
    private static readonly Dictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["noguitar"] = "No guitar", ["prechorus"] = "Pre-chorus", ["postchorus"] = "Post-chorus",
        ["preverse"] = "Pre-verse", ["postvs"] = "Post-verse", ["postverse"] = "Post-verse", ["buildup"] = "Build-up",
        ["modchorus"] = "Modulated chorus", ["modverse"] = "Modulated verse", ["modbridge"] = "Modulated bridge",
        ["fadein"] = "Fade in", ["fadeout"] = "Fade out", ["breakdown"] = "Breakdown", ["interlude"] = "Interlude",
    };

    public static string Pretty(string name)
    {
        string b = TrailingNumber().Replace(name.Trim(), "");
        if (b.Length == 0) return name;
        return Names.TryGetValue(b, out var n) ? n : char.ToUpperInvariant(b[0]) + b[1..].ToLowerInvariant();
    }

    /// <summary>Label per section, numbered by occurrence.</summary>
    public static List<string> Labels(IReadOnlyList<Section> sections)
    {
        var bases = sections.Select(s => Pretty(s.Name)).ToList();
        var totals = bases.GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
        var seen = new Dictionary<string, int>();
        return bases.Select(b =>
        {
            seen[b] = seen.GetValueOrDefault(b) + 1;
            return totals[b] > 1 ? $"{b} {seen[b]}" : b;
        }).ToList();
    }

    [GeneratedRegex(@"[\s_-]*\d+$")]
    private static partial Regex TrailingNumber();
}
