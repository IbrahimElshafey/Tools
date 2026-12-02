using GitPngTool.Models;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GitPngTool.Services;

/// <summary>Reads, writes and validates the manifest.json document.</summary>
public static class ManifestService
{
    public const string ManifestFileName = "manifest.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = true
    };

    private static readonly string[] ReservedDeviceNames =
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    public static string GetBlobFileName(int fileId) => fileId.ToString(CultureInfo.InvariantCulture) + ".bin";

    public static void WriteManifest(string directory, GitPngManifest manifest)
    {
        string json = JsonSerializer.Serialize(manifest, JsonOptions);
        File.WriteAllText(Path.Combine(directory, ManifestFileName), json, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public static GitPngManifest ReadManifest(string directory)
    {
        string path = Path.Combine(directory, ManifestFileName);
        if (!File.Exists(path))
            throw new InvalidDataException($"{ManifestFileName} was not found in the decoded archive.");

        GitPngManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<GitPngManifest>(File.ReadAllText(path), JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{ManifestFileName} is not valid JSON: {ex.Message}", ex);
        }

        return manifest ?? throw new InvalidDataException($"{ManifestFileName} could not be parsed.");
    }

    /// <summary>Returns every problem that would make the manifest unsafe or unreplayable.</summary>
    public static IReadOnlyList<string> Validate(GitPngManifest manifest)
    {
        var errors = new List<string>();

        if (manifest.SchemaVersion != GitPngManifest.CurrentSchemaVersion)
            errors.Add($"Unsupported schema version {manifest.SchemaVersion} (expected {GitPngManifest.CurrentSchemaVersion}).");

        if (manifest.Commits.Count == 0)
            errors.Add("The manifest does not contain any commits.");

        var seenIndices = new HashSet<int>();
        foreach (ManifestCommit commit in manifest.Commits)
        {
            string label = $"commit #{commit.Index} ({Shorten(commit.CommitHash)})";

            if (!seenIndices.Add(commit.Index))
                errors.Add($"{label}: duplicate Index value.");

            foreach (ManifestDeletedFile deleted in commit.DeletedFiles)
            {
                if (!IsSafeRelativePath(deleted.FilePath))
                    errors.Add($"{label}: unsafe deleted path '{deleted.FilePath}'.");
            }

            foreach (ManifestAddedFile added in commit.AddedFiles)
            {
                if (!IsSafeRelativePath(added.FilePath))
                    errors.Add($"{label}: unsafe added path '{added.FilePath}'.");
                if (added.OldFilePath is not null && !IsSafeRelativePath(added.OldFilePath))
                    errors.Add($"{label}: unsafe old path '{added.OldFilePath}'.");
                ValidateFileId(added.FileId, label, added.FilePath);
            }

            foreach (ManifestUpdatedFile updated in commit.UpdatedFiles)
            {
                if (!IsSafeRelativePath(updated.FilePath))
                    errors.Add($"{label}: unsafe updated path '{updated.FilePath}'.");
                ValidateFileId(updated.FileId, label, updated.FilePath);
            }
        }

        foreach (string key in manifest.Files.Keys)
        {
            if (!int.TryParse(key, NumberStyles.Integer, CultureInfo.InvariantCulture, out int id) || id <= 0)
                errors.Add($"Files table contains an invalid FileId key '{key}'.");
        }

        return errors;

        void ValidateFileId(int fileId, string commitLabel, string filePath)
        {
            if (fileId <= 0)
                errors.Add($"{commitLabel}: '{filePath}' has invalid FileId {fileId}.");
            else if (!manifest.Files.ContainsKey(fileId.ToString(CultureInfo.InvariantCulture)))
                errors.Add($"{commitLabel}: '{filePath}' references FileId {fileId} which is missing from the Files table.");
        }
    }

    /// <summary>Rejects absolute paths, drive letters, "..", invalid Windows characters and reserved device names.</summary>
    public static bool IsSafeRelativePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return false;

        if (path.Contains('\0'))
            return false;

        string normalized = path.Replace('\\', '/');
        if (normalized.StartsWith('/'))
            return false;

        if (normalized.Length >= 2 && normalized[1] == ':')
            return false;

        char[] invalidChars = Path.GetInvalidFileNameChars();
        foreach (string segment in normalized.Split('/'))
        {
            if (segment.Length == 0 || segment == "." || segment == "..")
                return false;

            if (segment.IndexOfAny(invalidChars) >= 0)
                return false;

            if (segment.EndsWith(' ') || segment.EndsWith('.'))
                return false;

            string baseName = segment.Split('.')[0];
            if (ReservedDeviceNames.Contains(baseName, StringComparer.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }

    /// <summary>Combines a repo relative path with the target directory and guards against escaping it.</summary>
    public static string ResolveTargetPath(string targetDirectory, string relativePath)
    {
        if (!IsSafeRelativePath(relativePath))
            throw new InvalidDataException($"Unsafe file path in manifest: '{relativePath}'.");

        string root = Path.GetFullPath(targetDirectory);
        string fullPath = Path.GetFullPath(Path.Combine(root, relativePath.Replace('/', Path.DirectorySeparatorChar)));

        string rootWithSeparator = root.EndsWith(Path.DirectorySeparatorChar)
            ? root
            : root + Path.DirectorySeparatorChar;

        if (!fullPath.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(fullPath, root, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"Path '{relativePath}' resolves outside of the target directory.");
        }

        return fullPath;
    }

    private static string Shorten(string hash) => hash.Length <= 8 ? hash : hash[..8];
}
