using System.Runtime.InteropServices;
using AlRajhiParser.Core;
using AlRajhiParser.Core.Classification;
using AlRajhiParser.Core.Reports;

namespace AlRajhiParser.Core.Reports;

public sealed class ReportModelBuilder : IReportModelBuilder
{
    private const string AbroadGroup = "تحويلات خارجية";

    /// <summary>The file named in the report header, so the reader knows what was summarised.</summary>
    private readonly string _databaseFile;

    /// <summary>Where the "generated at" stamp comes from, so a test can pin it.</summary>
    private readonly TimeProvider _timeProvider;

    public ReportModelBuilder(string databaseFile, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(databaseFile);

        _databaseFile = databaseFile;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public ReportModel Build(IReadOnlyList<StoredTransaction> rows, ICategoryClassifier classifier)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(classifier);

        if (rows.Count == 0) throw new InvalidOperationException("The database has no rows to report on.");

        var ordered = new Dated[rows.Count];
        for (var index = 0; index < rows.Count; index++) ordered[index].Row = rows[index];

        Array.Sort(ordered, static (left, right) =>
        {
            var compare = string.CompareOrdinal(left.Row.Date, right.Row.Date);
            if (compare != 0) return compare;
            compare = string.CompareOrdinal(left.Row.Time, right.Row.Time);
            return compare != 0 ? compare : left.Row.Id.CompareTo(right.Row.Id);
        });

        // Rows sharing a date are neighbours once sorted, so the month and the year are sliced once
        // per date instead of once per row.
        var months = new HashSet<string>(StringComparer.Ordinal);
        var date = string.Empty;
        var month = string.Empty;
        var year = string.Empty;
        for (var index = 0; index < ordered.Length; index++)
        {
            if (!string.Equals(date, ordered[index].Row.Date, StringComparison.Ordinal))
            {
                date = ordered[index].Row.Date;
                month = MonthOf(date);
                year = YearOf(date);
            }

            ordered[index].Month = month;
            ordered[index].Year = year;
            months.Add(month);
        }

        var accountState = new Dictionary<string, AccountState>(StringComparer.Ordinal);
        var flowState = new Dictionary<string, FlowState>(StringComparer.Ordinal);
        var yearState = new Dictionary<string, YearState>(StringComparer.Ordinal);
        var categoryState = new Dictionary<(string Category, string Group), AmountState>();
        var groupState = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var merchantState = new Dictionary<string, MerchantState>(StringComparer.Ordinal);
        var spentByMonth = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var spentByGroupMonth = new Dictionary<(string Group, string Month), decimal>();
        var spentByYear = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var pairState = new Dictionary<string, PairState>(StringComparer.Ordinal);
        var abroadCategory = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var abroadMonth = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var abroadRecipient = new Dictionary<string, MerchantState>(StringComparer.Ordinal);
        var savingsMonth = new Dictionary<string, FlowState>(StringComparer.Ordinal);
        var transferMonth = new Dictionary<string, FlowState>(StringComparer.Ordinal);
        var refundGroup = new Dictionary<string, decimal>(StringComparer.Ordinal);
        var uncategorizedWork = new Dictionary<(string Category, string Merchant), AmountState>();
        var reviewWork = new Dictionary<(string Category, string Merchant), AmountState>();

        var spent = 0m;
        var earned = 0m;
        var abroadNegative = 0m;
        var abroadSent = 0m;
        var abroadFees = 0m;
        var abroadReceived = 0m;
        var abroadRows = 0;
        var savingsRows = 0;
        var savingsPutIn = 0m;
        var savingsTakenOut = 0m;
        var savingsNet = 0m;
        var transferNet = 0m;
        var refundRows = 0;
        var refundNet = 0m;
        var refunded = 0m;
        var uncategorizedCount = 0;
        var uncategorizedAmount = 0m;
        var reviewCount = 0;
        var reviewAmount = 0m;

        foreach (ref var item in ordered.AsSpan())
        {
            var row = item.Row;
            var amount = row.Amount;
            var negative = amount < 0;
            var size = negative ? -amount : amount;

            ref var account = ref CollectionsMarshal.GetValueRefOrAddDefault(accountState, row.Account, out var seenAccount);
            if (!seenAccount)
            {
                account.From = row.Date;
                account.FirstAmount = amount;
                account.FirstBalance = row.Balance;
            }

            account.Rows++;
            account.To = row.Date;
            account.LastBalance = row.Balance;
            account.Movements += amount;

            ref var flow = ref CollectionsMarshal.GetValueRefOrAddDefault(flowState, row.Flow, out _);
            flow.Rows++;
            if (negative) flow.Out += size; else if (amount > 0) flow.In += amount;

            ref var yearTotal = ref CollectionsMarshal.GetValueRefOrAddDefault(yearState, item.Year, out _);
            yearTotal.Rows++;
            if (negative) yearTotal.Out += size; else if (amount > 0) yearTotal.In += amount;

            if (row.Flow is Flows.Expense or Flows.Refund or Flows.Fee or Flows.Income or Flows.Cash)
            {
                ref var pair = ref CollectionsMarshal.GetValueRefOrAddDefault(pairState, row.CategoryGroup, out _);
                if (negative) { pair.Paid += size; pair.OutRows++; } else if (amount > 0) { pair.Back += amount; pair.InRows++; }
            }

            if (row.Flow == Flows.Expense && negative)
            {
                spent += size;
                Add(spentByMonth, item.Month, size);
                Add(spentByGroupMonth, (row.CategoryGroup, item.Month), size);
                Add(spentByYear, item.Year, size);

                ref var category = ref CollectionsMarshal.GetValueRefOrAddDefault(categoryState, (row.Category, row.CategoryGroup), out _);
                category.Count++;
                category.Total += size;

                Add(groupState, row.CategoryGroup, size);

                ref var merchant = ref CollectionsMarshal.GetValueRefOrAddDefault(merchantState, row.Merchant, out _);
                merchant.Count++;
                merchant.Total += size;
                if (string.CompareOrdinal(row.Date, merchant.Last) > 0) merchant.Last = row.Date;
            }
            else if (row.Flow == Flows.Income && amount > 0)
            {
                earned += amount;
            }

            if (row.Flow == Flows.Savings)
            {
                savingsRows++;
                savingsNet += amount;
                if (negative) savingsPutIn += size; else if (amount > 0) savingsTakenOut += amount;
                FlowAdd(savingsMonth, item.Month, amount, size, negative);
            }

            if (row.Flow == Flows.Refund)
            {
                refundRows++;
                refundNet += amount;
                if (amount > 0)
                {
                    refunded += amount;
                    Add(refundGroup, row.CategoryGroup, amount);
                }
            }

            if (row.Flow == Flows.Uncategorized)
            {
                uncategorizedCount++;
                uncategorizedAmount += amount;
                AmountAdd(uncategorizedWork, (row.Category, row.Merchant), amount);
            }

            if (negative && classifier.IsReview(row.Category))
            {
                reviewCount++;
                reviewAmount += amount;
                AmountAdd(reviewWork, (row.Category, row.Merchant), amount);
            }

            if (row.CategoryGroup == AbroadGroup)
            {
                abroadRows++;
                if (negative)
                {
                    abroadNegative += amount;
                    if (row.Flow == Flows.Transfer) abroadSent += size;
                    else if (row.Flow == Flows.Fee) abroadFees += size;

                    Add(abroadCategory, row.Category, size);
                    Add(abroadMonth, item.Month, size);

                    ref var recipient = ref CollectionsMarshal.GetValueRefOrAddDefault(abroadRecipient, row.Merchant, out _);
                    recipient.Count++;
                    recipient.Total += size;
                    if (string.CompareOrdinal(row.Date, recipient.Last) > 0) recipient.Last = row.Date;
                }
                else if (amount > 0)
                {
                    abroadReceived += amount;
                }
            }

            if (row.Flow == Flows.Transfer && row.Category == CategoryClassifier.InternalTransferCategory)
            {
                transferNet += amount;
                FlowAdd(transferMonth, item.Month, amount, size, negative);
            }
        }

        var monthList = months.ToList();
        monthList.Sort(StringComparer.Ordinal);

        var orderedGroups = groupState
            .Select(pair => new NamedTotal(pair.Key, pair.Value))
            .OrderByDescending(item => item.Total)
            .ToList();

        var header = new ReportHeader(_databaseFile, ordered[0].Row.Date, ordered[^1].Row.Date, accountState.Count, ordered.Length, _timeProvider.GetLocalNow().DateTime);

        var totals = new ReportTotals(
            monthList.Count,
            ordered.Length,
            spent,
            earned,
            savingsNet,
            earned - spent,
            -abroadNegative,
            uncategorizedCount,
            uncategorizedAmount,
            reviewCount,
            reviewAmount);

        var flows = flowState
            .Select(pair => new FlowSummary(pair.Key, pair.Value.Rows, pair.Value.Out, pair.Value.In))
            .OrderByDescending(line => line.Out)
            .ToList();

        var categories = categoryState
            .Select(pair => new CategorySummary(pair.Key.Category, pair.Key.Group, pair.Value.Count, pair.Value.Total))
            .OrderByDescending(line => line.Total)
            .ToList();

        var expensesByMonth = new List<MonthlyTotal>(monthList.Count);
        foreach (var name in monthList) expensesByMonth.Add(new MonthlyTotal(name, Lookup(spentByMonth, name)));

        var merchants = merchantState
            .Select(pair => new MerchantSummary(pair.Key, pair.Value.Count, pair.Value.Total, pair.Value.Last))
            .OrderByDescending(item => item.Total)
            .ToList();

        var abroadByCategory = abroadCategory
            .Select(pair => new NamedTotal(pair.Key, pair.Value))
            .OrderByDescending(item => item.Total)
            .ToList();

        var abroadByMonth = new List<MonthlyTotal>();
        foreach (var name in monthList)
        {
            var total = Lookup(abroadMonth, name);
            if (total > 0) abroadByMonth.Add(new MonthlyTotal(name, total));
        }

        var abroadByRecipient = abroadRecipient
            .Select(pair => new MerchantSummary(pair.Key, pair.Value.Count, pair.Value.Total, pair.Value.Last))
            .OrderByDescending(item => item.Total)
            .ToList();

        var pairs = pairState
            .Where(pair => pair.Value.Paid > 0 && pair.Value.Back > 0)
            .Select(pair => new OppositePair(pair.Key, pair.Value.Paid, pair.Value.Back, pair.Value.OutRows, pair.Value.InRows))
            .OrderByDescending(line => line.Paid)
            .ToList();

        var refundsByGroup = refundGroup
            .Select(pair => new NamedTotal(pair.Key, pair.Value))
            .OrderByDescending(item => item.Total)
            .ToList();

        var years = new List<YearSummary>();
        foreach (var name in yearState.Keys.OrderBy(key => key, StringComparer.Ordinal))
        {
            var state = yearState[name];
            years.Add(new YearSummary(name, state.Rows, state.Out, state.In, Lookup(spentByYear, name)));
        }

        var reconciliation = new List<ReconciliationRow>();
        foreach (var name in accountState.Keys.OrderBy(key => key, StringComparer.Ordinal))
        {
            var state = accountState[name];
            var opening = state.FirstBalance - state.FirstAmount;
            var closing = state.LastBalance;
            reconciliation.Add(new ReconciliationRow(name, state.Rows, state.From, state.To, opening, closing, state.Movements, state.Movements - (closing - opening)));
        }

        // A pair that is both uncategorised and under review is one line in the work list, and the
        // uncategorised rows come first because that is the order the rows were concatenated in.
        var workKeys = new List<(string Category, string Merchant)>();
        var workState = new Dictionary<(string Category, string Merchant), AmountState>();
        foreach (var pair in uncategorizedWork)
        {
            workKeys.Add(pair.Key);
            workState[pair.Key] = pair.Value;
        }

        foreach (var pair in reviewWork)
        {
            ref var state = ref CollectionsMarshal.GetValueRefOrAddDefault(workState, pair.Key, out var exists);
            if (!exists) workKeys.Add(pair.Key);
            state.Count += pair.Value.Count;
            state.Total += pair.Value.Total;
        }

        var worklist = new List<WorkItem>(workKeys.Count);
        foreach (var key in workKeys)
        {
            var state = workState[key];
            worklist.Add(new WorkItem(key.Category, key.Merchant, state.Count, state.Total));
        }

        worklist = [.. worklist.OrderBy(item => item.Total)];

        return new ReportModel(
            header,
            totals,
            flows,
            categories,
            orderedGroups,
            expensesByMonth,
            MonthlyMatrix(monthList, orderedGroups, spentByMonth, spentByGroupMonth),
            merchants,
            new SavingsReport(savingsRows, savingsPutIn, savingsTakenOut, savingsNet, FlowMonths(monthList, savingsMonth)),
            FlowMonths(monthList, transferMonth),
            transferNet,
            new AbroadReport(abroadSent, abroadFees, abroadReceived, abroadRows, abroadByCategory, abroadByMonth, abroadByRecipient),
            new OppositeReport(refunded, refundRows, refundNet, pairs, refundsByGroup),
            years,
            reconciliation,
            reconciliation.Sum(row => row.Gap),
            new WorkListReport(uncategorizedCount, uncategorizedAmount, reviewCount, reviewAmount, worklist));
    }

