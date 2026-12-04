namespace AlRajhiParser.Core.Storage;

/// <summary>
/// The SQLite implementation of <see cref="IStatementStore"/>. The work itself is synchronous
/// ADO.NET, so the async surface simply keeps it off the caller's thread; the CLI and the UI share
/// the same code path and therefore the same upsert rules.
/// </summary>
public sealed class SqliteStatementStore : IStatementStore
{
    public Task<DatabaseResult> SaveAsync(string path, IReadOnlyList<Transaction> rows, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(rows);

        return Task.Run(() => DatabaseExporter.Save(path, rows), ct);
    }

    public Task<IReadOnlyList<StoredTransaction>> LoadAsync(string path, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(path);

        return Task.Run<IReadOnlyList<StoredTransaction>>(() => DatabaseExporter.Load(path), ct);
    }

    public Task<DatabaseResult> RecategorizeAsync(string path, ICategoryClassifier classifier, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(classifier);

        return Task.Run(() => DatabaseExporter.Recategorize(path, classifier), ct);
    }
}
