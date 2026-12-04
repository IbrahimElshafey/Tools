using System.Runtime.Versioning;
using AlRajhiParser.Core;
using AlRajhiParser.Core.Classification;

namespace AlRajhiParser.Pdf;

/// <summary>
/// Draws the one PDF that answers the questions the database is kept for: where the money went, how
/// much of it left every month, what was paid against what came back, and what is still unnamed.
///
/// Every figure comes from <see cref="ReportModel"/>, so this class formats and draws but never
/// aggregates: a second renderer (HTML) reading the same model cannot disagree with this one.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class PdfReporter : IReportRenderer
{
    public const string FolderName = "Reports";

    private const string OtherLabel = "أخرى / Other";

    // The tables are drawn the same way on every render, so their layout is built once.
    private static readonly string[] FlowHeaders = ["التدفق / Flow", "Rows", "Out", "In", "Net"];
    private static readonly int[] FlowWidths = [34, 12, 18, 18, 18];
    private static readonly bool[] FlowNumeric = [false, true, true, true, true];

    private static readonly string[] CategoryHeaders =
        ["التصنيف / Category", "المجموعة / Group", "Rows", "Total", "Per month", "Share"];
    private static readonly int[] CategoryWidths = [30, 24, 10, 16, 16, 10];
    private static readonly bool[] CategoryNumeric = [false, false, true, true, true, true];

    private static readonly string[] MerchantHeaders =
        ["التاجر / Merchant", "Rows", "Total", "Average", "Share", "Last"];
    private static readonly int[] MerchantWidths = [38, 10, 17, 15, 10, 14];
    private static readonly bool[] MerchantNumeric = [false, true, true, true, true, true];

    private static readonly string[] SavingsHeaders = ["Month", "Put in", "Taken out", "Net"];
    private static readonly string[] InternalHeaders = ["Month", "Out", "In", "Net"];
    private static readonly int[] MonthWidths = [25, 25, 25, 25];
    private static readonly bool[] MonthNumeric = [false, true, true, true];

    private static readonly string[] RecipientHeaders =
        ["المستفيد / Recipient", "Rows", "Total", "Average", "Last"];
    private static readonly int[] RecipientWidths = [40, 10, 18, 16, 16];
    private static readonly bool[] RecipientNumeric = [false, true, true, true, true];

    private static readonly string[] PairHeaders =
        ["المجموعة / Group", "Paid", "Back", "Net", "Out rows", "In rows"];
    private static readonly int[] PairWidths = [30, 17, 17, 17, 10, 10];
    private static readonly bool[] PairNumeric = [false, true, true, true, true, true];

    private static readonly string[] YearHeaders = ["السنة / Year", "Rows", "Out", "In", "Net"];
    private static readonly int[] YearWidths = [22, 14, 22, 22, 20];
    private static readonly bool[] YearNumeric = [false, true, true, true, true];

    private static readonly string[] ReconciliationHeaders =
        ["الحساب / Account", "Rows", "From", "To", "Opening", "Closing", "Movements", "Gap"];
    private static readonly int[] ReconciliationWidths = [22, 8, 13, 13, 14, 14, 14, 10];
    private static readonly bool[] ReconciliationNumeric = [false, true, true, true, true, true, true, true];

    private static readonly string[] WorklistHeaders =
        ["التصنيف / Category", "التاجر / Merchant", "Rows", "Total"];
    private static readonly int[] WorklistWidths = [26, 46, 10, 18];
    private static readonly bool[] WorklistNumeric = [false, false, true, true];

    public Task<string> RenderAsync(ReportModel model, string outputPath, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(outputPath);

        ct.ThrowIfCancellationRequested();
        return Task.FromResult(Render(model, outputPath));
    }

    /// <summary>Draws the model and returns the path it was written to.</summary>
    public static string Render(ReportModel model, string outputPath)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(outputPath);

        var header = model.Header;
        var totals = model.Totals;

        var subtitle = $"{Path.GetFileName(header.DatabaseFile)}  ·  {header.From} → {header.To}  ·  "
                       + $"{header.Accounts} accounts  ·  {header.RowCount:N0} rows";

        using var canvas = new ReportCanvas("تقرير الحساب", "Al Rajhi account report", subtitle)
        {
            GeneratedAt = header.GeneratedAt,
        };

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

        return canvas.Save(outputPath);

        // ---------------------------------------------------------------- page 1
        void Overview()
        {
            canvas.Cover($"تم إنشاؤه في {header.GeneratedAt:yyyy-MM-dd HH:mm}");

            canvas.Kpis(
                ("إجمالي المصروفات / Expenses", ReportCanvas.Money(totals.Spent)),
                ("إجمالي الدخل / Income", ReportCanvas.Money(totals.Earned)),
                ("صافي التدفق / Net", ReportCanvas.Money(totals.Net)),
                ("عدد الحركات / Rows", $"{totals.Rows:N0}"));

            canvas.Kpis(
                ("تحويلات خارجية / Abroad", ReportCanvas.Money(totals.AbroadSent)),
                ("مدخرات / Savings", ReportCanvas.Money(totals.Saved)),
                ("غير مصنّف / Uncategorized", $"{totals.UncategorizedCount:N0}"),
                ("بحاجة لمراجعة / To review", $"{totals.ReviewCount:N0}"));

            canvas.Section("توزيع الأموال الخارجة", "Where the money that left went", 500);
            canvas.Pie(
                "",
                model.Flows
                    .Where(line => line.Out > 0)
                    .Select((line, index) => new ReportSlice(FlowName(line.Flow), line.Out, ReportCanvas.ColorAt(index)))
                    .ToList(),
                "الإجمالي",
                model.Flows.Sum(line => line.Out),
                330);

            canvas.Section("ملخص التدفقات", "Every flow, with what went out and what came in", 360);
            canvas.Table(
                FlowHeaders,
                model.Flows.Select(line => new[]
                {
                    FlowName(line.Flow),
                    $"{line.Count:N0}",
                    line.Out == 0 ? "" : ReportCanvas.Money(line.Out),
                    line.In == 0 ? "" : ReportCanvas.Money(line.In),
                    ReportCanvas.Money(line.In - line.Out),
                }).ToList(),
                FlowWidths,
                FlowNumeric);

            canvas.Note("المصروفات هي الأموال الخارجة التي صنّفها قاعدة التصنيف؛ التحويلات والمدخرات ليست مصروفاً.");
        }

        // ---------------------------------------------------------------- page 2
        void Categories()
        {
            canvas.Section("المصروفات حسب التصنيف", "Expenses by category, biggest first", 620);
            canvas.Kpis(
                ("عدد التصنيفات / Categories", $"{model.Categories.Count:N0}"),
                ("أكبر تصنيف / Biggest", model.Categories.Count > 0 ? model.Categories[0].Category : "-"),
                ("متوسط شهري / Per month", ReportCanvas.Money(PerMonth(totals.Spent))),
                ("الفترة / Months", $"{totals.Months:N0}"));

            canvas.Pie(
                "أكبر عشرة تصنيفات وكل ما تبقى",
                Top(model.Categories.Select(line => (line.Category, line.Total)), 10, OtherLabel),
                "إجمالي المصروفات",
                totals.Spent,
                340);

            canvas.Section("التصنيفات بالتفصيل", "Every category with its share of the spending");
            canvas.Table(
                CategoryHeaders,
                model.Categories.Select(line => new[]
                {
                    line.Category,
                    line.Group,
                    $"{line.Count:N0}",
                    ReportCanvas.Money(line.Total),
                    ReportCanvas.Money(PerMonth(line.Total)),
                    Share(line.Total, totals.Spent),
                }).ToList(),
                CategoryWidths,
                CategoryNumeric);
        }

        // ---------------------------------------------------------------- page 3
        void Groups()
        {
            canvas.Section("المصروفات حسب المجموعة", "Expenses by group: the bucket a category and its refund share", 520);
            canvas.Pie(
                "كل مجموعة وموقعها من إجمالي المصروفات",
                Top(model.Groups.Select(group => (group.Label, group.Total)), 12, OtherLabel),
                "إجمالي المصروفات",
                totals.Spent,
                360);

            canvas.Section("المصروفات شهرياً", "What each month cost");
            canvas.Bars(
                "",
                model.ExpensesByMonth.TakeLast(18).Select(month => (month.Month, month.Total)).ToList(),
                30);

            canvas.Note(totals.Months > 18
                ? "يُعرض آخر 18 شهراً؛ الملف الكامل في التقرير الشهري أدناه."
                : "كل شهر في قاعدة البيانات.");
        }

        // ---------------------------------------------------------------- page 4
        void MonthlyMatrix()
        {
            var matrix = model.Monthly;

            canvas.Section("المصروفات الشهرية حسب المجموعة", "Each month against the groups it was spent on", 500);

            var headers = new List<string> { "المجموعة / Group" };
            headers.AddRange(matrix.Months);
            headers.Add("Total");

            var tableRows = new List<string[]>();
            foreach (var group in matrix.Groups)
            {
                var row = new List<string> { group.Group };
                row.AddRange(group.PerMonth.Select(total => total == 0 ? "" : ReportCanvas.Whole(total)));
                row.Add(ReportCanvas.Whole(group.Total));
                tableRows.Add(row.ToArray());
            }

            var totalRow = new List<string> { "الإجمالي / Total" };
            totalRow.AddRange(matrix.MonthTotals.Select(ReportCanvas.Whole));
            totalRow.Add(ReportCanvas.Whole(matrix.MonthTotals.Sum()));
            tableRows.Add(totalRow.ToArray());

            var weights = new List<int> { 26 };
            weights.AddRange(matrix.Months.Select(_ => 8));
            weights.Add(12);

            var numeric = new List<bool> { false };
            numeric.AddRange(matrix.Months.Select(_ => true));
            numeric.Add(true);

            canvas.Table(headers, tableRows, weights, numeric);
            canvas.Note("الأرقام بالريال، بلا كسور، لتبقى الأعمدة قابلة للقراءة. المصروفات فقط: التحويلات والمدخرات ليست هنا.");
        }

        // ---------------------------------------------------------------- page 5
        void Merchants()
        {
            canvas.Section("أعلى التجار", "The merchants that took the most money", 470);

            canvas.Pie(
                "أكبر عشرة تجار وكل من تبقى",
                Top(model.Merchants.Select(item => (item.Merchant, item.Total)), 10, OtherLabel),
                "إجمالي المصروفات",
                totals.Spent,
                340);

            canvas.Table(
                MerchantHeaders,
                model.Merchants.Take(25).Select(item => new[]
                {
                    item.Merchant,
                    $"{item.Count:N0}",
                    ReportCanvas.Money(item.Total),
                    ReportCanvas.Money(item.Total / item.Count),
                    Share(item.Total, totals.Spent),
                    item.Last,
                }).ToList(),
                MerchantWidths,
                MerchantNumeric);

            canvas.Note($"التاجر مستخرج من ملاحظة الحركة. {totals.ReviewCount:N0} حركة شراء ما زالت بلا اسم تاجر معروف، وقائمتها في آخر صفحة.");
        }

        // ---------------------------------------------------------------- page 6
        void SavingsAndTransfers()
        {
            var savings = model.Savings;

            canvas.Section("المدخرات", "What was put aside and what was taken back", 340);

            canvas.Kpis(
                ("عدد الحركات / Rows", $"{savings.Rows:N0}"),
                ("أُدخل / Put in", ReportCanvas.Money(savings.PutIn)),
                ("أُخرج / Taken out", ReportCanvas.Money(savings.TakenOut)),
                ("الصافي / Net", ReportCanvas.Money(savings.Net)));

            canvas.Table(
                SavingsHeaders,
                savings.Months.Select(month => new[]
                {
                    month.Month,
                    ReportCanvas.Money(month.Out),
                    ReportCanvas.Money(month.In),
                    ReportCanvas.Money(month.Net),
                }).ToList(),
                MonthWidths,
                MonthNumeric);

            canvas.Note("حركة الادخار تظهر مرتين - مرة خارجة من الحساب الجاري ومرة داخلة إلى حساب الادخار - لذلك يكون صافي الشهر صفراً عندما يكون الحسابان في قاعدة البيانات.");

            canvas.Section("التحويلات الداخلية", "Movements between the holder's own accounts");

            canvas.Table(
                InternalHeaders,
                model.InternalTransfers.Select(month => new[]
                {
                    month.Month,
                    ReportCanvas.Money(month.Out),
                    ReportCanvas.Money(month.In),
                    ReportCanvas.Money(month.Net),
                }).ToList(),
                MonthWidths,
                MonthNumeric);

            canvas.Note(model.InternalTransferNet == 0
                ? "كل تحويل داخلي ظهر بطرفيه، فالصافي صفر: المال لم يخرج."
                : $"صافي التحويلات الداخلية {ReportCanvas.Money(model.InternalTransferNet)} ريال، أي أن أحد أطراف التحويل ليس في قاعدة البيانات.");
        }

        // ---------------------------------------------------------------- page 7
        void Abroad()
        {
            var abroad = model.Abroad;

            canvas.Section("التحويلات الخارجية", "Money sent abroad and what sending it cost", 580);

            canvas.Kpis(
                ("أُرسل / Sent", ReportCanvas.Money(abroad.Sent)),
                ("الرسوم / Fees", ReportCanvas.Money(abroad.Fees)),
                ("مُستلم / Received", ReportCanvas.Money(abroad.Received)),
                ("عدد الحركات / Rows", $"{abroad.Rows:N0}"));

            canvas.Pie(
                "التحويل نفسه مقابل رسومه",
                abroad.ByCategory
                    .Select((item, index) => new ReportSlice(item.Label, item.Total, ReportCanvas.ColorAt(index)))
                    .ToList(),
                "الإجمالي",
                abroad.ByCategory.Sum(item => item.Total),
                300);

            canvas.Bars(
                "ما أُرسل كل شهر",
                abroad.ByMonth.TakeLast(16).Select(month => (month.Month, month.Total)).ToList(),
                30);

            canvas.Section("المستفيدون", "Who the money was sent to");
            canvas.Table(
                RecipientHeaders,
                abroad.ByRecipient.Select(item => new[]
                {
                    item.Merchant,
                    $"{item.Count:N0}",
                    ReportCanvas.Money(item.Total),
                    ReportCanvas.Money(item.Total / item.Count),
                    item.Last,
                }).ToList(),
                RecipientWidths,
                RecipientNumeric);
        }

        // ---------------------------------------------------------------- page 8
        void OppositePairs()
        {
            var opposite = model.OppositePairs;

            canvas.Section("المدفوع مقابل المسترد", "Opposite pairs: what was paid against what came back", 320);

            canvas.Kpis(
                ("إجمالي المسترد / Refunded", ReportCanvas.Money(opposite.Refunded)),
                ("مجموعات بها استرداد / Groups", $"{opposite.Pairs.Count:N0}"),
                ("عدد حركات الاسترداد / Refund rows", $"{opposite.RefundRows:N0}"),
                ("صافي الاسترداد / Net", ReportCanvas.Money(opposite.Net)));

            canvas.Table(
                PairHeaders,
                opposite.Pairs.Select(line => new[]
                {
                    line.Group,
                    ReportCanvas.Money(line.Paid),
                    ReportCanvas.Money(line.Back),
                    ReportCanvas.Money(line.Back - line.Paid),
                    $"{line.OutRows:N0}",
                    $"{line.InRows:N0}",
                }).ToList(),
                PairWidths,
                PairNumeric);

            canvas.Note("كل مجموعة تجمع التصنيف وضده، فيظهر المدفوع والمسترد في صف واحد بدل أن يتفرقا بين تصنيفين.");

            canvas.Pie(
                "الاستردادات حسب المجموعة",
                Top(opposite.ByGroup.Select(item => (item.Label, item.Total)), 8, OtherLabel),
                "إجمالي المسترد",
                opposite.Refunded,
                300);
        }

        // ---------------------------------------------------------------- page 9
        void YearlyAndReconciliation()
        {
            canvas.Section("الملخص السنوي", "Year by year");
            canvas.Table(
                YearHeaders,
                model.Years.Select(year => new[]
                {
                    year.Year,
                    $"{year.Rows:N0}",
                    ReportCanvas.Money(year.Out),
                    ReportCanvas.Money(year.In),
                    ReportCanvas.Money(year.In - year.Out),
                }).ToList(),
                YearWidths,
                YearNumeric);

            canvas.Pie(
                "المصروفات حسب السنة",
                model.Years
                    .Select((year, index) => new ReportSlice(year.Year, year.Expenses, ReportCanvas.ColorAt(index)))
                    .ToList(),
                "إجمالي المصروفات",
                totals.Spent,
                290);

            canvas.Section("المطابقة", "Does the stored history add up to the balances the statement printed?");

            canvas.Table(
                ReconciliationHeaders,
                model.Reconciliation.Select(row => new[]
                {
                    row.Account,
                    $"{row.Rows:N0}",
                    row.From,
                    row.To,
                    ReportCanvas.Money(row.Opening),
                    ReportCanvas.Money(row.Closing),
                    ReportCanvas.Money(row.Movements),
                    ReportCanvas.Money(row.Gap),
                }).ToList(),
                ReconciliationWidths,
                ReconciliationNumeric);

            canvas.Note(Math.Abs(model.ReconciliationGap) < 0.005m
                ? "الفجوة صفر لكل حساب: مجموع الحركات يفسّر كل ريال تحرك بين الرصيد الافتتاحي والختامي."
                : $"الفجوة {ReportCanvas.Money(model.ReconciliationGap)} ريال: بيان ناقص من قاعدة البيانات أو صف لم يُقرأ.");
        }

        // ---------------------------------------------------------------- page 10
        void WorkList()
        {
            var worklist = model.Worklist;

            canvas.Section("قائمة المراجعة", "What is still unnamed, biggest first", 340);

            canvas.Kpis(
                ("غير مصنّف / Uncategorized", $"{worklist.UncategorizedCount:N0}"),
                ("غير مصنّف (ريال) / Amount", ReportCanvas.Money(worklist.UncategorizedAmount)),
                ("شراء بلا اسم تاجر / Unnamed", $"{worklist.ReviewCount:N0}"),
                ("قيمته / Worth", ReportCanvas.Money(worklist.ReviewAmount)));

            if (worklist.Items.Count == 0)
            {
                canvas.Note("كل حركة في قاعدة البيانات لها تصنيف وتاجر.");
                return;
            }

            canvas.Table(
                WorklistHeaders,
                worklist.Items.Take(12).Select(item => new[]
                {
                    item.Category,
                    item.Merchant,
                    $"{item.Count:N0}",
                    ReportCanvas.Money(item.Total),
                }).ToList(),
                WorklistWidths,
                WorklistNumeric);

            canvas.Note($"أكبر {Math.Min(12, worklist.Items.Count)} من {worklist.Items.Count} مجموعة تحتاج مراجعة. أضف قاعدة لهذا التاجر في appsettings.json ثم شغّل --recategorize ليصل التصنيف إلى كل التاريخ.");
        }

        decimal PerMonth(decimal total) => totals.Months == 0 ? 0 : total / totals.Months;

        static string Share(decimal part, decimal whole) => $"{(whole == 0 ? 0 : 100m * part / whole):0.0}%";
    }

    /// <summary>The default file: next to the database, in its own folder, named for the day it was written.</summary>
    public static string DefaultPath(string databasePath)
    {
        ArgumentNullException.ThrowIfNull(databasePath);

        var folder = Path.GetDirectoryName(Path.GetFullPath(databasePath)) ?? Directory.GetCurrentDirectory();
        return Path.Combine(folder, FolderName, $"AlRajhiReport_{DateTime.Now:yyyyMMdd_HHmm}.pdf");
    }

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
}
