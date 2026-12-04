using System.Globalization;
using System.Runtime.Versioning;

namespace AlRajhiParser;

/// <summary>
/// Builds the one PDF that answers the questions the database is kept for: where the money went, how
/// much of it left every month, what was paid against what came back, and what is still unnamed.
///
/// The figures come from the rows already stored - the same Flow, CategoryGroup and Category columns
/// the queries in the Queries folder read - so the report and the SQL answers can never disagree.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class PdfReporter
{
    public const string FolderName = "Reports";

    private const string OtherLabel = "أخرى / Other";

    public static string Write(
        string databasePath,
        IReadOnlyList<StoredTransaction> rows,
        CategoryClassifier classifier,
        string? outputPath = null)
    {
        if (rows.Count == 0) throw new InvalidOperationException("The database has no rows to report on.");

        var ordered = rows
            .OrderBy(row => row.Date, StringComparer.Ordinal)
            .ThenBy(row => row.Time, StringComparer.Ordinal)
            .ThenBy(row => row.Id)
            .ToList();

        var months = ordered.Select(row => MonthOf(row.Date)).Distinct().OrderBy(month => month, StringComparer.Ordinal).ToList();
        var from = ordered[0].Date;
        var to = ordered[^1].Date;
        var accounts = ordered.Select(row => row.Account).Distinct().Count();

        var expenses = ordered.Where(row => row.Flow == Flows.Expense && row.Amount < 0).ToList();
        var income = ordered.Where(row => row.Flow == Flows.Income && row.Amount > 0).ToList();

        var spent = expenses.Sum(row => -row.Amount);
        var earned = income.Sum(row => row.Amount);
        var saved = ordered.Where(row => row.Flow == Flows.Savings).Sum(row => row.Amount);
        var review = ordered.Where(row => classifier.IsReview(row.Category) && row.Amount < 0).ToList();
        var uncategorized = ordered.Where(row => row.Flow == Flows.Uncategorized).ToList();
        var abroad = ordered.Where(row => row.CategoryGroup == "تحويلات خارجية").ToList();

        var subtitle = $"{Path.GetFileName(databasePath)}  ·  {from} → {to}  ·  {accounts} accounts  ·  {ordered.Count:N0} rows";

        using var canvas = new ReportCanvas("تقرير الحساب", "Al Rajhi account report", subtitle);

        Overview();
        Categories();
        Groups();
        MonthlyMatrix();
        Merchants();
        SavingsAndTransfers();
        Abroad();
        OppositePairs();
        YearlyAndReconciliation();
        WorkList();

        var path = outputPath ?? DefaultPath(databasePath);
        return canvas.Save(path);

        // ---------------------------------------------------------------- page 1
        void Overview()
        {
            canvas.Cover($"تم إنشاؤه في {DateTime.Now:yyyy-MM-dd HH:mm}");

            canvas.Kpis(
                ("إجمالي المصروفات / Expenses", ReportCanvas.Money(spent)),
                ("إجمالي الدخل / Income", ReportCanvas.Money(earned)),
                ("صافي التدفق / Net", ReportCanvas.Money(earned - spent)),
                ("عدد الحركات / Rows", $"{ordered.Count:N0}"));

            canvas.Kpis(
                ("تحويلات خارجية / Abroad", ReportCanvas.Money(-abroad.Where(row => row.Amount < 0).Sum(row => row.Amount))),
                ("مدخرات / Savings", ReportCanvas.Money(saved)),
                ("غير مصنّف / Uncategorized", $"{uncategorized.Count:N0}"),
                ("بحاجة لمراجعة / To review", $"{review.Count:N0}"));

            var flows = ordered
                .GroupBy(row => row.Flow)
                .Select(group => new FlowLine(
                    group.Key,
                    group.Count(),
                    group.Where(row => row.Amount < 0).Sum(row => -row.Amount),
                    group.Where(row => row.Amount > 0).Sum(row => row.Amount)))
                .OrderByDescending(line => line.Out)
                .ToList();

            canvas.Section("توزيع الأموال الخارجة", "Where the money that left went", 500);
            canvas.Pie(
                "",
                flows.Where(line => line.Out > 0)
                    .Select((line, index) => new ReportSlice(FlowName(line.Flow), line.Out, ReportCanvas.ColorAt(index)))
                    .ToList(),
                "الإجمالي",
                flows.Sum(line => line.Out),
                330);

            canvas.Section("ملخص التدفقات", "Every flow, with what went out and what came in", 360);
            canvas.Table(
                new[] { "التدفق / Flow", "Rows", "Out", "In", "Net" },
                flows.Select(line => new[]
                {
                    FlowName(line.Flow),
                    $"{line.Count:N0}",
                    line.Out == 0 ? "" : ReportCanvas.Money(line.Out),
                    line.In == 0 ? "" : ReportCanvas.Money(line.In),
                    ReportCanvas.Money(line.In - line.Out),
                }).ToList(),
                new[] { 34, 12, 18, 18, 18 },
                new[] { false, true, true, true, true });

            canvas.Note("المصروفات هي الأموال الخارجة التي صنّفها قاعدة التصنيف؛ التحويلات والمدخرات ليست مصروفاً.");
        }

        // ---------------------------------------------------------------- page 2
        void Categories()
        {
            var byCategory = expenses
                .GroupBy(row => (row.Category, row.CategoryGroup))
                .Select(group => new CategoryLine(
                    group.Key.Category,
                    group.Key.CategoryGroup,
                    group.Count(),
                    group.Sum(row => -row.Amount)))
                .OrderByDescending(line => line.Total)
                .ToList();

            canvas.Section("المصروفات حسب التصنيف", "Expenses by category, biggest first", 620);
            canvas.Kpis(
                ("عدد التصنيفات / Categories", $"{byCategory.Count:N0}"),
                ("أكبر تصنيف / Biggest", byCategory.Count > 0 ? byCategory[0].Category : "-"),
                ("متوسط شهري / Per month", ReportCanvas.Money(months.Count == 0 ? 0 : spent / months.Count)),
                ("الفترة / Months", $"{months.Count:N0}"));

            canvas.Pie(
                "أكبر عشرة تصنيفات وكل ما تبقى",
                Top(byCategory.Select(line => (line.Category, line.Total)), 10, OtherLabel),
                "إجمالي المصروفات",
                spent,
                340);

            canvas.Section("التصنيفات بالتفصيل", "Every category with its share of the spending");
            canvas.Table(
                new[] { "التصنيف / Category", "المجموعة / Group", "Rows", "Total", "Per month", "Share" },
                byCategory.Select(line => new[]
                {
                    line.Category,
                    line.Group,
                    $"{line.Count:N0}",
                    ReportCanvas.Money(line.Total),
                    ReportCanvas.Money(months.Count == 0 ? 0 : line.Total / months.Count),
                    $"{(spent == 0 ? 0 : 100m * line.Total / spent):0.0}%",
                }).ToList(),
                new[] { 30, 24, 10, 16, 16, 10 },
                new[] { false, false, true, true, true, true });
        }

        // ---------------------------------------------------------------- page 3
        void Groups()
        {
            var byGroup = expenses
                .GroupBy(row => row.CategoryGroup)
                .Select(group => (Label: group.Key, Total: group.Sum(row => -row.Amount)))
                .OrderByDescending(item => item.Total)
                .ToList();

            var byMonth = months
                .Select(month => (Label: month, Total: expenses.Where(row => MonthOf(row.Date) == month).Sum(row => -row.Amount)))
                .ToList();

            canvas.Section("المصروفات حسب المجموعة", "Expenses by group: the bucket a category and its refund share", 520);
            canvas.Pie(
                "كل مجموعة وموقعها من إجمالي المصروفات",
                Top(byGroup, 12, OtherLabel),
                "إجمالي المصروفات",
                spent,
                360);

            canvas.Section("المصروفات شهرياً", "What each month cost");
            canvas.Bars(
                "",
                byMonth.TakeLast(18).ToList(),
                30);

            canvas.Note(months.Count > 18
                ? "يُعرض آخر 18 شهراً؛ الملف الكامل في التقرير الشهري أدناه."
                : "كل شهر في قاعدة البيانات.");
        }

        // ---------------------------------------------------------------- page 4
        void MonthlyMatrix()
        {
            var groups = expenses
                .GroupBy(row => row.CategoryGroup)
                .Select(group => (Label: group.Key, Total: group.Sum(row => -row.Amount)))
                .OrderByDescending(item => item.Total)
                .Take(10)
                .ToList();

            var shown = months.TakeLast(12).ToList();

            canvas.Section("المصروفات الشهرية حسب المجموعة", "Each month against the groups it was spent on", 500);

            var headers = new List<string> { "المجموعة / Group" };
            headers.AddRange(shown);
            headers.Add("Total");

            var tableRows = new List<string[]>();
            foreach (var group in groups)
            {
                var row = new List<string> { group.Label };
                foreach (var month in shown)
                {
                    var total = expenses
                        .Where(entry => entry.CategoryGroup == group.Label && MonthOf(entry.Date) == month)
                        .Sum(entry => -entry.Amount);
                    row.Add(total == 0 ? "" : ReportCanvas.Whole(total));
                }

                row.Add(ReportCanvas.Whole(group.Total));
                tableRows.Add(row.ToArray());
            }

            var monthTotals = shown
                .Select(month => expenses.Where(entry => MonthOf(entry.Date) == month).Sum(entry => -entry.Amount))
                .ToList();

            var totalRow = new List<string> { "الإجمالي / Total" };
            totalRow.AddRange(monthTotals.Select(ReportCanvas.Whole));
            totalRow.Add(ReportCanvas.Whole(monthTotals.Sum()));
            tableRows.Add(totalRow.ToArray());

            var weights = new List<int> { 26 };
            weights.AddRange(shown.Select(_ => 8));
            weights.Add(12);

            var numeric = new List<bool> { false };
            numeric.AddRange(shown.Select(_ => true));
            numeric.Add(true);

            canvas.Table(headers, tableRows, weights, numeric);
            canvas.Note("الأرقام بالريال، بلا كسور، لتبقى الأعمدة قابلة للقراءة. المصروفات فقط: التحويلات والمدخرات ليست هنا.");
        }

        // ---------------------------------------------------------------- page 5
        void Merchants()
        {
            var byMerchant = expenses
                .GroupBy(row => row.Merchant)
                .Select(group => new
                {
                    Merchant = group.Key,
                    Count = group.Count(),
                    Total = group.Sum(row => -row.Amount),
                    Last = group.Max(row => row.Date),
                })
                .OrderByDescending(item => item.Total)
                .ToList();

            canvas.Section("أعلى التجار", "The merchants that took the most money", 470);

            canvas.Pie(
                "أكبر عشرة تجار وكل من تبقى",
                Top(byMerchant.Select(item => (item.Merchant, item.Total)), 10, OtherLabel),
                "إجمالي المصروفات",
                spent,
                340);

            canvas.Table(
                new[] { "التاجر / Merchant", "Rows", "Total", "Average", "Share", "Last" },
                byMerchant.Take(25).Select(item => new[]
                {
                    item.Merchant,
                    $"{item.Count:N0}",
                    ReportCanvas.Money(item.Total),
                    ReportCanvas.Money(item.Total / item.Count),
                    $"{(spent == 0 ? 0 : 100m * item.Total / spent):0.0}%",
                    item.Last,
                }).ToList(),
                new[] { 38, 10, 17, 15, 10, 14 },
                new[] { false, true, true, true, true, true });

            canvas.Note($"التاجر مستخرج من ملاحظة الحركة. {review.Count:N0} حركة شراء ما زالت بلا اسم تاجر معروف، وقائمتها في آخر صفحة.");
        }

        // ---------------------------------------------------------------- page 6
        void SavingsAndTransfers()
        {
            var savings = ordered.Where(row => row.Flow == Flows.Savings).ToList();
            var internalTransfers = ordered
                .Where(row => row.Flow == Flows.Transfer && row.Category == CategoryClassifier.InternalTransferCategory)
                .ToList();

            canvas.Section("المدخرات", "What was put aside and what was taken back", 340);

            canvas.Kpis(
                ("عدد الحركات / Rows", $"{savings.Count:N0}"),
                ("أُدخل / Put in", ReportCanvas.Money(-savings.Where(row => row.Amount < 0).Sum(row => row.Amount))),
                ("أُخرج / Taken out", ReportCanvas.Money(savings.Where(row => row.Amount > 0).Sum(row => row.Amount))),
                ("الصافي / Net", ReportCanvas.Money(savings.Sum(row => row.Amount))));

            var savingsMonths = months
                .Select(month =>
                {
                    var slice = savings.Where(row => MonthOf(row.Date) == month).ToList();
                    return new[]
                    {
                        month,
                        ReportCanvas.Money(-slice.Where(row => row.Amount < 0).Sum(row => row.Amount)),
                        ReportCanvas.Money(slice.Where(row => row.Amount > 0).Sum(row => row.Amount)),
                        ReportCanvas.Money(slice.Sum(row => row.Amount)),
                    };
                })
                .Where(row => row[1] != "0.00" || row[2] != "0.00")
                .ToList();

            canvas.Table(
                new[] { "Month", "Put in", "Taken out", "Net" },
                savingsMonths,
                new[] { 25, 25, 25, 25 },
                new[] { false, true, true, true });

            canvas.Note("حركة الادخار تظهر مرتين - مرة خارجة من الحساب الجاري ومرة داخلة إلى حساب الادخار - لذلك يكون صافي الشهر صفراً عندما يكون الحسابان في قاعدة البيانات.");

            canvas.Section("التحويلات الداخلية", "Movements between the holder's own accounts");

            var transferMonths = months
                .Select(month =>
                {
                    var slice = internalTransfers.Where(row => MonthOf(row.Date) == month).ToList();
                    return new[]
                    {
                        month,
                        ReportCanvas.Money(slice.Where(row => row.Amount < 0).Sum(row => -row.Amount)),
                        ReportCanvas.Money(slice.Where(row => row.Amount > 0).Sum(row => row.Amount)),
                        ReportCanvas.Money(slice.Sum(row => row.Amount)),
                    };
                })
                .Where(row => row[1] != "0.00" || row[2] != "0.00")
                .ToList();

            canvas.Table(
                new[] { "Month", "Out", "In", "Net" },
                transferMonths,
                new[] { 25, 25, 25, 25 },
                new[] { false, true, true, true });

            var netTransfer = internalTransfers.Sum(row => row.Amount);
            canvas.Note(netTransfer == 0
                ? "كل تحويل داخلي ظهر بطرفيه، فالصافي صفر: المال لم يخرج."
                : $"صافي التحويلات الداخلية {ReportCanvas.Money(netTransfer)} ريال، أي أن أحد أطراف التحويل ليس في قاعدة البيانات.");
        }

        // ---------------------------------------------------------------- page 7
        void Abroad()
        {
            var sent = abroad.Where(row => row.Flow == Flows.Transfer && row.Amount < 0).Sum(row => -row.Amount);
            var fees = abroad.Where(row => row.Flow == Flows.Fee && row.Amount < 0).Sum(row => -row.Amount);
            var received = abroad.Where(row => row.Amount > 0).Sum(row => row.Amount);

            canvas.Section("التحويلات الخارجية", "Money sent abroad and what sending it cost", 580);

            canvas.Kpis(
                ("أُرسل / Sent", ReportCanvas.Money(sent)),
                ("الرسوم / Fees", ReportCanvas.Money(fees)),
                ("مُستلم / Received", ReportCanvas.Money(received)),
                ("عدد الحركات / Rows", $"{abroad.Count:N0}"));

            var byCategory = abroad
                .Where(row => row.Amount < 0)
                .GroupBy(row => row.Category)
                .Select(group => (Label: group.Key, Total: group.Sum(row => -row.Amount)))
                .OrderByDescending(item => item.Total)
                .ToList();

            canvas.Pie(
                "التحويل نفسه مقابل رسومه",
                byCategory.Select((item, index) => new ReportSlice(item.Label, item.Total, ReportCanvas.ColorAt(index))).ToList(),
                "الإجمالي",
                byCategory.Sum(item => item.Total),
                300);

            var byMonth = months
                .Select(month => (Label: month, Total: abroad.Where(row => MonthOf(row.Date) == month && row.Amount < 0).Sum(row => -row.Amount)))
                .Where(item => item.Total > 0)
                .ToList();

            canvas.Bars("ما أُرسل كل شهر", byMonth.TakeLast(16).ToList(), 30);

            var byRecipient = abroad
                .Where(row => row.Amount < 0)
                .GroupBy(row => row.Merchant)
                .Select(group => new
                {
                    Merchant = group.Key,
                    Count = group.Count(),
                    Total = group.Sum(row => -row.Amount),
                    Last = group.Max(row => row.Date),
                })
                .OrderByDescending(item => item.Total)
                .ToList();

            canvas.Section("المستفيدون", "Who the money was sent to");
            canvas.Table(
                new[] { "المستفيد / Recipient", "Rows", "Total", "Average", "Last" },
                byRecipient.Select(item => new[]
                {
                    item.Merchant,
                    $"{item.Count:N0}",
                    ReportCanvas.Money(item.Total),
                    ReportCanvas.Money(item.Total / item.Count),
                    item.Last,
                }).ToList(),
                new[] { 40, 10, 18, 16, 16 },
                new[] { false, true, true, true, true });
        }

        // ---------------------------------------------------------------- page 8
        void OppositePairs()
        {
            var pairs = ordered
                .Where(row => row.Flow is Flows.Expense or Flows.Refund or Flows.Fee or Flows.Income or Flows.Cash)
                .GroupBy(row => row.CategoryGroup)
                .Select(group => new PairLine(
                    group.Key,
                    group.Where(row => row.Amount < 0).Sum(row => -row.Amount),
                    group.Where(row => row.Amount > 0).Sum(row => row.Amount),
                    group.Where(row => row.Amount < 0).Count(),
                    group.Where(row => row.Amount > 0).Count()))
                .Where(line => line.Paid > 0 && line.Back > 0)
                .OrderByDescending(line => line.Paid)
                .ToList();

            canvas.Section("المدفوع مقابل المسترد", "Opposite pairs: what was paid against what came back", 320);

            var refunded = ordered.Where(row => row.Flow == Flows.Refund && row.Amount > 0).Sum(row => row.Amount);
            canvas.Kpis(
                ("إجمالي المسترد / Refunded", ReportCanvas.Money(refunded)),
                ("مجموعات بها استرداد / Groups", $"{pairs.Count:N0}"),
                ("عدد حركات الاسترداد / Refund rows", $"{ordered.Count(row => row.Flow == Flows.Refund):N0}"),
                ("صافي الاسترداد / Net", ReportCanvas.Money(ordered.Where(row => row.Flow == Flows.Refund).Sum(row => row.Amount))));

            canvas.Table(
                new[] { "المجموعة / Group", "Paid", "Back", "Net", "Out rows", "In rows" },
                pairs.Select(line => new[]
                {
                    line.Group,
                    ReportCanvas.Money(line.Paid),
                    ReportCanvas.Money(line.Back),
                    ReportCanvas.Money(line.Back - line.Paid),
                    $"{line.OutRows:N0}",
                    $"{line.InRows:N0}",
                }).ToList(),
                new[] { 30, 17, 17, 17, 10, 10 },
                new[] { false, true, true, true, true, true });

            canvas.Note("كل مجموعة تجمع التصنيف وضده، فيظهر المدفوع والمسترد في صف واحد بدل أن يتفرقا بين تصنيفين.");

            var byRefundGroup = ordered
                .Where(row => row.Flow == Flows.Refund && row.Amount > 0)
                .GroupBy(row => row.CategoryGroup)
                .Select(group => (Label: group.Key, Total: group.Sum(row => row.Amount)))
                .OrderByDescending(item => item.Total)
                .ToList();

            canvas.Pie(
                "الاستردادات حسب المجموعة",
                Top(byRefundGroup, 8, OtherLabel),
                "إجمالي المسترد",
                refunded,
                300);
        }

        // ---------------------------------------------------------------- page 9
        void YearlyAndReconciliation()
        {
            var years = ordered
                .GroupBy(row => YearOf(row.Date))
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group => new
                {
                    Year = group.Key,
                    Out = group.Where(row => row.Amount < 0).Sum(row => -row.Amount),
                    In = group.Where(row => row.Amount > 0).Sum(row => row.Amount),
                    Rows = group.Count(),
                })
                .ToList();

            canvas.Section("الملخص السنوي", "Year by year");
            canvas.Table(
                new[] { "السنة / Year", "Rows", "Out", "In", "Net" },
                years.Select(year => new[]
                {
                    year.Year,
                    $"{year.Rows:N0}",
                    ReportCanvas.Money(year.Out),
                    ReportCanvas.Money(year.In),
                    ReportCanvas.Money(year.In - year.Out),
                }).ToList(),
                new[] { 22, 14, 22, 22, 20 },
                new[] { false, true, true, true, true });

            canvas.Pie(
                "المصروفات حسب السنة",
                years.Select((year, index) => new ReportSlice(
                    year.Year,
                    expenses.Where(row => YearOf(row.Date) == year.Year).Sum(row => -row.Amount),
                    ReportCanvas.ColorAt(index))).ToList(),
                "إجمالي المصروفات",
                spent,
                290);

            canvas.Section("المطابقة", "Does the stored history add up to the balances the statement printed?");

            var reconciliation = ordered
                .GroupBy(row => row.Account)
                .OrderBy(group => group.Key, StringComparer.Ordinal)
                .Select(group =>
                {
                    var first = group.First();
                    var last = group.Last();
                    var opening = first.Balance - first.Amount;
                    var closing = last.Balance;
                    var movements = group.Sum(row => row.Amount);
                    return new[]
                    {
                        group.Key,
                        $"{group.Count():N0}",
                        first.Date,
                        last.Date,
                        ReportCanvas.Money(opening),
                        ReportCanvas.Money(closing),
                        ReportCanvas.Money(movements),
                        ReportCanvas.Money(movements - (closing - opening)),
                    };
                })
                .ToList();

            canvas.Table(
                new[] { "الحساب / Account", "Rows", "From", "To", "Opening", "Closing", "Movements", "Gap" },
                reconciliation,
                new[] { 22, 8, 13, 13, 14, 14, 14, 10 },
                new[] { false, true, true, true, true, true, true, true });

            var gap = ordered
                .GroupBy(row => row.Account)
                .Sum(group =>
                {
                    var first = group.First();
                    var last = group.Last();
                    return group.Sum(row => row.Amount) - (last.Balance - (first.Balance - first.Amount));
                });

            canvas.Note(Math.Abs(gap) < 0.005m
                ? "الفجوة صفر لكل حساب: مجموع الحركات يفسّر كل ريال تحرك بين الرصيد الافتتاحي والختامي."
                : $"الفجوة {ReportCanvas.Money(gap)} ريال: بيان ناقص من قاعدة البيانات أو صف لم يُقرأ.");
        }

        // ---------------------------------------------------------------- page 10
        void WorkList()
        {
            canvas.Section("قائمة المراجعة", "What is still unnamed, biggest first", 340);

            canvas.Kpis(
                ("غير مصنّف / Uncategorized", $"{uncategorized.Count:N0}"),
                ("غير مصنّف (ريال) / Amount", ReportCanvas.Money(uncategorized.Sum(row => row.Amount))),
                ("شراء بلا اسم تاجر / Unnamed", $"{review.Count:N0}"),
                ("قيمته / Worth", ReportCanvas.Money(review.Sum(row => row.Amount))));

            if (uncategorized.Count == 0 && review.Count == 0)
            {
                canvas.Note("كل حركة في قاعدة البيانات لها تصنيف وتاجر.");
                return;
            }

            var work = uncategorized.Concat(review)
                .GroupBy(row => (row.Category, row.Merchant))
                .Select(group => new
                {
                    group.Key.Category,
                    group.Key.Merchant,
                    Count = group.Count(),
                    Total = group.Sum(row => row.Amount),
                })
                .OrderBy(item => item.Total)
                .ToList();

            canvas.Table(
                new[] { "التصنيف / Category", "التاجر / Merchant", "Rows", "Total" },
                work.Take(12).Select(item => new[]
                {
                    item.Category,
                    item.Merchant,
                    $"{item.Count:N0}",
                    ReportCanvas.Money(item.Total),
                }).ToList(),
                new[] { 26, 46, 10, 18 },
                new[] { false, false, true, true });

            canvas.Note($"أكبر {Math.Min(12, work.Count)} من {work.Count} مجموعة تحتاج مراجعة. أضف قاعدة لهذا التاجر في appsettings.json ثم شغّل --recategorize ليصل التصنيف إلى كل التاريخ.");
        }
    }

    /// <summary>The default file: next to the database, in its own folder, named for the day it was written.</summary>
    public static string DefaultPath(string databasePath)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(databasePath)) ?? Directory.GetCurrentDirectory();
        return Path.Combine(folder, FolderName, $"AlRajhiReport_{DateTime.Now:yyyyMMdd_HHmm}.pdf");
    }

    private static string MonthOf(string date) => date.Length >= 7 ? date[..7] : date;

    private static string YearOf(string date) => date.Length >= 4 ? date[..4] : date;

    /// <summary>The biggest few slices plus one 'other', so a pie never becomes a hairline of 40 wedges.</summary>
    private static List<ReportSlice> Top(IEnumerable<(string Label, decimal Value)> source, int count, string otherLabel)
    {
        var ordered = source.Where(item => item.Value > 0).OrderByDescending(item => item.Value).ToList();

        var slices = ordered
            .Take(count)
            .Select((item, index) => new ReportSlice(item.Label, item.Value, ReportCanvas.ColorAt(index)))
            .ToList();

        var rest = ordered.Skip(count).Sum(item => item.Value);
        if (rest > 0) slices.Add(new ReportSlice(otherLabel, rest, ReportCanvas.ColorAt(count)));

        return slices;
    }

    private static string FlowName(string flow) => flow switch
    {
        Flows.Expense => "مصروف / Expense",
        Flows.Income => "دخل / Income",
        Flows.Transfer => "تحويل / Transfer",
        Flows.Savings => "ادخار / Savings",
        Flows.Refund => "استرداد / Refund",
        Flows.Fee => "رسوم / Fee",
        Flows.Cash => "نقد / Cash",
        Flows.Uncategorized => "غير مصنّف / Uncategorized",
        _ => flow,
    };

    private sealed record FlowLine(string Flow, int Count, decimal Out, decimal In);

    private sealed record CategoryLine(string Category, string Group, int Count, decimal Total);

    private sealed record PairLine(string Group, decimal Paid, decimal Back, int OutRows, int InRows);
}
