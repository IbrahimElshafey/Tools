using AlRajhiParser.Core;
using AlRajhiParser.Core.Storage;
using BenchmarkDotNet.Attributes;

namespace AlRajhiParser.Benchmarks;

/// <summary>Budget: 10,000 rows upsert into a fresh database in at most 2 s (see _dev-plan/06).</summary>
[MemoryDiagnoser]
public class StoreBenchmarks
{
    private readonly SqliteStatementStore _store = new();
    private List<Transaction> _rows = null!;
    private string _folder = null!;

    [GlobalSetup]
    public void Setup()
    {
        _rows = SampleData.Transactions(SampleData.UpsertRows);
        _folder = Path.Combine(Path.GetTempPath(), "AlRajhiParser.Benchmarks", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
    }

    [GlobalCleanup]
    public void Cleanup() => Directory.Delete(_folder, recursive: true);

    [Benchmark]
    public Task<DatabaseResult> Upsert10k()
        => _store.SaveAsync(Path.Combine(_folder, $"{Guid.NewGuid():N}.db"), _rows, CancellationToken.None);
}
