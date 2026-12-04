using System.Globalization;
using AlRajhiParser.App.Charts;
using AlRajhiParser.App.Services;
using AlRajhiParser.Core;
using AlRajhiParser.Core.Classification;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OxyPlot;

namespace AlRajhiParser.App.ViewModels;

/// <summary>
/// One headline figure on a page. The value is already formatted: the page formats once, so the view
/// never has to know how money is written.
/// </summary>
public sealed record Kpi(string Label, string Value, string? Note = null);

/// <summary>A flow with the money it moved, ready for the table.</summary>
public sealed record FlowRow(string Label, string Flow, int Count, decimal Out, decimal In, decimal Net);

/// <summary>A category with the share of the spending it accounts for.</summary>
public sealed record CategoryRow(
    string Category,
    string Group,
    int Count,
    decimal Total,
    decimal Share,
    decimal PerMonth);

/// <summary>A month with its share of the spending.</summary>
public sealed record MonthRow(string Month, decimal Total, decimal Share);

/// <summary>A merchant with the date it was last seen.</summary>
public sealed record MerchantRow(string Merchant, int Count, decimal Total, string Last);

/// <summary>A worklist entry as the grid shows it.</summary>
public sealed record WorkRow(string Category, string Merchant, int Count, decimal Total);

/// <summary>Raised when the user names a merchant, so the shell can write the rule and reclassify.</summary>
public sealed record CategorizeRequest(WorkRow Row, CategoryPick Pick);

/// <summary>Formats the figures the pages show, the same way on every page.</summary>
public static class Figures
{
    public static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    public static string Count(int value) => value.ToString("N0", CultureInfo.InvariantCulture);
}

/// <summary>
/// The first page: the totals, and the pie of where the money that left went. Every figure is read
/// straight from <see cref="ReportModel"/>; the only arithmetic here is a share of a total the model
/// already printed.
/// </summary>
public sealed partial class OverviewPageViewModel : ReportPageViewModel
{
    private readonly Dictionary<string, string> _flowByLabel = new(StringComparer.Ordinal);

    public OverviewPageViewModel()
        : base("overview", "نظرة عامة", "من أين جاء المال وإلى أين ذهب.")
    {
    }

    [ObservableProperty]
    private PlotModel? _flowChart;

    [ObservableProperty]
    private IReadOnlyList<FlowRow> _flowRows = [];

    [ObservableProperty]
    private IReadOnlyList<Kpi> _kpis = [];

    [ObservableProperty]
    private string _period = string.Empty;

    public override void Apply(ReportModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        _flowByLabel.Clear();
        var slices = new List<ChartSlice>();
        var rows = new List<FlowRow>(model.Flows.Count);
        foreach (var flow in model.Flows)
        {
            var label = FlowLabels.Name(flow.Flow);
            rows.Add(new FlowRow(label, flow.Flow, flow.Count, flow.Out, flow.In, flow.In - flow.Out));

            if (flow.Out <= 0)
            {
                continue;
            }

            _flowByLabel[label] = flow.Flow;
            slices.Add(new ChartSlice(label, flow.Out));
        }

        FlowChart = slices.Count > 0 ? ChartFactory.Pie(slices) : null;
        FlowRows = rows;

        var totals = model.Totals;
        Kpis =
        [
            new Kpi("المصروف", Figures.Money(totals.Spent)),
            new Kpi("الدخل", Figures.Money(totals.Earned)),
            new Kpi("الصافي", Figures.Money(totals.Net)),
            new Kpi("المدخر", Figures.Money(totals.Saved)),
            new Kpi("خارجياً", Figures.Money(totals.AbroadSent)),
            new Kpi("غير مصنّف", Figures.Money(totals.UncategorizedAmount), $"{Figures.Count(totals.UncategorizedCount)} حركة"),
            new Kpi("الحركات", Figures.Count(totals.Rows)),
            new Kpi("الأشهر", Figures.Count(totals.Months)),
        ];

        Period = string.Create(CultureInfo.InvariantCulture, $"{model.Header.From} → {model.Header.To}");
        HasData = true;
    }

