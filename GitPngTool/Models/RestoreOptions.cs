namespace GitPngTool.Models;

public enum RestoreMode
{
    /// <summary>Write files and apply deletions without touching git history.</summary>
    WorkingTree,

    /// <summary>Write files and create one real git commit per manifest commit.</summary>
    GitCommits
}

public enum OverwritePolicy
{
    Overwrite,
    Skip,
    Fail
}

/// <summary>Configurable plan used when converting a PNG archive back into commits/files.</summary>
public sealed class RestoreOptions
{
    public string TargetDirectory { get; set; } = string.Empty;
    public RestoreMode Mode { get; set; } = RestoreMode.GitCommits;
    public OverwritePolicy Overwrite { get; set; } = OverwritePolicy.Overwrite;

    /// <summary>Apply the manifest's DeletedFiles entries.</summary>
    public bool ApplyDeletions { get; set; } = true;

    /// <summary>Verify every referenced blob against its recorded length and SHA-256.</summary>
    public bool VerifyHashes { get; set; } = true;

    /// <summary>Validate and report without writing anything.</summary>
    public bool DryRun { get; set; }

    public int FromIndex { get; set; }
    public int? ToIndex { get; set; }
}

public sealed class RestoreReport
{
    public bool DryRun { get; set; }
    public int CommitsApplied { get; set; }
    public int FilesWritten { get; set; }
    public int FilesDeleted { get; set; }
    public int FilesSkipped { get; set; }
    public List<string> Warnings { get; } = new();
    public List<string> TreeMismatches { get; } = new();
}
