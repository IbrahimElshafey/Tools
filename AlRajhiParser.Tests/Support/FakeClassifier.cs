using AlRajhiParser.Core;
using AlRajhiParser.Core.Classification;

namespace AlRajhiParser.Tests.Support;

/// <summary>
/// A classifier with fixed answers. The reporting code only asks whether a category still needs a
/// name, so a test that is about aggregation should not depend on the rule file.
/// </summary>
internal sealed class FakeClassifier : ICategoryClassifier
{
    public const string ReviewCategory = "مشتريات نقاط البيع";

    public CategoryMatch Classify(string text, decimal amount)
        => amount >= 0
            ? new CategoryMatch("دخل", "دخل", Flows.Income)
            : new CategoryMatch("مصروف", "مصروف", Flows.Expense);

    public IReadOnlyList<CategoryDefinition> Categories =>
    [
        new CategoryDefinition("مصروف", "مصروف", Flows.Expense),
        new CategoryDefinition(ReviewCategory, "مصروف", Flows.Expense),
    ];

    public bool IsFallback(string category) => false;

    public bool IsReview(string category) => category == ReviewCategory;

    public bool IsCategoryExcluded(string category) => false;

    public bool IsDescriptionExcluded(string description) => false;

    public IReadOnlyList<string> CategoryExclusions => [];

    public IReadOnlyList<string> DescriptionExclusions => [];

    public bool ExcludeNonNegative => false;

    public string FallbackLabel => "Other";

    public int RuleCount => 1;
}
