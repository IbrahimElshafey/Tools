namespace GitPngTool.Models;

/// <summary>
/// Represents a single git commit displayed in the commits grid.
/// </summary>
public class CommitItem
{
    /// <summary>Full 40 character commit hash.</summary>
    public string Hash { get; set; } = string.Empty;

    /// <summary>Abbreviated hash used for display.</summary>
    public string ShortHash => Hash.Length <= 8 ? Hash : Hash[..8];

    public string Message { get; set; } = string.Empty;
    public DateTimeOffset? Date { get; set; }
}
