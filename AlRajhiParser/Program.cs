using System.Globalization;
using System.Text;
using AlRajhiParser;
using Microsoft.Data.Sqlite;
using TextCopy;

Console.OutputEncoding = Encoding.UTF8;

var exitCode = 0;

if (args.Length > 0)
{
    if (args.Length == 1 && IsHelpCommand(args[0])) PrintUsage();
    else exitCode = Run(args);
}
else
{
    // Double-clicked without arguments (or from a shortcut) the tool explains itself.
    PrintUsage();
}

// Commands are read in an endless loop, including the one that came from the command line, so the
// window never closes between statements and the next one can be dropped in straight away.
Console.Error.WriteLine("Type a command and press Enter, e.g. '--to-excel statement.pdf' or '--to-db-all 3'.");
Console.Error.WriteLine("'help' repeats this message and 'exit' closes the window.");
Console.Error.WriteLine();

while (true)
{
    var line = PromptForCommand();
    if (line is null || IsExitCommand(line)) break;
    if (line.Length == 0) continue;

    if (IsHelpCommand(line))
    {
        PrintUsage();
        continue;
    }

    exitCode = Run(SplitPaths(line));
    Console.Error.WriteLine();
}

return exitCode;

// One command line: the mode option, statement files and category file that a one-shot run takes as
// arguments, or that the prompt hands over one line at a time.
int Run(string[] commandArgs)
{
    // The database commands read what an earlier run stored: they re-classify the history with the
    // current rules or answer the questions in the Queries folder, so none of them needs a PDF.
    if (commandArgs.Length > 0 && IsDatabaseCommand(commandArgs[0])) return RunDatabaseCommand(commandArgs);

    // The mode is chosen by the first option; --to-excel* writes a workbook, --to-db* saves the rows to
    // a SQLite database and --parse-old* keeps the original tab-separated rows. The -all variants take
    // the PDFs sitting next to the executable or in the current directory (or in the folder named by
    // the first argument) and accept an optional count that keeps only the newest ones.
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
        var folders = sourceFolder is { } named
            ? [named]
            : new[] { Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), Directory.GetCurrentDirectory() };

        var found = folders
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(Directory.Exists)
            .SelectMany(folder => Directory.GetFiles(folder, "*.pdf"))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(File.GetLastWriteTimeUtc)
            .ToList();

        // The newest statements are the interesting ones; they are parsed oldest first so the rows
        // stay in chronological order.
        if (count is { } newest && found.Count > newest) found = found.Skip(found.Count - newest).ToList();

        Console.Error.WriteLine($"Found {found.Count} statement PDF(s) in {JoinFolders(folders)}.");
        statementInputs.AddRange(found);
    }

    if (statementInputs.Count == 0)
    {
        Console.Error.WriteLine(all
            ? "No statement PDFs were found in the folder(s) above."
            : "No statement PDFs were given.");
        PrintUsage();
        return 1;
    }

    var pathInputs = statementInputs.ToArray();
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

    var parsed = new List<Statement>();
    var unreadable = 0;

    foreach (var input in pathInputs)
    {
        var path = ResolveStatementPath(input);
        if (!File.Exists(path))
        {
            Console.Error.WriteLine($"File not found: {path}");
            if (IsBareName(input))
            {
                var executableFolder = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
                Console.Error.WriteLine(
                    $"Looked next to the executable ('{executableFolder}') and in the current directory ('{Directory.GetCurrentDirectory()}').");
            }

            unreadable++;
            continue;
        }

        switch (ParseStatement(path, mode == OutputMode.Tab, out var statement))
        {
            case ParseStatus.Parsed:
                parsed.Add(statement!);
                break;
            case ParseStatus.Failed:
                unreadable++;
                break;
        }
    }

    // Nothing usable came out: distinguish files that could not be read from files that held no transactions.
    if (parsed.Count == 0) return unreadable > 0 ? 1 : 2;

    // Statements often overlap (a short range exported next to the full statement), so a transaction
    // that already came out of another file is skipped instead of being counted twice.
    var transactions = Deduplicate(parsed.SelectMany(statement => statement.Visible));

    if (mode == OutputMode.Db)
    {
        // Like the workbook, the table mirrors the statement: the exclusion filters are left to SQL.
        DatabaseResult? result = null;
        string? databasePath = null;
        string? writeError = null;

        // The executable folder is the natural home for the database, but a published copy may sit in
        // a read-only place, so the current directory is tried as well.
        foreach (var candidate in DatabaseExporter.Locate(configPath, transactions))
        {
            try
            {
                result = DatabaseExporter.Save(candidate, transactions);
                databasePath = candidate;
                break;
            }
            catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
            {
                writeError = ex.Message;
            }
        }

        if (result is null || databasePath is null)
        {
            Console.Error.WriteLine($"Could not write the database: {writeError}");
            return 1;
        }

        Console.WriteLine($"{Count(transactions.Count)} saved to '{databasePath}' "
                          + $"({result.Inserted} new, {result.Updated} updated; {result.Total} rows in the table).");
        PrintSummaries();
        return unreadable > 0 ? 1 : 0;
    }

    if (mode == OutputMode.Excel)
    {
        var fileName = $"AlRajhiStatement_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx";
        string? outputPath = null;
        string? writeError = null;

        // The executable folder is the natural home for the workbook, but a published copy may sit in
        // a read-only place, so the current directory is tried as well.
        foreach (var folder in new[] { Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), Directory.GetCurrentDirectory() }
                     .Distinct(StringComparer.OrdinalIgnoreCase))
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
        PrintSummaries();
        return unreadable > 0 ? 1 : 0;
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

    PrintSummaries();

    return unreadable > 0 ? 1 : 0;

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

    void PrintSummaries()
    {
        if (parsed.Count == 1)
        {
            PrintSummary(parsed[0].Visible, classifier);
            return;
        }

        // With several statements the per-file totals make it easy to spot the one that parsed wrong.
        foreach (var statement in parsed)
        {
            PrintSummary(statement.Visible, classifier, $"{Path.GetFileName(statement.Path)}:", "    ");
        }

        PrintSummary(transactions, classifier, "All statements:", "  ");
    }


    // The balance column makes a transaction unique: two real movements never leave the same balance.
    static List<Transaction> Deduplicate(IEnumerable<Transaction> source)
    {
        var seen = new HashSet<(string, string, string, string, decimal, decimal)>();
        var unique = new List<Transaction>();
        var skipped = 0;

        foreach (var transaction in source)
        {
            var key = (transaction.Account, transaction.Date, transaction.Details.Time,
                transaction.Details.Note, transaction.Amount, transaction.Balance);

            if (seen.Add(key)) unique.Add(transaction);
            else skipped++;
        }

        if (skipped > 0)
        {
            Console.Error.WriteLine($"{Count(skipped)} skipped as duplicates - the statements cover the same transactions.");
        }

        return unique;
    }

    static string Format(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    static string Count(int value) => value == 1 ? "1 transaction" : $"{value} transactions";

    static void PrintSummary(IReadOnlyList<Transaction> transactions, CategoryClassifier classifier, string heading = "Summary:", string indent = "  ")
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

    // Per-file messages name their file once more than one statement was requested.
    void Warn(string path, string message)
        => Console.Error.WriteLine(pathInputs.Length > 1 ? $"{Path.GetFileName(path)}: {message}" : message);

    ParseStatus ParseStatement(string path, bool applyExclusions, out Statement? statement)
    {
        statement = null;

        List<IReadOnlyList<string>> rows;
        try
        {
            rows = PdfRows.Read(path).Where(row => !IsFurniture(row)).ToList();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Warn(path, $"Could not read '{path}': {ex.Message}");
            return ParseStatus.Failed;
        }

        var anchors = new List<int>();
        for (var i = 0; i < rows.Count; i++)
        {
            if (IsTransactionRow(rows[i])) anchors.Add(i);
        }

        if (anchors.Count == 0)
        {
            Warn(path, "No transactions found - is this an Al Rajhi account statement PDF?");
            return ParseStatus.NoTransactions;
        }

        var previousBalance = ReadBalance("Opening");
        decimal? closing = ReadBalance("Closing");
        var account = ReadAccountNumber();
        var transactions = new List<Transaction>(anchors.Count);

        for (var index = 0; index < anchors.Count; index++)
        {
            var anchor = anchors[index];
            var previousAnchor = index > 0 ? anchors[index - 1] : -1;

            // The row directly above a transaction row holds its description; everything below the
            // transaction row, up to the next description row, belongs to the same transaction.
            var start = anchor - 1 > previousAnchor ? anchor - 1 : anchor;
            var end = index + 1 < anchors.Count ? Math.Max(anchors[index + 1] - 1, anchor + 1) : rows.Count;

            // Amounts on the anchor row follow the column header order: balance, credit, debit.
            var amounts = rows[anchor].Where(Numbers.IsAmount).Select(Numbers.ParseAmount).ToArray();
            var (balance, credit, debit) = (amounts[0], amounts[1], amounts[2]);
            var amount = credit - debit;

            var date = rows[anchor].FirstOrDefault(Numbers.IsDate)
                       ?? rows.Skip(start).Take(end - start).SelectMany(row => row).FirstOrDefault(Numbers.IsDate)
                       ?? "";
            date = Numbers.Normalize(date);

            if (previousBalance is { } expectedBalance && expectedBalance + amount != balance)
            {
                Warn(path, $"Balance mismatch at {date}: expected {Format(expectedBalance + amount)}, statement shows {Format(balance)}.");
            }

            previousBalance = balance;

            var type = start < anchor ? string.Join(' ', rows[start]) : string.Empty;
            var notes = rows.Skip(anchor + 1).Take(end - anchor - 1).Select(row => string.Join(' ', row)).ToList();

            // The statement line is the whole block: the description row above the amount row, whatever
            // else sits on the amount row (note/reference/time fragments) and every note row below it.
            var extras = rows[anchor]
                .Where(token => !Numbers.IsAmount(token) && token != "SAR" && !Numbers.IsDate(token))
                .ToList();

            // Note and time fragments carry a "label:" prefix; a bare fragment is the first part of a
            // merchant name the PDF wrapped onto the amount row ("AL-" + "OTHAIM MARKETS COMP, RIYADH, SA").
            var fragments = extras.Where(token => !token.Contains(':')).ToList();
            var rest = notes;

            var details = new List<string>();
            if (type.Length > 0) details.Add(type);

            if (fragments.Count > 0 && rest.Count > 0)
            {
                var prefix = string.Join(' ', fragments);
                details.Add(prefix.EndsWith('-') ? prefix + rest[0] : $"{prefix} {rest[0]}");
                rest = rest.Skip(1).ToList();
            }
            else
            {
                details.AddRange(fragments);
            }

            details.AddRange(extras.Where(token => token.Contains(':')));
            details.AddRange(rest);

            var detailParts = details.Select(ArabicText.ToLogical).Select(ArabicText.FixLabel).Where(detail => detail.Length > 0).ToList();
            var description = string.Join(" | ", detailParts);

            // The row above the amount row is the classification; the rest of the block carries the
            // time and the note, which the workbook keeps in their own columns.
            var parsedDetails = type.Length > 0
                ? DetailsParser.Split(detailParts[0], detailParts.Skip(1))
                : DetailsParser.Split(string.Empty, detailParts);

            // Parsing and re-classification build the same text from the same three columns, so a row
            // classified twice cannot end up in two categories.
            var classification = classifier.Classify(
                Classification.Text(parsedDetails.Type, parsedDetails.Note, description), amount);
            var merchant = Merchants.Extract(parsedDetails.Type, parsedDetails.Note, description);

            transactions.Add(new Transaction(
                date, description, amount, classification, merchant, balance, parsedDetails, account));
        }

        if (closing is { } expectedClosing && previousBalance is { } parsedClosing && expectedClosing != parsedClosing)
        {
            Warn(path, $"Closing balance mismatch: statement says {Format(expectedClosing)}, parsed {Format(parsedClosing)}.");
        }

        // Excluded transactions stay in the parse (balances are still reconciled) but are left out of the
        // tab-separated output. The workbook mirrors the statement, so it is never filtered.
        var visible = applyExclusions
            ? transactions
                .Where(transaction => !classifier.IsCategoryExcluded(transaction.Category)
                                      && !classifier.IsDescriptionExcluded(transaction.Description)
                                      && !(classifier.ExcludeNonNegative && transaction.Amount >= 0))
                .ToList()
            : transactions;

        var hidden = transactions.Count - visible.Count;
        if (hidden > 0)
        {
            var filters = new List<string>();
            if (classifier.CategoryExclusions.Count > 0)
                filters.Add($"categories: {string.Join(", ", classifier.CategoryExclusions)}");
            if (classifier.DescriptionExclusions.Count > 0)
                filters.Add($"descriptions: {string.Join(", ", classifier.DescriptionExclusions)}");
            if (classifier.ExcludeNonNegative) filters.Add("non-negative amounts");

            Warn(path, $"{Count(hidden)} hidden by the exclusion filters ({string.Join("; ", filters)}).");
        }

        statement = new Statement(path, visible);
        return ParseStatus.Parsed;

        decimal? ReadBalance(string label)
        {
            var row = rows.FirstOrDefault(r => r.Contains(label, StringComparer.OrdinalIgnoreCase));
            var token = row?.LastOrDefault(Numbers.IsAmount);
            return token is null ? null : Numbers.ParseAmount(token);
        }

        // The account number sits in the header block, on the row labelled 'رقم الحساب' / 'Account Number'.
        string ReadAccountNumber()
        {
            foreach (var row in rows)
            {
                var logical = row.Select(ArabicText.ToLogical).ToList();
                var isAccountRow = row.Contains("Account", StringComparer.OrdinalIgnoreCase)
                                   && row.Contains("Number", StringComparer.OrdinalIgnoreCase)
                                   || logical.Contains("رقم") && logical.Contains("الحساب");
                if (!isAccountRow) continue;

                var number = row.Select(token => new string(Numbers.Normalize(token).Where(char.IsDigit).ToArray()))
                    .FirstOrDefault(digits => digits.Length >= 6);
                if (number is not null) return number;
            }

            return "";
        }
    }

    bool IsTransactionRow(IReadOnlyList<string> row)
        => row.Count(Numbers.IsAmount) == 3 && row.Count(token => token == "SAR") == 3;
}

