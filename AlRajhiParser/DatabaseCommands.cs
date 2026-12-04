using System.Globalization;
using AlRajhiParser.Core;
using AlRajhiParser.Core.Classification;
using AlRajhiParser.Core.Reports;
using AlRajhiParser.Core.Storage;
using AlRajhiParser.Pdf;
using Microsoft.Data.Sqlite;

namespace AlRajhiParser;

/// <summary>
/// The database commands answer questions about the stored history. They take an optional database
/// file, an optional category file and - for --report - the names of the queries to run; without a
/// database file the newest one in the configured folder is used.
/// </summary>
internal static class DatabaseCommands
{
    public static bool Handles(string argument)
        => argument.ToLowerInvariant() is "--recategorize" or "--report" or "--report-pdf" or "--pdf" or "--uncategorized";

    public static async Task<int> RunAsync(string[] commandArgs)
    {
        var command = commandArgs[0].ToLowerInvariant();
        var requested = new List<string>();
        string? configInput = null;

        foreach (var argument in commandArgs.Skip(1))
        {
            if (!argument.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                requested.Add(argument);
                continue;
            }

            if (configInput is not null)
            {
                Console.Error.WriteLine("Only one category file can be given.");
                return 1;
            }

            configInput = argument;
        }

        var databaseInput = requested.FirstOrDefault(argument => argument.EndsWith(".db", StringComparison.OrdinalIgnoreCase));
        if (databaseInput is not null) requested.Remove(databaseInput);

        // The PDF report takes the file to write as its other argument; without it the report is named
        // after the day it was generated and saved next to the database.
        var pdfOutput = command is "--report-pdf" or "--pdf"
            ? requested.FirstOrDefault(argument => argument.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
            : null;
        if (pdfOutput is not null) requested.Remove(pdfOutput);

        string configPath;
        CategoryClassifier classifier;
        try
        {
            configPath = configInput is not null
                ? Path.GetFullPath(configInput)
                : CategoryClassifier.Locate()
                  ?? throw new FileNotFoundException($"No '{CategoryClassifier.FileName}' found in the current directory or the executable folder; pass a path explicitly.");

            classifier = CategoryClassifier.Load(configPath, message => Console.Error.WriteLine(message));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Console.Error.WriteLine($"Could not load categories: {ex.Message}");
            return 1;
        }

        string databasePath;
        if (databaseInput is not null)
        {
            databasePath = Path.GetFullPath(databaseInput);
            if (!File.Exists(databasePath))
            {
                Console.Error.WriteLine($"File not found: {databasePath}");
                return 1;
            }
        }
        else
        {
            var found = DatabaseExporter.FindDefault(configPath);
            if (found is null)
            {
                Console.Error.WriteLine("No database was found; parse a statement with '--to-db-all' first.");
                return 1;
            }

            databasePath = found;
        }

        Console.Error.WriteLine($"Database: '{databasePath}'");

        var store = new SqliteStatementStore();

        try
        {
            return command switch
            {
                "--recategorize" => await RecategorizeAsync(),
                "--uncategorized" => await ShowUncategorizedAsync(),
                "--report-pdf" or "--pdf" => await WritePdfReportAsync(),
                _ => await RunReportsAsync(),
            };
        }
        catch (SqliteException ex)
        {
            Console.Error.WriteLine($"Could not read the database: {ex.Message}");
            return 1;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Could not read the database: {ex.Message}");
            return 1;
        }

        async Task<int> RecategorizeAsync()
        {
            var result = await store.RecategorizeAsync(databasePath, classifier, CancellationToken.None);
            Console.Error.WriteLine($"{result.Updated} of {Rows(result.Total)} re-classified from '{configPath}'.");
            await ShowUncategorizedAsync();
            return 0;
        }

        // The rows no rule named are the work list: one line per merchant with the money it moved, so a
        // missing rule is a number rather than a guess.
        async Task<int> ShowUncategorizedAsync()
        {
            var rows = await store.LoadAsync(databasePath, CancellationToken.None);
            var open = rows.Where(row => row.Flow == Flows.Uncategorized).ToList();

            var share = rows.Count == 0 ? 0 : 100m * open.Count / rows.Count;
            Console.Error.WriteLine();
            Console.Error.WriteLine($"{Rows(open.Count)} uncategorized ({share:0.0}% of {Rows(rows.Count)}, "
                                    + $"{Money(open.Sum(row => row.Amount))} SAR).");

            if (open.Count > 0)
            {
                PrintWorkList(open, "Add a rule for the biggest of these to");
            }

            // A card payment whose merchant matched nothing is counted as spending but named only after
            // the channel it was paid through; the merchants behind it are the next rules to write.
            var review = rows.Where(row => classifier.IsReview(row.Category) && row.Amount < 0).ToList();
            if (review.Count > 0)
            {
                var reviewShare = rows.Count == 0 ? 0 : 100m * review.Count / rows.Count;
                Console.Error.WriteLine();
                Console.Error.WriteLine($"{Rows(review.Count)} unnamed purchases ({reviewShare:0.0}% of "
                                        + $"{Rows(rows.Count)}, {Money(review.Sum(row => row.Amount))} SAR).");
                PrintWorkList(review, "Add a rule for the biggest of these to");
            }

            if (open.Count == 0 && review.Count == 0)
            {
                Console.Error.WriteLine($"Every row is named. '{QueryRunner.FolderName}' has the reports.");
            }

            return 0;

            void PrintWorkList(List<StoredTransaction> source, string advice)
            {
                var groups = source
                    .GroupBy(row => (row.Category, row.Merchant), (key, group) => new
                    {
                        key.Category,
                        key.Merchant,
                        Count = group.Count(),
                        Total = group.Sum(row => row.Amount),
                    })
                    .OrderBy(group => group.Total)
                    .ThenBy(group => group.Merchant, StringComparer.OrdinalIgnoreCase)
                    .ToList();

                Console.Error.WriteLine($"{"Category",-24}  {"Count",5}  {"Total",12}  Merchant");
                foreach (var group in groups)
                {
                    Console.Error.WriteLine(
                        $"{group.Category,-24}  {group.Count,5}  {Money(group.Total),12}  {group.Merchant}");
                }

                Console.Error.WriteLine();
                Console.Error.WriteLine($"{advice} '{CategoryClassifier.FileName}', then run '--recategorize'.");
            }
        }

        // The same answers as --report, drawn instead of printed: one file with the charts a table of
        // numbers cannot show, and the tables that a chart cannot.
        Task<int> WritePdfReportAsync()
        {
            if (!OperatingSystem.IsWindows())
            {
                Console.Error.WriteLine("The PDF report draws its pages with GDI+ so Arabic renders correctly, which needs Windows.");
                return Task.FromResult(1);
            }

            return WriteAsync();

            async Task<int> WriteAsync()
            {
                var rows = await store.LoadAsync(databasePath, CancellationToken.None);
                if (rows.Count == 0)
                {
                    Console.Error.WriteLine($"'{Path.GetFileName(databasePath)}' has no rows; parse a statement with '--to-db-all' first.");
                    return 1;
                }

                var model = new ReportModelBuilder(databasePath).Build(rows, classifier);
                var path = PdfReporter.Render(
                    model,
                    pdfOutput is null ? PdfReporter.DefaultPath(databasePath) : Path.GetFullPath(pdfOutput));

                var size = new FileInfo(path).Length / 1024.0 / 1024.0;
                Console.Error.WriteLine($"Report written: '{path}' ({size:0.0} MB).");
                return 0;
            }
        }

        Task<int> RunReportsAsync()
        {
            var queries = QueryRunner.Locate();
            if (queries.Count == 0)
            {
                Console.Error.WriteLine($"No *.sql queries were found in '{QueryRunner.FolderName}'; they ship with the tool.");
                return Task.FromResult(1);
            }

            var selected = QueryRunner.Select(queries, requested);
            if (selected.Count == 0)
            {
                Console.Error.WriteLine($"No query matches '{string.Join(", ", requested)}'. Available:");
                foreach (var query in queries) Console.Error.WriteLine($"  {Path.GetFileNameWithoutExtension(query)}");
                return Task.FromResult(1);
            }

            QueryRunner.Prepare(databasePath);

            foreach (var query in selected)
            {
                var result = QueryRunner.Run(databasePath, query);
                QueryRunner.Write(result, Console.Out);
                Console.WriteLine();
            }

            Console.Error.WriteLine($"{selected.Count} query result(s) written for '{Path.GetFileName(databasePath)}'.");
            return Task.FromResult(0);
        }
    }

    private static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    private static string Rows(int value) => value == 1 ? "1 row" : $"{value} rows";
}
