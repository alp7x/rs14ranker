using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace RsDiff.App;

/// <summary>Rocksmith's path icons (Assets/paths).</summary>
public static class PathIcons
{
    private static readonly Dictionary<string, Bitmap?> Cache = new();

    public static Bitmap? For(string path)
    {
        string key = path switch { "Lead" => "lead", "Rhythm" => "rhythm", "Bass" => "bass", _ => "" };
        if (key.Length == 0) return null;
        lock (Cache)
        {
            if (!Cache.TryGetValue(key, out var bmp))
            {
                try { bmp = new Bitmap(AssetLoader.Open(new Uri($"avares://RS14Ranker/Assets/paths/{key}.png"))); }
                catch (Exception) { bmp = null; }
                Cache[key] = bmp;
            }
            return bmp;
        }
    }
}
