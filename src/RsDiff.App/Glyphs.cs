using Avalonia.Media;

namespace RsDiff.App;

/// <summary>Small vector icons (24×24 boxes), drawn with Path so they look the same on every PC. Text symbols such
/// as ✎ ⚠ ♥ fall back to the colour emoji font on Windows (user R33).</summary>
public static class Glyphs
{
    public static Geometry Pencil { get; } = StreamGeometry.Parse(
        "M3,17.25 L3,21 L6.75,21 L17.81,9.94 L14.06,6.19 Z M20.71,7.04 C21.1,6.65 21.1,6.02 20.71,5.63 L18.37,3.29 C17.98,2.9 17.35,2.9 16.96,3.29 L15.13,5.12 L18.88,8.87 Z");

    public static Geometry Check { get; } = StreamGeometry.Parse(
        "M9,16.17 L4.83,12 L3.41,13.41 L9,19 L21,7 L19.59,5.59 Z");

    // Triangle with the "!" cut out (even-odd fill).
    public static Geometry Warning { get; } = StreamGeometry.Parse(
        "F0 M1,21 L23,21 L12,2 Z M13,18 L11,18 L11,16 L13,16 Z M13,14 L11,14 L11,10 L13,10 Z");

    // Outline heart (even-odd: the inner heart is cut out).
    public static Geometry HeartOutline { get; } = StreamGeometry.Parse(
        "F0 M12,21.35 L10.55,20.03 C5.4,15.36 2,12.28 2,8.5 C2,5.42 4.42,3 7.5,3 C9.24,3 10.91,3.81 12,5.09 C13.09,3.81 14.76,3 16.5,3 C19.58,3 22,5.42 22,8.5 C22,12.28 18.6,15.36 13.45,20.04 Z " +
        "M12,18.65 L12.1,18.55 C16.86,14.24 20,11.39 20,8.5 C20,6.5 18.5,5 16.5,5 C14.96,5 13.46,5.99 12.94,7.36 L11.07,7.36 C10.54,5.99 9.04,5 7.5,5 C5.5,5 4,6.5 4,8.5 C4,11.39 7.14,14.24 11.9,18.55 Z");

    public static Geometry Heart { get; } = StreamGeometry.Parse(
        "M12,21.35 L10.55,20.03 C5.4,15.36 2,12.28 2,8.5 C2,5.42 4.42,3 7.5,3 C9.24,3 10.91,3.81 12,5.09 C13.09,3.81 14.76,3 16.5,3 C19.58,3 22,5.42 22,8.5 C22,12.28 18.6,15.36 13.45,20.04 Z");
}
