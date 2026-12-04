using AlRajhiParser.Core.Classification;

namespace AlRajhiParser.Core;

/// <summary>Persists the movements and re-runs the current rules over the stored history.</summary>
public interface IStatementStore
{
    Task<DatabaseResult> SaveAsync(string path, IReadOnlyList<Transaction> rows, CancellationToken ct);

    Task<IReadOnlyList<StoredTransaction>> LoadAsync(string path, CancellationToken ct);

    Task<DatabaseResult> RecategorizeAsync(string path, ICategoryClassifier classifier, CancellationToken ct);
}