    protected override void Clear()
    {
        _flowByLabel.Clear();
        FlowChart = null;
        FlowRows = [];
        Kpis = [];
        Period = string.Empty;
    }

    protected override DrillDownRequest? Describe(object? row)
        => row is FlowRow flow ? new DrillDownRequest(Flow: flow.Flow) : null;

    [RelayCommand]
    private void DrillFlow(ChartSelection? selection)
    {
        if (selection is null || !_flowByLabel.TryGetValue(selection.Label, out var flow))
        {
            return;
        }

        RequestDrillDown(new DrillDownRequest(Flow: flow));
    }
}

/// <summary>What the months cost, category by category.</summary>
public sealed partial class ExpensesPageViewModel : ReportPageViewModel
{
    private readonly HashSet<string> _categories = new(StringComparer.Ordinal);

    public ExpensesPageViewModel()
        : base("expenses", "المصروفات", "ما كلفه كل شهر، وإلى أي فئة ذهب.")
    {
    }

    [ObservableProperty]
    private PlotModel? _categoryChart;

    [ObservableProperty]
    private PlotModel? _monthChart;

    [ObservableProperty]
    private IReadOnlyList<CategoryRow> _categoryRows = [];

    [ObservableProperty]
    private IReadOnlyList<Kpi> _kpis = [];

    public override void Apply(ReportModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        _categories.Clear();
        foreach (var category in model.Categories)
        {
            _categories.Add(category.Category);
        }

        var slices = ChartFactory.Top(
            model.Categories.Select(category => new ChartSlice(category.Category, category.Total)).ToList(),
            10);

        CategoryChart = slices.Count > 0 ? ChartFactory.Pie(slices) : null;
        MonthChart = model.ExpensesByMonth.Count > 0
            ? ChartFactory.Columns(model.ExpensesByMonth.Select(month => new ChartSlice(month.Month, month.Total)).ToList())
            : null;

        var totals = model.Totals;
        var months = totals.Months;
        Kpis =
        [
            new Kpi("المصروف", Figures.Money(totals.Spent)),
            new Kpi("شهرياً", Figures.Money(months > 0 ? totals.Spent / months : 0m)),
            new Kpi("الأشهر", Figures.Count(months)),
            new Kpi("الفئات", Figures.Count(model.Categories.Count),
                model.Categories.Count > 0 ? model.Categories[0].Category : "-"),
        ];

        var rows = new List<CategoryRow>(model.Categories.Count);
        foreach (var category in model.Categories)
        {
            rows.Add(new CategoryRow(
                category.Category,
                category.Group,
                category.Count,
                category.Total,
                totals.Spent > 0 ? category.Total * 100m / totals.Spent : 0m,
                months > 0 ? category.Total / months : 0m));
        }

        CategoryRows = rows;
        HasData = true;
    }

    protected override void Clear()
    {
        _categories.Clear();
        CategoryChart = null;
        MonthChart = null;
        CategoryRows = [];
        Kpis = [];
    }

    protected override DrillDownRequest? Describe(object? row)
        => row is CategoryRow category ? new DrillDownRequest(Category: category.Category) : null;

    [RelayCommand]
    private void DrillCategory(ChartSelection? selection)
    {
        if (selection is null || !_categories.Contains(selection.Label))
        {
            return;
        }

        RequestDrillDown(new DrillDownRequest(Category: selection.Label));
    }

    [RelayCommand]
    private void DrillMonth(ChartSelection? selection)
    {
        if (selection is null)
        {
            return;
        }

        RequestDrillDown(new DrillDownRequest(Month: selection.Label));
    }
}

/// <summary>Spending by group: the bucket a category and its refund share.</summary>
public sealed partial class CategoriesPageViewModel : ReportPageViewModel
{
    private readonly HashSet<string> _groups = new(StringComparer.Ordinal);