    /// <summary>The month a stored ISO date falls in, or the date itself if it is malformed.</summary>
    private static string MonthOf(string date) => date.Length >= 7 ? date[..7] : date;

    /// <summary>The year a stored ISO date falls in, or the date itself if it is malformed.</summary>
    private static string YearOf(string date) => date.Length >= 4 ? date[..4] : date;

    /// <summary>Adds to a running total, creating the entry the first time it is seen.</summary>
    private static void Add<TKey>(Dictionary<TKey, decimal> totals, TKey key, decimal value) where TKey : notnull
        => totals[key] = totals.TryGetValue(key, out var total) ? total + value : value;

    /// <summary>A month or year with nothing in it reads as zero rather than being missing.</summary>
    private static decimal Lookup(Dictionary<string, decimal> totals, string key)
        => totals.TryGetValue(key, out var total) ? total : 0m;

    /// <summary>One month of a two-sided flow: what left, what came in, and the difference.</summary>
    private static void FlowAdd(Dictionary<string, FlowState> months, string month, decimal amount, decimal size, bool negative)
    {
        ref var state = ref CollectionsMarshal.GetValueRefOrAddDefault(months, month, out _);
        if (negative) state.Out += size; else if (amount > 0) state.In += amount;
        state.Net += amount;
    }

