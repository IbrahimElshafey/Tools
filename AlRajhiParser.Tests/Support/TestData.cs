using System.Globalization;
using System.IO;
using AlRajhiParser.Core;

namespace AlRajhiParser.Tests.Support;

/// <summary>Where the fixtures live and how a parsed movement is written down.</summary>
internal static class TestData
{
    private const string ProjectFile = "AlRajhiParser.Tests.csproj";

    /// <summary>
    /// The fixture folder. Running from the build output it is the source folder, so a regenerated
    /// golden lands in the tree where the diff is reviewed; a copy that was moved elsewhere falls back
    /// to the copy next to the test assembly.
    /// </summary>
    public static string Folder { get; } = Locate();

    /// <summary>A short real statement: eight movements, one of them hidden by the shipped rules.</summary>
    public static string SamplePdf => Path.Combine(Folder, "smaple.pdf");

    public static string SampleConfig => Path.Combine(Folder, "appsettings.json");

    /// <summary>A readable PDF that holds no statement: one line of text, so the parse finds nothing.</summary>
    public static string EmptyPdf => Path.Combine(Folder, "empty.pdf");

    public static string Golden(string name) => Path.Combine(Folder, name);

    /// <summary>
    /// One movement per line, the fields tab-separated, money and dates invariant: the file a reviewer
    /// reads in a diff.
    /// </summary>
    public static string Serialize(IEnumerable<Transaction> transactions)
    {
        var lines = new List<string>
        {
            string.Join('\t', "Date", "Time", "Type", "Note", "Amount", "Balance",
                "Category", "Group", "Flow", "Merchant", "Description", "Account"),
        };

        foreach (var row in transactions)
        {
            lines.Add(string.Join('\t',
                row.Date,
                row.Details.Time,
                row.Details.Type,
                row.Details.Note,
                Money(row.Amount),
                Money(row.Balance),
                row.Category,
                row.Group,
                row.Flow,
                row.Merchant,
                row.Description,
                row.Account));
        }

        return string.Join('\n', lines) + '\n';
    }

    public static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    private static string Locate()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, ProjectFile)))
                return Path.Combine(directory.FullName, "TestData");
        }

        return Path.Combine(AppContext.BaseDirectory, "TestData");
    }
}
