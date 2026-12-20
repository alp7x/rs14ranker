using System.Text.Json;

namespace RsDiff.Core.Library;

/// <summary>A column the player added himself: free text, or a tick (✓) such as "verified" or "screenshot".</summary>
public sealed class CustomColumn
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsCheck { get; set; }
    /// <summary>A list column: the choices of its dropdown, in the player's order (null for tick/text columns).</summary>
    public List<string>? Options { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public bool IsList => Options != null;
    [System.Text.Json.Serialization.JsonIgnore] public bool IsText => !IsCheck && Options == null;
}

/// <summary>Things the player adds himself (tags), saved in %LOCALAPPDATA%\RS14Ranker\userdata.json, keyed by
/// the chart's PersistentID (or file#index for charts without one) so they survive re-analysis and renames.</summary>
public sealed class UserData
{
    public Dictionary<string, List<string>> Tags { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Mastery typed in by the player (0–1), replacing the profile's: for charts with the 100% bug, or
    /// scores the game didn't record. 100% counts as a full combo.</summary>
    public Dictionary<string, double> Mastery { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Path the player says a chart counts as (Lead / Rhythm / Bass), replacing the detected one.</summary>
    public Dictionary<string, string> PathOverride { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The player's own columns, in the order they were added.</summary>
    public List<CustomColumn> Columns { get; set; } = [];
    /// <summary>Their values: chart key → column id → text ("1" for a tick). Empty values aren't stored.</summary>
    public Dictionary<string, Dictionary<string, string>> Values { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public string? GetValue(string key, string columnId) =>
        Values.TryGetValue(key, out var row) && row.TryGetValue(columnId, out var v) ? v : null;

    public void SetValue(string key, string columnId, string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            if (Values.TryGetValue(key, out var row) && row.Remove(columnId) && row.Count == 0) Values.Remove(key);
            return;
        }
        if (!Values.TryGetValue(key, out var r)) Values[key] = r = [];
        r[columnId] = value.Trim();
    }

    /// <summary>Whether the player has saved anything for this chart (tags, own columns, path, typed mastery).</summary>
    public bool HasAny(string key) =>
        Tags.ContainsKey(key) || Values.ContainsKey(key) || PathOverride.ContainsKey(key) || Mastery.ContainsKey(key);

    /// <summary>Copies what the player saved for one chart to another (a new version of it). The typed mastery only
    /// when asked: it is a score, and belongs to a chart with the same notes.</summary>
    public void Copy(string from, string to, bool withMastery)
    {
        if (Tags.TryGetValue(from, out var tags)) Tags[to] = [.. tags];
        if (Values.TryGetValue(from, out var values)) Values[to] = new Dictionary<string, string>(values);
        if (PathOverride.TryGetValue(from, out var kind)) PathOverride[to] = kind;
        if (withMastery && Mastery.TryGetValue(from, out var m)) Mastery[to] = m;
    }

    public CustomColumn AddColumn(string name, bool isCheck, List<string>? options = null)
    {
        var col = new CustomColumn { Id = Guid.NewGuid().ToString("N")[..8], Name = name.Trim(), IsCheck = isCheck && options == null, Options = options };
        Columns.Add(col);
        return col;
    }

    /// <summary>Removes a column and all its values.</summary>
    public void RemoveColumn(string id)
    {
        Columns.RemoveAll(c => c.Id == id);
        foreach (var key in Values.Keys.ToList()) SetValue(key, id, null);
    }

    public static string DefaultPath => Path.Combine(Path.GetDirectoryName(LibraryStore.DefaultPath)!, "userdata.json");

    public static string Key(LibraryEntry e) => e.PersistentId.Length > 0 ? e.PersistentId : $"{e.File}#{e.Index}";

    /// <summary>Set when the saved file couldn't be read: where the unreadable file was put aside (nothing is lost by
    /// the next save), for the app to tell the player.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public string? LoadProblem { get; private set; }
    private bool _backedUp;
    // NaN/Infinity are written as text instead of failing the whole save (a damaged value must not block saving).
    private static readonly JsonSerializerOptions SaveOptions = new()
    {
        WriteIndented = true,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    public static UserData Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (File.Exists(path))
            {
                var d = JsonSerializer.Deserialize<UserData>(File.ReadAllText(path), SaveOptions) ?? new();
                d.Tags = new Dictionary<string, List<string>>(d.Tags ?? [], StringComparer.OrdinalIgnoreCase);
                d.Mastery = new Dictionary<string, double>(d.Mastery ?? [], StringComparer.OrdinalIgnoreCase);
                d.Columns ??= [];
                d.PathOverride = new Dictionary<string, string>(d.PathOverride ?? [], StringComparer.OrdinalIgnoreCase);
                d.Values = new Dictionary<string, Dictionary<string, string>>(d.Values ?? [], StringComparer.OrdinalIgnoreCase);
                return d;
            }
        }
        catch (Exception e)
        {
            // Start empty, but never overwrite what was there: the next save would wipe tags, typed masteries and the
            // player's columns for good.
            string aside = path + $".unreadable-{DateTime.Now:yyyyMMdd-HHmmss}";
            try { File.Copy(path, aside, overwrite: true); } catch (Exception) { aside = "(couldn't be copied)"; }
            // _backedUp: the first save must not copy the unreadable file over userdata.backup.json (the last good copy).
            return new() { LoadProblem = $"Couldn't read your saved tags, columns and manual masteries ({e.Message}). The file was kept as {aside}; starting with none.", _backedUp = true };
        }
        return new();
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // One backup per run of the app, of the file as it was when the app started (userdata.backup.json).
        if (!_backedUp)
        {
            _backedUp = true;
            try { if (File.Exists(path)) File.Copy(path, Path.ChangeExtension(path, ".backup.json"), overwrite: true); }
            catch (Exception) { /* the backup is a convenience */ }
        }
        SafeFile.WriteAllText(path, JsonSerializer.Serialize(this, SaveOptions));
    }

    /// <summary>Splits "a, b,c" into distinct trimmed tags.</summary>
    public static List<string> Parse(string text) =>
        text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
}
