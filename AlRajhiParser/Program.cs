using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AlRajhiParser;
using TextCopy;

Console.OutputEncoding = Encoding.UTF8;

// Opened without arguments (double-clicked or from a shortcut) the tool explains itself and
// waits for files instead of printing usage into a window that closes immediately.
var interactive = args.Length == 0;

string[] requested;
if (interactive)
{
    PrintUsage();
    requested = PromptForPaths();
}
else
{
    requested = args;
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
    return Exit(1);
}

if (statementInputs.Count == 0)
{
    // The interactive prompt already said that no file was given.
    if (requested.Length > 0) Console.Error.WriteLine("No statement PDFs were given.");
    if (!interactive) PrintUsage();
    return Exit(1);
}

var pathInputs = statementInputs.ToArray();
var configInput = configInputs.Count == 1 ? configInputs[0] : null;

var amountRx = new Regex(@"^-?\d[\d,]*\.\d{2}$", RegexOptions.CultureInvariant);
var dateRx = new Regex(@"^\d{4}/\d{2}/\d{2}$", RegexOptions.CultureInvariant);

CategoryClassifier classifier;
try
{
    var configPath = configInput is not null ? Path.GetFullPath(configInput) : CategoryClassifier.Locate()
        ?? throw new FileNotFoundException($"No '{CategoryClassifier.FileName}' found in the current directory or the executable folder; pass a path explicitly.");

    classifier = CategoryClassifier.Load(configPath, message => Console.Error.WriteLine(message));
    Console.Error.WriteLine($"Loaded {classifier.RuleCount} category rules from '{configPath}'.");
}
catch (Exception ex) when (ex is not OutOfMemoryException)
{
    Console.Error.WriteLine($"Could not load categories: {ex.Message}");
    return Exit(1);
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

    switch (ParseStatement(path, out var statement))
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
if (parsed.Count == 0) return Exit(unreadable > 0 ? 1 : 2);

var transactions = parsed.SelectMany(statement => statement.Visible).ToList();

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

if (parsed.Count == 1)
{
    PrintSummary(parsed[0].Visible, classifier.Fallback);
}
else
{
    // With several statements the per-file totals make it easy to spot the one that parsed wrong.
    foreach (var statement in parsed)
    {
        PrintSummary(statement.Visible, classifier.Fallback, $"{Path.GetFileName(statement.Path)}:", "    ");
    }

    PrintSummary(transactions, classifier.Fallback, "All statements:", "  ");
}

return Exit(unreadable > 0 ? 1 : 0);

decimal ParseAmount(string token) => decimal.Parse(token, NumberStyles.Number, CultureInfo.InvariantCulture);

static string Format(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

static string Count(int value) => value == 1 ? "1 transaction" : $"{value} transactions";

static void PrintSummary(IReadOnlyList<Transaction> transactions, string fallback, string heading = "Summary:", string indent = "  ")
{
    var categorized = transactions
        .Where(transaction => !string.Equals(transaction.Category, fallback, StringComparison.OrdinalIgnoreCase))
        .GroupBy(transaction => transaction.Category, StringComparer.OrdinalIgnoreCase)
        .Select(group => (Category: group.Key, Count: group.Count(), Total: group.Sum(transaction => transaction.Amount)))
        .OrderByDescending(group => group.Count)
        .ThenBy(group => group.Category, StringComparer.OrdinalIgnoreCase)
        .ToList();

    var uncategorized = transactions
        .Where(transaction => string.Equals(transaction.Category, fallback, StringComparison.OrdinalIgnoreCase))
        .ToList();

    var uncategorizedLabel = $"Uncategorized ({fallback})";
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

ParseStatus ParseStatement(string path, out Statement? statement)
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
        var amounts = rows[anchor].Where(token => amountRx.IsMatch(token)).Select(ParseAmount).ToArray();
        var (balance, credit, debit) = (amounts[0], amounts[1], amounts[2]);
        var amount = credit - debit;

        var date = rows[anchor].FirstOrDefault(token => dateRx.IsMatch(token))
                   ?? rows.Skip(start).Take(end - start).SelectMany(row => row).FirstOrDefault(token => dateRx.IsMatch(token))
                   ?? "";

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
            .Where(token => !amountRx.IsMatch(token) && token != "SAR" && !dateRx.IsMatch(token))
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

        var description = string.Join(" | ", details.Select(ArabicText.ToLogical).Select(ArabicText.FixLabel).Where(detail => detail.Length > 0));
        var category = classifier.Classify(ArabicText.ToLogical(string.Join(' ', details)));
        transactions.Add(new Transaction(date, description, amount, category));
    }

    if (closing is { } expectedClosing && previousBalance is { } parsedClosing && expectedClosing != parsedClosing)
    {
        Warn(path, $"Closing balance mismatch: statement says {Format(expectedClosing)}, parsed {Format(parsedClosing)}.");
    }

    // Excluded transactions stay in the parse (balances are still reconciled) but are left out of the output.
    var visible = transactions
        .Where(transaction => !classifier.IsCategoryExcluded(transaction.Category)
                              && !classifier.IsDescriptionExcluded(transaction.Description)
                              && !(classifier.ExcludeNonNegative && transaction.Amount >= 0))
        .ToList();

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
        var token = row?.LastOrDefault(t => amountRx.IsMatch(t));
        return token is null ? null : ParseAmount(token);
    }
}

