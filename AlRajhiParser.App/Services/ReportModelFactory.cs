using AlRajhiParser.Core;
using AlRajhiParser.Core.Classification;
using AlRajhiParser.Core.Reports;

namespace AlRajhiParser.App.Services;

/// <summary>
/// The model for one filter, plus the rows it was built from — the rows page needs the same rows the
/// figures came from, and filtering them a second time would be another pass over the whole database.
/// </summary>
public sealed record ReportBuild(ReportModel? Model, IReadOnlyList<StoredTransaction> Rows)
{
    public static ReportBuild Empty { get; } = new(null, []);
}

/// <summary>Builds the immutable <see cref="ReportModel"/> the pages bind to, off the UI thread.</summary>
public interface IReportModelFactory
{
    /// <summary>
    /// The model for the rows the filter keeps, or <see cref="ReportBuild.Empty"/> when nothing is left —
    /// the pages show their empty state rather than a model full of zeros.
    /// </summary>
    Task<ReportBuild> BuildAsync(
        string databaseFile,
        IReadOnlyList<StoredTransaction> rows,
        ReportFilter filter,
        ICategoryClassifier classifier,
        CancellationToken cancellationToken);
}

/// <inheritdoc />
public sealed class ReportModelFactory : IReportModelFactory
{
    public Task<ReportBuild> BuildAsync(
        string databaseFile,
        IReadOnlyList<StoredTransaction> rows,
        ReportFilter filter,
        ICategoryClassifier classifier,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(classifier);

        return Task.Run(
            () =>
            {
                var kept = filter.Apply(rows);
                return kept.Count == 0
                    ? ReportBuild.Empty
                    : new ReportBuild(new ReportModelBuilder(databaseFile).Build(kept, classifier), kept);
            },
            cancellationToken);
    }
}