    /// <summary>One category-and-merchant pair that still needs naming.</summary>
    private static void AmountAdd(Dictionary<(string Category, string Merchant), AmountState> totals, (string Category, string Merchant) key, decimal amount)
    {
        ref var state = ref CollectionsMarshal.GetValueRefOrAddDefault(totals, key, out _);
        state.Count++;
        state.Total += amount;
    }

    /// <summary>The months a two-sided flow moved in, so an empty month is not a row of zeros.</summary>
    private static List<FlowMonth> FlowMonths(List<string> months, Dictionary<string, FlowState> byMonth)
    {
        var result = new List<FlowMonth>();
        foreach (var month in months)
        {
            if (!byMonth.TryGetValue(month, out var state)) continue;
            if (state.Out == 0 && state.In == 0) continue;
            result.Add(new FlowMonth(month, state.Out, state.In, state.Net));
        }

        return result;
    }

    /// <summary>The biggest ten groups against the last twelve months, which is what a page holds.</summary>
    private static MonthlyMatrix MonthlyMatrix(
        List<string> months,
        List<NamedTotal> groups,
        Dictionary<string, decimal> spentByMonth,
        Dictionary<(string Group, string Month), decimal> spentByGroupMonth)
    {
        var shown = months.TakeLast(12).ToList();

        var rows = new List<MonthlyGroupRow>();
        foreach (var group in groups.Take(10))
        {
            var perMonth = new List<decimal>(shown.Count);
            foreach (var month in shown)
                perMonth.Add(spentByGroupMonth.TryGetValue((group.Label, month), out var total) ? total : 0m);
            rows.Add(new MonthlyGroupRow(group.Label, group.Total, perMonth));
        }

        var monthTotals = new List<decimal>(shown.Count);
        foreach (var month in shown) monthTotals.Add(Lookup(spentByMonth, month));

        return new MonthlyMatrix(shown, rows, monthTotals);
    }

    /// <summary>A row with the month and the year it falls in, worked out once instead of per figure.</summary>
    private struct Dated
    {
        public StoredTransaction Row;
        public string Month;
        public string Year;
    }

    private struct AccountState
    {
        public int Rows;
        public string From;
        public string To;
        public decimal FirstAmount;
        public decimal FirstBalance;
        public decimal LastBalance;
        public decimal Movements;
    }

    private struct FlowState
    {
        public int Rows;
        public decimal Out;
        public decimal In;
        public decimal Net;
    }

    private struct YearState
    {
        public int Rows;
        public decimal Out;
        public decimal In;
    }

    private struct AmountState
    {
        public int Count;
        public decimal Total;
    }

    private struct MerchantState
    {
        public int Count;
        public decimal Total;
        public string Last;
    }

    private struct PairState
    {
        public decimal Paid;
        public decimal Back;
        public int OutRows;
        public int InRows;
    }
}
