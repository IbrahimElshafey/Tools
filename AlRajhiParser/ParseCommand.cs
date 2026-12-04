using System.Globalization;
using System.Text;
using AlRajhiParser.Core;
using AlRajhiParser.Core.Classification;
using AlRajhiParser.Core.Export;
using AlRajhiParser.Core.Services;
using AlRajhiParser.Core.Storage;
using Microsoft.Data.Sqlite;
using TextCopy;

namespace AlRajhiParser;

/// <summary>
/// The parse command: the mode option, statement files and category file that a one-shot run takes as
/// arguments, or that the prompt hands over one line at a time. The work itself is in Core; this class
/// only chooses what to call and how to print it.
/// </summary>
internal static class ParseCommand
{
    public static async Task<int> RunAsync(string[] commandArgs)
    {
        // The mode is chosen by the first option; --to-excel* writes a workbook, --to-db* saves the rows
        // to a SQLite database and --parse-old* keeps the original tab-separated rows. The -all variants
        // take the PDFs sitting next to the executable or in the current directory (or in the folder
        // named by the first argument) and accept an optional count that keeps only the newest ones.
        var mode = (OutputMode?)null;
        var modeArgument = "";
        var all = false;
        var count = (int?)null;
        var requested = new List<string>();

        foreach (var argument in commandArgs)
        {
            switch (argument.ToLowerInvariant())
            {
                case "--to-excel":
                    if (!Select(OutputMode.Excel, argument)) return 1;
                    break;
                case "--to-excel-all":
                    if (!Select(OutputMode.Excel, argument)) return 1;
                    all = true;
                    break;
                case "--to-db":
                    if (!Select(OutputMode.Db, argument)) return 1;
                    break;
                case "--to-db-all":
                    if (!Select(OutputMode.Db, argument)) return 1;
                    all = true;
                    break;
                case "--parse-old":
                    if (!Select(OutputMode.Tab, argument)) return 1;
                    break;
                case "--parse-old-all":
                    if (!Select(OutputMode.Tab, argument)) return 1;
                    all = true;
                    break;
                default:
                    requested.Add(argument);
                    break;
            }
        }

        // A bare list of files keeps the original behaviour: rows for the clipboard.
        mode ??= OutputMode.Tab;

        // The -all variants read a whole folder of statements; naming one is the direct way to point the
        // tool at the folder that holds them.
        string? sourceFolder = null;
        if (all && requested.Count > 0 && Directory.Exists(requested[0]))
        {
            sourceFolder = Path.GetFullPath(requested[0]);
            requested.RemoveAt(0);
        }

        if (all && requested.Count > 0 && int.TryParse(requested[0], out var limit))
        {
            if (limit <= 0)
            {
                Console.Error.WriteLine($"'{modeArgument}' takes a positive count, not '{requested[0]}'.");
                return 1;
            }

            count = limit;
            requested.RemoveAt(0);
        }

        // The tab-separated output is the only one the exclusion filters apply to; the database and the
        // workbook mirror the statement.
        var options = new ParseOptions(mode == OutputMode.Tab, count);

        // Any argument naming a .json file is the category config; every other argument is a statement,
        // so several statements can be parsed in one session.
        var statementInputs = new List<string>();
        var configInputs = new List<string>();
        foreach (var input in requested)
        {
            if (input.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) configInputs.Add(input);
            else statementInputs.Add(input);
        }

        if (configInputs.Count > 1)
        {
            Console.Error.WriteLine("Only one category file can be given.");
            return 1;
        }

        if (all)
        {
            if (statementInputs.Count > 0)
            {
                Console.Error.WriteLine($"'{modeArgument}' reads every PDF in a folder; name the files with '{ModeOption(mode)}' instead.");
                return 1;
            }

            // A named statement is looked up next to the executable first and then in the current
            // directory, so the -all variants scan both: started from a terminal, or from Visual Studio
            // whose working directory is the project folder, the statements usually sit in the latter.
            IReadOnlyList<string> folders = sourceFolder is { } named ? [named] : StatementFiles.DefaultFolders();
            var found = StatementFiles.Scan(folders, options.Newest, options.Recursive);

            Console.Error.WriteLine($"Found {found.Count} statement PDF(s) in {StatementFiles.Describe(folders)}.");
            statementInputs.AddRange(found);
        }

        if (statementInputs.Count == 0)
        {
            Console.Error.WriteLine(all
                ? "No statement PDFs were found in the folder(s) above."
                : "No statement PDFs were given.");
            Usage.Print();
            return 1;
        }

        var files = statementInputs.ToArray();
        var configInput = configInputs.Count == 1 ? configInputs[0] : null;

        // The database path can come from the same file, so the resolved config path outlives the load.
        string? configPath = null;

        CategoryClassifier classifier;
        try
        {
            configPath = configInput is not null ? Path.GetFullPath(configInput) : CategoryClassifier.Locate()
                ?? throw new FileNotFoundException($"No '{CategoryClassifier.FileName}' found in the current directory or the executable folder; pass a path explicitly.");

            classifier = CategoryClassifier.Load(configPath, message => Console.Error.WriteLine(message));
            Console.Error.WriteLine($"Loaded {classifier.RuleCount} category rules from '{configPath}'.");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Console.Error.WriteLine($"Could not load categories: {ex.Message}");
            return 1;
        }

        var parser = new StatementParser(new PdfStatementReader(), classifier);
        var result = parser.Parse(files, options);

        // Per-file messages name their file once more than one statement was requested.
        foreach (var warning in result.Warnings)
        {
            Console.Error.WriteLine(warning.File.Length > 0 && files.Length > 1
                ? $"{Path.GetFileName(warning.File)}: {warning.Message}"
                : warning.Message);
        }

        // Nothing usable came out: distinguish files that could not be read from files that held no transactions.
        if (result.Statements.Count == 0) return result.FilesFailed > 0 ? 1 : 2;

        if (result.DuplicatesSkipped > 0)
        {
            Console.Error.WriteLine(
                $"{Count(result.DuplicatesSkipped)} skipped as duplicates - the statements cover the same transactions.");
        }

        var transactions = result.Transactions;

        if (mode == OutputMode.Db)
        {
            // Like the workbook, the table mirrors the statement: the exclusion filters are left to SQL.
            var store = new SqliteStatementStore();
            DatabaseResult? saved = null;
            string? databasePath = null;
            string? writeError = null;

            // The executable folder is the natural home for the database, but a published copy may sit in
            // a read-only place, so the current directory is tried as well.
            foreach (var candidate in DatabaseExporter.Locate(configPath, transactions))
            {
                try
                {
                    saved = await store.SaveAsync(candidate, transactions, CancellationToken.None);
                    databasePath = candidate;
                    break;
                }
                catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
                {
                    writeError = ex.Message;
                }
            }

            if (saved is null || databasePath is null)
            {
                Console.Error.WriteLine($"Could not write the database: {writeError}");
                return 1;
            }

            Console.WriteLine($"{Count(transactions.Count)} saved to '{databasePath}' "
                              + $"({saved.Inserted} new, {saved.Updated} updated; {saved.Total} rows in the table).");
            PrintSummaries(result.Statements, transactions, classifier);
            return result.FilesFailed > 0 ? 1 : 0;
        }

        if (mode == OutputMode.Excel)
        {
            var fileName = $"AlRajhiStatement_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx";
            string? outputPath = null;
            string? writeError = null;

            // The executable folder is the natural home for the workbook, but a published copy may sit in
            // a read-only place, so the current directory is tried as well.
            foreach (var folder in StatementFiles.DefaultFolders().Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var candidate = Path.Combine(folder, fileName);
                try
                {
                    ExcelExporter.Write(candidate, transactions);
                    outputPath = candidate;
                    break;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    writeError = ex.Message;
                }
            }

            if (outputPath is null)
            {
                Console.Error.WriteLine($"Could not write the workbook: {writeError}");
                return 1;
            }

            Console.WriteLine($"{Count(transactions.Count)} written to '{outputPath}'.");
            PrintSummaries(result.Statements, transactions, classifier);
            return result.FilesFailed > 0 ? 1 : 0;
        }

        var lines = new StringBuilder();
        foreach (var transaction in transactions)
        {
            lines.Append(transaction.Date).Append('\t')
                .Append(transaction.Description).Append('\t')
                .Append(Format(transaction.Amount)).Append('\t')
                .Append(transaction.Category).Append('\n');
        }

        var output = lines.ToString();
        Console.WriteLine($"التاريخ\tالبيان\tالقيمة\tالفئة\n{output}");

        try
        {
            // The header is for the console only; pasted rows go straight into a spreadsheet.
            ClipboardService.SetText(output);
            Console.Error.WriteLine($"{Count(transactions.Count)} copied to the clipboard.");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Console.Error.WriteLine($"{Count(transactions.Count)} parsed, but the clipboard is unavailable: {ex.Message}");
        }

        PrintSummaries(result.Statements, transactions, classifier);

        return result.FilesFailed > 0 ? 1 : 0;

        static string ModeOption(OutputMode? selected) => selected switch
        {
            OutputMode.Excel => "--to-excel",
            OutputMode.Db => "--to-db",
            _ => "--parse-old",
        };

        bool Select(OutputMode selected, string argument)
        {
            if (mode is { } current && current != selected)
            {
                Console.Error.WriteLine($"'{argument}' cannot be combined with '{modeArgument}'.");
                return false;
            }

            mode = selected;
            modeArgument = argument;
            return true;
        }
    }

