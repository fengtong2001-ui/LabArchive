using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LabArchive.DeskSpike;

public sealed partial class EditorOverlay : UserControl
{
    private Paper? _paper;

    internal event Action? Closed;

    public EditorOverlay() => InitializeComponent();

    internal void Open(Paper paper)
    {
        _paper = paper;
        PaperTitle.Text = paper.Title;
        PaperText.Text = paper.Text;
        Visibility = Visibility.Visible;
        PaperText.Focus(FocusState.Programmatic);
        PaperText.Select(PaperText.Text.Length, 0);
    }

    private void SaveClicked(object sender, RoutedEventArgs args)
    {
        if (_paper is not null)
        {
            _paper.Text = PaperText.Text;
        }

        Close();
    }

    private void CancelClicked(object sender, RoutedEventArgs args) => Close();

    private void Close()
    {
        _paper = null;
        Visibility = Visibility.Collapsed;
        Closed?.Invoke();
    }
}