static string JoinFolders(IEnumerable<string> folders)
    => string.Join(" and ", folders.Select(folder => $"'{folder}'"));

static bool IsDatabaseCommand(string argument)
    => argument.ToLowerInvariant() is "--recategorize" or "--report" or "--report-pdf" or "--pdf" or "--uncategorized";

static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

static string Rows(int value) => value == 1 ? "1 row" : $"{value} rows";

// The database commands answer questions about the stored history. They take an optional database
// file, an optional category file and - for --report - the names of the queries to run; without a
// database file the newest one in the configured folder is used.
static int RunDatabaseCommand(string[] commandArgs)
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

    string? configPath;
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

    string? databasePath;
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
        databasePath = DatabaseExporter.FindDefault(configPath);
        if (databasePath is null)
        {
            Console.Error.WriteLine("No database was found; parse a statement with '--to-db-all' first.");
            return 1;
        }
    }

    Console.Error.WriteLine($"Database: '{databasePath}'");

    try
    {
        return command switch
        {
            "--recategorize" => Recategorize(),
            "--uncategorized" => ShowUncategorized(),
            "--report-pdf" or "--pdf" => WritePdfReport(),
            _ => RunReports(),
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

    int Recategorize()
    {
        var result = DatabaseExporter.Recategorize(databasePath, classifier);
        Console.Error.WriteLine($"{result.Updated} of {Rows(result.Total)} re-classified from '{configPath}'.");
        ShowUncategorized();
        return 0;
    }

    // The rows no rule named are the work list: one line per merchant with the money it moved, so a
    // missing rule is a number rather than a guess.
    int ShowUncategorized()
    {
        var rows = DatabaseExporter.Load(databasePath);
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
    int WritePdfReport()
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine("The PDF report draws its pages with GDI+ so Arabic renders correctly, which needs Windows.");
            return 1;
        }

        var rows = DatabaseExporter.Load(databasePath);
        if (rows.Count == 0)
        {
            Console.Error.WriteLine($"'{Path.GetFileName(databasePath)}' has no rows; parse a statement with '--to-db-all' first.");
            return 1;
        }

        var path = PdfReporter.Write(
            databasePath,
            rows,
            classifier,
            pdfOutput is null ? null : Path.GetFullPath(pdfOutput));

        var size = new FileInfo(path).Length / 1024.0 / 1024.0;
        Console.Error.WriteLine($"Report written: '{path}' ({size:0.0} MB).");
        return 0;
    }

    int RunReports()
    {
        var queries = QueryRunner.Locate();
        if (queries.Count == 0)
        {
            Console.Error.WriteLine($"No *.sql queries were found in '{QueryRunner.FolderName}'; they ship with the tool.");
            return 1;
        }

        var selected = QueryRunner.Select(queries, requested);
        if (selected.Count == 0)
        {
            Console.Error.WriteLine($"No query matches '{string.Join(", ", requested)}'. Available:");
            foreach (var query in queries) Console.Error.WriteLine($"  {Path.GetFileNameWithoutExtension(query)}");
            return 1;
        }

        QueryRunner.Prepare(databasePath);

        foreach (var query in selected)
        {
            var result = QueryRunner.Run(databasePath, query);
            QueryRunner.Write(result, Console.Out);
            Console.WriteLine();
        }

        Console.Error.WriteLine($"{selected.Count} query result(s) written for '{Path.GetFileName(databasePath)}'.");
        return 0;
    }
}

