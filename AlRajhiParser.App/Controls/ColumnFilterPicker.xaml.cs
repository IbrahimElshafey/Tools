using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AlRajhiParser.App.Controls;

public partial class ColumnFilterPicker : UserControl
{
    private readonly List<Choice> _choices;
    private readonly ICollectionView _visibleChoices;
    private readonly Action<HashSet<string>?> _apply;

    internal ColumnFilterPicker(IEnumerable<string> values, HashSet<string>? selected, Action<HashSet<string>?> apply)
    {
        _apply = apply;
        _choices = values.Select(value => new Choice(value, selected?.Contains(value) ?? true)).ToList();
        _visibleChoices = CollectionViewSource.GetDefaultView(_choices);
        InitializeComponent();
        _visibleChoices.Filter = item => item is Choice choice
            && choice.Label.Contains(ValueSearch.Text.Trim(), StringComparison.CurrentCultureIgnoreCase);
        Values.ItemsSource = _visibleChoices;
    }

    internal void FocusSearch() => ValueSearch.Focus();

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => _visibleChoices.Refresh();

    private void OnSelectAll(object sender, RoutedEventArgs e) => SetVisibleChoices(true);

    private void OnDeselectAll(object sender, RoutedEventArgs e) => SetVisibleChoices(false);

    private void SetVisibleChoices(bool isChecked)
    {
        foreach (Choice choice in _visibleChoices)
        {
            choice.IsChecked = isChecked;
        }
    }

    private void OnApply(object sender, RoutedEventArgs e)
    {
        var selected = _choices.Where(choice => choice.IsChecked).Select(choice => choice.Value)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        _apply(selected.Count == _choices.Count ? null : selected);
    }

    private void OnClear(object sender, RoutedEventArgs e) => _apply(null);

    private sealed class Choice(string value, bool isChecked) : ObservableObject
    {
        private bool _isChecked = isChecked;

        public string Value { get; } = value;

        public string Label => Value.Length == 0 ? "(فارغ)" : Value;

        public bool IsChecked
        {
            get => _isChecked;
            set => SetProperty(ref _isChecked, value);
        }
    }
}
