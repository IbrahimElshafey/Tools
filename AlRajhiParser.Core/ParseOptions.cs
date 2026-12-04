namespace AlRajhiParser.Core;

/// <summary>
/// What a parse run should do beyond reading the given files. <paramref name="ApplyExclusions"/> is
/// the tab-separated path, which hides the rows the category file excludes; the database and the
/// workbook mirror the statement and keep every row.
/// </summary>
public sealed record ParseOptions(
    bool ApplyExclusions = false,
    int? Newest = null,
    bool Recursive = false);