    public CategoriesPageViewModel()
        : base("categories", "المجموعات", "المجموعات التي تتوزع عليها المصروفات، الأكبر أولاً.")
    {
    }

    [ObservableProperty]
    private PlotModel? _groupChart;

    [ObservableProperty]
    private IReadOnlyList<NamedTotal> _groupRows = [];

    [ObservableProperty]
    private IReadOnlyList<Kpi> _kpis = [];

    public override void Apply(ReportModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        _groups.Clear();
        foreach (var group in model.Groups)
        {
            _groups.Add(group.Label);
        }

        GroupChart = model.Groups.Count > 0
            ? ChartFactory.Bars(model.Groups.Select(group => new ChartSlice(group.Label, group.Total)).ToList())
            : null;
        GroupRows = model.Groups;
        Kpis =
        [
            new Kpi("المجموعات", Figures.Count(model.Groups.Count),
                model.Groups.Count > 0 ? model.Groups[0].Label : "-"),
            new Kpi("المصروف", Figures.Money(model.Totals.Spent)),
            new Kpi("غير مصنّف", Figures.Money(model.Totals.UncategorizedAmount),
                $"{Figures.Count(model.Totals.UncategorizedCount)} حركة"),
        ];
        HasData = true;
    }

    protected override void Clear()
    {
        _groups.Clear();
        GroupChart = null;
        GroupRows = [];
        Kpis = [];
    }

    protected override DrillDownRequest? Describe(object? row)
        => row is NamedTotal group ? new DrillDownRequest(Group: group.Label) : null;

    [RelayCommand]
    private void DrillGroup(ChartSelection? selection)
    {
        if (selection is null || !_groups.Contains(selection.Label))
        {
            return;
        }

        RequestDrillDown(new DrillDownRequest(Group: selection.Label));
    }
}

/// <summary>The months by groups grid: which group took how much, when.</summary>
public sealed partial class MonthlyPageViewModel : ReportPageViewModel
{
    public MonthlyPageViewModel()
        : base("monthly", "الحركة الشهرية", "كل شهر مقابل المجموعات التي أُنفق عليها.")
    {
    }

    [ObservableProperty]
    private PlotModel? _matrixChart;

    [ObservableProperty]
    private IReadOnlyList<MonthRow> _monthRows = [];

    [ObservableProperty]
    private IReadOnlyList<Kpi> _kpis = [];

    [ObservableProperty]
    private string _note = string.Empty;

    public override void Apply(ReportModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var matrix = model.Monthly;
        if (matrix.Months.Count > 0 && matrix.Groups.Count > 0)
        {
            var values = new decimal[matrix.Months.Count, matrix.Groups.Count];
            for (var column = 0; column < matrix.Months.Count; column++)
            {
                for (var row = 0; row < matrix.Groups.Count; row++)
                {
                    var perMonth = matrix.Groups[row].PerMonth;
                    values[column, row] = column < perMonth.Count ? perMonth[column] : 0m;
                }
            }

            var grid = new ChartGrid(matrix.Months, matrix.Groups.Select(group => group.Group).ToList());
            MatrixChart = ChartFactory.HeatMap(grid, values);
        }
        else
        {
            MatrixChart = null;
        }

        var rows = new List<MonthRow>(matrix.Months.Count);
        for (var index = 0; index < matrix.Months.Count; index++)
        {
            var total = index < matrix.MonthTotals.Count ? matrix.MonthTotals[index] : 0m;
            rows.Add(new MonthRow(
                matrix.Months[index],
                total,
                model.Totals.Spent > 0 ? total * 100m / model.Totals.Spent : 0m));
        }

        MonthRows = rows;
        Kpis =
        [
            new Kpi("الأشهر", Figures.Count(matrix.Months.Count)),
            new Kpi("المجموعات", Figures.Count(matrix.Groups.Count)),
            new Kpi("المصروف", Figures.Money(model.Totals.Spent)),
        ];
        Note = matrix.Months.Count == 0
            ? string.Empty
            : "المصروفات فقط: التحويلات والمدخرات ليست هنا.";
        HasData = true;
    }

