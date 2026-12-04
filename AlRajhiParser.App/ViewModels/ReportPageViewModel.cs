using AlRajhiParser.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AlRajhiParser.App.ViewModels;

/// <summary>
/// What a page asks the shell to narrow to. Only the fields the click named are set, so the shell can
/// merge them into the filter already in force instead of replacing it.
/// </summary>
public sealed record DrillDownRequest(
    string? Account = null,
    string? Flow = null,
    string? Category = null,
    string? Group = null,
    string? Merchant = null,
    string? Text = null,
    string? Month = null);

/// <summary>One entry in the navigation rail.</summary>
public sealed partial class NavigationItem : ObservableObject
{
    public NavigationItem(string key, string title, ReportPageViewModel? page)
    {
        Key = key;
        Title = title;
        Page = page;
        IsEnabled = true;
    }

    public string Key { get; }

    public string Title { get; }

    /// <summary>The page to show, or <c>null</c> for the import page.</summary>
    public ReportPageViewModel? Page { get; }

    [ObservableProperty]
    private bool _isEnabled;

    /// <summary>The rail reads this out to screen readers, so it is the label and not the type name.</summary>
    public override string ToString() => Title;
}

/// <summary>
/// One page of the report. A page draws the figures it is given; it never adds them up itself, so the
/// window and the printed report cannot disagree.
/// </summary>
public abstract partial class ReportPageViewModel : ObservableObject
{
    protected ReportPageViewModel(string key, string title, string subtitle)
    {
        Key = key;
        Title = title;
        Subtitle = subtitle;
    }

    public string Key { get; }

    public string Title { get; }

    public string Subtitle { get; }

    [ObservableProperty]
    private bool _hasData;

    [ObservableProperty]
    private string _emptyMessage = "لا توجد حركات مطابقة للمرشحات.";

    /// <summary>The row the user picked in the page's table, if it has one.</summary>
    [ObservableProperty]
    private object? _selectedRow;

    /// <summary>Raised when a click on the page asks for a narrower view.</summary>
    public event EventHandler<DrillDownRequest>? DrillDown;

    /// <summary>Binds a freshly built model. Every page redraws from it, so no page keeps its own totals.</summary>
    public abstract void Apply(ReportModel model);

    /// <summary>Shows the empty state instead of a model built from nothing.</summary>
    public void ShowEmpty(string? message = null)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            EmptyMessage = message;
        }

        Clear();
        SelectedRow = null;
        HasData = false;
    }

    /// <summary>Drops the charts and tables the previous model left behind.</summary>
    protected virtual void Clear()
    {
    }

    protected void RequestDrillDown(DrillDownRequest request) => DrillDown?.Invoke(this, request);

    /// <summary>
    /// The filter a row implies, or <c>null</c> when the page does not drill from its table. Pages that do
    /// only have to say what a row means; the double-click plumbing is here.
    /// </summary>
    protected virtual DrillDownRequest? Describe(object? row) => null;

    [RelayCommand]
    private void DrillRow()
    {
        if (Describe(SelectedRow) is { } request)
        {
            RequestDrillDown(request);
        }
    }

    partial void OnSelectedRowChanged(object? value) => OnRowSelected(value);

    /// <summary>
    /// Lets a page react to a row being picked without taking the selection over itself. Pages that care
    /// only about double-clicks leave this alone.
    /// </summary>
    protected virtual void OnRowSelected(object? row)
    {
    }
}
