using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using AlRajhiParser.App.Behaviors;

namespace AlRajhiParser.App.Controls;

/// <summary>
/// The search box and the "clear" link that sit above a filtered grid. Point <see cref="Target"/> at the
/// grid; the bar then drives the grid's search text and shows how many rows the filter left.
/// </summary>
public partial class GridFilterBar : UserControl
{
    public static readonly DependencyProperty TargetProperty = DependencyProperty.Register(
        nameof(Target),
        typeof(DataGrid),
        typeof(GridFilterBar),
        new PropertyMetadata(null, OnTargetChanged));

    private DataGrid? _bound;

    public GridFilterBar()
    {
        InitializeComponent();
    }

    public DataGrid? Target
    {
        get => (DataGrid?)GetValue(TargetProperty);
        set => SetValue(TargetProperty, value);
    }

    private static void OnTargetChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((GridFilterBar)d).Attach(e.NewValue as DataGrid);

    private void Attach(DataGrid? grid)
    {
        if (_bound is not null)
        {
            BindingOperations.ClearBinding(_bound, GridFilter.SearchTextProperty);
        }

        _bound = grid;

        if (grid is null)
        {
            CountText.ClearValue(TextBlock.TextProperty);
            return;
        }

        BindingOperations.SetBinding(
            grid,
            GridFilter.SearchTextProperty,
            new Binding(nameof(TextBox.Text))
            {
                Source = SearchBox,
                Mode = BindingMode.OneWay,
            });

        BindingOperations.SetBinding(
            CountText,
            TextBlock.TextProperty,
            new Binding
            {
                Source = grid,
                Path = new PropertyPath(GridFilter.FilteredTextProperty),
                Mode = BindingMode.OneWay,
            });
    }

    private void OnClearClick(object sender, RoutedEventArgs e)
    {
        SearchBox.Text = string.Empty;
        if (_bound is { } grid)
        {
            GridFilter.Clear(grid);
        }
    }
}
