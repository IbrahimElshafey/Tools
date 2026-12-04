namespace AlRajhiParser.Core;

/// <summary>How bad a <see cref="ParseWarning"/> is; the CLI prints them all, a UI may filter.</summary>
public enum WarningSeverity
{
    Info,
    Warning,
    Error,
}

/// <summary>
/// An expected failure or noteworthy event during a parse. A folder of statements is expected to
/// contain junk, so these are collected instead of thrown; <see cref="File"/> is empty when the
/// message is about the run rather than about one file.
/// </summary>
public sealed record ParseWarning(
    WarningSeverity Severity,
    string File,
    string Message);
