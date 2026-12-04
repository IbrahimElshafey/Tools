using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using AlRajhiParser.App.Controls;
using AlRajhiParser.App.ViewModels;

namespace AlRajhiParser.App.Behaviors;

/// <summary>
/// Gives a <see cref="DataGrid"/> text and value filters in its column headers and one search box that looks
/// through every column. The predicate is put on the grid's view, never on the bound list, so sorting and
/// selection keep working and the view model's data is never rewritten. A page that pages its own rows can
/// implement <see cref="IGridFilterHost"/> to have the filter reach every row instead of the current page.
/// </summary>
public static class GridFilter
{
    /// <summary>Turns the column filter boxes on. The grid needs no other wiring.</summary>
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled",
        typeof(bool),
        typeof(GridFilter),
        new PropertyMetadata(false, OnIsEnabledChanged));

    /// <summary>The text of the search box; empty means "do not search".</summary>
    public static readonly DependencyProperty SearchTextProperty = DependencyProperty.RegisterAttached(
        "SearchText",
        typeof(string),
        typeof(GridFilter),
        new PropertyMetadata(string.Empty, OnSearchTextChanged));

    /// <summary>"shown / total" for the filtered view, so a toolbar can say what the filter left.</summary>
    public static readonly DependencyProperty FilteredTextProperty = DependencyProperty.RegisterAttached(
        "FilteredText",
        typeof(string),
        typeof(GridFilter),
        new PropertyMetadata(string.Empty));

    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
        "State",
        typeof(State),
        typeof(GridFilter),
        new PropertyMetadata(null));

    private static readonly ConcurrentDictionary<(Type Type, string Path), PropertyInfo?> Readers = new();

    public static void SetIsEnabled(DependencyObject element, bool value)
        => element.SetValue(IsEnabledProperty, value);

    public static bool GetIsEnabled(DependencyObject element)
        => (bool)element.GetValue(IsEnabledProperty);

    public static void SetSearchText(DependencyObject element, string? value)
        => element.SetValue(SearchTextProperty, value ?? string.Empty);

    public static string GetSearchText(DependencyObject element)
        => (string)element.GetValue(SearchTextProperty);

    public static void SetFilteredText(DependencyObject element, string? value)
        => element.SetValue(FilteredTextProperty, value ?? string.Empty);

    public static string GetFilteredText(DependencyObject element)
        => (string)element.GetValue(FilteredTextProperty);

    /// <summary>Empties every column filter and the search text, then shows every row again.</summary>
    public static void Clear(DataGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);

        if (grid.GetValue(StateProperty) is not State state)
        {
            return;
        }

        state.Suppress = true;
        try
        {
            foreach (var box in state.Boxes.Values)
            {
                box.Text = string.Empty;
            }

            foreach (var button in state.Pickers.Values)
            {
                SetPickerState(button, false);
            }

            state.Filters.Clear();
            state.Selections.Clear();
            grid.SetCurrentValue(SearchTextProperty, string.Empty);
        }
        finally
        {
            state.Suppress = false;
        }

        Apply(grid, state);
    }

    private static void OnIsEnabledChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not DataGrid grid)
        {
            return;
        }

        if (e.NewValue is true)
        {
            Attach(grid);
        }
        else
        {
            Detach(grid);
        }
    }

    private static void OnSearchTextChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not DataGrid grid || grid.GetValue(StateProperty) is not State state)
        {
            return;
        }

        state.Search = (string?)e.NewValue ?? string.Empty;
        if (!state.Suppress)
        {
            Apply(grid, state);
        }
    }

    private static void Attach(DataGrid grid)
    {
        if (grid.GetValue(StateProperty) is State)
        {
            return;
        }

        var state = new State { Search = GetSearchText(grid) };
        grid.SetValue(StateProperty, state);

        state.ColumnsChanged = (_, _) => WrapColumns(grid, state);
        grid.Columns.CollectionChanged += state.ColumnsChanged;

        state.ItemsSourceDescriptor = DependencyPropertyDescriptor.FromProperty(
            DataGrid.ItemsSourceProperty,
            typeof(DataGrid));
        state.ItemsSourceChanged = (_, _) => Apply(grid, state, force: true);
        state.ItemsSourceDescriptor?.AddValueChanged(grid, state.ItemsSourceChanged);

        state.HostTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(200),
        };
        state.HostTimer.Tick += (_, _) =>
        {
            state.HostTimer!.Stop();
            if (grid.DataContext is IGridFilterHost host)
            {
                host.SetRowFilter(state.HasFilters ? item => item is not null && Matches(grid, state, item) : null);
            }
        };

        WrapColumns(grid, state);
        Apply(grid, state);
    }

    private static void Detach(DataGrid grid)
    {
        if (grid.GetValue(StateProperty) is not State state)
        {
            return;
        }

        grid.Columns.CollectionChanged -= state.ColumnsChanged;
        state.ItemsSourceDescriptor?.RemoveValueChanged(grid, state.ItemsSourceChanged);
        state.HostTimer?.Stop();

        foreach (var (column, original) in state.Originals)
        {
            column.Header = original;
        }

        if (grid.DataContext is IGridFilterHost host)
        {
            host.SetRowFilter(null);
        }
        else if (grid.ItemsSource is { } source
            && CollectionViewSource.GetDefaultView(source) is { CanFilter: true } view)
        {
            view.Filter = null;
        }

        state.Boxes.Clear();
        state.Filters.Clear();
        state.Selections.Clear();
        state.Pickers.Clear();
        state.Originals.Clear();
        state.Wrapped.Clear();
        grid.ClearValue(StateProperty);
        SetFilteredText(grid, string.Empty);
    }

    private static void WrapColumns(DataGrid grid, State state)
    {
        var filtersRemoved = false;
        foreach (var column in state.Wrapped.Where(column => !grid.Columns.Contains(column)).ToArray())
        {
            column.Header = state.Originals[column];
            state.Originals.Remove(column);
            state.Wrapped.Remove(column);
            state.Boxes.Remove(column);
            state.Pickers.Remove(column);
            filtersRemoved |= state.Filters.Remove(column) | state.Selections.Remove(column);
        }

        foreach (var column in grid.Columns)
        {
            if (column is not DataGridBoundColumn { Binding: Binding } || !state.Wrapped.Add(column))
            {
                continue;
            }

            var original = column.Header;
            state.Originals[column] = original;

            var box = new TextBox
            {
                Style = grid.TryFindResource("GridFilterTextBox") as Style,
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };

            box.TextChanged += (_, _) =>
            {
                if (state.Suppress)
                {
                    return;
                }

                state.Filters[column] = box.Text;
                Apply(grid, state);
            };

            // The header is a button; a click inside the filter box must type, not sort.
            box.AddHandler(
                UIElement.MouseLeftButtonDownEvent,
                new MouseButtonEventHandler((_, args) => args.Handled = true),
                handledEventsToo: true);
            box.AddHandler(
                UIElement.MouseLeftButtonUpEvent,
                new MouseButtonEventHandler((_, args) => args.Handled = true),
                handledEventsToo: true);

            var picker = new Button
            {
                Padding = new Thickness(4, 0, 4, 0),
                Margin = new Thickness(4, 0, 0, 0),
                FontSize = 11,
            };
            SetPickerState(picker, false);
            picker.Click += (_, e) =>
            {
                e.Handled = true;
                OpenPicker(grid, state, column, picker);
            };

            var filters = new DockPanel();
            DockPanel.SetDock(picker, Dock.Right);
            filters.Children.Add(picker);
            filters.Children.Add(new ContentPresenter { Content = original, VerticalAlignment = VerticalAlignment.Center });

            var panel = new StackPanel();
            panel.Children.Add(filters);
            panel.Children.Add(box);
            state.Boxes[column] = box;
            state.Pickers[column] = picker;
            column.Header = panel;
        }

        if (filtersRemoved)
        {
            Apply(grid, state);
        }
    }

    private static void SetPickerState(Button button, bool active)
    {
        button.Content = active ? "● ▾" : "▾";
        var label = active ? "تصفية القيم نشطة" : "تصفية حسب القيم";
        button.ToolTip = label;
        AutomationProperties.SetName(button, label);
    }

    private static void OpenPicker(DataGrid grid, State state, DataGridColumn column, Button button)
    {
        var source = (grid.DataContext as IGridFilterHost)?.FilterRows ?? grid.ItemsSource;
        var values = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (source is not null)
        {
            foreach (var item in source)
            {
                if (item is not null && TryRead(column, item, out _, out var shown))
                {
                    values.Add(shown);
                }
            }
        }

        var popup = new Popup
        {
            PlacementTarget = button,
            Placement = PlacementMode.Bottom,
            StaysOpen = false,
            FlowDirection = button.FlowDirection,
        };
        var picker = new ColumnFilterPicker(
            values.Order(StringComparer.CurrentCultureIgnoreCase),
            state.Selections.GetValueOrDefault(column),
            selected =>
            {
                popup.IsOpen = false;
                button.Focus();
                if (selected is null)
                {
                    state.Selections.Remove(column);
                }
                else
                {
                    state.Selections[column] = selected;
                }

                SetPickerState(button, selected is not null);
                Apply(grid, state);
            });
        picker.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                popup.IsOpen = false;
                button.Focus();
            }
        };
        popup.Child = picker;
        popup.Opened += (_, _) => picker.FocusSearch();
        popup.IsOpen = true;
    }

    private static void Apply(DataGrid grid, State state, bool force = false)
    {
        if (state.Applying)
        {
            return;
        }

        state.Applying = true;
        try
        {
            if (grid.DataContext is IGridFilterHost host)
            {
                // The page owns its rows; it re-pages itself once the typing settles.
                if (!force)
                {
                    state.HostTimer?.Stop();
                    state.HostTimer?.Start();
                }

                SetFilteredText(grid, string.Empty);
                return;
            }

            if (grid.ItemsSource is not { } source
                || CollectionViewSource.GetDefaultView(source) is not { } view)
            {
                SetFilteredText(grid, string.Empty);
                return;
            }

            if (view.CanFilter)
            {
                view.Filter = state.HasFilters ? item => Matches(grid, state, item) : null;
            }

            var shown = Count(view);
            var total = Count(source);
            SetFilteredText(grid, total == shown ? $"{total:N0}" : $"{shown:N0} / {total:N0}");
        }
        finally
        {
            state.Applying = false;
        }
    }

    private static bool Matches(DataGrid grid, State state, object? item)
    {
        if (item is null)
        {
            return false;
        }

        var search = state.Search.Trim();
        if (search.Length > 0 && !grid.Columns.Any(column => Contains(column, item, search)))
        {
            return false;
        }

        foreach (var (column, text) in state.Filters)
        {
            var filter = text.Trim();
            if (filter.Length > 0 && !Contains(column, item, filter))
            {
                return false;
            }
        }

        foreach (var (column, selected) in state.Selections)
        {
            if (!TryRead(column, item, out _, out var shown) || !selected.Contains(shown))
            {
                return false;
            }
        }

        return true;
    }

    private static bool Contains(DataGridColumn column, object item, string filter)
    {
        if (!TryRead(column, item, out var value, out var shown))
        {
            return false;
        }

        if (shown.Contains(filter, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // The column may show "1,234.00" while the user types "1234".
        var raw = value?.ToString();
        return raw is not null && raw.Contains(filter, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryRead(DataGridColumn column, object item, out object? value, out string shown)
    {
        value = null;
        shown = string.Empty;

        if (column is not DataGridBoundColumn { Binding: Binding binding }
            || string.IsNullOrWhiteSpace(binding.Path?.Path))
        {
            return false;
        }

        var path = binding.Path.Path;
        var property = Readers.GetOrAdd(
            (item.GetType(), path),
            static key => key.Type.GetProperty(key.Path, BindingFlags.Public | BindingFlags.Instance));

        if (property is null)
        {
            return false;
        }

        value = property.GetValue(item);
        shown = Display(binding, value);
        return true;
    }

    /// <summary>The text a cell shows, so a filter matches what the user can see and not the raw value.</summary>
    private static string Display(Binding binding, object? value)
    {
        var text = value?.ToString() ?? string.Empty;

        var culture = binding.ConverterCulture ?? CultureInfo.CurrentCulture;
        var displayed = binding.Converter is { } converter
            ? converter.Convert(value, typeof(string), binding.ConverterParameter, culture)
            : value;

        if (!string.IsNullOrEmpty(binding.StringFormat))
        {
            try
            {
                var format = binding.StringFormat.Contains('{') ? binding.StringFormat : "{0:" + binding.StringFormat + "}";
                return string.Format(culture, format, displayed);
            }
            catch (FormatException)
            {
                // Use the converted value if the format is invalid.
            }
        }

        return displayed?.ToString() ?? string.Empty;
    }

    private static int Count(IEnumerable source)
    {
        var count = 0;
        foreach (var _ in source)
        {
            count++;
        }

        return count;
    }

    private sealed class State
    {
        public Dictionary<DataGridColumn, string> Filters { get; } = [];

        public Dictionary<DataGridColumn, TextBox> Boxes { get; } = [];

        public Dictionary<DataGridColumn, HashSet<string>> Selections { get; } = [];

        public Dictionary<DataGridColumn, Button> Pickers { get; } = [];

        public Dictionary<DataGridColumn, object?> Originals { get; } = [];

        public HashSet<DataGridColumn> Wrapped { get; } = [];

        public NotifyCollectionChangedEventHandler ColumnsChanged { get; set; } = (_, _) => { };

        public DependencyPropertyDescriptor? ItemsSourceDescriptor { get; set; }

        public EventHandler ItemsSourceChanged { get; set; } = (_, _) => { };

        public DispatcherTimer? HostTimer { get; set; }

        public string Search { get; set; } = string.Empty;

        public bool Suppress { get; set; }

        public bool Applying { get; set; }

        public bool HasFilters => Selections.Count > 0
            || !string.IsNullOrWhiteSpace(Search)
            || Filters.Values.Any(text => !string.IsNullOrWhiteSpace(text));
    }
}
