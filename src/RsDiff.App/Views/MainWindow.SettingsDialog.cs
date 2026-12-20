using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using RsDiff.Core.Library;
using RsDiff.Core.Profile;

namespace RsDiff.App.Views;

/// <summary>Settings… (R48): the things that are set once or used now and then, moved out of the toolbar — the profile,
/// the library's folders (add a folder or files, forget the library), the exports and where the app keeps its files.</summary>
public partial class MainWindow
{
    private Window? _settingsDialog;   // one at a time (tests)

    private void OnSettings(object? sender, RoutedEventArgs e)
    {
        if (_settingsDialog != null) { _settingsDialog.Activate(); return; }
        var vm = Vm;
        var dialog = new Window
        {
            Title = "Settings", Width = 640, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Background, Icon = Icon,
        };
        static TextBlock Heading(string text) => new() { Text = text, FontSize = 11, Opacity = 0.7, Margin = new Thickness(0, 10, 0, 0) };
        static TextBlock Note(string text) => new() { Text = text, FontSize = 12, Opacity = 0.7, TextWrapping = TextWrapping.Wrap };
        static StackPanel Row(params Control[] items)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.AddRange(items);
            return row;
        }
        Button Do(string text, Func<Task> action, string? tip = null)
        {
            var b = new Button { Content = text };
            if (tip != null) ToolTip.SetTip(b, tip);
            b.Click += async (_, _) =>
            {
                try { await action(); }
                catch (Exception ex) { vm.ShowError($"{text.TrimEnd('…')} failed: {ex.Message}"); }
            };
            return b;
        }

