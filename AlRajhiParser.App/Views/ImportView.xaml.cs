using System.Windows;
using System.Windows.Controls;
using AlRajhiParser.App.ViewModels;

namespace AlRajhiParser.App.Views;

/// <summary>
/// The import page's only code: turning a drop into a list of paths. Everything the drop means — which
/// files count, what happens to a folder — belongs to <see cref="ImportViewModel"/>.
/// </summary>
public partial class ImportView : UserControl
{
    public ImportView()
    {
        InitializeComponent();
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = HasDroppableData(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (DataContext is not ImportViewModel import || !HasDroppableData(e.Data))
        {
            return;
        }

        import.AddPaths((string[])e.Data.GetData(DataFormats.FileDrop));
        e.Handled = true;
    }

    private static bool HasDroppableData(IDataObject? data)
        => data?.GetDataPresent(DataFormats.FileDrop) == true;
}
