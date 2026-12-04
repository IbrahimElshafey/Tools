namespace AlRajhiParser.Core;

/// <summary>What the report says about itself, before any figure is drawn.</summary>
public sealed record ReportHeader(
    string DatabaseFile,
    string From,
    string To,
    int Accounts,
    int RowCount,
    DateTime GeneratedAt);

/// <summary>The headline figures, so every renderer shows the same totals.</summary>
public sealed record ReportTotals(
    int Months,
    int Rows,
    decimal Spent,
    decimal Earned,
    decimal Saved,
    decimal Net,
    decimal AbroadSent,
    int UncategorizedCount,
    decimal UncategorizedAmount,
    int ReviewCount,
    decimal ReviewAmount);

/// <summary>One row of the flow table: how much went out, how much came in, over how many rows.</summary>
public sealed record FlowSummary(string Flow, int Count, decimal Out, decimal In);

/// <summary>One category's spending, with the group it belongs to.</summary>
public sealed record CategorySummary(string Category, string Group, int Count, decimal Total);

/// <summary>A labelled amount, used wherever a pie or a bar needs one.</summary>
public sealed record NamedTotal(string Label, decimal Total);

/// <summary>One month's total.</summary>
public sealed record MonthlyTotal(string Month, decimal Total);

/// <summary>One group's total plus its value in each of the matrix's months.</summary>
public sealed record MonthlyGroupRow(string Group, decimal Total, IReadOnlyList<decimal> PerMonth);

/// <summary>The months-by-groups grid: which group took how much, when.</summary>
public sealed record MonthlyMatrix(
    IReadOnlyList<string> Months,
    IReadOnlyList<MonthlyGroupRow> Groups,
    IReadOnlyList<decimal> MonthTotals);

/// <summary>One merchant's spending, with the date it was last seen.</summary>
public sealed record MerchantSummary(string Merchant, int Count, decimal Total, string Last);

/// <summary>One month of a two-sided flow: what left, what came back, and the difference.</summary>
public sealed record FlowMonth(string Month, decimal Out, decimal In, decimal Net);

/// <summary>What was put aside and what was taken back.</summary>
public sealed record SavingsReport(
    int Rows,
    decimal PutIn,
    decimal TakenOut,
    decimal Net,
    IReadOnlyList<FlowMonth> Months);

/// <summary>Money sent abroad: the transfer, its fees, and who received it.</summary>
public sealed record AbroadReport(
    decimal Sent,
    decimal Fees,
    decimal Received,
    int Rows,
    IReadOnlyList<NamedTotal> ByCategory,
    IReadOnlyList<MonthlyTotal> ByMonth,
    IReadOnlyList<MerchantSummary> ByRecipient);

/// <summary>One group where money went out and some of it came back.</summary>
public sealed record OppositePair(string Group, decimal Paid, decimal Back, int OutRows, int InRows);

/// <summary>Refunds, and the groups where a payment and its refund both appear.</summary>
public sealed record OppositeReport(
    decimal Refunded,
    int RefundRows,
    decimal Net,
    IReadOnlyList<OppositePair> Pairs,
    IReadOnlyList<NamedTotal> ByGroup);

/// <summary>One year's totals, with the part of it that was spending.</summary>
public sealed record YearSummary(string Year, int Rows, decimal Out, decimal In, decimal Expenses);

/// <summary>One account's opening and closing balance against the movements stored for it.</summary>
public sealed record ReconciliationRow(
    string Account,
    int Rows,
    string From,
    string To,
    decimal Opening,
    decimal Closing,
    decimal Movements,
    decimal Gap);

/// <summary>One category-and-merchant pair that still needs naming.</summary>
public sealed record WorkItem(string Category, string Merchant, int Count, decimal Total);

/// <summary>What is still unnamed, and how much of the spending it accounts for.</summary>
public sealed record WorkListReport(
    int UncategorizedCount,
    decimal UncategorizedAmount,
    int ReviewCount,
    decimal ReviewAmount,
    IReadOnlyList<WorkItem> Items);

/// <summary>
/// Every figure the PDF, and any later renderer, draws. Built once from the stored rows so no two
/// outputs can disagree; it holds numbers, never formatted text.
/// </summary>
public sealed record ReportModel(
    ReportHeader Header,
    ReportTotals Totals,
    IReadOnlyList<FlowSummary> Flows,
    IReadOnlyList<CategorySummary> Categories,
    IReadOnlyList<NamedTotal> Groups,
    IReadOnlyList<MonthlyTotal> ExpensesByMonth,
    MonthlyMatrix Monthly,
    IReadOnlyList<MerchantSummary> Merchants,
    SavingsReport Savings,
    IReadOnlyList<FlowMonth> InternalTransfers,
    decimal InternalTransferNet,
    AbroadReport Abroad,
    OppositeReport OppositePairs,
    IReadOnlyList<YearSummary> Years,
    IReadOnlyList<ReconciliationRow> Reconciliation,
    decimal ReconciliationGap,
    WorkListReport Worklist);