bool IsTransactionRow(IReadOnlyList<string> row)
    => row.Count(token => amountRx.IsMatch(token)) == 3 && row.Count(token => token == "SAR") == 3;

static void PrintUsage()
{
    Console.Error.WriteLine("AlRajhiParser - turns Al Rajhi account statement PDFs into tab-separated rows.");
    Console.Error.WriteLine();
    Console.Error.WriteLine("Usage:");
    Console.Error.WriteLine("  AlRajhiParser                                   asks for the statement PDFs");
    Console.Error.WriteLine("  AlRajhiParser <statement.pdf> [<statement.pdf> ...] [categories.json]");
    Console.Error.WriteLine();
    Console.Error.WriteLine("  <statement.pdf>    One or more statement files, parsed in one session and printed as a");
    Console.Error.WriteLine("                     single block of rows in the order given. A plain file name is");
    Console.Error.WriteLine("                     looked up next to the executable first, then in the current");
    Console.Error.WriteLine("                     directory; anything with a folder in it is used as a path.");
    Console.Error.WriteLine("                     Drag & drop works too.");
    Console.Error.WriteLine($"  [categories.json]  Category rules; defaults to '{CategoryClassifier.FileName}' in the current");
    Console.Error.WriteLine("                     directory, then next to the executable. Any argument ending in");
    Console.Error.WriteLine("                     '.json' is taken as the category file.");
    Console.Error.WriteLine();
}

static string[] PromptForPaths()
{
    Console.Error.Write("Statement PDFs (drag & drop or type file names/paths, quote names with spaces): ");
    var input = Console.ReadLine();
    if (input is null)
    {
        Console.Error.WriteLine();
        return [];
    }

    var paths = SplitPaths(input);
    if (paths.Length == 0) Console.Error.WriteLine("No file given.");

    return paths;
}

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

int Exit(int code)
{
    // Keep a double-clicked window open so the usage text, results and errors stay readable.
    if (interactive && !Console.IsInputRedirected)
    {
        Console.Error.WriteLine();
        Console.Error.Write("Press Enter to exit...");
        Console.ReadLine();
    }

    return code;
}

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

internal sealed record Transaction(string Date, string Description, decimal Amount, string Category);

internal sealed record Statement(string Path, IReadOnlyList<Transaction> Visible);

internal enum ParseStatus
{
    Parsed,
    NoTransactions,
    Failed,
}