    protected override void Clear()
    {
        MatrixChart = null;
        MonthRows = [];
        Kpis = [];
        Note = string.Empty;
    }

    protected override DrillDownRequest? Describe(object? row)
        => row is MonthRow month ? new DrillDownRequest(Month: month.Month) : null;

    [RelayCommand]
    private void DrillCell(ChartSelection? selection)
    {
        if (selection is null)
        {
            return;
        }

        RequestDrillDown(new DrillDownRequest(Group: selection.Detail, Month: selection.Label));
    }

    [RelayCommand]
    private void DrillMonth(ChartSelection? selection)
    {
        if (selection is null)
        {
            return;
        }

        RequestDrillDown(new DrillDownRequest(Month: selection.Label));
    }
}

/// <summary>The merchants that took the most money.</summary>
public sealed partial class MerchantsPageViewModel : ReportPageViewModel
{
    private readonly HashSet<string> _merchants = new(StringComparer.Ordinal);

    public MerchantsPageViewModel()
        : base("merchants", "التجار", "إلى من ذهب المال، الأكبر أولاً.")
    {
    }

    [ObservableProperty]
    private PlotModel? _merchantChart;

    [ObservableProperty]
    private IReadOnlyList<MerchantRow> _merchantRows = [];

    [ObservableProperty]
    private IReadOnlyList<Kpi> _kpis = [];

    public override void Apply(ReportModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        _merchants.Clear();
        var rows = new List<MerchantRow>(model.Merchants.Count);
        foreach (var merchant in model.Merchants)
        {
            _merchants.Add(merchant.Merchant);
            rows.Add(new MerchantRow(merchant.Merchant, merchant.Count, merchant.Total, merchant.Last));
        }

        MerchantChart = model.Merchants.Count > 0
            ? ChartFactory.Bars(
                model.Merchants
                    .Take(20)
                    .Select(merchant => new ChartSlice(merchant.Merchant, merchant.Total))
                    .ToList())
            : null;
        MerchantRows = rows;
        Kpis =
        [
            new Kpi("التجار", Figures.Count(rows.Count)),
            new Kpi("المصروف", Figures.Money(model.Totals.Spent)),
            new Kpi("الأكبر", rows.Count > 0 ? rows[0].Merchant : "-",
                rows.Count > 0 ? Figures.Money(rows[0].Total) : null),
        ];
        HasData = true;
    }

    protected override void Clear()
    {
        _merchants.Clear();
        MerchantChart = null;
        MerchantRows = [];
        Kpis = [];
    }

    protected override DrillDownRequest? Describe(object? row)
        => row is MerchantRow merchant ? new DrillDownRequest(Merchant: merchant.Merchant) : null;

    [RelayCommand]
    private void DrillMerchant(ChartSelection? selection)
    {
        if (selection is null || !_merchants.Contains(selection.Label))
        {
            return;
        }

        RequestDrillDown(new DrillDownRequest(Merchant: selection.Label));
    }
}

/// <summary>What was put aside, what was taken back, and the transfers between the holder's accounts.</summary>
public sealed partial class SavingsPageViewModel : ReportPageViewModel
{
    public SavingsPageViewModel()
        : base("savings", "المدخرات والتحويلات", "ما تم ادخاره وما تحرك بين الحسابات.")
    {
    }

    [ObservableProperty]
    private PlotModel? _savingsChart;

    [ObservableProperty]
    private PlotModel? _transferChart;

    [ObservableProperty]
    private IReadOnlyList<FlowMonth> _savingsRows = [];

    [ObservableProperty]
    private IReadOnlyList<FlowMonth> _transferRows = [];

    [ObservableProperty]
    private IReadOnlyList<Kpi> _kpis = [];

