using System.ComponentModel;
using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI.Text;

namespace LabArchive.App.Models;

/// <summary>
/// One cell of the table view. The value lives here rather than in the visual tree, so an edit
/// survives row virtualization: the grid only has to render what is on screen.
/// </summary>
public sealed class CellItem : INotifyPropertyChanged
{
    private string _value;
    private bool _readOnly = true;

    public CellItem(string address, string value, bool header = false)
    {
        Address = address;
        Original = value;
        _value = value;
        IsHeader = header;
    }

    public string Address { get; }
    public string Original { get; }
    public bool IsHeader { get; }

    /// <summary>Set for cells a save would refuse, such as formulas and error values.</summary>
    public bool Locked { get; init; }

    public bool Bold { get; init; }

    public Brush? Background { get; init; }

    public FontWeight Weight => Bold ? new FontWeight { Weight = 600 } : new FontWeight { Weight = 400 };

    public string Value
    {
        get => _value;
        set
        {
            if (_value == value) return;
            _value = value;
            Changed = !IsHeader && !string.Equals(_value, Original, StringComparison.Ordinal);
            OnPropertyChanged();
            OnPropertyChanged(nameof(Changed));
        }
    }

    public bool Changed { get; private set; }

    public bool ReadOnly
    {
        get => _readOnly;
        set
        {
            if (_readOnly == value) return;
            _readOnly = value;
            OnPropertyChanged();
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class RowItem
{
    public RowItem(int index, IReadOnlyList<CellItem> cells, bool header = false)
    {
        Index = index;
        Cells = cells;
        IsHeader = header;
    }

    public int Index { get; }
    public bool IsHeader { get; }
    public IReadOnlyList<CellItem> Cells { get; }
    public string Number => IsHeader ? "" : (Index + 1).ToString();
}
