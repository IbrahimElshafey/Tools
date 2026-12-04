using AlRajhiParser.Core.Classification;

namespace AlRajhiParser.Core;

/// <summary>Names the money: the category, the analytics bucket and the flow a movement belongs to.</summary>
public interface ICategoryClassifier
{
    CategoryMatch Classify(string text, decimal amount);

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
