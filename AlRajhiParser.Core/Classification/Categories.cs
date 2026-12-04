using System.Text.Json;

namespace AlRajhiParser.Core.Classification;

/// <summary>
/// Transaction categories are matched with ordered rules read from appsettings.json,
/// so merchants can be classified without rebuilding the tool.
/// </summary>
public sealed class CategoryClassifier : ICategoryClassifier
{
    public const string FileName = "appsettings.json";

    /// <summary>Bucket for a movement no rule named.</summary>
    public const string OtherGroup = "أخرى";

    /// <summary>Category for a movement between two of the holder's own accounts.</summary>
    public const string InternalTransferCategory = "تحويلات داخلية";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly Rule[] _rules;
    private readonly string[] _categoryExclusions;
    private readonly string[] _descriptionExclusions;
    private readonly string[] _placeholders;
    private readonly string[] _review;
    private readonly string[] _internalAccounts;
    private readonly CategoryDefinition[] _categories;

    private CategoryClassifier(
        Rule[] rules,
        string creditFallback,
        string debitFallback,
        string[] categoryExclusions,
        string[] descriptionExclusions,
        bool excludeNonNegative,
        string[] placeholders,
        string[] review,
        string[] internalAccounts)
    {
        _rules = rules;
        CreditFallback = creditFallback;
        DebitFallback = debitFallback;
        _categoryExclusions = categoryExclusions;
        _descriptionExclusions = descriptionExclusions;
        ExcludeNonNegative = excludeNonNegative;
        _placeholders = placeholders;
        _review = review;
        _internalAccounts = internalAccounts;
        _categories = Describe(rules, placeholders);
    }

    /// <summary>Category for a credit (money in) that matches no rule.</summary>
    public string CreditFallback { get; }

    /// <summary>Category for a debit (money out) that matches no rule.</summary>
    public string DebitFallback { get; }

    /// <summary>Both fallbacks as one label, for the summary heading.</summary>
    public string FallbackLabel => string.Equals(CreditFallback, DebitFallback, StringComparison.OrdinalIgnoreCase)
        ? CreditFallback
        : $"{CreditFallback} / {DebitFallback}";

    public int RuleCount => _rules.Length;

    /// <inheritdoc />
    public IReadOnlyList<CategoryDefinition> Categories => _categories;

    /// <summary>Categories whose transactions are left out of the output.</summary>
    public IReadOnlyList<string> CategoryExclusions => _categoryExclusions;

    /// <summary>Description fragments whose transactions are left out of the output.</summary>
    public IReadOnlyList<string> DescriptionExclusions => _descriptionExclusions;

    /// <summary>When true, credits and zero amounts are left out of the output.</summary>
    public bool ExcludeNonNegative { get; }

