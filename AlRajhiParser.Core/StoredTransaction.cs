namespace AlRajhiParser.Core;

/// <summary>One row of the Transactions table, including the derived analytics columns.</summary>
public sealed record StoredTransaction(
    long Id,
    string Account,
    string Date,
    string Time,
    string Type,
    string Note,
    string Description,
    decimal Amount,
    decimal Balance,
    string Category,
    string CategoryGroup,
    string Flow,
    string Merchant);
