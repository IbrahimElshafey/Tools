using System.Text.Json;

namespace AlRajhiParser;

/// <summary>
/// Transaction categories are matched with ordered rules read from appsettings.json,
/// so merchants can be classified without rebuilding the tool.
/// </summary>
internal sealed class CategoryClassifier
{
    public const string FileName = "appsettings.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly (string[] Fragments, string Name)[] _rules;
    private readonly string[] _categoryExclusions;
    private readonly string[] _descriptionExclusions;

    private CategoryClassifier(
        (string[] Fragments, string Name)[] rules,
        string fallback,
        string[] categoryExclusions,
        string[] descriptionExclusions,
        bool excludeNonNegative)
        => (_rules, Fallback, _categoryExclusions, _descriptionExclusions, ExcludeNonNegative)
            = (rules, fallback, categoryExclusions, descriptionExclusions, excludeNonNegative);

    public string Fallback { get; }

    public int RuleCount => _rules.Length;

    /// <summary>Categories whose transactions are left out of the output.</summary>
    public IReadOnlyList<string> CategoryExclusions => _categoryExclusions;

    /// <summary>Description fragments whose transactions are left out of the output.</summary>
    public IReadOnlyList<string> DescriptionExclusions => _descriptionExclusions;

    /// <summary>When true, credits and zero amounts are left out of the output.</summary>
    public bool ExcludeNonNegative { get; }

    public bool IsCategoryExcluded(string category)
        => _categoryExclusions.Contains(category, StringComparer.OrdinalIgnoreCase);

    /// <summary>A transaction is hidden when its description contains any configured fragment.</summary>
    public bool IsDescriptionExcluded(string description)
        => _descriptionExclusions.Any(fragment => description.Contains(fragment, StringComparison.OrdinalIgnoreCase));

    /// <summary>First matching rule wins, so the order of the rules matters.</summary>
    public string Classify(string text)
    {
        foreach (var (fragments, name) in _rules)
        {
            if (fragments.Any(fragment => text.Contains(fragment, StringComparison.OrdinalIgnoreCase))) return name;
        }

        return Fallback;
    }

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

        var compiled = new (string[] Fragments, string Name)[section.Rules.Count];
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

            compiled[i] = (fragments, rule.Name);
        }

        var fallback = string.IsNullOrWhiteSpace(section.Fallback) ? "Other" : section.Fallback;

        var categoryExclusions = Normalize(section.ExcludeCategories);
        var descriptionExclusions = Normalize(section.ExcludeDescriptions);

        if (section.Exclude is { Count: > 0 })
        {
            warn?.Invoke($"'Categories:Exclude' in '{path}' is ignored; use 'ExcludeCategories' and 'ExcludeDescriptions'.");
        }

        // A mistyped category exclusion would silently hide nothing, so say so rather than failing.
        var known = new HashSet<string>(compiled.Select(rule => rule.Name), StringComparer.OrdinalIgnoreCase) { fallback };
        foreach (var name in categoryExclusions.Where(name => !known.Contains(name)))
        {
            warn?.Invoke($"'{name}' in '{path}' is neither a rule name nor the fallback, so it never hides anything.");
        }

        return new CategoryClassifier(
            compiled, fallback, categoryExclusions, descriptionExclusions, section.ExcludeNonNegative ?? false);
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
        public string? Fallback { get; set; }

        public List<string?>? Exclude { get; set; }

        public List<string?>? ExcludeCategories { get; set; }

        public List<string?>? ExcludeDescriptions { get; set; }

        public bool? ExcludeNonNegative { get; set; }

        public List<CategoryRule?>? Rules { get; set; }
    }

    private sealed class CategoryRule
    {
        public string? Name { get; set; }

        public List<string?>? Pattern { get; set; }
    }
}
