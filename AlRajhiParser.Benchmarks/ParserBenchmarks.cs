using AlRajhiParser.Core;
using AlRajhiParser.Core.Services;
using BenchmarkDotNet.Attributes;

namespace AlRajhiParser.Benchmarks;

/// <summary>Budget: one statement PDF parses in at most 1.5 s (see _dev-plan/06).</summary>
[MemoryDiagnoser]
public class ParserBenchmarks
{
    private StatementParser _parser = null!;

    [GlobalSetup]
    public void Setup() => _parser = new StatementParser(new PdfStatementReader(), SampleData.Classifier());

    [Benchmark]
    public ParseResult ParseSamplePdf() => _parser.Parse([SampleData.Pdf], new ParseOptions());
}