        // Profile
        var profiles = new ComboBox
        {
            ItemsSource = vm.Profiles, SelectedItem = vm.SelectedProfile, MinWidth = 220, PlaceholderText = "No Rocksmith profile found",
            ItemTemplate = new FuncDataTemplate<ProfileInfo>((_, _) => new TextBlock { [!TextBlock.TextProperty] = new Avalonia.Data.Binding(nameof(ProfileInfo.Name)) }),
        };
        var profilePath = Note("");
        void ShowProfilePath() => profilePath.Text = vm.SelectedProfile?.File ?? "Rocksmith 2014 from Steam keeps it in Steam\\userdata\\<your id>\\221680\\remote; the file's name ends in _PRFLDB.";
        profiles.SelectionChanged += (_, _) =>
        {
            if (profiles.SelectedItem is ProfileInfo p && p != vm.SelectedProfile) vm.SelectedProfile = p;
            ShowProfilePath();
        };
        var chooseProfile = Do("Choose profile file…", async () =>
        {
            var files = await dialog.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose your Rocksmith 2014 profile (file ending in _PRFLDB)", AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("Rocksmith profiles") { Patterns = ["*_PRFLDB"] }, new FilePickerFileType("All files") { Patterns = ["*"] }],
            });
            if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
            vm.UseProfileFile(path);
            profiles.SelectedItem = vm.SelectedProfile;
        }, "Use this if your profile isn't in the default Steam folder.");
        ShowProfilePath();

        // Library folders
        var folders = new StackPanel { Spacing = 2 };
        void ShowFolders()
        {
            folders.Children.Clear();
            if (vm.LibraryRoots.Count == 0) folders.Children.Add(Note("Nothing loaded yet."));
            foreach (var root in vm.LibraryRoots) folders.Children.Add(new SelectableTextBlock { Text = root, TextWrapping = TextWrapping.Wrap });
        }
        ShowFolders();
        var addFolder = Do("Add folder…", async () => { await AddFolderAsync(dialog); ShowFolders(); },
            "Add a folder of song files (e.g. a CDLC folder outside the game). Subfolders are included; adding the game folder also loads songs.psarc.");
        var addFiles = Do("Add files…", async () => { await AddFilesAsync(dialog); ShowFolders(); });
        var forget = Do("Clear library", () => { vm.Clear(); ShowFolders(); return Task.CompletedTask; },
            "Clears the library and folder list (deleted charts with progress are kept for your EXP). Your tags, custom columns, and manual masteries stay.");

        // Export
        var xlsx = Do("Export XLSX…", () => Export("xlsx", "Excel workbook", dialog), "Currently shown rows, using the table's columns and sort order, plus Progress and Stats sheets");
        var csv = Do("Export CSV…", () => Export("csv", "CSV file", dialog), "Currently shown rows, using the table's columns and sort order");

        // Files
        string dataFolder = Path.GetDirectoryName(LibraryStore.DefaultPath)!;
        var openData = Do("Open folder", () =>
        {
            Directory.CreateDirectory(dataFolder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dataFolder) { UseShellExecute = true });
            return Task.CompletedTask;
        });

        // Backups (R50)
        var backupNote = Note("");
        void ShowBackups()
        {
            var autos = Directory.Exists(Backups.Folder) ? Directory.GetFiles(Backups.Folder, "auto-*.zip").Order().ToList() : [];
            backupNote.Text = $"A backup is a .zip of the four files above. One is made automatically each day you start the app " +
                $"(the last {Backups.AutoKept} are kept in the Backups folder" + (autos.Count > 0 ? $", newest {Path.GetFileNameWithoutExtension(autos[^1])[5..]})." : ").");
        }
        ShowBackups();
        var makeBackup = Do("Create backup…", async () =>
        {
            Directory.CreateDirectory(Backups.Folder);
            var file = await dialog.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Save RS14Ranker backup", SuggestedFileName = $"RS14Ranker backup {DateTime.Now:yyyy-MM-dd HHmm}.zip",
                DefaultExtension = "zip", FileTypeChoices = [new FilePickerFileType("Backup") { Patterns = ["*.zip"] }],
                SuggestedStartLocation = await dialog.StorageProvider.TryGetFolderFromPathAsync(Backups.Folder),
            });
            if (file?.TryGetLocalPath() is not { } path) return;
            vm.SaveNow();
            var files = Backups.Create(path, Program.AppVersion);
            vm.Status = $"Backup saved: {Path.GetFileName(path)} ({string.Join(", ", files)}).";
        }, "Saves library.json, userdata.json, settings.json, and history.json in one .zip, wherever you like.");
        var restore = Do("Restore backup…", async () =>
        {
            var files = await dialog.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Choose an RS14Ranker backup to restore", AllowMultiple = false,
                FileTypeFilter = [new FilePickerFileType("Backups") { Patterns = ["*.zip"] }],
                SuggestedStartLocation = Directory.Exists(Backups.Folder) ? await dialog.StorageProvider.TryGetFolderFromPathAsync(Backups.Folder) : null,
            });
            if (files.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
            var info = Backups.Read(path);   // refuses a file that isn't a backup before asking
            if (!await ConfirmRestoreAsync(dialog, info)) return;
            Backups.PrepareRestore(path, Program.AppVersion);
            RestartForRestore();
        }, "Restores files from a backup and restarts the app. Your current files are backed up first.");
        var openBackups = Do("Open Backups folder", () =>
        {
            Directory.CreateDirectory(Backups.Folder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Backups.Folder) { UseShellExecute = true });
            return Task.CompletedTask;
        });

        var close = new Button { Content = "Close", IsDefault = true, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        close.Click += (_, _) => dialog.Close();

        var content = new StackPanel { Margin = new Thickness(16, 6, 16, 16), Spacing = 6 };
        content.Children.AddRange(
        [
            Heading("PROFILE"), Row(profiles, chooseProfile), profilePath,
            Note("Your scores are read from your Rocksmith save. RS14Ranker never modifies it and reloads it whenever the game saves."),
            Heading("LIBRARY FOLDERS"), folders, Row(addFolder, addFiles, forget),
            Note("You can also drop song files or folders onto the main window."),
            Heading("EXPORT"), Row(xlsx, csv), Note("Exports the rows currently shown in the table (search and filters apply)."),
            Heading("APP DATA FILES"), new SelectableTextBlock { Text = dataFolder, TextWrapping = TextWrapping.Wrap }, Row(openData),
            Note("library.json (the analyzed library), userdata.json (your tags, custom columns, manual masteries; userdata.backup.json is the copy from the last start), settings.json, history.json (your progress history)."),
            Heading("BACKUPS"), Row(makeBackup, restore, openBackups), backupNote,
            close,
        ]);
        dialog.Content = content;
        dialog.Closed += (_, _) => _settingsDialog = null;
        _settingsDialog = dialog;
        dialog.Show(this);
    }

    /// <summary>Asks before a restore: what the backup holds and from when.</summary>
    private async Task<bool> ConfirmRestoreAsync(Window owner, Backups.Info info)
    {
        var dialog = new Window
        {
            Title = "Restore backup", Width = 500, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Background, Icon = Icon,
        };
        bool ok = false;
        var yes = new Button { Content = "Restore and restart", Classes = { "accent" } };
        yes.Click += (_, _) => { ok = true; dialog.Close(); };
        var no = new Button { Content = "Cancel", IsDefault = true, IsCancel = true };
        no.Click += (_, _) => dialog.Close();
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(18), Spacing = 12,
            Children =
            {
                new TextBlock { TextWrapping = TextWrapping.Wrap, Text = $"This backup is from {info.Created:yyyy-MM-dd HH:mm} (app version {info.Version}) and contains {string.Join(", ", info.Files)}." },
                new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "These files will replace your current ones and the app will restart. Your current files are backed up first (before-restore-… in the Backups folder), so you can undo this by restoring that backup." },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { yes, no } },
            },
        };
        _askDialog = dialog;
        await dialog.ShowDialog(owner);
        _askDialog = null;
        return ok;
    }

    /// <summary>Starts the app again (it puts the restored files in place once this run has ended) and closes this run.</summary>
    private void RestartForRestore()
    {
        if (Environment.ProcessPath is not { } exe) { Vm.Status = "Restart the app to finish restoring the backup."; return; }
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe)
        {
            ArgumentList = { Backups.RestoreArgument, Environment.ProcessId.ToString() }, UseShellExecute = false,
        });
        if (Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime life)
            life.Shutdown();
        else Close();
    }

    /// <summary>The library button couldn't find the game through Steam (R48): explain, and let the player pick the folder.</summary>
    private async Task AskForGameFolderAsync()
    {
        var dialog = new Window
        {
            Title = "Rocksmith 2014 not found", Width = 520, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Background, Icon = Icon,
        };
        bool choose = false;
        var pick = new Button { Content = "Choose folder…", IsDefault = true, Classes = { "accent" } };
        pick.Click += (_, _) => { choose = true; dialog.Close(); };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        cancel.Click += (_, _) => dialog.Close();
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(18), Spacing = 12,
            Children =
            {
                new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "RS14Ranker couldn't find your Rocksmith 2014 library through Steam." },
                new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "Please choose your Rocksmith 2014 folder (the one containing Rocksmith2014.exe). This loads both the base game songs (songs.psarc) and your dlc folder." },
                new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.7, FontSize = 12, Text = "If your scores don't appear, select your profile file in Settings… (file ending in _PRFLDB)." },
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { pick, cancel } },
            },
        };
        _askDialog = dialog;
        await dialog.ShowDialog(this);
        _askDialog = null;
        if (!choose) return;
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Choose your Rocksmith 2014 folder (containing Rocksmith2014.exe)", AllowMultiple = false,
        });
        if (folders.FirstOrDefault()?.TryGetLocalPath() is not { } path) return;
        bool looksRight = File.Exists(Path.Combine(path, "songs.psarc")) || Directory.Exists(Path.Combine(path, "dlc"));
        await Vm.AddPathsAsync([path]);
        if (!looksRight) Vm.Status = $"That folder doesn't contain songs.psarc or a dlc folder, so it may not be your Rocksmith 2014 folder. {Vm.Status}";
    }
    private Window? _askDialog;   // tests
}
