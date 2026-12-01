using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AlRajhiParser;
using TextCopy;

if (args.Length is < 1 or > 2)
{
    Console.Error.WriteLine("Usage: AlRajhiParser <statement.pdf> [categories.json]");
    Console.Error.WriteLine($"Without a path, '{CategoryClassifier.FileName}' is read from the current directory, then from the executable folder.");
    return 1;
}

Console.OutputEncoding = Encoding.UTF8;

var path = args[0];
if (!File.Exists(path))
{
    Console.Error.WriteLine($"File not found: {path}");
    return 1;
}

var amountRx = new Regex(@"^-?\d[\d,]*\.\d{2}$", RegexOptions.CultureInvariant);
var dateRx = new Regex(@"^\d{4}/\d{2}/\d{2}$", RegexOptions.CultureInvariant);

CategoryClassifier classifier;
try
{
    var configPath = args.Length > 1 ? Path.GetFullPath(args[1]) : CategoryClassifier.Locate()
        ?? throw new FileNotFoundException($"No '{CategoryClassifier.FileName}' found in the current directory or the executable folder; pass a path explicitly.");

    classifier = CategoryClassifier.Load(configPath, message => Console.Error.WriteLine(message));
    Console.Error.WriteLine($"Loaded {classifier.RuleCount} category rules from '{configPath}'.");
}
catch (Exception ex) when (ex is not OutOfMemoryException)
{
    Console.Error.WriteLine($"Could not load categories: {ex.Message}");
    return 1;
}

List<IReadOnlyList<string>> rows;
try
{
    rows = PdfRows.Read(path).Where(row => !IsFurniture(row)).ToList();
}
catch (Exception ex) when (ex is not OutOfMemoryException)
{
    Console.Error.WriteLine($"Could not read '{path}': {ex.Message}");
    return 1;
}

var anchors = new List<int>();
for (var i = 0; i < rows.Count; i++)
{
    if (IsTransactionRow(rows[i])) anchors.Add(i);
}

if (anchors.Count == 0)
{
    Console.Error.WriteLine("No transactions found - is this an Al Rajhi account statement PDF?");
    return 2;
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
        Console.Error.WriteLine(
            $"Balance mismatch at {date}: expected {Format(expectedBalance + amount)}, statement shows {Format(balance)}.");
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
    Console.Error.WriteLine(
        $"Closing balance mismatch: statement says {Format(expectedClosing)}, parsed {Format(parsedClosing)}.");
}

// Excluded categories stay in the parse (balances are still reconciled) but are left out of the output.
var visible = transactions.Where(transaction => !classifier.IsExcluded(transaction.Category)).ToList();
var hidden = transactions.Count - visible.Count;
if (hidden > 0)
{
    Console.Error.WriteLine($"{Count(hidden)} hidden by the category filter ({string.Join(", ", classifier.Exclusions)}).");
}

var tsv = new StringBuilder("التاريخ\tالبيان\tالقيمة\tالفئة\n");
foreach (var transaction in visible)
{
    tsv.Append(transaction.Date).Append('\t')
        .Append(transaction.Description).Append('\t')
        .Append(Format(transaction.Amount)).Append('\t')
        .Append(transaction.Category).Append('\n');
}

var output = tsv.ToString();
Console.WriteLine(output);

try
{
    ClipboardService.SetText(output);
    Console.Error.WriteLine($"{Count(visible.Count)} copied to the clipboard.");
}
catch (Exception ex) when (ex is not OutOfMemoryException)
{
    Console.Error.WriteLine($"{Count(visible.Count)} parsed, but the clipboard is unavailable: {ex.Message}");
}

return 0;

decimal ParseAmount(string token) => decimal.Parse(token, NumberStyles.Number, CultureInfo.InvariantCulture);

static string Format(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

static string Count(int value) => value == 1 ? "1 transaction" : $"{value} transactions";

bool IsTransactionRow(IReadOnlyList<string> row)
    => row.Count(token => amountRx.IsMatch(token)) == 3 && row.Count(token => token == "SAR") == 3;

decimal? ReadBalance(string label)
{
    var row = rows.FirstOrDefault(r => r.Contains(label, StringComparer.OrdinalIgnoreCase));
    var token = row?.LastOrDefault(t => amountRx.IsMatch(t));
    return token is null ? null : ParseAmount(token);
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