    public override void Apply(ReportModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var savings = model.Savings;
        SavingsRows = savings.Months;
        TransferRows = model.InternalTransfers;

        var cumulative = new List<ChartSlice>(savings.Months.Count);
        var running = 0m;
        foreach (var month in savings.Months)
        {
            running += month.Net;
            cumulative.Add(new ChartSlice(month.Month, running));
        }

        SavingsChart = cumulative.Count > 0 ? ChartFactory.Line(cumulative) : null;
        TransferChart = model.InternalTransfers.Count > 0
            ? ChartFactory.Columns(
                model.InternalTransfers.Select(month => new ChartSlice(month.Month, month.Net)).ToList())
            : null;

        Kpis =
        [
            new Kpi("أُدخل", Figures.Money(savings.PutIn), $"{Figures.Count(savings.Rows)} حركة"),
            new Kpi("أُخذ", Figures.Money(savings.TakenOut)),
            new Kpi("الصافي", Figures.Money(savings.Net)),
            new Kpi("التحويلات", Figures.Money(model.InternalTransferNet)),
        ];
        HasData = true;
    }

    protected override void Clear()
    {
        SavingsChart = null;
        TransferChart = null;
        SavingsRows = [];
        TransferRows = [];
        Kpis = [];
    }

    protected override DrillDownRequest? Describe(object? row)
        => row is FlowMonth month ? new DrillDownRequest(Month: month.Month) : null;

    [RelayCommand]
    private void DrillMonth(ChartSelection? selection)
    {
        if (selection is null)
        {
            return;
        }

        RequestDrillDown(new DrillDownRequest(Month: selection.Label));
    }
}

/// <summary>Money sent abroad: the transfer, its fees, and who received it.</summary>
public sealed partial class AbroadPageViewModel : ReportPageViewModel
{
    private readonly HashSet<string> _categories = new(StringComparer.Ordinal);

    public AbroadPageViewModel()
        : base("abroad", "التحويلات الخارجية", "ما خرج من البلد، وكم كلف، وإلى من.")
    {
    }

    [ObservableProperty]
    private PlotModel? _monthChart;

    [ObservableProperty]
    private PlotModel? _categoryChart;

    [ObservableProperty]
    private IReadOnlyList<MerchantRow> _recipientRows = [];

    [ObservableProperty]
    private IReadOnlyList<Kpi> _kpis = [];

    public override void Apply(ReportModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var abroad = model.Abroad;
        _categories.Clear();
        foreach (var category in abroad.ByCategory)
        {
            _categories.Add(category.Label);
        }

        MonthChart = abroad.ByMonth.Count > 0
            ? ChartFactory.Columns(abroad.ByMonth.Select(month => new ChartSlice(month.Month, month.Total)).ToList())
            : null;
        CategoryChart = abroad.ByCategory.Count > 0
            ? ChartFactory.Pie(abroad.ByCategory.Select(category => new ChartSlice(category.Label, category.Total)).ToList())
            : null;

        var rows = new List<MerchantRow>(abroad.ByRecipient.Count);
        foreach (var recipient in abroad.ByRecipient)
        {
            rows.Add(new MerchantRow(recipient.Merchant, recipient.Count, recipient.Total, recipient.Last));
        }

        RecipientRows = rows;
        Kpis =
        [
            new Kpi("المُرسل", Figures.Money(abroad.Sent), $"{Figures.Count(abroad.Rows)} تحويل"),
            new Kpi("الرسوم", Figures.Money(abroad.Fees)),
            new Kpi("المستلم", Figures.Money(abroad.Received)),
        ];
        HasData = true;
    }

    protected override void Clear()
    {
        _categories.Clear();
        MonthChart = null;
        CategoryChart = null;
        RecipientRows = [];
        Kpis = [];
    }

    protected override DrillDownRequest? Describe(object? row)
        => row is MerchantRow recipient ? new DrillDownRequest(Merchant: recipient.Merchant) : null;