    private static void PrintSummaries(
        IReadOnlyList<Statement> statements,
        IReadOnlyList<Transaction> transactions,
        ICategoryClassifier classifier)
    {
        if (statements.Count == 1)
        {
            PrintSummary(statements[0].Visible, classifier);
            return;
        }

        // With several statements the per-file totals make it easy to spot the one that parsed wrong.
        foreach (var statement in statements)
        {
            PrintSummary(statement.Visible, classifier, $"{Path.GetFileName(statement.Path)}:", "    ");
        }

        PrintSummary(transactions, classifier, "All statements:", "  ");
    }

    private static void PrintSummary(
        IReadOnlyList<Transaction> transactions,
        ICategoryClassifier classifier,
        string heading = "Summary:",
        string indent = "  ")
    {
        var categorized = transactions
            .Where(transaction => !classifier.IsFallback(transaction.Category))
            .GroupBy(transaction => transaction.Category, StringComparer.OrdinalIgnoreCase)
            .Select(group => (Category: group.Key, Count: group.Count(), Total: group.Sum(transaction => transaction.Amount)))
            .OrderByDescending(group => group.Count)
            .ThenBy(group => group.Category, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var uncategorized = transactions
            .Where(transaction => classifier.IsFallback(transaction.Category))
            .ToList();

        var uncategorizedLabel = $"Uncategorized ({classifier.FallbackLabel})";
        var labelWidth = Math.Max(uncategorizedLabel.Length, categorized.Count == 0 ? 0 : categorized.Max(group => group.Category.Length));

        Console.Error.WriteLine(heading);
        WriteRow(uncategorizedLabel, uncategorized.Count, uncategorized.Sum(transaction => transaction.Amount));

        foreach (var (category, count, total) in categorized)
        {
            WriteRow(category, count, total);
        }

        WriteRow("Total", transactions.Count, transactions.Sum(transaction => transaction.Amount));

        void WriteRow(string name, int count, decimal total)
            => Console.Error.WriteLine($"{indent}{name.PadRight(labelWidth)}  {count,4}  {Format(total),12}");
    }

    private static string Format(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    private static string Count(int value) => value == 1 ? "1 transaction" : $"{value} transactions";

    private enum OutputMode
    {
        Tab,
        Excel,
        Db,
    }
}
