using System.Collections;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using AlRajhiParser.App.Behaviors;

namespace AlRajhiParser.App.Controls;

/// <summary>
/// A table that is searchable, sortable and filterable like a spreadsheet. The search box above it looks
/// through every column, each column header has text and value filters, and a click on a header sorts.
/// Pages declare their columns exactly as they would on a <see cref="DataGrid"/>.
/// </summary>
public partial class RichDataGrid : UserControl
{
    public static readonly DependencyProperty ItemsSourceProperty = DependencyProperty.Register(
        nameof(ItemsSource),
        typeof(IEnumerable),
        typeof(RichDataGrid),
        new PropertyMetadata(null, OnItemsSourceChanged));

    public static readonly DependencyProperty SelectedItemProperty = DependencyProperty.Register(
        nameof(SelectedItem),
        typeof(object),
        typeof(RichDataGrid),
        new FrameworkPropertyMetadata(
            null,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            OnSelectedItemChanged));

    public static readonly DependencyProperty RowActivationCommandProperty = DependencyProperty.Register(
        nameof(RowActivationCommand),
        typeof(ICommand),
        typeof(RichDataGrid),
        new PropertyMetadata(null, OnRowActivationCommandChanged));

    private bool _syncingSelection;

    public RichDataGrid()
    {
        InitializeComponent();

        // Two-way on purpose: the filter's Clear writes the search text back, so the box empties itself
        // and the binding survives instead of being replaced by a local value.
        BindingOperations.SetBinding(
            Grid,
            GridFilter.SearchTextProperty,
            new Binding(nameof(TextBox.Text))
            {
                Source = SearchBox,
                Mode = BindingMode.TwoWay,
                UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged,
            });

        BindingOperations.SetBinding(
            CountText,
            TextBlock.TextProperty,
            new Binding
            {
                Source = Grid,
                Path = new PropertyPath(GridFilter.FilteredTextProperty),
                Mode = BindingMode.OneWay,
            });

        Grid.SelectionChanged += OnGridSelectionChanged;
        Loaded += OnLoaded;
    }

    /// <summary>The rows the grid shows.</summary>
    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    /// <summary>The picked row, kept in step with the page's own selection property.</summary>
    public object? SelectedItem
    {
        get => GetValue(SelectedItemProperty);
        set => SetValue(SelectedItemProperty, value);
    }

    /// <summary>Runs when a row is double-clicked; the grid itself owns no drill-down logic.</summary>
    public ICommand? RowActivationCommand
    {
        get => (ICommand?)GetValue(RowActivationCommandProperty);
        set => SetValue(RowActivationCommandProperty, value);
    }

    /// <summary>The column definitions, declared as a property element in the page's XAML.</summary>
    public ObservableCollection<DataGridColumn> Columns => Grid.Columns;

    private static void OnItemsSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((RichDataGrid)d).Grid.ItemsSource = (IEnumerable?)e.NewValue;

    private static void OnSelectedItemChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (RichDataGrid)d;
        if (control._syncingSelection)
        {
            return;
        }

        control._syncingSelection = true;
        try
        {
            control.Grid.SelectedItem = e.NewValue;
        }
        finally
        {
            control._syncingSelection = false;
        }
    }

    private static void OnRowActivationCommandChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => RowActivation.SetCommand(((RichDataGrid)d).Grid, (ICommand?)e.NewValue);

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;

        // Attach once the columns exist and the control is in the tree, so every header is wrapped and
        // the filter-box style resolves from the application resources.
        GridFilter.SetIsEnabled(Grid, true);
    }

    private void OnGridSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelection)
        {
            return;
        }

        _syncingSelection = true;
        try
        {
            SetCurrentValue(SelectedItemProperty, Grid.SelectedItem);
        }
        finally
        {
            _syncingSelection = false;
        }
    }

    private void OnClearClick(object sender, RoutedEventArgs e) => GridFilter.Clear(Grid);
}
