using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using RsDiff.Core.Library;

namespace RsDiff.App.Views;

/// <summary>Columns…: a checkbox per column (hidden columns are remembered), Reset order, and the player's own
/// columns: add a tick or text column, rename it, remove it (with its values).</summary>
public partial class MainWindow
{
    private async void OnColumns(object? sender, RoutedEventArgs e)
    {
        var vm = Vm;
        var dialog = new Window
        {
            Title = "Columns", Width = 640, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Background, Icon = Icon,
        };
        var boxes = new List<CheckBox>();
        var showPanel = new WrapPanel { Orientation = Orientation.Horizontal };
        var ownPanel = new StackPanel { Spacing = 6 };
        var error = new TextBlock { Foreground = new SolidColorBrush(Color.Parse("#F05050")), FontSize = 12, IsVisible = false, TextWrapping = TextWrapping.Wrap };

        void ShowError(string? text) { error.Text = text; error.IsVisible = text != null; }

        // A name must be new: not empty and not the name of another column (built-in or own).
        string? Check(string name, CustomColumn? self)
        {
            name = name.Trim();
            if (name.Length == 0) return "Enter a column name.";
            bool taken = ResultsGrid.Columns.Any(c => c.Tag != self && c.Header is string h && h.Equals(name, StringComparison.OrdinalIgnoreCase));
            return taken ? $"A column named \"{name}\" already exists." : null;
        }

        // "a, b, c" → distinct choices in that order.
        static List<string> Choices(string? text) =>
            (text ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        void Fill()
        {
            // Show/hide checkboxes, in the table's order.
            boxes.Clear();
            showPanel.Children.Clear();
            foreach (var col in ResultsGrid.Columns.OrderBy(c => c.DisplayIndex))
            {
                if (col.Header is not string h) continue;
                var box = new CheckBox { Content = h, IsChecked = !vm.Settings.HiddenColumns.Contains(h), Width = 160, Margin = new Thickness(0, 2) };
                box.IsCheckedChanged += (_, _) =>
                {
                    vm.Settings.HiddenColumns.Remove(h);
                    if (box.IsChecked != true) vm.Settings.HiddenColumns.Add(h);
                    vm.Settings.Save();
                    UpdateColumns();
                };
                boxes.Add(box);
                showPanel.Children.Add(box);
            }

            // The player's own columns: name (edit to rename), kind, Remove.
            ownPanel.Children.Clear();
            foreach (var def in vm.CustomColumns.ToList())
            {
                var name = new TextBox { Text = def.Name, Width = 200 };
                void Rename()
                {
                    if (name.Text?.Trim() == def.Name) return;
                    if (Check(name.Text ?? "", def) is { } problem) { ShowError(problem); name.Text = def.Name; return; }
                    ShowError(null);
                    vm.RenameCustomColumn(def, name.Text!);
                    Fill();
                }
                name.LostFocus += (_, _) => Rename();
                name.KeyDown += (_, k) => { if (k.Key == Key.Enter) { Rename(); k.Handled = true; } };
                var remove = new Button { Content = "Remove" };
                ToolTip.SetTip(remove, "Removes this column and all its saved values.");
                remove.Click += (_, _) =>
                {
                    // Two clicks: the values are lost with the column.
                    if (remove.Tag is not true) { remove.Tag = true; remove.Content = "Sure? Click again"; return; }
                    vm.RemoveCustomColumn(def);
                    Fill();
                };
                var row = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 8,
                    Children =
                    {
                        name,
                        new TextBlock { Text = def.IsCheck ? "Tick ✓" : def.IsList ? "List" : "Text", Width = 50, VerticalAlignment = VerticalAlignment.Center, Classes = { "muted" } },
                    },
                };
                if (def.IsList)
                {
                    // The list's choices, editable here (comma-separated; values already chosen are kept).
                    var options = new TextBox { Text = string.Join(", ", def.Options!), Width = 220, PlaceholderText = "Choices, separated by commas" };
                    ToolTip.SetTip(options, "Dropdown choices in display and sort order. Existing chart values are kept.");
                    void SaveOptions()
                    {
                        var list = Choices(options.Text);
                        if (list.Count == 0) { ShowError("A list needs at least one choice."); options.Text = string.Join(", ", def.Options!); return; }
                        ShowError(null);
                        if (!list.SequenceEqual(def.Options!)) vm.SetListOptions(def, list);
                        options.Text = string.Join(", ", list);
                    }
                    options.LostFocus += (_, _) => SaveOptions();
                    options.KeyDown += (_, k) => { if (k.Key == Key.Enter) { SaveOptions(); k.Handled = true; } };
                    row.Children.Add(options);
                }
                row.Children.Add(remove);
                ownPanel.Children.Add(row);
            }
            if (vm.CustomColumns.Count == 0)
                ownPanel.Children.Add(new TextBlock { Text = "None yet.", Classes = { "muted" } });
        }

        // Add a column.
        var newName = new TextBox { Width = 200, PlaceholderText = "New column name" };
        var kind = new ComboBox { Width = 90, ItemsSource = new[] { "Tick ✓", "Text", "List" }, SelectedIndex = 0 };
        var newOptions = new TextBox { Width = 200, PlaceholderText = "Choices, separated by commas", IsVisible = false };
        kind.SelectionChanged += (_, _) => newOptions.IsVisible = kind.SelectedIndex == 2;
        var add = new Button { Content = "Add" };
        void Add()
        {
            if (Check(newName.Text ?? "", null) is { } problem) { ShowError(problem); return; }
            List<string>? options = null;
            if (kind.SelectedIndex == 2)
            {
                options = Choices(newOptions.Text);
                if (options.Count == 0) { ShowError("Enter the list choices, separated by commas (e.g. Easy, Medium, Hard)."); return; }
            }
            ShowError(null);
            vm.AddCustomColumn(newName.Text!, isCheck: kind.SelectedIndex == 0, options);
            newName.Text = "";
            newOptions.Text = "";
            Fill();
        }
        add.Click += (_, _) => Add();
        newName.KeyDown += (_, k) => { if (k.Key == Key.Enter) { Add(); k.Handled = true; } };
        newOptions.KeyDown += (_, k) => { if (k.Key == Key.Enter) { Add(); k.Handled = true; } };

        var showAll = new Button { Content = "Show all" };
        showAll.Click += (_, _) => { foreach (var b in boxes) b.IsChecked = true; };
        var resetOrder = new Button { Content = "Reset order" };
        ToolTip.SetTip(resetOrder, "Restore the default column order (drag a header to reorder columns).");
        resetOrder.Click += (_, _) => { ResetColumnOrder(); Fill(); };
        var resetWidths = new Button { Content = "Reset widths" };
        ToolTip.SetTip(resetWidths, "Auto-fit all columns to their content (double-click a header border to fit one).");
        resetWidths.Click += (_, _) => ResetColumnWidths();
        var done = new Button { Content = "Done", Classes = { "accent" } };
        done.Click += (_, _) => dialog.Close();

        Fill();
        dialog.Content = new StackPanel
        {
            Margin = new Thickness(18), Spacing = 10,
            Children =
            {
                new TextBlock { Text = "Choose which columns to show. Empty columns are hidden automatically. Drag a column header to reorder.", Classes = { "muted" }, TextWrapping = TextWrapping.Wrap },
                showPanel,
                new TextBlock { Text = "YOUR COLUMNS", Classes = { "h2" } },
                new TextBlock { Text = "Click ticks in the table, double-click text cells (Enter saves, Esc cancels), and double-click or press Alt+Down for lists, or edit in the detail panel. Saved per chart; press Ctrl+Z to undo.", Classes = { "muted" }, FontSize = 12, TextWrapping = TextWrapping.Wrap },
                ownPanel,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { newName, kind, newOptions, add } },
                error,
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 0), Children = { resetWidths, resetOrder, showAll, done } },
            },
        };
        await dialog.ShowDialog(this);
    }
}
