using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace RsDiff.Core.Profile;

/// <summary>Per-arrangement stats from a Rocksmith 2014 save profile (Stats/Songs, keyed by PersistentID).</summary>
public sealed record ArrangementStats(double MasteryPeak, int Streak, int PlayedCount, string LastPlayed);

public sealed record ProfileInfo(string Name, string File, DateTime Modified);

/// <summary>Reads Rocksmith 2014 profiles (*_PRFLDB in Steam\userdata\&lt;id&gt;\221680\remote). Read only.
/// Format: "EVAS" header (16 bytes), uncompressed size (4 bytes LE), then AES-256-ECB encrypted zlib JSON.
/// Key and layout as in rsrtools (BuongiornoTexas) and the Rocksmith Custom Song Toolkit.</summary>
public static class RocksmithProfile
{
    private static readonly byte[] Key = Convert.FromHexString("728B369E24ED0134768511021812AFC0A3C25D02065F166B4BCC58CD2644F29E");

    /// <summary>All Rocksmith profiles of all Steam accounts on this PC, newest first.</summary>
    public static List<ProfileInfo> Find()
    {
        var result = new List<ProfileInfo>();
        foreach (var steam in GameLocator.SteamFolders())
        {
            var userdata = Path.Combine(steam, "userdata");
            if (!Directory.Exists(userdata)) continue;
            foreach (var account in Directory.EnumerateDirectories(userdata))
            {
                var remote = Path.Combine(account, "221680", "remote");
                if (!Directory.Exists(remote)) continue;
                var names = ProfileNames(Path.Combine(remote, "LocalProfiles.json"));
                foreach (var f in Directory.EnumerateFiles(remote, "*_PRFLDB"))
                {
                    string id = Path.GetFileName(f)[..^"_PRFLDB".Length];
                    result.Add(new ProfileInfo(names.GetValueOrDefault(id, id), f, File.GetLastWriteTime(f)));
                }
            }
        }
        return result.DistinctBy(p => Path.GetFullPath(p.File), StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(p => p.Modified).ToList();
    }

    /// <summary>A profile file the player picked himself (a copy of the game that isn't in Steam's usual place): named
    /// from the LocalProfiles.json beside it when there is one, else by its file name.</summary>
    public static ProfileInfo FromFile(string file)
    {
        string id = Path.GetFileName(file);
        if (id.EndsWith("_PRFLDB", StringComparison.OrdinalIgnoreCase)) id = id[..^"_PRFLDB".Length];
        var names = ProfileNames(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file)) ?? "", "LocalProfiles.json"));
        return new ProfileInfo(names.GetValueOrDefault(id, id), file, File.Exists(file) ? File.GetLastWriteTime(file) : default);
    }

    private static Dictionary<string, string> ProfileNames(string localProfiles)
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var doc = JsonDocument.Parse(ReadJson(localProfiles)); // encrypted like the profiles
            foreach (var p in doc.RootElement.GetProperty("Profiles").EnumerateArray())
                if (p.TryGetProperty("UniqueID", out var id) && p.TryGetProperty("PlayerName", out var n))
                    names[id.GetString() ?? ""] = n.GetString() ?? "";
        }
        catch (Exception) { /* names are optional */ }
        return names;
    }

    /// <summary>Decrypts a profile and returns its JSON text.</summary>
    public static string ReadJson(string file)
    {
        byte[] data = ReadShared(file);
        if (data.Length < 20 || data[0] != 'E' || data[1] != 'V' || data[2] != 'A' || data[3] != 'S')
            throw new InvalidDataException("Not a Rocksmith profile (missing EVAS header).");
        using var aes = Aes.Create();
        aes.Key = Key;
        byte[] z = aes.DecryptEcb(data.AsSpan(20, (data.Length - 20) / 16 * 16), PaddingMode.None);
        using var zs = new ZLibStream(new MemoryStream(z), CompressionMode.Decompress);
        using var ms = new MemoryStream();
        zs.CopyTo(ms);
        var bytes = ms.ToArray();
        int len = Array.IndexOf(bytes, (byte)0);
        return System.Text.Encoding.UTF8.GetString(bytes, 0, len < 0 ? bytes.Length : len);
    }

    /// <summary>Reads the file even while Rocksmith or Steam has it open; a save in progress is retried a few times.</summary>
    private static byte[] ReadShared(string file)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var data = new byte[f.Length];
                f.ReadExactly(data);
                return data;
            }
            catch (IOException) when (attempt < 4) { Thread.Sleep(150); }
        }
    }

    /// <summary>Stats and favourites of a profile in one read.</summary>
    public static (Dictionary<string, ArrangementStats> Stats, HashSet<string> Favorites) Read(string file)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using var doc = JsonDocument.Parse(ReadJson(file));
                return (ReadStats(doc), ReadFavorites(doc));
            }
            // Caught mid-save: the file is briefly incomplete.
            catch (Exception e) when (attempt < 2 && e is InvalidDataException or JsonException) { Thread.Sleep(300); }
        }
    }

    /// <summary>Stats/Songs of a profile: PersistentID (upper case) → stats.</summary>
    public static Dictionary<string, ArrangementStats> ReadStats(string file)
    {
        using var doc = JsonDocument.Parse(ReadJson(file));
        return ReadStats(doc);
    }

    private static Dictionary<string, ArrangementStats> ReadStats(JsonDocument doc)
    {
        var result = new Dictionary<string, ArrangementStats>(StringComparer.OrdinalIgnoreCase);
        // Checked like the favourites: a new or odd profile may hold null or a list here (R66).
        if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("Stats", out var stats)
            || stats.ValueKind != JsonValueKind.Object || !stats.TryGetProperty("Songs", out var songs)
            || songs.ValueKind != JsonValueKind.Object) return result;
        foreach (var s in songs.EnumerateObject())
        {
            if (s.Value.ValueKind != JsonValueKind.Object) continue;
            double D(string n) => s.Value.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number && v.GetDouble() is var x
                && double.IsFinite(x) ? x : 0;
            string last = !s.Value.TryGetProperty("DateLAS", out var d) ? "" : d.ValueKind switch
            {
                JsonValueKind.String => d.GetString() ?? "",
                JsonValueKind.Number => d.GetRawText(),   // a Unix time (ProfileDates reads both)
                _ => "",
            };
            if (D("MasteryPeak") <= 0 && D("Streak") <= 0 && D("PlayedCount") <= 0) continue;
            result[s.Name.ToUpperInvariant()] = new ArrangementStats(D("MasteryPeak"), (int)D("Streak"), (int)D("PlayedCount"), last);
        }
        return result;
    }

    /// <summary>The songs marked as favourite in the game (FavoritesListRoot/FavoritesList: song keys).</summary>
    public static HashSet<string> ReadFavorites(string file)
    {
        using var doc = JsonDocument.Parse(ReadJson(file));
        return ReadFavorites(doc);
    }

    private static HashSet<string> ReadFavorites(JsonDocument doc)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (doc.RootElement.TryGetProperty("FavoritesListRoot", out var root) && root.ValueKind == JsonValueKind.Object &&
            root.TryGetProperty("FavoritesList", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var k in list.EnumerateArray())
                if (k.ValueKind == JsonValueKind.String && k.GetString() is { Length: > 0 } key) result.Add(key);
        return result;
    }
}
