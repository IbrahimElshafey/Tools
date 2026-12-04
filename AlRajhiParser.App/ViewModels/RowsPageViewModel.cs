using System.Collections;
using System.Globalization;
using System.Text;
using AlRajhiParser.App.Services;
using AlRajhiParser.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AlRajhiParser.App.ViewModels;

/// <summary>
/// The rows behind every figure on the other pages, paged so the grid never binds a hundred thousand
/// rows at once. The totals come from the model, so this page cannot disagree with the charts.
/// </summary>
public sealed partial class RowsPageViewModel : ReportPageViewModel, IGridFilterHost
{
    /// <summary>Rows per page. Large enough to scan, small enough that a page change is instant.</summary>
    public const int PageSize = 200;

    private readonly IClipboardService _clipboard;
    private IReadOnlyList<StoredTransaction> _rows = [];
    private IReadOnlyList<StoredTransaction> _filtered = [];
    private Predicate<object?>? _gridFilter;

    IEnumerable IGridFilterHost.FilterRows => _rows;

    public RowsPageViewModel(IClipboardService clipboard)
        : base("rows", "الحركات", "كل حركة مخزنة، صفحة واحدة في كل مرة.")
    {
        ArgumentNullException.ThrowIfNull(clipboard);
        _clipboard = clipboard;
    }

    [ObservableProperty]
    private IReadOnlyList<StoredTransaction> _visibleRows = [];

    [ObservableProperty]
    private int _pageIndex;

    [ObservableProperty]
    private int _pageCount = 1;

    [ObservableProperty]
    private string _pageText = "0 من 0";

    [ObservableProperty]
    private StoredTransaction? _selected;

    [ObservableProperty]
    private decimal _spent;

    [ObservableProperty]
    private decimal _earned;

    [ObservableProperty]
    private decimal _net;

    [ObservableProperty]
    private int _rowCount;

    [ObservableProperty]
    private IReadOnlyList<Kpi> _kpis = [];

    public bool CanGoBack => PageIndex > 0;

    public bool CanGoForward => PageIndex + 1 < PageCount;

    /// <summary>True when a row is picked, so the detail panel has something to show.</summary>
    public bool HasSelection => Selected is not null;

    public override void Apply(ReportModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        Spent = model.Totals.Spent;
        Earned = model.Totals.Earned;
        Net = model.Totals.Net;
        RowCount = model.Totals.Rows;
        Kpis =
        [
            new Kpi("المصروف", Figures.Money(Spent)),
            new Kpi("الدخل", Figures.Money(Earned)),
            new Kpi("الصافي", Figures.Money(Net)),
            new Kpi("الحركات", Figures.Count(RowCount)),
        ];
        HasData = true;
    }

    /// <summary>Binds the rows the model was built from; the filter has already been applied to them.</summary>
    public void ApplyRows(IReadOnlyList<StoredTransaction> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);

        _rows = rows;
        RebuildFilteredRows();
        Selected = null;
        PageIndex = 0;
        ShowPage();
    }

    /// <summary>
    /// Narrows the rows before they are paged, so a column filter on the grid searches every stored row
    /// rather than only the page on screen.
    /// </summary>
    public void SetRowFilter(Predicate<object?>? filter)
    {
        _gridFilter = filter;
        RebuildFilteredRows();
        Selected = null;
        PageIndex = 0;
        ShowPage();
    }

    protected override void Clear()
    {
        _rows = [];
        _filtered = [];
        _gridFilter = null;
        VisibleRows = [];
        PageIndex = 0;
        PageCount = 1;
        PageText = "0 من 0";
        Selected = null;
        Spent = 0;
        Earned = 0;
        Net = 0;
        RowCount = 0;
        Kpis = [];
    }

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void First() => PageIndex = 0;

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void Previous() => PageIndex--;

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void Next() => PageIndex++;

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void Last() => PageIndex = PageCount - 1;

    /// <summary>Copies the visible page as tab-separated text, for a spreadsheet.</summary>
    [RelayCommand]
    private void CopyRows()
    {
        if (VisibleRows.Count == 0)
        {
            return;
        }

        var text = new StringBuilder();
        text.AppendLine("Account\tDate\tTime\tType\tNote\tDescription\tAmount\tBalance\tCategory\tGroup\tFlow\tMerchant");
        foreach (var row in VisibleRows)
        {
            text.Append(row.Account).Append('\t')
                .Append(row.Date).Append('\t')
                .Append(row.Time).Append('\t')
                .Append(row.Type).Append('\t')
                .Append(row.Note).Append('\t')
                .Append(row.Description).Append('\t')
                .Append(row.Amount.ToString("0.00", CultureInfo.InvariantCulture)).Append('\t')
                .Append(row.Balance.ToString("0.00", CultureInfo.InvariantCulture)).Append('\t')
                .Append(row.Category).Append('\t')
                .Append(row.CategoryGroup).Append('\t')
                .Append(row.Flow).Append('\t')
                .Append(row.Merchant)
                .AppendLine();
        }

        _clipboard.SetText(text.ToString());
    }

    partial void OnPageIndexChanged(int value) => ShowPage();

    partial void OnSelectedChanged(StoredTransaction? value)
    {
        OnPropertyChanged(nameof(HasSelection));
        CopyDescriptionCommand.NotifyCanExecuteChanged();
        CopyMerchantCommand.NotifyCanExecuteChanged();
    }

    /// <summary>The raw description of the picked row, for a bug report or a new rule.</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void CopyDescription()
    {
        if (Selected is { } row)
        {
            _clipboard.SetText(row.Description);
        }
    }

    /// <summary>The merchant name, ready to paste into a rule in <c>appsettings.json</c>.</summary>
    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void CopyMerchant()
    {
        if (Selected is { } row)
        {
            _clipboard.SetText(row.Merchant);
        }
    }

    private void RebuildFilteredRows()
        => _filtered = _gridFilter is null
            ? _rows
            : _rows.Where(row => _gridFilter(row)).ToList();

    private void ShowPage()
    {
        var total = _filtered.Count;
        PageCount = total == 0 ? 1 : ((total - 1) / PageSize) + 1;

        if (PageIndex >= PageCount)
        {
            PageIndex = PageCount - 1;
            return;
        }

        if (PageIndex < 0)
        {
            PageIndex = 0;
            return;
        }

        var start = PageIndex * PageSize;
        VisibleRows = start >= total ? [] : _filtered.Skip(start).Take(PageSize).ToList();

        PageText = total == 0
            ? "0 من 0"
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{start + 1:N0}–{Math.Min(start + PageSize, total):N0} من {total:N0}");

        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoForward));
        FirstCommand.NotifyCanExecuteChanged();
        PreviousCommand.NotifyCanExecuteChanged();
        NextCommand.NotifyCanExecuteChanged();
        LastCommand.NotifyCanExecuteChanged();
    }
}
