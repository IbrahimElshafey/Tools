namespace AlRajhiParser.Core;

/// <summary>The rows one statement contributed, after the exclusion filters were applied.</summary>
public sealed record Statement(string Path, IReadOnlyList<Transaction> Visible);
