using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;

namespace RsDiff.Core.Library;

/// <summary>Backups of the app's own files (R50): library.json, userdata.json and settings.json in one .zip.
/// <list type="bullet">
/// <item>Automatic: once a day, at the first start of that day, of the files as the last run left them
/// (Backups\auto-YYYY-MM-DD.zip, the newest <see cref="AutoKept"/> are kept).</item>
/// <item>By hand: Settings › Make a backup… (anywhere; the Backups folder is offered).</item>
/// <item>Restoring: the chosen backup is unpacked into a "restore" folder and the app restarts; the new start waits for
/// the old one to end (so nothing it saves on the way out can overwrite the restored files), puts the files in place,
/// then loads them. The files as they were just before are saved first as Backups\before-restore-….zip.</item>
/// </list></summary>
public static class Backups
{
    public const int AutoKept = 10;
    /// <summary>The files a backup holds, by name in the app data folder.</summary>
    public static readonly string[] Files = ["library.json", "userdata.json", "settings.json", ProgressHistory.FileName];
    private const string Manifest = "backup.json";

    public static string DataFolder => Path.GetDirectoryName(LibraryStore.DefaultPath)!;
    public static string Folder => Path.Combine(DataFolder, "Backups");
    private static string PendingFolder => Path.Combine(DataFolder, "restore");

    public sealed record Info(string App, string Version, DateTime Created, string[] Files);

    /// <summary>Writes a backup of the app's files to zipPath (replaced if it exists). Returns the files it holds.</summary>
    public static string[] Create(string zipPath, string appVersion, string? dataFolder = null)
    {
        dataFolder ??= DataFolder;
        var present = Files.Where(f => File.Exists(Path.Combine(dataFolder, f))).ToArray();
        if (present.Length == 0) throw new InvalidOperationException("Nothing to back up yet.");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(zipPath))!);
        string tmp = zipPath + ".tmp";
        File.Delete(tmp);
        using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
        {
            foreach (var f in present)
            {
                // Read with shared access: the app may be saving one of them right now.
                using var src = new FileStream(Path.Combine(dataFolder, f), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var dst = zip.CreateEntry(f, CompressionLevel.Optimal).Open();
                src.CopyTo(dst);
            }
            using var m = new StreamWriter(zip.CreateEntry(Manifest).Open());
            m.Write(JsonSerializer.Serialize(new Info("RS14Ranker", appVersion, DateTime.Now, present)));
        }
        File.Move(tmp, zipPath, overwrite: true);
        return present;
    }

    /// <summary>What a backup file holds; throws (with a message for the player) if it isn't one of the app's backups.</summary>
    public static Info Read(string zipPath)
    {
        try { return ReadCore(zipPath); }
        catch (Exception e) when (e is InvalidDataException or JsonException)
        {
            throw new InvalidDataException(e.Message.StartsWith("That file") ? e.Message : "That file isn't an RS14Ranker backup, or it is damaged.", e);
        }
    }

    private static Info ReadCore(string zipPath)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var files = Files.Where(f => zip.GetEntry(f) != null).ToArray();
        if (files.Length == 0) throw new InvalidDataException("That file isn't an RS14Ranker backup (it has no library.json, userdata.json, settings.json or history.json).");
        foreach (var f in files)
        {
            // Each file must at least be JSON, so a damaged backup is refused before anything is replaced.
            using var s = zip.GetEntry(f)!.Open();
            using var doc = JsonDocument.Parse(s);
        }
        Info? info = null;
        if (zip.GetEntry(Manifest) is { } m)
            try { using var s = m.Open(); info = JsonSerializer.Deserialize<Info>(s); } catch (JsonException) { }
        return (info ?? new Info("RS14Ranker", "?", File.GetLastWriteTime(zipPath), files)) with { Files = files };
    }

    /// <summary>At the first start of a day: a backup of the files as the last run left them. Old ones beyond
    /// <see cref="AutoKept"/> are deleted. Never throws (a backup must not stop the app).</summary>
    public static string? AutoBackup(string appVersion)
    {
        try
        {
            string path = Path.Combine(Folder, $"auto-{DateTime.Now:yyyy-MM-dd}.zip");
            if (File.Exists(path) || !Files.Any(f => File.Exists(Path.Combine(DataFolder, f)))) return null;
            Create(path, appVersion);
            foreach (var old in Directory.GetFiles(Folder, "auto-*.zip").OrderByDescending(f => f, StringComparer.Ordinal).Skip(AutoKept))
                File.Delete(old);
            return path;
        }
        catch (Exception) { return null; }
    }

    /// <summary>Prepares a restore: checks the backup, saves the current files as a backup, unpacks the chosen one into
    /// the restore folder. The caller then restarts the app with <see cref="RestoreArgument"/>.</summary>
    public static string PrepareRestore(string zipPath, string appVersion)
    {
        var info = Read(zipPath);
        string before = Path.Combine(Folder, $"before-restore-{DateTime.Now:yyyy-MM-dd_HHmmss}.zip");
        if (Files.Any(f => File.Exists(Path.Combine(DataFolder, f)))) Create(before, appVersion);
        if (Directory.Exists(PendingFolder)) Directory.Delete(PendingFolder, recursive: true);
        Directory.CreateDirectory(PendingFolder);
        using (var zip = ZipFile.OpenRead(zipPath))
            foreach (var f in info.Files) zip.GetEntry(f)!.ExtractToFile(Path.Combine(PendingFolder, f));
        return before;
    }

    public const string RestoreArgument = "--restore-after";

    /// <summary>The command line without the restore argument and its process id (they aren't files to add).</summary>
    public static string[] WithoutRestoreArgs(string[] args)
    {
        var list = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == RestoreArgument) { i++; continue; }
            list.Add(args[i]);
        }
        return [.. list];
    }

    /// <summary>At start-up (before anything is loaded): if a restore is waiting, waits for the old run (its process id
    /// follows <see cref="RestoreArgument"/>) to end, then puts the restored files in place. A file the backup doesn't
    /// hold is left as it is. Returns a line for the status bar, or null.</summary>
    public static string? FinishRestore(string[] args)
    {
        if (!Directory.Exists(PendingFolder)) return null;
        int i = Array.IndexOf(args, RestoreArgument);
        if (i >= 0 && i + 1 < args.Length && int.TryParse(args[i + 1], out int pid))
        {
            bool ended = true;
            try { using var old = Process.GetProcessById(pid); ended = old.WaitForExit(15_000); }
            catch (Exception) { /* already gone, or not ours to wait for */ }
            // Still running: it could save over the restored files on its way out. Leave them waiting; the next start
            // (without the argument, once that window is closed) puts them in place.
            if (!ended)
                return $"Couldn't finish restoring the backup because another RS14Ranker window is still open. Close all RS14Ranker windows and reopen the app.";
        }
        try
        {
            var restored = new List<string>();
            foreach (var f in Files)
            {
                string src = Path.Combine(PendingFolder, f);
                if (!File.Exists(src)) continue;
                File.Move(src, Path.Combine(DataFolder, f), overwrite: true);
                restored.Add(f);
            }
            Directory.Delete(PendingFolder, recursive: true);
            return restored.Count > 0 ? $"Backup restored ({string.Join(", ", restored)}). Your previous files were saved in the Backups folder." : null;
        }
        catch (Exception ex) { return $"Couldn't finish restoring the backup: {ex.Message} (the files are in {PendingFolder})"; }
    }
}