    public bool IsCategoryExcluded(string category)
        => _categoryExclusions.Contains(category, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// True when no rule named the merchant. Besides the two fallbacks this covers the placeholder
    /// categories the statement itself uses ('شراء عبر نقاط البيع', 'مشتريات إنترنت', …): a row filed
    /// under one of those carries no information beyond the channel it was paid through.
    /// </summary>
    public bool IsFallback(string category)
        => string.Equals(category, CreditFallback, StringComparison.OrdinalIgnoreCase)
           || string.Equals(category, DebitFallback, StringComparison.OrdinalIgnoreCase)
           || IsPlaceholder(category);

    /// <summary>True when the category names a channel rather than what was bought.</summary>
    public bool IsPlaceholder(string category)
        => _placeholders.Contains(category, StringComparer.OrdinalIgnoreCase);

    /// <summary>Categories that stand for 'not classified yet', for reports.</summary>
    public IReadOnlyList<string> PlaceholderCategories => _placeholders;

    /// <summary>
    /// Categories that were named but say nothing about what was bought ('مشتريات نقاط البيع'): they
    /// count as spending, and the merchants behind them are the work list for the next rule.
    /// </summary>
    public IReadOnlyList<string> ReviewCategories => _review;

    /// <summary>True when the category is named but still needs a merchant rule.</summary>
    public bool IsReview(string category)
        => _review.Contains(category, StringComparer.OrdinalIgnoreCase);

    /// <summary>The account numbers that belong to the statement holder.</summary>
    public IReadOnlyList<string> InternalAccounts => _internalAccounts;

    /// <summary>
    /// True when the text mentions one of the holder's own accounts. The statement writes the account
    /// in a 17-digit form that ends with the 13 significant digits, so only that suffix is compared.
    /// </summary>
    public bool IsInternalAccount(string text)
    {
        foreach (var account in _internalAccounts)
        {
            var key = account.Length > 13 ? account[^13..] : account;
            if (text.Contains(key, StringComparison.Ordinal)) return true;
        }

        return false;
    }

    /// <summary>A transaction is hidden when its description contains any configured fragment.</summary>
    public bool IsDescriptionExcluded(string description)
        => _descriptionExclusions.Any(fragment => description.Contains(fragment, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// First matching rule wins, so the order of the rules matters. A rule is scoped to one side: a
    /// debit rule never names a credit (money in) and a credit rule never names a debit (money out),
    /// so a refund from a merchant cannot land in the merchant's spending category. A rule with no
    /// side names both directions, which is how a merchant and its refunds share one category. An
    /// unmatched movement that moves money between the holder's own accounts is an internal
    /// transfer; anything else gets the fallback for its side.
    /// </summary>
    public CategoryMatch Classify(string text, decimal amount)
    {
        var side = SideOf(amount);

        foreach (var rule in _rules)
        {
            if (rule.Side is { } ruleSide && ruleSide != side) continue;
            if (!rule.Fragments.Any(fragment => text.Contains(fragment, StringComparison.OrdinalIgnoreCase))) continue;

            // A rule that only names a payment channel ('شراء عبر نقاط البيع') says nothing about what
            // the money bought, so it is reported as unclassified even though it matched.
            if (IsPlaceholder(rule.Name))
                return new CategoryMatch(rule.Name, OtherGroup, Flows.Uncategorized);

            return new CategoryMatch(rule.Name, rule.Group, rule.Flow ?? DefaultFlow(side));
        }

        if (IsInternalAccount(text))
            return new CategoryMatch(InternalTransferCategory, InternalTransferCategory, Flows.Transfer);

        return side == MovementSide.Credit
            ? new CategoryMatch(CreditFallback, OtherGroup, Flows.Uncategorized)
            : new CategoryMatch(DebitFallback, OtherGroup, Flows.Uncategorized);
    }

    private static string DefaultFlow(MovementSide side)
        => side == MovementSide.Credit ? Flows.Income : Flows.Expense;

    /// <summary>
    /// One entry per category name, in the order the rules are checked. A channel placeholder names no
    /// purchase, so it is not offered as a category a new rule could name.
    /// </summary>
    private static CategoryDefinition[] Describe(Rule[] rules, string[] placeholders)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var categories = new List<CategoryDefinition>(rules.Length);
        foreach (var rule in rules)
        {
            if (placeholders.Contains(rule.Name, StringComparer.OrdinalIgnoreCase) || !seen.Add(rule.Name))
            {
                continue;
            }

            categories.Add(new CategoryDefinition(
                rule.Name,
                rule.Group,
                rule.Flow ?? DefaultFlow(rule.Side ?? MovementSide.Debit)));
        }

        return [.. categories];
    }

    private static MovementSide SideOf(decimal amount) => amount >= 0 ? MovementSide.Credit : MovementSide.Debit;

    /// <summary>Prefers the working directory, then the folder holding the executable.</summary>
    public static string? Locate()
    {
        foreach (var directory in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            var candidate = Path.GetFullPath(Path.Combine(directory, FileName));
            if (File.Exists(candidate)) return candidate;
        }

        return null;
    }

    public static CategoryClassifier Load(string path, Action<string>? warn = null)
    {
        var json = File.ReadAllText(path);

        CategoryConfig config;
        try
        {
            config = JsonSerializer.Deserialize<CategoryConfig>(json, JsonOptions)
                     ?? throw new InvalidDataException($"'{path}' is empty.");
        }
        catch (JsonException ex)
        {
            // The likeliest mistake is an older 'Pattern' string instead of the required list.
            throw new InvalidDataException(
                $"'{path}' is not valid category config; each rule 'Pattern' must be a list such as [ \"payroll\" ]: {ex.Message}",
                ex);
        }

        if (config.Categories is not { Rules.Count: > 0 } section)
            throw new InvalidDataException($"'{path}' has no 'Categories:Rules' entries.");

        var compiled = new Rule[section.Rules.Count];
        var missingSide = new List<string>();

        for (var i = 0; i < section.Rules.Count; i++)
        {
            var rule = section.Rules[i];
            if (rule is null || string.IsNullOrWhiteSpace(rule.Name))
                throw new InvalidDataException($"Rule #{i + 1} in '{path}' needs a 'name'.");

            // Statements mix Arabic with inconsistently cased Latin merchant names, so matching
            // ignores case and the entries are plain substrings rather than regular expressions.
            var fragments = Normalize(rule.Pattern);
            if (fragments.Length == 0)
                throw new InvalidDataException($"Rule #{i + 1} ('{rule.Name}') in '{path}' needs at least one 'pattern' entry.");

            // A rule names the money that went out, the money that came in, or both; spending rules
            // are the common case, so an omitted side means debit.
            MovementSide? side;
            if (string.IsNullOrWhiteSpace(rule.Side))
            {
                side = MovementSide.Debit;
                missingSide.Add(rule.Name);
            }
            else
            {
                side = ParseSide(rule.Side, rule.Name, path);
            }

            var name = rule.Name.Trim();
            var group = string.IsNullOrWhiteSpace(rule.Group) ? name : rule.Group.Trim();
            var flow = string.IsNullOrWhiteSpace(rule.Flow) ? null : ParseFlow(rule.Flow, rule.Name, path);

            compiled[i] = new Rule(fragments, name, group, flow, side);
        }

        if (missingSide.Count > 0)
        {
            warn?.Invoke($"Rules without 'Side' in '{path}' are treated as debits: {string.Join(", ", missingSide)}.");
        }

        var (creditFallback, debitFallback) = ParseFallback(section.Fallback, path);

        var categoryExclusions = Normalize(section.ExcludeCategories);
        var descriptionExclusions = Normalize(section.ExcludeDescriptions);

        if (section.Exclude is { Count: > 0 })
        {
            warn?.Invoke($"'Categories:Exclude' in '{path}' is ignored; use 'ExcludeCategories' and 'ExcludeDescriptions'.");
        }

        var placeholders = Normalize(section.PlaceholderCategories);
        var review = Normalize(section.ReviewCategories);
        var internalAccounts = Normalize(section.InternalAccounts)
            .Select(account => new string(account.Where(char.IsDigit).ToArray()))
            .Where(account => account.Length > 0)
            .ToArray();

        // A mistyped category exclusion would silently hide nothing, so say so rather than failing.
        var known = new HashSet<string>(compiled.Select(rule => rule.Name), StringComparer.OrdinalIgnoreCase)
        {
            creditFallback,
            debitFallback,
        };
        foreach (var name in categoryExclusions.Where(name => !known.Contains(name) && !placeholders.Contains(name, StringComparer.OrdinalIgnoreCase)))
        {
            warn?.Invoke($"'{name}' in '{path}' is neither a rule name nor a fallback, so it never hides anything.");
        }

        return new CategoryClassifier(
            compiled, creditFallback, debitFallback, categoryExclusions, descriptionExclusions,
            section.ExcludeNonNegative ?? false, placeholders, review, internalAccounts);
    }

    // 'Debit' and 'Credit' are the statement's own words (مدين / دائن); the aliases keep the config
    // readable for anyone who thinks in income and expenses. 'Both' names a merchant on either side,
    // so a refund and the purchase it reverses share one category and net out.
    private static MovementSide? ParseSide(string value, string ruleName, string path)
        => value.Trim().ToLowerInvariant() switch
        {
            "debit" or "expense" or "مدين" => MovementSide.Debit,
            "credit" or "income" or "دائن" => MovementSide.Credit,
            "both" or "any" or "الكل" => null,
            _ => throw new InvalidDataException(
                $"Rule '{ruleName}' in '{path}' has an unknown 'Side' '{value}'; use 'Debit', 'Credit' or 'Both'."),
        };

    private static string ParseFlow(string value, string ruleName, string path)
        => Flows.IsKnown(value)
            ? Flows.Normalize(value)
            : throw new InvalidDataException(
                $"Rule '{ruleName}' in '{path}' has an unknown 'Flow' '{value}'; use one of {string.Join(", ", Flows.Known)}.");

    // 'Fallback' is either one name used for both sides or an object that names the credit and the
    // debit side separately; an older config with a single string keeps working.
    private static (string Credit, string Debit) ParseFallback(JsonElement? fallback, string path)
    {
        const string Default = "Other";

        if (fallback is not { } value || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            return (Default, Default);

        if (value.ValueKind == JsonValueKind.String)
        {
            var name = value.GetString()?.Trim();
            return string.IsNullOrEmpty(name) ? (Default, Default) : (name, name);
        }

        if (value.ValueKind == JsonValueKind.Object)
        {
            var credit = ReadFallbackName(value, "Credit") ?? ReadFallbackName(value, "Income");
            var debit = ReadFallbackName(value, "Debit") ?? ReadFallbackName(value, "Expense");
            credit ??= debit;
            debit ??= credit;
            return (credit ?? Default, debit ?? Default);
        }

        throw new InvalidDataException(
            $"'Categories:Fallback' in '{path}' must be a name or an object such as {{ \"Credit\": \"…\", \"Debit\": \"…\" }}.");
    }

    private static string? ReadFallbackName(JsonElement section, string property)
    {
        foreach (var candidate in section.EnumerateObject())
        {
            if (!candidate.Name.Equals(property, StringComparison.OrdinalIgnoreCase)) continue;
            if (candidate.Value.ValueKind != JsonValueKind.String) return null;

            var name = candidate.Value.GetString()?.Trim();
            return string.IsNullOrEmpty(name) ? null : name;
        }

        return null;
    }

    private static string[] Normalize(List<string?>? values)
        => (values ?? [])
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => value!.Trim())
            .ToArray();

    private sealed class CategoryConfig
    {
        public CategorySection? Categories { get; set; }
    }

    private sealed class CategorySection
    {
        public JsonElement? Fallback { get; set; }

        public List<string?>? Exclude { get; set; }

        public List<string?>? ExcludeCategories { get; set; }

        public List<string?>? ExcludeDescriptions { get; set; }

        public bool? ExcludeNonNegative { get; set; }

        /// <summary>Categories the statement uses for a payment channel instead of a purchase.</summary>
        public List<string?>? PlaceholderCategories { get; set; }

        /// <summary>Named categories that still need a merchant rule, listed by --uncategorized.</summary>
        public List<string?>? ReviewCategories { get; set; }

        /// <summary>The holder's own accounts; a movement between them is an internal transfer.</summary>
        public List<string?>? InternalAccounts { get; set; }

        public List<CategoryRule?>? Rules { get; set; }
    }

    private sealed class CategoryRule
    {
        public string? Name { get; set; }

        public string? Side { get; set; }

        /// <summary>Analytics bucket shared by opposite categories (a payment and its refund).</summary>
        public string? Group { get; set; }

        /// <summary>Expense, Income, Transfer, Savings, Refund, Fee or Cash.</summary>
        public string? Flow { get; set; }

        public List<string?>? Pattern { get; set; }
    }

    /// <summary>One compiled classification rule.</summary>
    private sealed record Rule(string[] Fragments, string Name, string Group, string? Flow, MovementSide? Side);

    internal enum MovementSide
    {
        Debit,
        Credit,
    }
}

/// <summary>What a transaction turned out to be: the leaf category, its bucket and the money flow.</summary>
public readonly record struct CategoryMatch(string Category, string Group, string Flow)
{
    /// <summary>
    /// The text a rule matches against. Parsing and re-classification build it the same way from the
    /// three descriptive columns, so classifying the same row twice cannot drift.
    /// </summary>
    public static string Text(string type, string note, string description)
        => string.Join(" | ", new[] { type, note, description }.Where(part => !string.IsNullOrWhiteSpace(part)));
}

/// <summary>The money flows a transaction can belong to.</summary>
public static class Flows
{
    public const string Expense = "Expense";
    public const string Income = "Income";
    public const string Transfer = "Transfer";
    public const string Savings = "Savings";
    public const string Refund = "Refund";
    public const string Fee = "Fee";
    public const string Cash = "Cash";
    public const string Uncategorized = "Uncategorized";

    public static readonly string[] Known =
        [Expense, Income, Transfer, Savings, Refund, Fee, Cash, Uncategorized];

    public static bool IsKnown(string? value)
        => value is not null && Known.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase);

    public static string Normalize(string value)
        => Known.First(known => known.Equals(value.Trim(), StringComparison.OrdinalIgnoreCase));
}
