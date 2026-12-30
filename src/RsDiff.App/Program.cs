using Avalonia;

namespace RsDiff.App;

internal static class Program
{
    /// <summary>A line for the status bar once the library is loaded (a restored backup).</summary>
    public static string? StartupNote { get; private set; }

    public static string AppVersion => typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "?";

    [STAThread]
    public static void Main(string[] args)
    {
        // One window at a time (R81): two would overwrite each other's tags and masteries. A second start brings the
        // open window to the front, hands it the files it was given, and ends. A restart for a restore first waits for the
        // old run to end (in FinishRestore).
        bool restoring = args.Contains(RsDiff.Core.Library.Backups.RestoreArgument);
        if (!restoring && !SingleInstance.TryStart(args)) return;
        // A backup being restored goes in place before anything is loaded; then today's automatic backup (R50).
        StartupNote = RsDiff.Core.Library.Backups.FinishRestore(args);
        if (restoring && !SingleInstance.TryStart([])) return;
        _ = Task.Run(() => RsDiff.Core.Library.Backups.AutoBackup(AppVersion));
        try { BuildAvaloniaApp().StartWithClassicDesktopLifetime(args); }
        catch (Exception e)
        {
            LogCrash(e);
            throw;
        }
    }

    /// <summary>Appends an unexpected error to %LOCALAPPDATA%\RS14Ranker\crash.log (kept small).</summary>
    public static void LogCrash(Exception e)
    {
        try
        {
            string file = Path.Combine(Path.GetDirectoryName(RsDiff.Core.Library.LibraryStore.DefaultPath)!, "crash.log");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            if (File.Exists(file) && new FileInfo(file).Length > 512 * 1024) File.Delete(file);
            File.AppendAllText(file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  v{typeof(Program).Assembly.GetName().Version}\n{e}\n\n");
        }
        catch (Exception) { /* nothing more to do */ }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
