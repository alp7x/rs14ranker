using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using RsDiff.App.ViewModels;
using RsDiff.Core.Library;

namespace RsDiff.App.Views;

/// <summary>R66: search ×, reset filters, saved views, the Progress window (overview and history), tags for many rows,
/// Explorer, the problems list's Clear, remembered window size and detail panel width.</summary>
public partial class MainWindow
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Wired up once the view model is set (from the constructor's DataContextChanged).</summary>
    private void SetUpExtras(MainViewModel vm)
    {
        SearchBox.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape || string.IsNullOrEmpty(vm.Search)) return;
            vm.Search = "";
            e.Handled = true;
        };
        FiltersButton.ContextRequested += (_, e) => { vm.ResetFilters(); e.Handled = true; };
        vm.SortRequested += ApplySort;
        RestoreWindowPlacement(vm.Settings);
        Closing += (_, _) =>
        {
            vm.FlushPendingFilter();
            SaveWindowPlacement(vm.Settings);   // also writes column widths changed a moment ago
        };
    }

    private void OnClearSearch(object? sender, RoutedEventArgs e)
    {
        Vm.Search = "";
        SearchBox.Focus();
    }

    private void OnResetFilters(object? sender, RoutedEventArgs e) => Vm.ResetFilters();

    private void OnClearProblems(object? sender, RoutedEventArgs e) => Vm.ClearProblems();

    private void OnFilePathClick(object? sender, PointerReleasedEventArgs e)
    {
        if (e.InitialPressMouseButton == MouseButton.Left && Vm.Selected is { } row) Vm.ShowInExplorer(row);
    }

    /// <summary>A saved view's sort: that column (if it still exists), or the table unsorted.</summary>
    private void ApplySort(string? header, bool descending)
    {
        if (header is null)
        {
            ResultsGrid.CollectionView?.SortDescriptions.Clear();
            Vm.Settings.SortColumn = null;
            Vm.Settings.Save();
            return;
        }
        Vm.Settings.SortColumn = header;
        Vm.Settings.SortDescending = descending;
        RestoreSort();
        Vm.Settings.Save();
    }

    // ---------- Window size and place, detail panel width (Q9) ----------

    private void RestoreWindowPlacement(AppSettings s)
    {
        if (s.WindowWidth >= MinWidth && s.WindowHeight >= MinHeight)
        {
            Width = s.WindowWidth;
            Height = s.WindowHeight;
        }
        if (s.WindowX is { } x && s.WindowY is { } y)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(x, y);
        }
        if (s.DetailWidth >= 280) MainGrid.ColumnDefinitions[2].Width = new GridLength(s.DetailWidth);
        Opened += (_, _) =>
        {
            // A screen that is gone (a laptop away from its monitor): back to the middle of this one.
            if (Screens.ScreenFromWindow(this) is null && Screens.Primary is { } p)
                Position = new PixelPoint(p.WorkingArea.X + 40, p.WorkingArea.Y + 40);
            if (s.WindowMaximized) WindowState = WindowState.Maximized;
        };
    }

    private void SaveWindowPlacement(AppSettings s)
    {
        s.WindowMaximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal)
        {
            s.WindowWidth = Bounds.Width;
            s.WindowHeight = Bounds.Height;
            s.WindowX = Position.X;
            s.WindowY = Position.Y;
        }
        double detail = MainGrid.ColumnDefinitions[2].ActualWidth;
        if (detail >= 280) s.DetailWidth = Math.Round(detail);
        s.Save();
    }

    // ---------- Saved views (F9) ----------

    private void OnViews(object? sender, RoutedEventArgs e)
    {
        var vm = Vm;
        var menu = new MenuFlyout();
        foreach (var view in vm.Views.OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            var item = new MenuItem { Header = view.Name };
            item.Click += (_, _) => vm.ApplyView(view);
            menu.Items.Add(item);
        }
        if (vm.Views.Count > 0) menu.Items.Add(new MenuItem { Header = "-" });
        var save = new MenuItem { Header = "Save current view…" };
        ToolTip.SetTip(save, "Saves the current search, filters, and sort order under a name. Reusing a name overwrites it.");
        save.Click += async (_, _) =>
        {
            if (await AskText("Save view", "Name for the current search, filters, and sort:", "e.g. Lead FC grind") is { } name)
                vm.SaveView(name);
        };
        menu.Items.Add(save);
        if (vm.Views.Count > 0)
        {
            var delete = new MenuItem { Header = "Delete view" };
            foreach (var view in vm.Views.OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                var item = new MenuItem { Header = view.Name };
                item.Click += (_, _) => vm.DeleteView(view);
                delete.Items.Add(item);
            }
            menu.Items.Add(delete);
        }
        menu.ShowAt(ViewsButton);
    }

    /// <summary>A small window asking for one line of text (null = cancelled or empty).</summary>
    private async Task<string?> AskText(string title, string prompt, string placeholder, string initial = "")
    {
        var box = new TextBox { Text = initial, PlaceholderText = placeholder, Width = 320 };
        var dialog = new Window
        {
            Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Background, Icon = Icon,
        };
        string? result = null;
        void Ok()
        {
            if (string.IsNullOrWhiteSpace(box.Text)) return;
            result = box.Text.Trim();
            dialog.Close();
        }
        var ok = new Button { Content = "OK", IsDefault = true, MinWidth = 70 };
        ok.Click += (_, _) => Ok();
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 70 };
        cancel.Click += (_, _) => dialog.Close();
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 10,
            Children =
            {
                new TextBlock { Text = prompt },
                box,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { ok, cancel } },
            },
        };
        dialog.Opened += (_, _) => box.Focus();
        await dialog.ShowDialog(this);
        return result;
    }

    // ---------- Right-click on rows: Explorer and tags for all selected rows (Q3, Q4) ----------

    /// <summary>Menu items added to the table's right-click menu for the selected rows.</summary>
    private void AddRowMenuItems(MenuFlyout menu, IReadOnlyList<RowViewModel> rows)
    {
        if (rows.Count == 0) return;
        var vm = Vm;
        var explorer = new MenuItem { Header = "Show in Explorer", IsEnabled = rows.Count == 1 };
        ToolTip.SetTip(explorer, "Opens this chart's folder with the file selected (nothing is modified).");
        explorer.Click += (_, _) => vm.ShowInExplorer(rows[0]);
        menu.Items.Add(explorer);
        menu.Items.Add(new MenuItem { Header = "-" });

        string which = rows.Count == 1 ? "this chart" : $"{rows.Count} charts";
        var add = new MenuItem { Header = $"Add tag to {which}" };
        var known = vm.TagCounts.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.CurrentCultureIgnoreCase)
            .Select(kv => kv.Key).Take(20).ToList();
        foreach (var tag in known.Order(StringComparer.CurrentCultureIgnoreCase))
        {
            var item = new MenuItem { Header = tag };
            item.Click += (_, _) => vm.ChangeTag(rows, tag, add: true);
            add.Items.Add(item);
        }
        if (known.Count > 0) add.Items.Add(new MenuItem { Header = "-" });
        var other = new MenuItem { Header = "New tag…" };
        other.Click += async (_, _) =>
        {
            if (await AskText("Add tag", $"Tag to add to {which} (existing tags stay):", "e.g. practice") is { } tag)
                vm.ChangeTag(rows, tag, add: true);
        };
        add.Items.Add(other);
        menu.Items.Add(add);

        var present = rows.SelectMany(r => UserData.Parse(r.Tags)).Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        var remove = new MenuItem { Header = $"Remove tag from {which}", IsEnabled = present.Count > 0 };
        foreach (var tag in present)
        {
            var item = new MenuItem { Header = tag };
            item.Click += (_, _) => vm.ChangeTag(rows, tag, add: false);
            remove.Items.Add(item);
        }
        menu.Items.Add(remove);
        menu.Items.Add(new MenuItem { Header = "-" });
    }

    // ---------- The Progress window: overview and history ----------

    private Window? _progressWindow;

    private void OnProgressWindow(object? sender, RoutedEventArgs e)
    {
        if (_progressWindow != null) { _progressWindow.Activate(); return; }
        var vm = Vm;
        var tabs = new TabControl { Margin = new Thickness(12, 4, 12, 12) };
        var window = new Window
        {
            Title = $"Progress – {vm.SelectedProfile?.Name}", Width = 1180, Height = 700, MinWidth = 700, MinHeight = 400,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Background, Icon = Icon, Content = tabs,
        };
        var overviewTab = new TabItem { Header = "Overview" };
        var historyTab = new TabItem { Header = "History" };
        tabs.Items.Add(overviewTab);
        tabs.Items.Add(historyTab);
        void Fill()
        {
            overviewTab.Content = new ScrollViewer { Content = OverviewPanel(vm) };
            historyTab.Content = new ScrollViewer { Content = HistoryPanel(vm) };
        }
        Fill();
        // The game saves the profile while you play: the window follows.
        void Changed() => Avalonia.Threading.Dispatcher.UIThread.Post(Fill);
        vm.HistoryChanged += Changed;
        window.Closed += (_, _) => { vm.HistoryChanged -= Changed; _progressWindow = null; };
        _progressWindow = window;
        window.Show(this);
    }

    private static TextBlock Text(string text, double size = 13, bool bold = false, double opacity = 1, IBrush? brush = null)
    {
        var t = new TextBlock
        {
            Text = text, FontSize = size, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, Opacity = opacity,
            TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
        };
        if (brush != null) t.Foreground = brush;   // null would hide the text (it doesn't fall back to the theme's colour)
        return t;
    }

    private static IBrush PathBrush(string path) => Brush.Parse(path switch
    {
        "Lead" => "#F07830", "Rhythm" => "#18C030", "Bass" => "#00A8D8", "Guitar" => "#F0B030", _ => "#F0F0F0",
    });

    private static string Duration(double seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}";
    }

    /// <summary>The Progress sheet of the export, in the app: levels, per path, time, hardest full combos.</summary>
    private static Control OverviewPanel(MainViewModel vm)
    {
        var root = new StackPanel { Spacing = 6, Margin = new Thickness(4, 10, 16, 10) };
        root.Children.Add(Text("LEVELS", 11, opacity: 0.7));
        foreach (var t in vm.Tracks)
        {
            string next = t.Level < 100
                ? $" · {Progress.ExpForLevel(t.Level + 1, t.Level100) - t.Exp:#,##0} EXP to Level {t.Level + 1}" : " · max level";
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
            line.Children.Add(new TextBlock { Text = t.Name, Width = 90, FontWeight = FontWeight.SemiBold, Foreground = PathBrush(t.Name) });
            line.Children.Add(new TextBlock { Text = $"Level {t.Level}", Width = 70, FontWeight = FontWeight.Bold });
            line.Children.Add(Text($"{t.Exp:#,##0} EXP · {t.FullCombos:#,##0} full combos{next}", opacity: 0.85));
            root.Children.Add(line);
        }

        var paths = vm.Overview();
        var perPath = Text("PER PATH", 11, opacity: 0.7);
        perPath.Margin = new Thickness(0, 14, 0, 0);
        root.Children.Add(perPath);
        string[] heads = ["Path", "In library", "Played", "Full combos", "FC rate", "100% bug", "Average mastery", "Average FC difficulty",
            "FC share of library time", "Hardest full combo"];
        var grid = new Grid { ColumnDefinitions = ColumnDefinitions.Parse("70,80,70,90,70,80,110,130,170,*"), Margin = new Thickness(0, 0, 0, 8) };
        for (int r = 0; r <= paths.Count; r++) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        void Cell(int row, int col, Control c)
        {
            Grid.SetRow(c, row);
            Grid.SetColumn(c, col);
            c.Margin = new Thickness(0, 3, 8, 3);
            c.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(c);
        }
        for (int c = 0; c < heads.Length; c++) Cell(0, c, Text(heads[c], 11, opacity: 0.7));
        for (int i = 0; i < paths.Count; i++)
        {
            var p = paths[i];
            int r = i + 1;
            Cell(r, 0, new TextBlock { Text = p.Path, FontWeight = FontWeight.SemiBold, Foreground = PathBrush(p.Path) });
            Cell(r, 1, Text($"{p.Charts:#,##0}"));
            Cell(r, 2, Text($"{p.Played:#,##0}"));
            Cell(r, 3, Text($"{p.FullCombos:#,##0}"));
            Cell(r, 4, Text(p.Played > 0 ? $"{100.0 * p.FullCombos / p.Played:0.0}%" : "–"));
            Cell(r, 5, Text(p.Broken > 0 ? $"{p.Broken}" : "–", brush: p.Broken > 0 ? Brush.Parse("#F05050") : null));
            Cell(r, 6, Text(p.Played > 0 ? $"{Math.Floor(p.AverageMastery * 10000) / 100:0.00}%" : "–"));
            Cell(r, 7, Text(p.FullCombos > 0 ? $"{p.AverageFcDifficulty:0.00}" : "–"));
            Cell(r, 8, Text(p.LibrarySeconds > 0
                ? $"{100 * p.FcSeconds / p.LibrarySeconds:0.0}% ({Duration(p.FcSeconds)} of {Duration(p.LibrarySeconds)})" : "–"));
            Cell(r, 9, Text(p.HardestFc.Length > 0 ? p.HardestFc : "–"));
        }
        root.Children.Add(grid);

        var hardest = vm.HardestFullCombos(15);
        if (hardest.Count > 0)
        {
            var hardestHead = Text("HARDEST FULL COMBOS", 11, opacity: 0.7);
            hardestHead.Margin = new Thickness(0, 6, 0, 0);
            root.Children.Add(hardestHead);
            foreach (var h in hardest)
            {
                var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                line.Children.Add(new TextBlock { Text = h.Difficulty.ToString("0.00"), Width = 44, FontWeight = FontWeight.Bold });
                line.Children.Add(new TextBlock { Text = h.Path, Width = 110, Foreground = PathBrush(h.PathKind) });
                line.Children.Add(Text($"{h.Artist} – {h.Title}"));
                root.Children.Add(line);
            }
        }
        root.Children.Add(Text("Like levels, each chart counts once (your best version). Played means at least 1 play or 50%+ mastery; " +
            "played and full combo counts include deleted charts kept for EXP. In library and library time count only current charts.",
            11, opacity: 0.6));
        return root;
    }

    /// <summary>What you gained, day by day (F4): EXP, new full combos, levels, and which charts got better.</summary>
    private static Control HistoryPanel(MainViewModel vm)
    {
        var root = new StackPanel { Spacing = 8, Margin = new Thickness(4, 10, 16, 10) };
        var h = vm.ProfileHistory;
        if (h is null || h.Days.Count == 0)
        {
            root.Children.Add(Text("Your history starts now. From here on, each day you improve a score (in-game or entered manually) is logged here with the EXP earned, new full combos, and your levels.", opacity: 0.8));
            return root;
        }
        var start = h.Days.First();
        var summary = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 30 };
        foreach (var (label, from) in new[] { ("Today", DateTime.Today), ("Last 7 days", DateTime.Today.AddDays(-6)),
                     ("Last 30 days", DateTime.Today.AddDays(-29)), ($"Since {start.Date.ToString("yyyy-MM-dd", Inv)}", DateTime.MinValue) })
        {
            var (exp, fcs, charts) = h.Since(from);
            summary.Children.Add(new StackPanel
            {
                Children =
                {
                    Text(label.ToUpperInvariant(), 11, opacity: 0.7),
                    Text($"+{exp:#,##0} EXP", 18, bold: true),
                    Text($"{fcs} new full combo{(fcs == 1 ? "" : "s")} · {charts} chart{(charts == 1 ? "" : "s")} improved", 12, opacity: 0.8),
                },
            });
        }
        root.Children.Add(summary);
        root.Children.Add(new Separator { Margin = new Thickness(0, 6) });

        string[] order = ["Rocksmith", "Guitar", "Lead", "Rhythm", "Bass"];
        string[] shownUps = ["Rocksmith", "Lead", "Rhythm", "Bass"];   // Guitar is Lead + Rhythm: the header stays short
        foreach (var day in Enumerable.Reverse(h.Days))
        {
            string date = day.Date.ToString("yyyy-MM-dd (ddd)", Inv);
            if (day.Start)
            {
                var levels = string.Join(" · ", order.Where(day.Tracks.ContainsKey).Select(t => $"{t} {day.Tracks[t].Level}"));
                root.Children.Add(Text($"{date}: history started ({levels}).", 12, opacity: 0.7));
                continue;
            }
            // Levels that went up that day.
            var ups = shownUps.Where(t => day.Tracks.TryGetValue(t, out var a) && day.TracksBefore.TryGetValue(t, out var b) && a.Level > b.Level)
                .Select(t => $"{t} {day.TracksBefore[t].Level} → {day.Tracks[t].Level}").ToList();
            string header = $"{date}   +{day.Exp:#,##0} EXP   ·   {day.FullCombos} new full combo{(day.FullCombos == 1 ? "" : "s")}   ·   " +
                            $"{day.Charts.Count} chart{(day.Charts.Count == 1 ? "" : "s")} improved" +
                            (ups.Count > 0 ? "   ·   ▲ " + string.Join(", ", ups) : "");
            var list = new StackPanel { Spacing = 2, Margin = new Thickness(8, 4, 0, 4) };
            foreach (var c in day.Charts.OrderByDescending(c => c.ExpGained))
            {
                var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10 };
                line.Children.Add(new TextBlock { Text = $"+{c.ExpGained:#,##0}", Width = 64, FontWeight = FontWeight.SemiBold });
                line.Children.Add(new TextBlock { Text = c.Path, Width = 56, Foreground = PathBrush(c.Path) });
                string before = c.MasteryBefore > 0 ? $"{Math.Floor(c.MasteryBefore * 10000) / 100:0.00}% → " : "";
                string after = c.NewFullCombo ? "full combo ✓" : $"{Math.Floor(c.MasteryAfter * 10000) / 100:0.00}%";
                line.Children.Add(new TextBlock { Text = c.Name, MaxWidth = 460, TextTrimming = TextTrimming.CharacterEllipsis });
                line.Children.Add(Text(before + after + (c.Typed ? "  (manual)" : ""), opacity: 0.85,
                    brush: c.NewFullCombo ? Brush.Parse("#4CD964") : null));
                list.Children.Add(line);
            }
            root.Children.Add(new Expander
            {
                Header = header, Content = list, HorizontalAlignment = HorizontalAlignment.Stretch,
                IsExpanded = day == h.Days[^1] && day.Date == DateTime.Today,
            });
        }
        root.Children.Add(Text("A day is logged whenever a chart gets a higher score (each chart counts once). EXP shows the total gained from those improvements.",
            11, opacity: 0.6));
        return root;
    }
}
