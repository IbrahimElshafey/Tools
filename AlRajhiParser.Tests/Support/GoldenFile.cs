using System.IO;

namespace AlRajhiParser.Tests.Support;

/// <summary>
/// Goldens are the tool's own output kept in <c>TestData</c>, so a behaviour change has to be written
/// down instead of discovered by a user. Set <c>ALRAJHI_UPDATE_GOLDEN=1</c> to rewrite them after an
/// intended change, then read the diff: that diff is the review.
/// </summary>
internal static class GoldenFile
{
    public const string UpdateVariable = "ALRAJHI_UPDATE_GOLDEN";

    public static bool IsUpdating
        => Environment.GetEnvironmentVariable(UpdateVariable) is { Length: > 0 } value && value != "0";

    /// <summary>Line endings are normalised: the golden records content, not the platform.</summary>
    public static void Verify(string path, string actual)
    {
        var text = actual.ReplaceLineEndings("\n");

        if (IsUpdating)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            return;
        }

        Assert.IsTrue(File.Exists(path), $"The golden '{path}' is missing; run with {UpdateVariable}=1 to write it.");
        Assert.AreEqual(
            File.ReadAllText(path).ReplaceLineEndings("\n"),
            text,
            $"'{Path.GetFileName(path)}' differs; run with {UpdateVariable}=1 to accept the change.");
    }
}
