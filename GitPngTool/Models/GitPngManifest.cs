namespace GitPngTool.Models;

/// <summary>
/// Single JSON document stored next to the numbered file blobs inside the archive.
/// Every commit is recorded separately so the archive can be replayed commit by commit.
/// </summary>
public sealed class GitPngManifest
{
    public const int CurrentSchemaVersion = 2;

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string ToolVersion { get; set; } = "2.0";
    public DateTimeOffset CreatedUtc { get; set; } = DateTimeOffset.UtcNow;
    public string? SourceRepository { get; set; }
    public string? BaseCommit { get; set; }
    public string? EndCommit { get; set; }
    public string PathFormat { get; set; } = "posix";

    /// <summary>FileId (as string) to stored blob metadata. Blobs live at "&lt;FileId&gt;.bin".</summary>
    public Dictionary<string, ManifestFileInfo> Files { get; set; } = new();

    public List<ManifestCommit> Commits { get; set; } = new();
}

public sealed class ManifestFileInfo
{
    public long Length { get; set; }
    public string Sha256 { get; set; } = string.Empty;
}

public sealed class ManifestCommit
{
    /// <summary>Zero based position in the replay order.</summary>
    public int Index { get; set; }

    public string CommitHash { get; set; } = string.Empty;
    public string? ParentCommitHash { get; set; }
    public string TreeHash { get; set; } = string.Empty;
    public string CommitMessage { get; set; } = string.Empty;
    public string CommitBody { get; set; } = string.Empty;
    public string AuthorName { get; set; } = string.Empty;
    public string AuthorEmail { get; set; } = string.Empty;
    public DateTimeOffset? AuthorDate { get; set; }

    public List<ManifestAddedFile> AddedFiles { get; set; } = new();
    public List<ManifestDeletedFile> DeletedFiles { get; set; } = new();
    public List<ManifestUpdatedFile> UpdatedFiles { get; set; } = new();
}

public sealed class ManifestAddedFile
{
    public string FilePath { get; set; } = string.Empty;
    public int FileId { get; set; }

    /// <summary>Set when the entry came from a git rename (R status).</summary>
    public string? OldFilePath { get; set; }

    /// <summary>Git file mode (100644, 100755, 120000).</summary>
    public string Mode { get; set; } = "100644";
}

public sealed class ManifestUpdatedFile
{
    public string FilePath { get; set; } = string.Empty;
    public int FileId { get; set; }
    public string Mode { get; set; } = "100644";
}

public sealed class ManifestDeletedFile
{
    public string FilePath { get; set; } = string.Empty;
}
