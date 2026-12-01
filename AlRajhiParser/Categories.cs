using System.Text.Json;
using System.Text.RegularExpressions;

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

    private readonly (Regex Rx, string Name)[] _rules;
    private readonly string[] _exclusions;

    private CategoryClassifier((Regex Rx, string Name)[] rules, string fallback, string[] exclusions)
        => (_rules, Fallback, _exclusions) = (rules, fallback, exclusions);

    public string Fallback { get; }

    public int RuleCount => _rules.Length;

    /// <summary>Categories whose transactions are left out of the output.</summary>
    public IReadOnlyList<string> Exclusions => _exclusions;

    public bool IsExcluded(string category) => _exclusions.Contains(category, StringComparer.OrdinalIgnoreCase);

    /// <summary>First matching rule wins, so the order of the rules matters.</summary>
    public string Classify(string text)
    {
        foreach (var (rx, name) in _rules)
        {
            if (rx.IsMatch(text)) return name;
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
        var config = JsonSerializer.Deserialize<CategoryConfig>(json, JsonOptions)
                     ?? throw new InvalidDataException($"'{path}' is empty.");

        if (config.Categories is not { Rules.Count: > 0 } section)
            throw new InvalidDataException($"'{path}' has no 'Categories:Rules' entries.");

        var compiled = new (Regex Rx, string Name)[section.Rules.Count];
        for (var i = 0; i < section.Rules.Count; i++)
        {
            var rule = section.Rules[i];
            if (rule is null || string.IsNullOrWhiteSpace(rule.Name) || string.IsNullOrWhiteSpace(rule.Pattern))
                throw new InvalidDataException($"Rule #{i + 1} in '{path}' needs both 'name' and 'pattern'.");

            try
            {
                // Statements mix Arabic with inconsistently cased Latin merchant names.
                compiled[i] = (new Regex(rule.Pattern, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase), rule.Name);
            }
            catch (ArgumentException ex)
            {
                throw new InvalidDataException($"Rule #{i + 1} ('{rule.Name}') in '{path}' has an invalid pattern: {ex.Message}");
            }
        }

        var fallback = string.IsNullOrWhiteSpace(section.Fallback) ? "Other" : section.Fallback;

        var exclusions = (section.Exclude ?? [])
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!.Trim())
            .ToArray();

        // A mistyped exclusion would silently hide nothing, so say so rather than failing.
        var known = new HashSet<string>(compiled.Select(rule => rule.Name), StringComparer.OrdinalIgnoreCase) { fallback };
        foreach (var name in exclusions.Where(name => !known.Contains(name)))
        {
            warn?.Invoke($"'{name}' in '{path}' is neither a rule name nor the fallback, so it never hides anything.");
        }

        return new CategoryClassifier(compiled, fallback, exclusions);
    }

    private sealed class CategoryConfig
    {
        public CategorySection? Categories { get; set; }
    }

    private sealed class CategorySection
    {
        public string? Fallback { get; set; }

        public List<string?>? Exclude { get; set; }

        public List<CategoryRule?>? Rules { get; set; }
    }

    private sealed class CategoryRule
    {
        public string? Name { get; set; }

        public string? Pattern { get; set; }
    }
}
