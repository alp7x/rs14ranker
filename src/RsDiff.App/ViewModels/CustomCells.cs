using System.ComponentModel;
using RsDiff.Core.Library;

namespace RsDiff.App.ViewModels;

/// <summary>A row's values in the player's own columns, by column id ("Custom[id]" in bindings). Reading and writing
/// go through MainViewModel, which keeps them in userdata.json.</summary>
public sealed class CustomCells(Func<string, string?> get, Action<string, string?> set) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public string this[string id]
    {
        get => get(id) ?? "";
        set
        {
            if (this[id] == (value ?? "").Trim()) return;
            set(id, value);
        }
    }

    /// <summary>Tells bindings that some value changed (also used when the same chart is edited in another file).</summary>
    public void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
}

/// <summary>The same values seen as ticks ("Checks[id]"): ticked = "1".</summary>
public sealed class CheckCells : INotifyPropertyChanged
{
    private readonly CustomCells _cells;

    public CheckCells(CustomCells cells)
    {
        _cells = cells;
        _cells.PropertyChanged += (_, e) => PropertyChanged?.Invoke(this, e);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool this[string id]
    {
        get => _cells[id] == "1";
        set => _cells[id] = value ? "1" : "";
    }
}

/// <summary>One of the player's columns in the detail panel, for the selected row.</summary>
public sealed class CustomField : INotifyPropertyChanged
{
    private readonly CustomColumn column;
    private readonly CustomCells cells;

    public CustomField(CustomColumn column, CustomCells cells)
    {
        this.column = column;
        this.cells = cells;
        _options = Views.MainWindow.ListChoices(column, cells[column.Id]);
        // Changed elsewhere (table, undo, the same chart in another file): show it here too.
        _onChanged = (_, _) =>
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Checked)));
            // A new item list resets the dropdown's selection: replace it only when the choices really changed.
            var options = Views.MainWindow.ListChoices(column, cells[column.Id]);
            if (!options.SequenceEqual(_options))
            {
                _options = options;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Options)));   // before ListValue
            }
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ListValue)));
        };
        cells.PropertyChanged += _onChanged;
    }

    private readonly PropertyChangedEventHandler _onChanged;

    /// <summary>Stops listening to the row's values (the field is being replaced by a new one).</summary>
    public void Detach() => cells.PropertyChanged -= _onChanged;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name => column.Name;
    public bool IsCheck => column.IsCheck;
    public bool IsText => column.IsText;
    public bool IsList => column.IsList;
    /// <summary>A list column's choices, with an empty one first to clear it.</summary>
    public IReadOnlyList<string> Options => _options;
    private List<string> _options = [];

    public string Text
    {
        get => cells[column.Id];
        set { cells[column.Id] = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text))); }
    }

    /// <summary>The dropdown's value. Only a list column writes through it, and never "nothing": a dropdown that can't
    /// find a value among its items reports null, which used to erase ticks and text of the selected row (R34).</summary>
    public string? ListValue
    {
        get => cells[column.Id];
        set
        {
            if (!column.IsList || value is null) return;
            Text = value;
        }
    }

    public bool Checked
    {
        get => cells[column.Id] == "1";
        set { cells[column.Id] = value ? "1" : ""; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Checked))); }
    }
}