static void PrintUsage()
{
    Console.Error.WriteLine("AlRajhiParser - turns Al Rajhi account statement PDFs into tab-separated rows, a workbook or a database.");
    Console.Error.WriteLine();
    Console.Error.WriteLine("Usage:");
    Console.Error.WriteLine("  AlRajhiParser                                   asks for commands and stays open");
    Console.Error.WriteLine("  AlRajhiParser --to-excel <statement.pdf> [...] [categories.json]");
    Console.Error.WriteLine("  AlRajhiParser --to-excel-all [<folder>] [<count>] [categories.json]");
    Console.Error.WriteLine("  AlRajhiParser --to-db <statement.pdf> [...] [categories.json]");
    Console.Error.WriteLine("  AlRajhiParser --to-db-all [<folder>] [<count>] [categories.json]");
    Console.Error.WriteLine("  AlRajhiParser --parse-old <statement.pdf> [...] [categories.json]");
    Console.Error.WriteLine("  AlRajhiParser --parse-old-all [<folder>] [<count>] [categories.json]");
    Console.Error.WriteLine("  AlRajhiParser <statement.pdf> [...] [categories.json]      same as --parse-old");
    Console.Error.WriteLine();
    Console.Error.WriteLine("  AlRajhiParser --recategorize [<database.db>] [categories.json]");
    Console.Error.WriteLine("  AlRajhiParser --uncategorized [<database.db>] [categories.json]");
    Console.Error.WriteLine("  AlRajhiParser --report [<database.db>] [<query> ...] [categories.json]");
    Console.Error.WriteLine("  AlRajhiParser --report-pdf [<database.db>] [<report.pdf>] [categories.json]");
    Console.Error.WriteLine();
    Console.Error.WriteLine("  --to-excel         Writes a workbook from the given statements, with every parsed row.");
    Console.Error.WriteLine("                     Columns: التاريخ، التصنيف، الوقت، ملاحظة، مدين، دائن، القيمة، الرصيد، الفئة، المجموعة، التدفق، التاجر، الحساب -");
    Console.Error.WriteLine("                     the details cell is split into its classification, time and note, مدين and");
    Console.Error.WriteLine("                     دائن are separate positive amounts (the unused one is 0, never blank, so a");
    Console.Error.WriteLine("                     pivot table aggregates every row instead of showing '(blank)') and each can");
    Console.Error.WriteLine("                     be summed or charted on its own, القيمة is the signed movement, الفئة is the");
    Console.Error.WriteLine("                     category derived from the statement description, المجموعة the bucket opposite");
    Console.Error.WriteLine("                     categories share, التدفق the money flow, التاجر the merchant taken out of the");
    Console.Error.WriteLine("                     note and الحساب the 'رقم الحساب' / Account Number from the statement header.");
    Console.Error.WriteLine("                     A second sheet, 'مصروفات شهرية', crosses the expense groups with the months");
    Console.Error.WriteLine("                     so the spending of each month and where it went is one table.");
    Console.Error.WriteLine("                     A transaction that appears in more than one statement is written once.");
    Console.Error.WriteLine("                     Rows are written oldest first: by date, then by time.");
    Console.Error.WriteLine("                     Saved next to the executable as AlRajhiStatement_<timestamp>.xlsx.");
    Console.Error.WriteLine("  --to-excel-all     Same, for every *.pdf in a folder. Without <folder> the executable folder");
    Console.Error.WriteLine("                     and the current directory are scanned. The optional <count> keeps only");
    Console.Error.WriteLine("                     the newest statements (parsed oldest first).");
    Console.Error.WriteLine("  --to-db            Saves the parsed rows to a SQLite database, with every statement row.");
    Console.Error.WriteLine("                     Columns: Account, Date, Time, Type, Note, Description, Amount, Balance,");
    Console.Error.WriteLine("                     Category, CategoryGroup, Flow, Merchant - the last three are derived: the");
    Console.Error.WriteLine("                     analytics bucket a category belongs to (a payment and its refund share one),");
    Console.Error.WriteLine("                     the money flow (Expense, Income, Transfer, Savings, Refund, Fee, Cash) and");
    Console.Error.WriteLine("                     the merchant name taken out of the note.");
    Console.Error.WriteLine("                     Like the workbook, the exclusion filters are not applied, so the table can");
    Console.Error.WriteLine("                     be filtered and aggregated with SQL instead. Dates are stored as yyyy-MM-dd,");
    Console.Error.WriteLine("                     Amount is the signed movement and Balance is the running statement balance.");
    Console.Error.WriteLine("                     A transaction that is already stored is updated in place, so a repeated run");
    Console.Error.WriteLine("                     never duplicates rows, and history accumulates in one file: the database");
    Console.Error.WriteLine("                     named by 'Database:File', otherwise the newest *.db next to the executable,");
    Console.Error.WriteLine("                     in the current directory or in 'Database:Folder'.");
    Console.Error.WriteLine("  --to-db-all        Same, for every *.pdf in a folder [<folder>] [<count>].");
    Console.Error.WriteLine("  --recategorize     Re-runs the current rules over the stored rows and rewrites Category,");
    Console.Error.WriteLine("                     CategoryGroup, Flow and Merchant. No PDF is re-parsed, so a new rule");
    Console.Error.WriteLine("                     reaches the whole history in seconds. Ends with the uncategorized list.");
    Console.Error.WriteLine("  --uncategorized    Lists the rows no rule named, one line per category and merchant, so a");
    Console.Error.WriteLine("                     missing rule is a number rather than a guess. Card payments that only the");
    Console.Error.WriteLine("                     channel named are listed too: they are counted as spending, but the merchant");
    Console.Error.WriteLine("                     behind them is the next rule to write.");
    Console.Error.WriteLine("  --report           Runs the queries in the Queries folder and prints each result as");
    Console.Error.WriteLine("                     tab-separated columns. Without a name every query runs; a name (or");
    Console.Error.WriteLine("                     several, or 'all') selects the files whose name contains it, e.g.");
    Console.Error.WriteLine("                     'expenses'.");
    Console.Error.WriteLine("  --report-pdf       Draws every report into one PDF instead of printing it: an overview with");
    Console.Error.WriteLine("                     the money flows, the expenses by category, group and month (pie charts and");
    Console.Error.WriteLine("                     a month-by-group matrix), the merchants, the savings, the internal and the");
    Console.Error.WriteLine("                     international transfers, the refunds against the payments they reverse, the");
    Console.Error.WriteLine("                     yearly summary, the reconciliation and the rows still waiting for a rule.");
    Console.Error.WriteLine("                     The charts are drawn with GDI+ and embedded as page images, so the Arabic");
    Console.Error.WriteLine("                     labels are shaped and joined correctly.");
    Console.Error.WriteLine("                     Written next to the database as Reports\\AlRajhiReport_<timestamp>.pdf.");
    Console.Error.WriteLine("  --parse-old        Prints the tab-separated rows and copies them to the clipboard.");
    Console.Error.WriteLine("                     Unlike the workbook, the exclusion filters of the category file are");
    Console.Error.WriteLine("                     applied, so unwanted rows stay hidden here.");
    Console.Error.WriteLine("  --parse-old-all    Same, for every *.pdf in a folder [<folder>] [<count>].");
    Console.Error.WriteLine();
    Console.Error.WriteLine("  <statement.pdf>    One or more statement files, parsed in one session and printed as a");
    Console.Error.WriteLine("                     single block of rows in the order given. A plain file name is");
    Console.Error.WriteLine("                     looked up next to the executable first, then in the current");
    Console.Error.WriteLine("                     directory; anything with a folder in it is used as a path.");
    Console.Error.WriteLine("                     Drag & drop works too.");
    Console.Error.WriteLine("  <folder>           Folder scanned by the -all variants. Without it they scan the folder");
    Console.Error.WriteLine("                     next to the executable and the current directory, so starting the");
    Console.Error.WriteLine("                     tool from the folder that holds the statements finds them.");
    Console.Error.WriteLine($"  [categories.json]  Category rules; defaults to '{CategoryClassifier.FileName}' in the current");
    Console.Error.WriteLine("                     directory, then next to the executable. Any argument ending in");
    Console.Error.WriteLine("                     '.json' is taken as the category file. 'Fallback' names the category");
    Console.Error.WriteLine("                     for unmatched movements: one name, or { \"Credit\": …, \"Debit\": … }");
    Console.Error.WriteLine("                     to name money-in and money-out separately. Each rule needs a 'Side'");
    Console.Error.WriteLine("                     ('Debit', 'Credit' or 'Both'), so a rule only ever names one direction;");
    Console.Error.WriteLine("                     'Both' lets a merchant and its refund share one category, and a rule");
    Console.Error.WriteLine("                     without 'Side' is treated as a debit. 'Group' names the analytics bucket");
    Console.Error.WriteLine("                     opposite categories share (a payment and its refund), 'Flow' the money");
    Console.Error.WriteLine("                     flow, 'PlaceholderCategories' the categories that only name a payment");
    Console.Error.WriteLine("                     channel and 'InternalAccounts' the holder's own accounts, so a movement");
    Console.Error.WriteLine("                     between them becomes an internal transfer instead of an expense.");
    Console.Error.WriteLine();
    Console.Error.WriteLine("Examples:");
    Console.Error.WriteLine("  AlRajhiParser --to-excel statement.pdf");
    Console.Error.WriteLine("  AlRajhiParser --to-excel-all 3");
    Console.Error.WriteLine("  AlRajhiParser --to-db statement.pdf");
    Console.Error.WriteLine("  AlRajhiParser --to-db-all 3");
    Console.Error.WriteLine("  AlRajhiParser --to-db-all \"D:\\statements\" 3");
    Console.Error.WriteLine("  AlRajhiParser --parse-old statement.pdf");
    Console.Error.WriteLine("  AlRajhiParser --parse-old-all");
    Console.Error.WriteLine("  AlRajhiParser --recategorize");
    Console.Error.WriteLine("  AlRajhiParser --uncategorized");
    Console.Error.WriteLine("  AlRajhiParser --report expenses");
    Console.Error.WriteLine("  AlRajhiParser --report all");
    Console.Error.WriteLine("  AlRajhiParser --report-pdf");
    Console.Error.WriteLine();
}

