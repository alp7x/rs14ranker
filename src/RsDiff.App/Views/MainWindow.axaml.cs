using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Input.Platform;
using Avalonia.Threading;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Platform.Storage;
using RsDiff.App.ViewModels;

namespace RsDiff.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        var v = typeof(MainWindow).Assembly.GetName().Version;
        Title = $"RS14Ranker v{v?.Major}.{v?.Minor}";
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);
        DataContextChanged += (_, _) =>
        {
            if (DataContext is MainViewModel vm)
            {
                vm.Rows.CollectionChanged += OnRowsChanged;
                vm.PropertyChanged += (_, a) =>
                {
                    // The totals can change in the middle of a layout pass (filtering), which left the text cut at
                    // its old width: measure the status bar again afterwards.
                    if (a.PropertyName == nameof(MainViewModel.ShownText))
                        Dispatcher.UIThread.Post(() =>
                        {
                            TotalsText.InvalidateMeasure();
                            (TotalsText.Parent as Control)?.InvalidateMeasure();
                        }, DispatcherPriority.Background);
                    if (a.PropertyName != nameof(MainViewModel.Overall)) return;
                    OnRowsChanged(null, Reset);
                    FitColumns(); // the library or progress changed
                };
                vm.CustomColumnsChanged += BuildCustomColumns;
                vm.FirstShown = () => ResultsGrid.CollectionView?.Cast<RowViewModel>().FirstOrDefault();
                // A selection is the player's within a moment of a click on a row or a key press in the table.
                ResultsGrid.AddHandler(PointerPressedEvent, (_, e) =>
                {
                    if ((e.Source as Visual)?.FindAncestorOfType<DataGridRow>(includeSelf: true) != null) _userInputAt = DateTime.UtcNow;
                }, RoutingStrategies.Tunnel, handledEventsToo: true);
                ResultsGrid.AddHandler(KeyDownEvent, (_, _) => _userInputAt = DateTime.UtcNow, RoutingStrategies.Tunnel, handledEventsToo: true);
                vm.IsUserSelecting = () => DateTime.UtcNow - _userInputAt < TimeSpan.FromSeconds(1);
                vm.RowsFiltered += () => Dispatcher.UIThread.Post(() =>
                {
                    vm.SelectFirstUnlessPicked();
                    if (vm.Selected is { } sel) ScrollRowIntoView(sel);   // up/down only (R64)
                }, DispatcherPriority.Background);
                vm.ValuesChanged += RefitSoon;   // a typed value may widen a column or end its centring
                SetUpExtras(vm);
                BuildCustomColumns();   // also applies the saved order and fits the widths
                FitColumns();
                OnRowsChanged(null, Reset);
            }
        };
        SetUpColumns();
        // Enter in the tags box saves the tags (the binding updates when the box loses focus).
        TagsBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { ResultsGrid.Focus(); e.Handled = true; } };
        // Right-click a filter button: show only that one in its group (again: all of the group).
        foreach (var tb in this.GetLogicalDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().Where(t => t.Classes.Contains("filter")))
            tb.ContextRequested += (_, e) =>
            {
                if (DataContext is MainViewModel vm && tb.Tag is string name) vm.Solo(name);
                e.Handled = true;
            };
        Opened += async (_, _) =>
        {
            if (DataContext is not MainViewModel vm) return;
            RestoreSort();
            await vm.InitializeAsync();
            if (Program.StartupNote is { } note)
            {
                if (note.StartsWith("Couldn't", StringComparison.Ordinal)) vm.ShowError(note);
                else vm.Status = note;
            }
        };
        // Right-click on the table: remove deleted charts (kept for their EXP) from the library.
        ResultsGrid.ContextRequested += OnTableContext;
        // Right-click a slider: reset it (the Reset button is gone, R36).
        foreach (var slider in this.GetLogicalDescendants().OfType<Controls.RangeSlider>())
            slider.ContextRequested += (_, e) =>
            {
                if (DataContext is MainViewModel vm && slider.Tag is string which) vm.ResetRange(which);
                e.Handled = true;
            };
        // Ctrl+Z / Ctrl+Y / Ctrl+Shift+Z: undo and redo changed values. Inside a text box they keep their usual
        // meaning (undo typing).
        AddHandler(KeyDownEvent, OnUndoRedoKey, RoutingStrategies.Tunnel);
    }

    private void OnTableContext(object? sender, ContextRequestedEventArgs e)
    {
        if (DataContext is not MainViewModel vm) return;
        // On a column header: hide that column (R46), or open Columns….
        if (e.Source is Avalonia.Visual v &&
            (v as DataGridColumnHeader ?? Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<DataGridColumnHeader>(v))
            is { Content: string header })
        {
            var headerMenu = new MenuFlyout();
            var hide = new MenuItem { Header = $"Hide \"{header}\"" };
            ToolTip.SetTip(hide, "Use Columns… to show it again.");
            hide.Click += (_, _) => HideColumn(header);
            var columns = new MenuItem { Header = "Columns…" };
            columns.Click += (_, _) => OnColumns(null, new RoutedEventArgs());
            headerMenu.Items.Add(hide);
            headerMenu.Items.Add(columns);
            headerMenu.ShowAt(ResultsGrid, showAtPointer: true);
            e.Handled = true;
            return;
        }
        var rows = ResultsGrid.SelectedItems.OfType<RowViewModel>().ToList();
        int deleted = rows.Count(r => r.Entry.Deleted);
        var menu = new MenuFlyout();
        AddRowMenuItems(menu, rows);
        var remove = new MenuItem
        {
            Header = deleted switch
            {
                0 => "Remove from library (only for deleted charts)",
                1 => "Remove this deleted chart from the library",
                _ => $"Remove {deleted} deleted charts from the library",
            },
            IsEnabled = deleted > 0,
        };
        ToolTip.SetTip(remove, "Charts whose files were deleted are kept so your progress still counts. Removing them also removes their EXP. Press Ctrl+Z to undo.");
        remove.Click += (_, _) => vm.RemoveDeleted(rows);
        menu.Items.Add(remove);
        menu.ShowAt(ResultsGrid, showAtPointer: true);
        e.Handled = true;
    }

    private void HideColumn(string header)
    {
        if (!Vm.Settings.HiddenColumns.Contains(header)) Vm.Settings.HiddenColumns.Add(header);
        Vm.Settings.Save();
        UpdateColumns();
        Vm.Status = $"Column \"{header}\" hidden. Use Columns… to show it again.";
    }

    private void OnUndoRedoKey(object? sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel vm || !e.KeyModifiers.HasFlag(KeyModifiers.Control)) return;
        if (FocusManager?.GetFocusedElement() is TextBox) return;
        bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (e.Key == Key.Z && !shift) { vm.Undo(); e.Handled = true; }
        else if (e.Key == Key.Y || e.Key == Key.Z && shift) { vm.Redo(); e.Handled = true; }
    }

    /// <summary>Path badge in the detail panel: choose the path the chart counts as (or the detected one).</summary>
    private void OnPathBadge(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || vm.Selected is not { } row || sender is not Control anchor) return;
        var menu = new MenuFlyout();
        foreach (var kind in new[] { "Lead", "Rhythm", "Bass" })
        {
            var item = new MenuItem { Header = $"Count as {kind}", Icon = new Image { Source = PathIcons.For(kind), Width = 16, Height = 16 } };
            if (row.PathKind == kind) item.FontWeight = Avalonia.Media.FontWeight.Bold;
            item.Click += (_, _) => vm.SetPathOverride(row, kind);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var auto = new MenuItem { Header = $"As detected ({row.Entry.Path})", IsEnabled = row.PathIsOverridden };
        auto.Click += (_, _) => vm.SetPathOverride(row, null);
        menu.Items.Add(auto);
        menu.ShowAt(anchor);
    }

    /// <summary>✎ under Mastery: a small box to type your own mastery (empty or "Use the game's" clears it).</summary>
    private void OnEditMastery(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not MainViewModel vm || vm.Selected is not { } row || sender is not Control anchor) return;
        var box = new TextBox
        {
            Width = 90, Text = row.Progress is { } p ? (Math.Floor(p.Mastery * 10000) / 100).ToString("0.##") : "",
            PlaceholderText = "e.g. 99.89",
        };
        var flyout = new Flyout();
        void Commit(double? value) { vm.SetMastery(row, value); flyout.Hide(); }
        var hint = new TextBlock { Text = "100 counts as a full combo.", FontSize = 11, Opacity = 0.7 };
        void Save()
        {
            if (MainViewModel.TryParseMastery(box.Text, out var v)) { Commit(v); return; }
            // Q6: say why nothing happened instead of staying silent.
            hint.Text = "Enter a number from 0 to 100 (e.g. 99.5), or leave blank.";
            hint.Foreground = Avalonia.Media.Brush.Parse("#FF6B73");
            hint.Opacity = 1;
        }
        box.KeyDown += (_, k) => { if (k.Key == Key.Enter) { Save(); k.Handled = true; } };
        var save = new Button { Content = "Save" };
        save.Click += (_, _) => Save();
        var clear = new Button { Content = "Use game score" };
        clear.Click += (_, _) => Commit(null);
        flyout.Content = new StackPanel
        {
            Spacing = 8,
            Children =
            {
                new TextBlock { Text = "Your mastery (%)" },
                new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6, Children = { box, save, clear } },
                hint,
            },
        };
        flyout.ShowAt(anchor);
        box.AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => { box.Focus(); box.SelectAll(); });
    }

    private static readonly NotifyCollectionChangedEventArgs Reset = new(NotifyCollectionChangedAction.Reset);


    // Columns that can be empty for every shown row (e.g. Version/Author when only official songs are shown):
    // hidden while empty, shown again when a row has a value.
    private static readonly Dictionary<string, Func<RowViewModel, bool>> Optional = new()
    {
        ["Version"] = r => r.Version.Length > 0,
        ["Author"] = r => r.Author.Length > 0,
        ["Status"] = r => r.StatusText.Length > 0,
        ["Mastery"] = r => r.Mastery.HasValue,
        ["EXP"] = r => r.Exp.HasValue,
        ["♥"] = r => r.Favorite,
        ["Last played"] = r => r.LastPlayed.HasValue,
        ["Year"] = r => r.Year.HasValue,
        ["Album"] = r => r.Album.Length > 0,
        ["RS diff"] = r => r.RsDifficulty.HasValue,
        ["Source"] = r => r.Type.Length > 0,
    };

    private bool _columnUpdatePending;
    private DateTime _userInputAt;   // last click on a row / key press in the table

    private void OnRowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_columnUpdatePending) return;
        _columnUpdatePending = true;
        Dispatcher.UIThread.Post(UpdateColumns, DispatcherPriority.Background); // once per filter change, not per row
    }

    private void UpdateColumns()
    {
        _columnUpdatePending = false;
        var rows = Vm.Rows;
        var hidden = Vm.Settings.HiddenColumns;
        foreach (var col in ResultsGrid.Columns)
        {
            if (col.Header is not string h) continue;
            bool hasValue = !Optional.TryGetValue(h, out var check) || rows.Count == 0 || rows.Any(check);
            col.IsVisible = hasValue && !hidden.Contains(h);
        }
    }

    private async void OnCopyProblems(object? sender, RoutedEventArgs e)
    {
        if (Clipboard is { } cb && Vm.Errors.Length > 0)
        {
            await cb.SetTextAsync(Vm.Errors);
            Vm.Status = "Problems copied to clipboard.";
        }
    }

    private MainViewModel Vm => (MainViewModel)DataContext!;

    private void OnDragOver(object? sender, DragEventArgs e) =>
        e.DragEffects = e.DataTransfer.TryGetFiles() is { Length: > 0 } ? DragDropEffects.Copy : DragDropEffects.None;

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        var items = e.DataTransfer.TryGetFiles();
        if (items is null) return;
        var paths = items.Select(i => i.TryGetLocalPath()).OfType<string>().ToList();
        await Vm.AddPathsAsync(paths);
    }

    private async Task AddFilesAsync(Window owner)
    {
        var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Add Rocksmith 2014 files",
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType("Rocksmith 2014 files") { Patterns = ["*.psarc", "*.xml", "*.disabled"] },
                new FilePickerFileType("All files") { Patterns = ["*"] },
            ],
        });
        await Vm.AddPathsAsync(files.Select(f => f.TryGetLocalPath()).OfType<string>());
    }

    private async Task AddFolderAsync(Window owner)
    {
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Add folder (scans subfolders for song files; adding the game folder also loads songs.psarc)",
            AllowMultiple = true,
        });
        await Vm.AddPathsAsync(folders.Select(f => f.TryGetLocalPath()).OfType<string>());
    }

    /// <summary>The library button: Load my Rocksmith library, or Refresh once it is loaded. When the game can't be
    /// found, a message asks for its folder.</summary>
    private async void OnAddLibrary(object? sender, RoutedEventArgs e)
    {
        if (!await Vm.LoadOrRefreshAsync()) await AskForGameFolderAsync();
    }

    private async Task Export(string ext, string label, Window? owner = null)
    {
        if (Vm.Rows.Count == 0)
        {
            Vm.Status = "Nothing to export yet.";
            return;
        }
        var file = await (owner ?? this).StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = $"Export {label}",
            SuggestedFileName = $"RS14Ranker library.{ext}",
            DefaultExtension = ext,
            FileTypeChoices = [new FilePickerFileType(label) { Patterns = [$"*.{ext}"] }],
        });
        if (file?.TryGetLocalPath() is not { } path) return;
        // Written in the background (R66): the window stays usable; the status line says when it's done.
        await Vm.ExportAsync(path, ExportColumns(), ResultsGrid.CollectionView?.Cast<RowViewModel>().ToList());
    }
}
