namespace AlRajhiParser.Core;

/// <summary>Answers the questions in the Queries folder against the stored history.</summary>
public interface IReportSource
{
    Task<IReadOnlyList<QueryResult>> RunAsync(
        string databasePath,
        IReadOnlyList<string> selection,
        CancellationToken ct);
}
