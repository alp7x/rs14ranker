using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using Avalonia.VisualTree;
using Avalonia.Threading;
using RsDiff.App.ViewModels;
using RsDiff.Core.Export;
using RsDiff.Core.Library;

namespace RsDiff.App.Views;

/// <summary>Column widths and alignment for the results table.
/// Widths are fitted to the longest value in the whole library (not just the rows on screen, so a column doesn't
/// grow while scrolling), capped at the column's MaxWidth; longer values wrap onto a second line. The fitted width
/// is also the minimum, so a column can't be dragged narrower than its content or header. Double-clicking a
/// column border sets it back to the fitted width, like Excel. Columns can be dragged to another place; the order
/// is saved in settings.json.</summary>
public partial class MainWindow
{
    public const double CellPad = 8;          // left and right, cells and headers alike
    private const double SortIconRoom = 18;   // a sorted header's arrow (+4 margin)

    // Text columns are left-aligned; numbers and short codes are centred (headers follow their column).
    private static readonly HashSet<string> LeftColumns = ["Artist", "Title", "Album", "Path", "Tags", "Tuning", "Author", "File"];

    private readonly Dictionary<DataGridColumn, double> _fitted = [];
    private List<DataGridColumn> _builtin = [];

    // The player's own text columns are left-aligned like the other text; ticks are centred.
    private bool IsLeft(string header) => IsTextColumn(header) &&
        !ResultsGrid.Columns.Any(c => c.Tag is CustomColumn d && _centredIds.Contains(d.Id) && Equals(c.Header, header));

    // Text columns are left-aligned unless every value fits within the header (_centred, set when fitting): then
    // header and cells are centred, like the tick columns (R34: a short "SS" text column looked off-centre).
    private bool IsTextColumn(string header) => LeftColumns.Contains(header) ||
        ResultsGrid.Columns.Any(c => c.Tag is CustomColumn { IsCheck: false } && Equals(c.Header, header));   // text and list
    // Only the player's own text/list columns are centred when short. A column's alignment can't change on cells that
    // already exist (the grid copies CellStyleClasses when it creates a cell), so a flip rebuilds the own columns
    // (R35: rows made while Artist/Title were briefly "short", before the library loaded, stayed centred).
    private readonly HashSet<string> _centredIds = [];
    private bool _rebuildPending;

    private void SetUpColumns()
    {
        MakeTagsEditable();
        // Tunings sort by pitch, highest first (R51), not alphabetically.
        if (ResultsGrid.Columns.FirstOrDefault(c => Equals(c.Header, "Tuning")) is { } tuning)
            tuning.CustomSortComparer = Comparer<object>.Create((a, b) =>
                a is RowViewModel x && b is RowViewModel y ? RsDiff.Core.Tunings.Compare(x.Tuning, y.Tuning) : 0);
        foreach (var col in ResultsGrid.Columns)
        {
            if (_textValues.ContainsKey(col)) continue;   // already set up (editable)
            if (col.Header is string h) col.CellStyleClasses.Add(LeftColumns.Contains(h) ? "left" : "center");
            col.IsReadOnly = true;   // only the player's own text columns are edited in the table
        }
        // Double-click on a header border (handled events too: the header uses the pointer for resizing/sorting).
        ResultsGrid.AddHandler(DoubleTappedEvent, OnHeaderDoubleTapped, RoutingStrategies.Bubble, handledEventsToo: true);
        ResultsGrid.LayoutUpdated += (_, _) => AlignHeaders();
        _builtin = ResultsGrid.Columns.ToList();
        foreach (var col in _builtin) WatchWidth(col);
        ResultsGrid.ColumnReordered += (_, _) => SaveColumnOrder();
        // The sort is remembered between runs (R50): read once the grid has applied the click.
        // Sorting keeps the table where it was scrolled sideways (R64: it jumped back to the first columns, so a
        // column on the right had to be scrolled to again after every click).
        ResultsGrid.Sorting += (_, e) =>
        {
            double? offset = HorizontalOffset();
            Dispatcher.UIThread.Post(() =>
            {
                SaveSort(e.Column);
                // No row picked yet: follow the new top row (R52), moving only up/down.
                var before = Vm.Selected;
                Vm.SelectFirstUnlessPicked();
                if (Vm.Selected is { } sel && sel != before) ScrollRowIntoView(sel, e.Column);
                if (offset is { } o) RestoreHorizontalOffset(o);
            }, DispatcherPriority.Background);
        };
        // Delete clears the current column's value on every selected row; Space ticks them; Alt+Down/F2 on a list cell
        // opens its choices (Enter just moves down, R36).
        ResultsGrid.AddHandler(KeyDownEvent, OnGridKey, RoutingStrategies.Tunnel);
    }

    /// <summary>Scrolls a row into view up or down only. Without a column the table picks one itself, which can be
    /// the first column and scrolls the table back to the left (R64); so a column already in full view is given:
    /// the preferred one if it is, else the leftmost one shown in full.</summary>
    private void ScrollRowIntoView(RowViewModel row, DataGridColumn? prefer = null)
    {
        var inView = ColumnsInFullView();
        var column = prefer != null && inView.Contains(prefer) ? prefer : inView.FirstOrDefault();
        ResultsGrid.ScrollIntoView(row, column);
    }

