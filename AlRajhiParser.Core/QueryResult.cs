namespace AlRajhiParser.Core;

/// <summary>The rows one *.sql query returned, with the title its first comment line gave it.</summary>
public sealed record QueryResult(
    string Name,
    string Title,
    IReadOnlyList<string> Columns,
    IReadOnlyList<string[]> Rows);
