namespace AlRajhiParser.Core;

/// <summary>What a save or a re-classification changed.</summary>
public sealed record DatabaseResult(int Inserted, int Updated, int Total);
