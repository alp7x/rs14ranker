using System.Globalization;

namespace RsDiff.Core.Profile;

/// <summary>Dates from the profile (DateLAS = last played). Read leniently: an ISO/invariant date, the PC's own
/// format, or a Unix time in seconds.</summary>
public static class ProfileDates
{
    public static DateTime? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        text = text.Trim();
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var unix))
            return unix > 1e8 && unix < 1e10 ? DateTimeOffset.FromUnixTimeSeconds((long)unix).LocalDateTime : null;
        foreach (var culture in new[] { CultureInfo.InvariantCulture, CultureInfo.CurrentCulture, CultureInfo.GetCultureInfo("en-US") })
            if (DateTime.TryParse(text, culture, DateTimeStyles.AllowWhiteSpaces, out var d) && d.Year >= 2000)
                return d;
        return null;
    }
}
