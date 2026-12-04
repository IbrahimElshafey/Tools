using AlRajhiParser.Core;
using AlRajhiParser.Core.Classification;
using AlRajhiParser.Core.Text;

namespace AlRajhiParser.Tests.Support;

/// <summary>
/// A movement with sensible defaults, so a test names only the field it is about. The natural key is
/// (account, date, time, note, amount, balance), which is why the time and the note are parameters:
/// two rows that differ only in the balance are two movements, not a duplicate.
/// </summary>
internal static class Movements
{
    public static Transaction Create(
        string date = "2026-01-12",
        decimal amount = -100m,
        decimal balance = 900m,
        string category = "بقالة",
        string group = "بقالة",
        string flow = Flows.Expense,
        string merchant = "AL-OTHAIM MARKETS COMP",
        string account = "1234567890123",
        string time = "10:00:00",
        string type = "شراء عبر نقاط البيع أثير (محلي)",
        string note = "Ref 1")
        => new(
            date,
            $"{type} | {note}",
            amount,
            new CategoryMatch(category, group, flow),
            merchant,
            balance,
            new TransactionDetails(type, time, note),
            account);

    /// <summary>The same movement as it comes back out of the database.</summary>
    public static StoredTransaction Stored(long id, Transaction row)
        => new(
            id,
            row.Account,
            row.Date,
            row.Details.Time,
            row.Details.Type,
            row.Details.Note,
            row.Description,
            row.Amount,
            row.Balance,
            row.Category,
            row.Group,
            row.Flow,
            row.Merchant);
}
