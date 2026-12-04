namespace AlRajhiParser.Core;

/// <summary>
/// The natural key two statements use for the same movement. Stored here rather than inside the parser
/// so the importer can tell the user which files repeat each other without re-deriving the rule.
/// </summary>
public readonly record struct TransactionKey(
    string Account,
    string Date,
    string Time,
    string Note,
    decimal Amount,
    decimal Balance)
{
    public static TransactionKey Of(Transaction transaction)
    {
        ArgumentNullException.ThrowIfNull(transaction);

        return new TransactionKey(
            transaction.Account,
            transaction.Date,
            transaction.Details.Time,
            transaction.Details.Note,
            transaction.Amount,
            transaction.Balance);
    }
}
