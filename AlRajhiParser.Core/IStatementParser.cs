namespace AlRajhiParser.Core;

/// <summary>Reads statements into movements, collecting expected failures as warnings.</summary>
public interface IStatementParser
{
    ParseResult Parse(
        IReadOnlyList<string> files,
        ParseOptions options,
        IProgress<ParseProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
