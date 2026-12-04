namespace AlRajhiParser.Core;

/// <summary>
/// Everything a parse run produced: the per-file statements (for per-file totals), the de-duplicated
/// movements (for output), the warnings to show and the counts the exit code is derived from.
/// </summary>
public sealed record ParseResult(
    IReadOnlyList<Statement> Statements,
    IReadOnlyList<Transaction> Transactions,
    IReadOnlyList<ParseWarning> Warnings,
    int DuplicatesSkipped,
    int FilesFailed);