    /// <summary>The columns whose headers are shown in full now, left to right.</summary>
    private List<DataGridColumn> ColumnsInFullView()
    {
        AlignHeaders();   // finds the header panel
        if (_headerPanel is null) return [];
        // The vertical scroll bar takes the right edge.
        double right = ResultsGrid.Bounds.Width - (ResultsGrid.GetVisualDescendants().OfType<ScrollBar>()
            .FirstOrDefault(s => s.Orientation == Orientation.Vertical && s.IsVisible)?.Bounds.Width ?? 0);
        var shown = new List<(DataGridColumn Column, double X)>();
        foreach (var header in _headerPanel.GetVisualChildren().OfType<DataGridColumnHeader>())
        {
            if (header.Content is not string h || !header.IsVisible || header.Bounds.Width <= 0) continue;
            if (header.TranslatePoint(default, ResultsGrid) is not { } p) continue;
            if (p.X < -0.5 || p.X + header.Bounds.Width > right + 0.5) continue;
            if (ResultsGrid.Columns.FirstOrDefault(c => Equals(c.Header, h) && c.IsVisible) is { } col) shown.Add((col, p.X));
        }
        return [.. shown.OrderBy(s => s.X).Select(s => s.Column)];
    }

    // The table's sideways scroll position isn't public; read and set through its own members (found once; when a
    // future version renames them, sorting simply doesn't restore the position).
    private const System.Reflection.BindingFlags Inner = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
    private static readonly System.Reflection.PropertyInfo? HorizontalOffsetProperty =
        typeof(DataGrid).GetProperty("HorizontalOffset", Inner);
    private static readonly System.Reflection.MethodInfo? UpdateHorizontalOffsetMethod =
        typeof(DataGrid).GetMethod("UpdateHorizontalOffset", Inner, [typeof(double)]);

    private double? HorizontalOffset()
    {
        try { return HorizontalOffsetProperty?.GetValue(ResultsGrid) as double?; }
        catch (Exception) { return null; }
    }

    /// <summary>Scrolls the table sideways back to where it was (no change when it is still there).</summary>
    private void RestoreHorizontalOffset(double offset)
    {
        if (UpdateHorizontalOffsetMethod is null || HorizontalOffset() is not { } now || Math.Abs(now - offset) < 0.5) return;
        try { UpdateHorizontalOffsetMethod.Invoke(ResultsGrid, [offset]); }
        catch (Exception) { /* the position stays where the table put it */ }
    }

    /// <summary>Default order: the built-in columns as in the XAML, then the player's columns in the order added.</summary>
    private List<DataGridColumn> DefaultOrder() =>
        [.. _builtin, .. ResultsGrid.Columns.Where(c => c.Tag is CustomColumn).OrderBy(c => Vm.CustomColumns.ToList().FindIndex(x => x == c.Tag))];

    /// <summary>Puts the columns in the saved order. A column the saved order doesn't know (new in this version, or
    /// just added) goes right after the column it follows by default.</summary>
    private void ApplyColumnOrder(IReadOnlyList<string> order)
    {
        if (order.Count == 0) { ApplyOrder(DefaultOrder()); return; }
        var defaults = DefaultOrder();
        // Two columns with one name (a future built-in column named like one of yours) must not stop the start (R66).
        var byName = new Dictionary<string, DataGridColumn>();
        foreach (var c in defaults) if (c.Header is string h) byName.TryAdd(h, c);
        var ordered = order.Where(byName.ContainsKey).Distinct().Select(n => byName[n]).ToList();
        for (int i = 0; i < defaults.Count; i++)
        {
            if (ordered.Contains(defaults[i])) continue;
            int after = i == 0 ? -1 : ordered.IndexOf(defaults[i - 1]);
            ordered.Insert(after + 1, defaults[i]);
        }
        ApplyOrder(ordered);
    }

    private static void ApplyOrder(List<DataGridColumn> ordered)
    {
        for (int i = 0; i < ordered.Count; i++)
            if (ordered[i].DisplayIndex != i) ordered[i].DisplayIndex = i;
    }

    /// <summary>(Re)creates the table columns for the player's own columns, then restores order and widths.</summary>
    private void BuildCustomColumns()
    {
        foreach (var old in ResultsGrid.Columns.Where(c => c.Tag is CustomColumn).ToList())
        {
            ResultsGrid.Columns.Remove(old);
            _fitted.Remove(old);
            _textValues.Remove(old);
            _listOptions.Remove(old);

        }
        foreach (var def in Vm.CustomColumns)
        {
            var col = def.IsCheck ? CheckColumn(def) : def.IsList ? Aligned(ListColumn(def), def) : TextColumn(def);
            WatchWidth(col);
            ResultsGrid.Columns.Add(col);
        }
        ApplyColumnOrder(Vm.Settings.ColumnOrder);
        FitColumns();
        UpdateColumns();
    }

    private static System.Collections.IComparer SortBy(Func<RowViewModel, string> value) =>
        Comparer<object>.Create((a, b) => string.Compare(a is RowViewModel x ? value(x) : "", b is RowViewModel y ? value(y) : "",
            StringComparison.CurrentCultureIgnoreCase));

