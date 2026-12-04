namespace AlRajhiParser.Core.Services;

/// <summary>
/// Finds the files a run should parse. A plain file name is looked up next to the executable first
/// and then in the current directory, so a drag &amp; dropped name and a name typed at the prompt both
/// work; anything with a folder in it is used as a path.
/// </summary>
public static class StatementFiles
{
    /// <summary>Where a bare name is looked for: the executable folder, then the current directory.</summary>
    public static IReadOnlyList<string> DefaultFolders()
        => [Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), Directory.GetCurrentDirectory()];

    public static bool IsBareName(string input)
        => !Path.IsPathRooted(input)
           && input.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) < 0;

    /// <summary>The path a statement argument stands for, whether or not the file exists.</summary>
    public static string Resolve(string input, IReadOnlyList<string>? folders = null)
    {
        if (IsBareName(input))
        {
            foreach (var directory in folders ?? DefaultFolders())
            {
                var candidate = Path.Combine(directory, input);
                if (File.Exists(candidate)) return Path.GetFullPath(candidate);
            }
        }

        try
        {
            return Path.GetFullPath(input);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return input;
        }
    }

    /// <summary>
    /// Every *.pdf in the folders, oldest first, so the rows stay in chronological order. The newest
    /// statements are the interesting ones, so <paramref name="newest"/> keeps only those;
    /// <paramref name="recursive"/> also looks in the folders below the named ones.
    /// </summary>
    public static IReadOnlyList<string> Scan(IEnumerable<string> folders, int? newest = null, bool recursive = false)
    {
        ArgumentNullException.ThrowIfNull(folders);

        var option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;

        var found = folders
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(Directory.Exists)
            .SelectMany(folder => Directory.GetFiles(folder, "*.pdf", option))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(File.GetLastWriteTimeUtc)
            .ToList();

        return newest is { } count && found.Count > count ? found.Skip(found.Count - count).ToList() : found;
    }

    /// <summary>The folder list as one readable phrase: <c>'a' and 'b'</c>.</summary>
    public static string Describe(IEnumerable<string> folders)
        => string.Join(" and ", folders.Select(folder => $"'{folder}'"));
}
