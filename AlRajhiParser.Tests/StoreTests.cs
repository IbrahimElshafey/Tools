using AlRajhiParser.Core;
using AlRajhiParser.Core.Classification;
using AlRajhiParser.Core.Storage;
using AlRajhiParser.Tests.Support;

namespace AlRajhiParser.Tests;

/// <summary>
/// The SQLite store against a throwaway database: what a save inserts, what a second save updates,
/// and what re-classification rewrites.
/// </summary>
[TestClass]
public sealed class StoreTests
{
    private static readonly SqliteStatementStore Store = new();

    private static string Database(TempFolder folder) => folder.Combine("statements.db");

    private static Task<DatabaseResult> SaveAsync(string path, params Transaction[] rows)
        => Store.SaveAsync(path, rows, CancellationToken.None);

    [TestMethod]
    public async Task SaveInsertsEveryRow()
    {
        using var folder = new TempFolder();

        var result = await SaveAsync(Database(folder), Movements.Create(), Movements.Create(time: "10:05:00"));

        Assert.AreEqual(new DatabaseResult(Inserted: 2, Updated: 0, Total: 2), result);
    }

    [TestMethod]
    public async Task SavingTheSameRowsTwiceUpdatesInsteadOfDuplicating()
    {
        using var folder = new TempFolder();
        var path = Database(folder);
        await SaveAsync(path, Movements.Create());

        var result = await SaveAsync(path, Movements.Create());

        Assert.AreEqual(new DatabaseResult(Inserted: 0, Updated: 1, Total: 1), result);
    }

    [TestMethod]
    public async Task LoadReturnsTheStoredFields()
    {
        using var folder = new TempFolder();
        var path = Database(folder);
        var row = Movements.Create(amount: -44.68m, balance: 138.42m, merchant: "GREENIA COMPANY");
        await SaveAsync(path, row);

        var loaded = (await Store.LoadAsync(path, CancellationToken.None)).Single();

        Assert.AreEqual(
            $"{row.Account}|{row.Date}|{row.Details.Time}|{row.Details.Type}|{row.Details.Note}|"
            + $"{row.Description}|{row.Amount}|{row.Balance}|{row.Category}|{row.Group}|{row.Flow}|{row.Merchant}",
            $"{loaded.Account}|{loaded.Date}|{loaded.Time}|{loaded.Type}|{loaded.Note}|"
            + $"{loaded.Description}|{loaded.Amount}|{loaded.Balance}|{loaded.Category}|{loaded.CategoryGroup}|"
            + $"{loaded.Flow}|{loaded.Merchant}");
    }

    [TestMethod]
    public async Task LoadOfAFreshFileReturnsNothing()
    {
        using var folder = new TempFolder();

        Assert.AreEqual(0, (await Store.LoadAsync(Database(folder), CancellationToken.None)).Count);
    }

    [TestMethod]
    public async Task RecategorizeRewritesTheDerivedColumns()
    {
        using var folder = new TempFolder();
        var path = Database(folder);
        await SaveAsync(path, Movements.Create(category: "قديم", group: "قديم", flow: Flows.Uncategorized));

        var result = await Store.RecategorizeAsync(path, new FakeClassifier(), CancellationToken.None);

        Assert.AreEqual(new DatabaseResult(Inserted: 0, Updated: 1, Total: 1), result);
        var loaded = (await Store.LoadAsync(path, CancellationToken.None)).Single();
        Assert.AreEqual("مصروف|مصروف|Expense", $"{loaded.Category}|{loaded.CategoryGroup}|{loaded.Flow}");
    }

    [TestMethod]
    public async Task RecategorizeKeepsTheAmountsItDidNotTouch()
    {
        using var folder = new TempFolder();
        var path = Database(folder);
        await SaveAsync(path, Movements.Create(amount: -44.68m, balance: 138.42m));

        await Store.RecategorizeAsync(path, new FakeClassifier(), CancellationToken.None);

        var loaded = (await Store.LoadAsync(path, CancellationToken.None)).Single();
        Assert.AreEqual("-44.68|138.42", $"{TestData.Money(loaded.Amount)}|{TestData.Money(loaded.Balance)}");
    }
}