    /// <summary>Text the player edits in the table: double-click (or F2) on the cell, Enter to save, Escape to
    /// discard (like Excel). Used for Tags and the player's own text columns.</summary>
    private DataGridTemplateColumn EditableTextColumn(string header, string path, Func<RowViewModel, string> value,
        double maxWidth, object? tag = null, string? shownPath = null)
    {
        var col = new DataGridTemplateColumn
        {
            Header = header, Tag = tag, Width = DataGridLength.Auto, MaxWidth = maxWidth, IsReadOnly = false, CanUserSort = true,
            CustomSortComparer = SortBy(value),
            CellTemplate = new FuncDataTemplate<RowViewModel>((_, _) => new TextBlock
            {
                [!TextBlock.TextProperty] = new Binding(shownPath ?? path),   // shown (and sorted) form; the edit box has the stored one
                Margin = new Thickness(CellPad, 4), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
                TextAlignment = tag is CustomColumn d && _centredIds.Contains(d.Id) ? TextAlignment.Center : TextAlignment.Left,
            }),
            CellEditingTemplate = new FuncDataTemplate<RowViewModel>((_, _) =>
            {
                var box = new TextBox
                {
                    // Saved when the box closes (Enter, clicking elsewhere); Escape puts the old text back first.
                    [!TextBox.TextProperty] = new Binding(path) { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus },
                    Margin = new Thickness(2), MinHeight = 0, Padding = new Thickness(CellPad - 2, 2), VerticalAlignment = VerticalAlignment.Center,
                };
                string original = "";
                box.AttachedToVisualTree += (_, _) => { original = box.Text ?? ""; box.Focus(); box.SelectAll(); };
                box.AddHandler(KeyDownEvent, (_, k) => { if (k.Key == Key.Escape) box.Text = original; }, RoutingStrategies.Tunnel);
                return box;
            }),
        };
        col.CellStyleClasses.Add("left");
        _textValues[col] = value;
        return col;
    }

    private readonly Dictionary<DataGridColumn, Func<RowViewModel, string>> _textValues = [];

    private DataGridTemplateColumn TextColumn(CustomColumn def) =>
        Aligned(EditableTextColumn(def.Name, $"Custom[{def.Id}]", r => r.Custom[def.Id], 240, def), def);

    private DataGridTemplateColumn Aligned(DataGridTemplateColumn col, CustomColumn def)
    {
        col.CellStyleClasses.Clear();
        col.CellStyleClasses.Add(_centredIds.Contains(def.Id) ? "center" : "left");
        return col;
    }

    /// <summary>Tags become editable in the table too (the XAML column is swapped for an editable one).</summary>
    private void MakeTagsEditable()
    {
        var old = ResultsGrid.Columns.First(c => Equals(c.Header, "Tags"));
        int i = ResultsGrid.Columns.IndexOf(old);
        ResultsGrid.Columns.RemoveAt(i);
        ResultsGrid.Columns.Insert(i, EditableTextColumn("Tags", nameof(RowViewModel.Tags), r => r.TagsShown, old.MaxWidth,
            shownPath: nameof(RowViewModel.TagsShown)));
    }

    /// <summary>A list: double-click the cell (or Alt+Down / F2 on it, like Excel) for a menu of its choices; picking one sets it.
    /// Not the grid's edit mode: a dropdown's popup takes the focus, and the grid ended the edit (closing the dropdown)
    /// before the choice arrived (R35). Sorted by the order of the choices (empty last).</summary>
    private DataGridTemplateColumn ListColumn(CustomColumn def)
    {
        string path = $"Custom[{def.Id}]";
        int Rank(RowViewModel r)
        {
            var v = r.Custom[def.Id];
            if (v.Length == 0) return int.MaxValue;
            int i = def.Options?.IndexOf(v) ?? -1;
            return i < 0 ? int.MaxValue - 1 : i;
        }
        var col = new DataGridTemplateColumn
        {
            Header = def.Name, Tag = def, Width = DataGridLength.Auto, MaxWidth = 240, IsReadOnly = true, CanUserSort = true,
            CustomSortComparer = Comparer<object>.Create((a, b) =>
                a is RowViewModel x && b is RowViewModel y ? Rank(x).CompareTo(Rank(y)) is var c && c != 0 ? c
                    : string.Compare(x.Custom[def.Id], y.Custom[def.Id], StringComparison.CurrentCultureIgnoreCase) : 0),
            CellTemplate = new FuncDataTemplate<RowViewModel>((_, _) =>
            {
                var text = new TextBlock
                {
                    [!TextBlock.TextProperty] = new Binding(path),
                    Margin = new Thickness(CellPad, 4), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center,
                    TextAlignment = _centredIds.Contains(def.Id) ? TextAlignment.Center : TextAlignment.Left,
                };
                var area = new Border { Background = Brushes.Transparent, Child = text };
                area.DoubleTapped += (_, e) =>
                {
                    if (area.DataContext is RowViewModel row) { ShowListMenu(def, row, area); e.Handled = true; }
                };
                return area;
            }),
        };
        col.CellStyleClasses.Add("left");
        _textValues[col] = r => r.Custom[def.Id];
        _listOptions[col] = def.Options ?? [];
        return col;
    }

