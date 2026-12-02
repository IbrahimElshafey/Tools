namespace GitPngTool.Models;

/// <summary>Result of exporting a commit range into a staging directory.</summary>
public sealed class GitPngExportResult
{
    public GitPngManifest Manifest { get; init; } = new();

    /// <summary>Non fatal problems (skipped submodules, symlinks, unhandled statuses...).</summary>
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
}
