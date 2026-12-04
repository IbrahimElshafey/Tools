using BenchmarkDotNet.Running;

namespace AlRajhiParser.Benchmarks;

/// <summary>
/// Run all benchmarks with <c>dotnet run -c Release --project AlRajhiParser.Benchmarks</c>, or name a
/// class (<c>-- --filter *ParserBenchmarks*</c>) to run one.
/// </summary>
internal static class Program
{
    private static void Main(string[] args) => BenchmarkSwitcher
        .FromAssembly(typeof(Program).Assembly)
        .Run(args);
}
