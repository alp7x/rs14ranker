using System.Text.RegularExpressions;

namespace RsDiff.Core;

/// <summary>Finds the Rocksmith 2014 install folder through Steam: the Steam folder from the registry (or the
/// usual default paths), then every library listed in steamapps/libraryfolders.vdf.</summary>
public static partial class GameLocator
{
    public static string? FindRocksmithFolder()
    {
        foreach (var steam in SteamFolders())
        foreach (var library in Libraries(steam))
        {
            var game = Path.Combine(library, "steamapps", "common", "Rocksmith2014");
            if (File.Exists(Path.Combine(game, "songs.psarc")) || Directory.Exists(Path.Combine(game, "dlc")))
                return game;
        }
        return null;
    }

    public static IEnumerable<string> SteamFolders()
    {
        var found = new List<string>();
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
                if (key?.GetValue("SteamPath") is string p) found.Add(p.Replace('/', Path.DirectorySeparatorChar));
            }
            catch (Exception) { /* no registry access: fall back to the default paths */ }
        }
        found.Add(@"C:\Program Files (x86)\Steam");
        found.Add(@"C:\Program Files\Steam");
        found.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".steam", "steam"));
        return found.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> Libraries(string steam)
    {
        yield return steam;
        var vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(vdf)) yield break;
        string text;
        try { text = File.ReadAllText(vdf); }
        catch (IOException) { yield break; }
        foreach (Match m in PathEntry().Matches(text))
            yield return m.Groups[1].Value.Replace(@"\\", @"\");
    }

    [GeneratedRegex("\"path\"\\s+\"([^\"]+)\"")]
    private static partial Regex PathEntry();
}
