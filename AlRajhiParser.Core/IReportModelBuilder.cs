namespace AlRajhiParser.Core;

/// <summary>
/// Aggregates stored rows into the one model every renderer (PDF today, HTML later) reads, so the
/// numbers cannot differ between outputs.
/// </summary>
public interface IReportModelBuilder
{
    ReportModel Build(IReadOnlyList<StoredTransaction> rows, ICategoryClassifier classifier);
}