    /// <summary>Refits widths and alignment shortly after values were edited (several edits → one refit).</summary>
    private void RefitSoon()
    {
        // Only the columns the player types in can have changed: the others aren't measured again.
        _refit ??= new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => { _refit!.Stop(); FitColumns(editedOnly: true); });
        _refit.Stop();
        _refit.Start();
    }
    private DispatcherTimer? _refit;

    private void OnGridKey(object? sender, KeyEventArgs e)
    {
        if (ResultsGrid.CurrentColumn is not { } col) return;
        if (e.KeyModifiers == KeyModifiers.Control && e.Key is Key.C or Key.V)
        {
            if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox) return;   // typing in a cell
            if (e.Key == Key.C) CopyCells(col); else _ = PasteCellsAsync(col);
            e.Handled = true;
            return;
        }
        bool altDown = e.Key == Key.Down && e.KeyModifiers == KeyModifiers.Alt;   // Excel's "open the list"
        if (e.KeyModifiers != KeyModifiers.None && !altDown) return;
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox) return;   // typing in a cell
        var rows = ResultsGrid.SelectedItems.OfType<RowViewModel>().ToList();
        if (rows.Count == 0) return;
        if (e.Key is Key.Delete or Key.Back)
        {
            Action<RowViewModel>? clear = col.Tag switch
            {
                CustomColumn def => r => r.Custom[def.Id] = "",
                _ when Equals(col.Header, "Tags") => r => r.Tags = "",
                _ => null,
            };
            if (clear is null) return;
            Vm.AsOneStep($"{col.Header} on {rows.Count} chart(s)", () => { foreach (var r in rows) clear(r); });
            e.Handled = true;
        }
        else if (e.Key == Key.Space && col.Tag is CustomColumn { IsCheck: true } tick)
        {
            // Space ticks (or unticks, if the first is ticked) every selected row.
            bool on = !rows[0].Checks[tick.Id];
            Vm.AsOneStep($"{tick.Name} on {rows.Count} chart(s)", () => { foreach (var r in rows) r.Checks[tick.Id] = on; });
            e.Handled = true;
        }
        else if ((altDown || e.Key == Key.F2) && col.Tag is CustomColumn { IsList: true } list && ResultsGrid.SelectedItem is RowViewModel row)
        {
            var dgRow = ResultsGrid.GetVisualDescendants().OfType<DataGridRow>().FirstOrDefault(x => x.DataContext == row);
            if (dgRow != null && col.GetCellContent(dgRow) is Control anchor) ShowListMenu(list, row, anchor);
            e.Handled = true;
        }
    }

    // ---- Ctrl+C / Ctrl+V on cells, like Excel (R45) ----

    /// <summary>The selected rows in the order the table shows them.</summary>
    private List<RowViewModel> SelectedInOrder()
    {
        var selected = ResultsGrid.SelectedItems.OfType<RowViewModel>().ToHashSet();
        return ResultsGrid.CollectionView?.Cast<RowViewModel>().Where(selected.Contains).ToList() ?? [.. selected];
    }

    private ExportColumn? ValueOf(DataGridColumn col) => ExportColumns(all: true).GetValueOrDefault(col);

    /// <summary>Ctrl+C: the current column's value of every selected row, one per line.</summary>
    private async void CopyCells(DataGridColumn col)
    {
        var rows = SelectedInOrder();
        if (rows.Count == 0 || ValueOf(col) is not { } value || Clipboard is not { } cb) return;
        try
        {
            await cb.SetTextAsync(string.Join(Environment.NewLine, rows.Select(r => Vm.CellText(r, value))));
            Vm.Status = rows.Count == 1 ? $"Copied {col.Header}." : $"Copied {col.Header} from {rows.Count} rows.";
        }
        catch (Exception ex) { Vm.ShowError($"Couldn't copy: {ex.Message}"); }
    }

    /// <summary>Ctrl+V into Tags, Mastery (typed masteries, R66) or one of your own columns: one copied value goes into
    /// every selected row; several lines go row by row (when as many rows are selected as lines were copied). One undo step.</summary>
    private async Task PasteCellsAsync(DataGridColumn col)
    {
        Action<RowViewModel, string>? set = col.Tag switch
        {
            CustomColumn { IsCheck: true } tick => (r, v) => { if (MainViewModel.TryParseTick(v, out bool on)) r.Checks[tick.Id] = on; },
            CustomColumn def => (r, v) => r.Custom[def.Id] = v.Trim(),
            _ when Equals(col.Header, "Tags") => (r, v) => r.Tags = string.Join(", ", UserData.Parse(v)),
            _ when Equals(col.Header, "Mastery") => (r, v) => { if (MainViewModel.TryParseMastery(v, out var m)) Vm.SetMastery(r, m); },
            _ => null,
        };
        var rows = SelectedInOrder();
        if (rows.Count == 0) return;
        if (set is null) { Vm.Status = $"Can't paste into {col.Header} (only Tags, Mastery, and custom columns support pasting)."; return; }
        try
        {
            if (Clipboard is not { } cb || await cb.TryGetTextAsync() is not { } text) return;
            // Excel ends a copy with one line break; only that one goes (R66: an empty last value was lost too).
            string norm = text.Replace("\r\n", "\n");
            if (norm.EndsWith('\n')) norm = norm[..^1];
            var lines = norm.Split('\n');
            if (Equals(col.Header, "Mastery") && lines.FirstOrDefault(l => !MainViewModel.TryParseMastery(l, out _)) is { } bad)
            {
                Vm.ShowError($"\"{bad.Trim()}\" isn't a valid mastery. Paste numbers from 0 to 100 (e.g. 99.5), or leave blank to use the game's score.");
                return;
            }
            if (col.Tag is CustomColumn { IsCheck: true } && lines.FirstOrDefault(l => !MainViewModel.TryParseTick(l, out _)) is { } odd)
            {
                Vm.ShowError($"\"{odd.Trim()}\" isn't a tick. Paste TRUE or FALSE, 1 or 0, ✓, or leave blank to untick.");
                return;
            }
            if (lines.Length > 1 && lines.Length != rows.Count)
            {
                Vm.Status = $"Copied {lines.Length} values, but {rows.Count} row(s) are selected. Select {lines.Length} rows, or copy a single value.";
                return;
            }
            Vm.AsOneStep($"pasting {col.Header} into {rows.Count} chart(s)", () =>
            {
                for (int i = 0; i < rows.Count; i++) set(rows[i], lines.Length == 1 ? lines[0] : lines[i]);
            });
            Vm.Status = $"Pasted into {col.Header} for {rows.Count} row(s). Press Ctrl+Z to undo.";
        }
        catch (Exception ex) { Vm.ShowError($"Couldn't paste: {ex.Message}"); }
    }

    // ---- Tag filter ----

    private Window? _tagDialog;   // the open Tags window (one at a time; tests)

    /// <summary>The Tags… button: a window like Columns… with every tag in use, in alphabetical order, with a box to
    /// find one (R45: a menu gets unwieldy with many tags). Ticking filters the table at once: rows with any ticked tag.</summary>
    private void OnTagFilter(object? sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton button) button.IsChecked = Vm.HasTagFilter;   // the click toggled it; it shows whether a filter is on
        if (_tagDialog != null) { _tagDialog.Activate(); return; }
        var vm = Vm;
        var counts = vm.TagCounts;
        var tags = counts.Keys.Concat(vm.TagFilter).Where(t => t != RowViewModel.NoTags).Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        // First entry: charts without any tag (R50); deleted charts count only while they are shown.
        int untagged = vm.AllRows.Count(r => (!r.Entry.Deleted || vm.ShowDeleted) && UserData.Parse(r.Tags).Count == 0);
        if (tags.Count > 0) { tags.Insert(0, RowViewModel.NoTags); counts = new(counts, StringComparer.OrdinalIgnoreCase) { [RowViewModel.NoTags] = untagged }; }
        var dialog = new Window
        {
            Title = "Tags", Width = 660, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Background, Icon = Icon,
        };
        var chosen = vm.TagFilter.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var boxes = new List<CheckBox>();
        var list = new WrapPanel { Orientation = Orientation.Horizontal };
        var summary = new TextBlock { Opacity = 0.75, VerticalAlignment = VerticalAlignment.Center };
        void Summarize() => summary.Text = vm.HasTagFilter
            ? $"{vm.Rows.Count} chart(s) shown with: {string.Join(", ", vm.TagFilter)}"
            : tags.Count == 0 ? "" : $"{tags.Count - 1} tag(s). Tick tags to show charts with any of them.";
        bool filling = false;
        foreach (var tag in tags)
        {
            var box = new CheckBox
            {
                Content = $"{tag}  ({counts.GetValueOrDefault(tag)})", Tag = tag, IsChecked = chosen.Contains(tag),
                Width = 200, Margin = new Thickness(0, 2),
                FontStyle = tag == RowViewModel.NoTags ? FontStyle.Italic : FontStyle.Normal,
            };
            box.IsCheckedChanged += (_, _) =>
            {
                if (filling) return;
                vm.SetTagFilter(boxes.Where(b => b.IsChecked == true).Select(b => (string)b.Tag!));
                Summarize();
            };
            boxes.Add(box);
            list.Children.Add(box);
        }
        var find = new TextBox { PlaceholderText = "Search tags…", Width = 240, HorizontalAlignment = HorizontalAlignment.Left };
        find.TextChanged += (_, _) =>
        {
            string t = find.Text?.Trim() ?? "";
            foreach (var b in boxes) b.IsVisible = t.Length == 0 || ((string)b.Tag!).Contains(t, StringComparison.CurrentCultureIgnoreCase);
        };
        var clear = new Button { Content = "Untick all" };
        clear.Click += (_, _) =>
        {
            filling = true;
            foreach (var b in boxes) b.IsChecked = false;
            filling = false;
            vm.SetTagFilter([]);
            Summarize();
        };
        var close = new Button { Content = "Close", IsDefault = true, IsCancel = true };
        close.Click += (_, _) => dialog.Close();
        Summarize();
        var bottom = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(clear);
        buttons.Children.Add(close);
        DockPanel.SetDock(buttons, Dock.Right);
        bottom.Children.Add(buttons);
        bottom.Children.Add(summary);
        var content = new StackPanel { Margin = new Thickness(16), Spacing = 10 };
        if (tags.Count == 0)
            content.Children.Add(new TextBlock { Text = "No tags yet. Add tags in the Tags column or the detail panel, separated by commas (e.g. \"live, practice\").", TextWrapping = TextWrapping.Wrap });
        else
        {
            content.Children.Add(find);
            content.Children.Add(new ScrollViewer { MaxHeight = 420, Content = list });
        }
        content.Children.Add(bottom);
        dialog.Content = content;
        dialog.Closed += (_, _) => { _tagDialog = null; TagFilterButton.IsChecked = vm.HasTagFilter; };
        _tagDialog = dialog;
        dialog.Show(this);
        if (tags.Count > 0) find.Focus();
    }

    /// <summary>The choices of a list column as a menu at the cell; the current one is ticked, the blank one clears.</summary>
    private void ShowListMenu(CustomColumn def, RowViewModel row, Control anchor)
    {
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        string current = row.Custom[def.Id];
        // The empty entry clears the cell; it is a blank line (a "-" header is drawn as a separator, R37/R38).
        foreach (var choice in ListChoices(def, current))
        {
            var item = new MenuItem { Header = choice.Length == 0 ? new TextBlock { Text = " " } : choice };
            if (choice == current)
                item.Icon = new Avalonia.Controls.Shapes.Path { Data = Glyphs.Check, Fill = Brushes.White, Width = 12, Height = 12, Stretch = Stretch.Uniform };
            item.Click += (_, _) => row.Custom[def.Id] = choice;
            menu.Items.Add(item);
        }
        _listMenu = menu;
        menu.ShowAt(anchor);
    }
    private MenuFlyout? _listMenu;   // the open list menu (tests)

    private readonly Dictionary<DataGridColumn, List<string>> _listOptions = [];

    /// <summary>A list's dropdown items: empty (clears it), the choices, and the current value if it is no longer one
    /// of them (so opening the dropdown never loses it).</summary>
    public static List<string> ListChoices(CustomColumn def, string? current)
    {
        var items = new List<string> { "" };
        items.AddRange(def.Options ?? []);
        if (!string.IsNullOrEmpty(current) && !items.Contains(current)) items.Add(current);
        return items;
    }

    /// <summary>A tick: click the box in the table.</summary>
    private static DataGridTemplateColumn CheckColumn(CustomColumn def)
    {
        var col = new DataGridTemplateColumn
        {
            Header = def.Name, Tag = def, Width = DataGridLength.Auto, IsReadOnly = true, CanUserSort = true,
            CustomSortComparer = SortBy(r => r.Custom[def.Id]),
            // The whole cell is the click target (the box alone is small): a click beside the box toggles it too.
            // The CheckBox handles clicks on itself, so the cell only sees the others.
            CellTemplate = new FuncDataTemplate<RowViewModel>((_, _) =>
            {
                var box = new CheckBox
                {
                    [!ToggleButton.IsCheckedProperty] = new Binding($"Checks[{def.Id}]") { Mode = BindingMode.TwoWay },
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    MinWidth = 0, MinHeight = 0, Padding = new Thickness(0), Margin = new Thickness(0),
                };
                var area = new Border { Background = Brushes.Transparent, Child = box };
                area.PointerReleased += (_, e) =>
                {
                    if (e.InitialPressMouseButton != MouseButton.Left || !area.IsPointerOver) return;
                    box.IsChecked = box.IsChecked != true;
                    e.Handled = true;
                };
                return area;
            }),
        };
        col.CellStyleClasses.Add("center");
        return col;
    }

    /// <summary>The table's shown columns in its order, for the export.</summary>
    private List<ExportColumn> ExportColumns() =>
        ResultsGrid.Columns.Where(c => c.IsVisible).OrderBy(c => c.DisplayIndex).Select(c => ExportColumns(all: true).GetValueOrDefault(c))
            .OfType<ExportColumn>().ToList();

    /// <summary>What each table column exports (and copies).</summary>
    private Dictionary<DataGridColumn, ExportColumn> ExportColumns(bool all)
    {
        var result = new Dictionary<DataGridColumn, ExportColumn>();
        foreach (var col in ResultsGrid.Columns.Where(c => all || c.IsVisible))
        {
            if (col.Tag is CustomColumn def)
            {
                string id = def.Id;
                // Ticks are TRUE/FALSE (Excel checkboxes, R50); text and lists are aligned as in the table.
                result[col] = def.IsCheck
                    ? new ExportColumn(def.Name, x => x.Custom?.GetValueOrDefault(id) == "1", Tick: true)
                    : new ExportColumn(def.Name, x => x.Custom?.GetValueOrDefault(id) is { Length: > 0 } v ? v : null,
                        Left: IsLeft(def.Name), MaxWidth: 30);
            }
            else if (col.Header is string h && ResultExporter.Column(h) is { } c) result[col] = c;
        }
        return result;
    }

    /// <summary>Saves which column the table is sorted by now (the one just clicked) and its direction.</summary>
    private void SaveSort(DataGridColumn clicked)
    {
        if (_restoringSort || clicked.Header is not string h) return;
        var sorts = ResultsGrid.CollectionView?.SortDescriptions;
        // The clicked column's own description: by its comparer (template columns) or its property path.
        var mine = sorts?.FirstOrDefault(d => d is Avalonia.Collections.DataGridComparerSortDescription c
                ? clicked.CustomSortComparer != null && ReferenceEquals(c.SourceComparer, clicked.CustomSortComparer)
                : d.HasPropertyPath && d.PropertyPath == clicked.SortMemberPath)
            ?? (sorts is { Count: 1 } ? sorts[0] : null);
        string? column = mine is null ? null : h;
        bool descending = mine?.Direction == System.ComponentModel.ListSortDirection.Descending;
        if (Vm.Settings.SortColumn == column && Vm.Settings.SortDescending == descending) return;
        Vm.Settings.SortColumn = column;
        Vm.Settings.SortDescending = descending;
        Vm.Settings.Save();
    }

    private bool _restoringSort;

    /// <summary>Sorts the table as it was when the app was closed (a column that no longer exists is ignored).</summary>
    private void RestoreSort()
    {
        if (Vm.Settings.SortColumn is not { } h || ResultsGrid.Columns.FirstOrDefault(c => Equals(c.Header, h) && c.CanUserSort) is not { } col)
            return;
        _restoringSort = true;
        try { col.Sort(Vm.Settings.SortDescending ? System.ComponentModel.ListSortDirection.Descending : System.ComponentModel.ListSortDirection.Ascending); }
        catch (Exception) { /* an unsortable column: leave the table as it is */ }
        finally { _restoringSort = false; }
    }

    private void SaveColumnOrder()
    {
        var order = ResultsGrid.Columns.OrderBy(c => c.DisplayIndex).Select(c => c.Header as string).OfType<string>().ToList();
        var defaults = DefaultOrder().Select(c => c.Header as string).OfType<string>();
        Vm.Settings.ColumnOrder = order.SequenceEqual(defaults) ? [] : order;
        Vm.Settings.Save();
    }

    private void ResetColumnOrder()
    {
        ApplyOrder(DefaultOrder());
        Vm.Settings.ColumnOrder = [];
        Vm.Settings.Save();
    }

    /// <summary>Header text aligned like its column (headers are created by the grid, so this is applied to them).</summary>
    private void AlignHeaders()
    {
        // The headers sit together in one panel: look there, not through every cell of the table (this runs at every
        // layout pass, e.g. for each step of scrolling).
        if (_headerPanel is null || !_headerPanel.IsAttachedToVisualTree())
            // The first header in the tree is the empty top-left corner header, which sits in another panel (R49: all
            // headers had stopped being aligned): take the panel of a real column header.
            _headerPanel = ResultsGrid.GetVisualDescendants().OfType<DataGridColumnHeader>()
                .FirstOrDefault(h => h.Content is string)?.GetVisualParent();
        if (_headerPanel is null) return;
        foreach (var header in _headerPanel.GetVisualChildren().OfType<DataGridColumnHeader>())
        {
            if (header.Content is not string h) continue;
            var a = IsLeft(h) ? HorizontalAlignment.Left : HorizontalAlignment.Center;
            if (header.HorizontalContentAlignment != a) header.HorizontalContentAlignment = a;
            header.Classes.Set("centerHeader", a == HorizontalAlignment.Center);
        }
    }

    private Visual? _headerPanel;

    /// <summary>Fits every column to the longest value in the library (and its header).</summary>
    private void FitColumns(bool resetWidths = false, bool editedOnly = false)
    {
        _fitting = true;
        try { FitColumnsCore(resetWidths, editedOnly); }
        finally { _fitting = false; }
    }

    private void FitColumnsCore(bool resetWidths, bool editedOnly)
    {
        var rows = Vm.AllRows;
        var family = ResultsGrid.FontFamily;
        double size = ResultsGrid.FontSize;
        double Measure(string text, double fontSize, FontWeight weight) =>
            text.Length == 0 ? 0 : new TextLayout(text, new Typeface(family, FontStyle.Normal, weight), fontSize, null).Width;

        foreach (var col in ResultsGrid.Columns)
        {
            if (col.Header is not string h) continue;
            if (editedOnly && !_textValues.ContainsKey(col)) continue;   // Tags and the player's text/list columns
            double headerText = Measure(h, 13, FontWeight.Normal);
            double content = 0;
            if (col is DataGridTextColumn tc && tc.Binding?.GetType() is { } bt)
            {
                var path = bt.GetProperty("Path")?.GetValue(tc.Binding) as string;
                var format = bt.GetProperty("StringFormat")?.GetValue(tc.Binding) as string;
                var prop = path is null ? null : typeof(RowViewModel).GetProperty(path);
                if (prop != null)
                {
                    var weight = tc.FontWeight;
                    // Measure only the longest few strings: character count is a good enough pre-filter.
                    var texts = rows.Select(r => Format(prop.GetValue(r), format)).Distinct()
                        .OrderByDescending(t => t.Length).Take(25);
                    content = texts.Select(t => Measure(t, size, weight)).DefaultIfEmpty(0).Max();
                }
            }
            else if (h == "Path")
                content = 18 + 6 + rows.Select(r => r.Path).Distinct().Select(t => Measure(t, size, FontWeight.Normal)).DefaultIfEmpty(0).Max();
            else if (h == "Mastery")
                content = 2 * (10 + 4) + Measure("100.00%", size, FontWeight.Normal);   // warning or pencil icon + text
            else if (h == "EXP")
                content = rows.Select(r => r.Exp is { } x ? x.ToString("#,##0") : "").Distinct().OrderByDescending(t => t.Length).Take(10)
                    .Select(t => Measure(t, size, FontWeight.Normal)).DefaultIfEmpty(0).Max();
            else if (col.Tag is CustomColumn { IsCheck: true })
                content = 20;
            else if (_textValues.TryGetValue(col, out var text))
                content = rows.Select(text).Concat(_listOptions.GetValueOrDefault(col) ?? []).Distinct().OrderByDescending(t => t.Length).Take(25)
                    .Select(t => Measure(t, size, FontWeight.Normal)).DefaultIfEmpty(0).Max();

            // Own text/list columns whose values all fit within the header are centred (see IsLeft).
            if (col.Tag is CustomColumn { IsCheck: false } own)
            {
                bool shortOnes = content <= headerText + SortIconRoom;
                if (shortOnes != _centredIds.Contains(own.Id))
                {
                    if (shortOnes) _centredIds.Add(own.Id); else _centredIds.Remove(own.Id);
                    if (!_rebuildPending)
                    {
                        _rebuildPending = true;
                        Dispatcher.UIThread.Post(() => { _rebuildPending = false; BuildCustomColumns(); });
                    }
                }
            }
            // Room for the sort arrow; centred headers a little more, so text + arrow sit centred with some air.
            double header = headerText + (IsLeft(h) ? SortIconRoom : SortIconRoom + 5);

            // + a few px: text renders a little wider on Windows than measured here (a date wrapped by one digit).
            double width = Math.Ceiling(Math.Max(header, content) + 2 * CellPad + 4);
            if (!double.IsInfinity(col.MaxWidth)) width = Math.Min(width, col.MaxWidth);
            _fitted[col] = width;
            col.MinWidth = width;
            // A width the user dragged to is kept (never narrower than the content); otherwise the fitted one.
            if (Vm.Settings.ColumnWidths.TryGetValue(h, out var saved)) col.Width = new DataGridLength(Math.Max(saved, width));
            else if (resetWidths || col.Width.IsAuto || col.Width.Value < width) col.Width = new DataGridLength(width);
        }
    }

    // ---- Widths the user drags columns to are remembered (settings.json ColumnWidths) ----

    private bool _fitting;
    private DispatcherTimer? _widthSave;

    /// <summary>Watches a column for the user resizing it (changes made by the fitting code are ignored).</summary>
    private void WatchWidth(DataGridColumn col)
    {
        col.PropertyChanged += (_, e) =>
        {
            if (e.Property != DataGridColumn.WidthProperty || _fitting || col.Header is not string h) return;
            if (e.GetNewValue<DataGridLength>() is not { IsAbsolute: true } w) return;
            var old = e.GetOldValue<DataGridLength>();
            if (old.IsAbsolute && Math.Abs(old.Value - w.Value) < 0.5) return;   // the grid refreshing its display value
            Vm.Settings.ColumnWidths[h] = Math.Round(w.Value);
            _widthSave ??= new DispatcherTimer(TimeSpan.FromMilliseconds(600), DispatcherPriority.Background, (_, _) =>
            {
                _widthSave!.Stop();
                Vm.Settings.Save();
            });
            _widthSave.Stop();
            _widthSave.Start();
        };
    }

    /// <summary>All columns back to their fitted widths.</summary>
    private void ResetColumnWidths()
    {
        Vm.Settings.ColumnWidths.Clear();
        Vm.Settings.Save();
        FitColumns(resetWidths: true);
    }

    private static string Format(object? value, string? format) => value switch
    {
        null => "",
        _ when format is { Length: > 0 } => string.Format(CultureInfo.CurrentCulture, format, value),
        _ => Convert.ToString(value, CultureInfo.CurrentCulture) ?? "",
    };

    private void OnHeaderDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is not Visual v) return;
        var header = v as DataGridColumnHeader ?? v.FindAncestorOfType<DataGridColumnHeader>();
        if (header?.Content is not string h) return;
        double x = e.GetPosition(header).X;
        var visible = ResultsGrid.Columns.Where(c => c.IsVisible).OrderBy(c => c.DisplayIndex).ToList();
        int i = visible.FindIndex(c => Equals(c.Header, h));
        if (i < 0) return;
        DataGridColumn? col = x >= header.Bounds.Width - 8 ? visible[i] : x <= 8 && i > 0 ? visible[i - 1] : null;
        if (col != null && _fitted.TryGetValue(col, out var w))
        {
            _fitting = true;
            col.Width = new DataGridLength(w);
            _fitting = false;
            if (col.Header is string name && Vm.Settings.ColumnWidths.Remove(name)) Vm.Settings.Save();
            e.Handled = true;
        }
    }
}
