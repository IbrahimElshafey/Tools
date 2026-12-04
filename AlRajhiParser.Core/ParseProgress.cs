namespace AlRajhiParser.Core;

/// <summary>How far a parse has got with one file, for a UI progress bar.</summary>
public sealed record ParseProgress(
    string File,
    int Index,
    int Total,
    ParseStage Stage);

/// <summary>The stages a statement goes through, in order.</summary>
public enum ParseStage
{
    Scanning,
    Reading,
    Extracting,
    Classifying,
}
