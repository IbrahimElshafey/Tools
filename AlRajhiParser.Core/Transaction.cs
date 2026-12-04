using AlRajhiParser.Core.Classification;
using AlRajhiParser.Core.Text;

namespace AlRajhiParser.Core;

/// <summary>One movement as it came out of a statement, with the classification derived from it.</summary>
public sealed record Transaction(
    string Date,
    string Description,
    decimal Amount,
    CategoryMatch Classification,
    string Merchant,
    decimal Balance,
    TransactionDetails Details,
    string Account)
{
    public string Category => Classification.Category;

    public string Group => Classification.Group;

    public string Flow => Classification.Flow;
}
