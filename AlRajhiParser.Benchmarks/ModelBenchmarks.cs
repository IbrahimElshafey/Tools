using AlRajhiParser.Core;
using AlRajhiParser.Core.Classification;
using AlRajhiParser.Core.Reports;
using BenchmarkDotNet.Attributes;

namespace AlRajhiParser.Benchmarks;

/// <summary>Budget: <see cref="ReportModelBuilder.Build"/> over 100,000 rows in at most 300 ms (see _dev-plan/06).</summary>
[MemoryDiagnoser]
public class ModelBenchmarks
{
    private ReportModelBuilder _builder = null!;
    private CategoryClassifier _classifier = null!;
    private List<StoredTransaction> _rows = null!;

    [GlobalSetup]
    public void Setup()
    {
        _builder = new ReportModelBuilder(Path.Combine(Path.GetTempPath(), "benchmarks.db"));
        _classifier = SampleData.Classifier();
        _rows = SampleData.StoredTransactions(SampleData.ReportRows);
    }

    [Benchmark]
    public ReportModel Build100k() => _builder.Build(_rows, _classifier);
}
