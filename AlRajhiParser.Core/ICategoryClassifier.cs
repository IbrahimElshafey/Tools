using AlRajhiParser.Core.Classification;

namespace AlRajhiParser.Core;

/// <summary>One category the rules name, with the group and the flow a new rule should copy.</summary>
public sealed record CategoryDefinition(string Name, string Group, string Flow);

/// <summary>Names the money: the category, the analytics bucket and the flow a movement belongs to.</summary>
public interface ICategoryClassifier
{
    CategoryMatch Classify(string text, decimal amount);

    /// <summary>The categories the rules name, in rule order, one entry per name.</summary>
    IReadOnlyList<CategoryDefinition> Categories { get; }

    bool IsFallback(string category);

    bool IsReview(string category);

    bool IsCategoryExcluded(string category);

    bool IsDescriptionExcluded(string description);

    IReadOnlyList<string> CategoryExclusions { get; }

    IReadOnlyList<string> DescriptionExclusions { get; }

    bool ExcludeNonNegative { get; }

    string FallbackLabel { get; }

    int RuleCount { get; }
}