static string? PromptForCommand()
{
    Console.Error.Write("> ");
    return Console.ReadLine()?.Trim();
}

static bool IsExitCommand(string line)
    => line.Equals("exit", StringComparison.OrdinalIgnoreCase)
       || line.Equals("quit", StringComparison.OrdinalIgnoreCase)
       || line.Equals("q", StringComparison.OrdinalIgnoreCase);

static bool IsHelpCommand(string line)
    => line.Equals("help", StringComparison.OrdinalIgnoreCase)
       || line.Equals("?", StringComparison.OrdinalIgnoreCase)
       || line.Equals("-h", StringComparison.OrdinalIgnoreCase)
       || line.Equals("--help", StringComparison.OrdinalIgnoreCase);

// Windows drag & drop pastes one quoted path per file, separated by spaces.
static string[] SplitPaths(string input)
{
    var paths = new List<string>();
    var current = new StringBuilder();
    var quoted = false;

    foreach (var character in input)
    {
        if (character == '"')
        {
            quoted = !quoted;
            continue;
        }

        if (!quoted && char.IsWhiteSpace(character))
        {
            Flush();
            continue;
        }

        current.Append(character);
    }

    Flush();
    return [.. paths];

    void Flush()
    {
        if (current.Length == 0) return;
        paths.Add(current.ToString());
        current.Clear();
    }
}