    [RelayCommand]
    private void DrillCategory(ChartSelection? selection)
    {
        if (selection is null || !_categories.Contains(selection.Label))
        {
            return;
        }

        RequestDrillDown(new DrillDownRequest(Category: selection.Label));
    }

    [RelayCommand]
    private void DrillMonth(ChartSelection? selection)
    {
        if (selection is null)
        {
            return;
        }

        RequestDrillDown(new DrillDownRequest(Month: selection.Label));
    }
}

/// <summary>Refunds against the payments they came back from.</summary>
public sealed partial class RefundsPageViewModel : ReportPageViewModel
{
    private readonly HashSet<string> _groups = new(StringComparer.Ordinal);

    public RefundsPageViewModel()
        : base("refunds", "المدفوع والمسترد", "حيث خرج المال وعاد بعضه.")
    {
    }

    [ObservableProperty]
    private PlotModel? _pairChart;

    [ObservableProperty]
    private IReadOnlyList<OppositePair> _pairRows = [];

    [ObservableProperty]
    private IReadOnlyList<Kpi> _kpis = [];

    public override void Apply(ReportModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var opposite = model.OppositePairs;
        _groups.Clear();
        var pairs = new List<ChartPair>(opposite.Pairs.Count);
        foreach (var pair in opposite.Pairs)
        {
            _groups.Add(pair.Group);
            pairs.Add(new ChartPair(pair.Group, pair.Paid, pair.Back));
        }

        PairChart = pairs.Count > 0 ? ChartFactory.Paired(pairs) : null;
        PairRows = opposite.Pairs;
        Kpis =
        [
            new Kpi("المسترد", Figures.Money(opposite.Refunded), $"{Figures.Count(opposite.RefundRows)} حركة"),
            new Kpi("الصافي", Figures.Money(opposite.Net)),
            new Kpi("المجموعات", Figures.Count(pairs.Count)),
        ];
        HasData = true;
    }

    protected override void Clear()
    {
        _groups.Clear();
        PairChart = null;
        PairRows = [];
        Kpis = [];
    }

    protected override DrillDownRequest? Describe(object? row)
        => row is OppositePair pair ? new DrillDownRequest(Group: pair.Group) : null;

    [RelayCommand]
    private void DrillPair(ChartSelection? selection)
    {
        if (selection is null || !_groups.Contains(selection.Label))
        {
            return;
        }

        RequestDrillDown(new DrillDownRequest(Group: selection.Label));
    }
}

/// <summary>What still needs naming, and how much of the spending it accounts for.</summary>
public sealed partial class WorklistPageViewModel : ReportPageViewModel
{
    /// <summary>How many entries the chart draws; the grid still lists them all.</summary>
    private const int ChartSlices = 12;

    private readonly Dictionary<string, WorkItem> _itemsByLabel = new(StringComparer.Ordinal);
    private readonly IClipboardService _clipboard;
    private readonly IDialogService _dialogs;

    public WorklistPageViewModel(IClipboardService clipboard, IDialogService dialogs)
        : base("worklist", "غير مصنف", "فئات وتجار ما زالوا بحاجة إلى قاعدة.")
    {
        ArgumentNullException.ThrowIfNull(clipboard);
        ArgumentNullException.ThrowIfNull(dialogs);
        _clipboard = clipboard;
        _dialogs = dialogs;
    }

    /// <summary>The categories the prompt offers, read from the rules in force.</summary>
    public IReadOnlyList<CategoryDefinition> Categories { get; set; } = [];

    /// <summary>Raised when the user picks a category for a row; the shell writes the rule.</summary>
    public event EventHandler<CategorizeRequest>? Categorize;

    [ObservableProperty]
    private PlotModel? _workChart;

    [ObservableProperty]
    private IReadOnlyList<WorkRow> _workRows = [];

    [ObservableProperty]
    private IReadOnlyList<Kpi> _kpis = [];

    [ObservableProperty]
    private string _copied = string.Empty;

