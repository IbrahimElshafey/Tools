namespace GitPngTool.Models;

/// <summary>
/// Represents a single git commit displayed in the commits grid.
/// </summary>
public class CommitItem
{
    /// <summary>Abbreviated hash shown in the UI.</summary>
    public string Hash { get; set; } = string.Empty;

    /// <summary>Full commit hash used for git operations.</summary>
    public string FullHash { get; set; } = string.Empty;

    public string Message { get; set; } = string.Empty;

    public DateTimeOffset? Date { get; set; }

    public string AuthorName { get; set; } = string.Empty;
    public string AuthorEmail { get; set; } = string.Empty;
    public DateTimeOffset? AuthorDate { get; set; }
}