static string ResolveStatementPath(string input)
{
    // A plain file name is looked up next to the executable first, then in the current
    // directory; anything else is used as a path.
    if (IsBareName(input))
    {
        foreach (var directory in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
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

static bool IsBareName(string input)
    => !Path.IsPathRooted(input)
       && input.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]) < 0;

static bool IsFurniture(IReadOnlyList<string> row)
{
    var text = string.Join(' ', row);

    if (text.StartsWith("Ref.", StringComparison.OrdinalIgnoreCase)) return true;                // page header
    if (text.StartsWith("This document is confidential", StringComparison.OrdinalIgnoreCase)) return true;
    if (text.Contains("responsibility of the holder", StringComparison.OrdinalIgnoreCase)) return true;
    if (row.All(token => token.All(char.IsAsciiDigit))) return true;                              // page number

    var logical = ArabicText.ToLogical(text);
    if (logical.StartsWith("Notes", StringComparison.OrdinalIgnoreCase)) return true;             // footer heading
    if (logical.Contains("الرصيد") && logical.Contains("مدين")) return true;                      // column header
    if (logical.Contains("مسؤولية")) return true;                                                 // confidentiality footer

    return false;
}

internal sealed record Transaction(
    string Date,
    string Description,
    decimal Amount,
    Classification Classification,
    string Merchant,
    decimal Balance,
    TransactionDetails Details,
    string Account)
{
    public string Category => Classification.Category;

    public string Group => Classification.Group;

    public string Flow => Classification.Flow;
}

internal sealed record Statement(string Path, IReadOnlyList<Transaction> Visible);

internal enum OutputMode
{
    Tab,
    Excel,
    Db,
}

internal enum ParseStatus
{
    Parsed,
    NoTransactions,
    Failed,
}