    public override void Apply(ReportModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        var worklist = model.Worklist;
        _itemsByLabel.Clear();
        var slices = new List<ChartSlice>();
        var rows = new List<WorkRow>(worklist.Items.Count);

        foreach (var item in worklist.Items)
        {
            var label = string.Create(CultureInfo.InvariantCulture, $"{item.Category} · {item.Merchant}");
            _itemsByLabel[label] = item;
            rows.Add(new WorkRow(item.Category, item.Merchant, item.Count, item.Total));

            // A debit is stored as a negative amount and the value axis starts at zero, so the bar is drawn
            // to the size of the money that moved rather than to its sign.
            if (slices.Count < ChartSlices && item.Total != 0)
            {
                slices.Add(new ChartSlice(label, Math.Abs(item.Total)));
            }
        }

        WorkChart = slices.Count > 0 ? ChartFactory.Bars(slices) : null;
        WorkRows = rows;
        Kpis =
        [
            new Kpi("غير مصنّف", Figures.Count(worklist.UncategorizedCount),
                Figures.Money(worklist.UncategorizedAmount)),
            new Kpi("للمراجعة", Figures.Count(worklist.ReviewCount),
                Figures.Money(worklist.ReviewAmount)),
            new Kpi("الأسطر", Figures.Count(rows.Count)),
        ];
        Copied = string.Empty;
        HasData = true;
    }

    protected override void Clear()
    {
        _itemsByLabel.Clear();
        WorkChart = null;
        WorkRows = [];
        Kpis = [];
        Copied = string.Empty;
    }

    protected override DrillDownRequest? Describe(object? row)
        => row is WorkRow item ? new DrillDownRequest(Category: item.Category, Merchant: item.Merchant) : null;

    /// <summary>
    /// Every row here still needs a name, so picking one is the moment to give it: the prompt shows the merchant
    /// and the money behind it, and the shell turns the answer into a rule.
    /// </summary>
    protected override void OnRowSelected(object? row) => PromptForCategory(row as WorkRow);

    /// <summary>Asks again for the row that is already selected, for when the prompt was cancelled.</summary>
    [RelayCommand]
    private void CategorizeSelected() => PromptForCategory(SelectedRow as WorkRow);

    private void PromptForCategory(WorkRow? work)
    {
        if (work is null)
        {
            return;
        }

        // A rule copies the flow of the category it names, and a debit is spending while a credit is income,
        // so the other side's categories are not offered: they would file the merchant under the wrong flow.
        var flow = work.Total < 0 ? Flows.Expense : Flows.Income;
        var options = Categories
            .Where(category => string.Equals(category.Flow, flow, StringComparison.Ordinal))
            .ToArray();

        if (options.Length == 0)
        {
            options = [.. Categories];
        }

        if (options.Length == 0)
        {
            return;
        }

        var detail = string.Create(
            CultureInfo.InvariantCulture,
            $"{work.Merchant} · {work.Category} · {Figures.Count(work.Count)} حركة · {Figures.Money(Math.Abs(work.Total))}");

        if (_dialogs.PickCategory(detail, work.Merchant, options) is { } pick)
        {
            Categorize?.Invoke(this, new CategorizeRequest(work, pick));
        }
    }

    [RelayCommand]
    private void DrillWork(ChartSelection? selection)
    {
        if (selection is null || !_itemsByLabel.TryGetValue(selection.Label, out var item))
        {
            return;
        }

        RequestDrillDown(new DrillDownRequest(Category: item.Category, Merchant: item.Merchant));
    }

    /// <summary>Puts the merchant on the clipboard so it can be pasted into a new rule.</summary>
    [RelayCommand]
    private void CopyMerchant()
    {
        var merchant = (SelectedRow as WorkRow)?.Merchant;
        if (string.IsNullOrWhiteSpace(merchant))
        {
            return;
        }

        _clipboard.SetText(merchant);
        Copied = string.Create(CultureInfo.InvariantCulture, $"تم نسخ '{merchant}' - الصقه في appsettings.json.");
    }
}
