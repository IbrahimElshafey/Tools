namespace GitPngTool.Models;

/// <summary>
/// Describes a patch series (one PNG payload) so the decoder can report and verify what it replays.
/// </summary>
public sealed class CommitExportManifest
{
    public int SchemaVersion { get; set; } = 1;
    public string Tool { get; set; } = "GitPngTool";
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public string SourceRepository { get; set; } = string.Empty;
    public string SourceBranch { get; set; } = string.Empty;
    public string BaseCommit { get; set; } = string.Empty;
    public string TipCommit { get; set; } = string.Empty;
    public bool IsRootSeries { get; set; }

    /// <summary>Merge commits inside the range. They cannot be replayed as merges by git am, so their own diff is skipped.</summary>
    public int MergeCommitCount { get; set; }

    public bool ContainsMergeCommits => MergeCommitCount > 0;

    public string PatchFile { get; set; } = "series.mbox";
    public List<CommitExportEntry> Commits { get; set; } = new();
}

/// <summary>A single commit recorded in the exported series.</summary>
public sealed class CommitExportEntry
{
    public string Hash { get; set; } = string.Empty;
    public string ShortHash { get; set; } = string.Empty;
    public string Subject { get; set; } = string.Empty;
    public string AuthorName { get; set; } = string.Empty;
    public string AuthorEmail { get; set; } = string.Empty;
    public DateTimeOffset? AuthorDate { get; set; }
}
