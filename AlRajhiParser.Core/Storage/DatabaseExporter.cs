using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace AlRajhiParser;

/// <summary>
/// Saves the parsed rows to a SQLite database so they can be queried and aggregated with SQL. The
/// workbook keeps every statement row, so the table does too; the exclusion filters of the category
/// file are not applied. The natural key of a transaction (account, date, time, note, amount and
/// balance) makes a repeated run idempotent: a row that is already stored is refreshed in place
/// instead of being inserted a second time.
/// </summary>
internal static class DatabaseExporter
{
    /// <summary>Derived columns added after the first schema; an older file gets them on open.</summary>
    private static readonly (string Column, string Definition)[] DerivedColumns =
    [
        ("CategoryGroup", "TEXT NOT NULL DEFAULT ''"),
        ("Flow", "TEXT NOT NULL DEFAULT ''"),
        ("Merchant", "TEXT NOT NULL DEFAULT ''"),
    ];

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS Transactions (
            Id            INTEGER PRIMARY KEY AUTOINCREMENT,
            Account       TEXT    NOT NULL,
            Date          TEXT    NOT NULL,
            Time          TEXT    NOT NULL,
            Type          TEXT    NOT NULL,
            Note          TEXT    NOT NULL,
            Description   TEXT    NOT NULL,
            Amount        REAL    NOT NULL,
            Balance       REAL    NOT NULL,
            Category      TEXT    NOT NULL,
            CategoryGroup TEXT    NOT NULL DEFAULT '',
            Flow          TEXT    NOT NULL DEFAULT '',
            Merchant      TEXT    NOT NULL DEFAULT ''
        );
        """;

    private const string Indexes = """
        CREATE UNIQUE INDEX IF NOT EXISTS IX_Transactions_NaturalKey
            ON Transactions (Account, Date, Time, Note, Amount, Balance);

        CREATE INDEX IF NOT EXISTS IX_Transactions_Date
            ON Transactions (Date);

        CREATE INDEX IF NOT EXISTS IX_Transactions_Category
            ON Transactions (Category);

        CREATE INDEX IF NOT EXISTS IX_Transactions_Group
            ON Transactions (CategoryGroup);
        """;

    private const string Upsert = """
        INSERT INTO Transactions (Account, Date, Time, Type, Note, Description, Amount, Balance, Category, CategoryGroup, Flow, Merchant)
        VALUES ($account, $date, $time, $type, $note, $description, $amount, $balance, $category, $group, $flow, $merchant)
        ON CONFLICT (Account, Date, Time, Note, Amount, Balance) DO UPDATE SET
            Type          = excluded.Type,
            Description   = excluded.Description,
            Category      = excluded.Category,
            CategoryGroup = excluded.CategoryGroup,
            Flow          = excluded.Flow,
            Merchant      = excluded.Merchant;
        """;

    private const string SelectAll = """
        SELECT Id, Account, Date, Time, Type, Note, Description, Amount, Balance, Category, CategoryGroup, Flow, Merchant
        FROM Transactions
        ORDER BY Date, Time, Id;
        """;

    /// <summary>
    /// The database files to try in order. History has to accumulate in one file - a new database per
    /// run would restart every monthly total from zero - so an existing database is reused: the one
    /// named by 'Database:File', otherwise the newest *.db in 'Database:Folder' (or next to the
    /// executable and in the current directory). Only a folder without a database gets a new name.
    /// </summary>
    public static IReadOnlyList<string> Locate(string? configPath, IReadOnlyList<Transaction> transactions)
    {
        var folders = SearchFolders(configPath).ToArray();
        var configured = ReadConfiguredFile(configPath);

        var fileName = (configured is not null && folders.Any(folder => File.Exists(Path.Combine(folder, configured))) ? configured : null)
                       ?? folders.Select(ExistingDatabase).FirstOrDefault(name => name is not null)
                       ?? configured
                       ?? FileNameFor(transactions, DateTime.Today);

        return folders.Select(folder => Path.GetFullPath(Path.Combine(folder, fileName))).ToArray();
    }

    /// <summary>
    /// The database the reports and the re-classification read: 'Database:File' when it exists,
    /// otherwise the newest *.db in the configured folder. Null when there is no database yet.
    /// </summary>
    public static string? FindDefault(string? configPath)
    {
        var configured = ReadConfiguredFile(configPath);

        foreach (var folder in SearchFolders(configPath))
        {
            if (configured is not null)
            {
                var candidate = Path.GetFullPath(Path.Combine(folder, configured));
                if (File.Exists(candidate)) return candidate;
            }

            if (ExistingDatabase(folder) is { } newest) return Path.GetFullPath(Path.Combine(folder, newest));
        }

        return null;
    }

    private static IEnumerable<string> SearchFolders(string? configPath)
    {
        var configured = ConfiguredFolder(configPath);
        if (configured is not null)
        {
            // 'Folder' is written relative to the category file, but the tool is usually started from
            // the project folder or from the build output, so the same relative folder is tried in
            // all of those places before giving up - including the folders the build output sits in,
            // which is what makes 'bin/Debug/net8.0' find the 'Data' folder of the project.
            var relative = ReadDatabaseSetting(configPath, "Folder")!;

            var folders = new List<string> { configured };
            folders.Add(Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), relative)));

            foreach (var folder in Ancestors(AppContext.BaseDirectory))
            {
                folders.Add(Path.GetFullPath(Path.Combine(folder, relative)));
            }

            return folders.Distinct(StringComparer.OrdinalIgnoreCase);
        }

        return new[] { Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), Directory.GetCurrentDirectory() }
            .Distinct(StringComparer.OrdinalIgnoreCase);
    }

    // The executable folder and the folders it is nested in, nearest first.
    private static IEnumerable<string> Ancestors(string folder)
    {
        var current = new DirectoryInfo(Path.TrimEndingDirectorySeparator(folder));
        for (var depth = 0; current is not null && depth < 5; depth++, current = current.Parent)
        {
            yield return current.FullName;
        }
    }

    private static string? ExistingDatabase(string folder)
    {
        if (!Directory.Exists(folder)) return null;

        return Directory.GetFiles(folder, "*.db")
            .Where(path => !path.EndsWith("-wal", StringComparison.OrdinalIgnoreCase)
                           && !path.EndsWith("-shm", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .Select(Path.GetFileName)
            .FirstOrDefault();
    }

    /// <summary>
    /// 'AlRajhiStatement_&lt;today&gt;_&lt;first date&gt;_&lt;last date&gt;.db': the name says when the file
    /// was written and which statement range it covers, so imports do not overwrite each other.
    /// </summary>
    public static string FileNameFor(IReadOnlyList<Transaction> transactions, DateTime today)
    {
        var dates = transactions
            .Select(transaction => TryDate(transaction.Date))
            .Where(date => date is not null)
            .Select(date => date!.Value)
            .ToList();

        var first = dates.Count > 0 ? dates.Min() : today;
        var last = dates.Count > 0 ? dates.Max() : today;

        return $"AlRajhiStatement_{today:yyyyMMdd}_{first:yyyyMMdd}_{last:yyyyMMdd}.db";
    }

    public static DatabaseResult Save(string path, IReadOnlyList<Transaction> transactions)
    {
        using var connection = Open(path);
        EnsureSchema(connection);

        var before = Count(connection);

        using (var transaction = connection.BeginTransaction())
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = Upsert;

            var account = command.Parameters.Add("$account", SqliteType.Text);
            var date = command.Parameters.Add("$date", SqliteType.Text);
            var time = command.Parameters.Add("$time", SqliteType.Text);
            var type = command.Parameters.Add("$type", SqliteType.Text);
            var note = command.Parameters.Add("$note", SqliteType.Text);
            var description = command.Parameters.Add("$description", SqliteType.Text);
            var amount = command.Parameters.Add("$amount", SqliteType.Real);
            var balance = command.Parameters.Add("$balance", SqliteType.Real);
            var category = command.Parameters.Add("$category", SqliteType.Text);
            var group = command.Parameters.Add("$group", SqliteType.Text);
            var flow = command.Parameters.Add("$flow", SqliteType.Text);
            var merchant = command.Parameters.Add("$merchant", SqliteType.Text);

            foreach (var item in transactions)
            {
                account.Value = item.Account;
                date.Value = IsoDate(item.Date);
                time.Value = item.Details.Time;
                type.Value = item.Details.Type;
                note.Value = item.Details.Note;
                description.Value = item.Description;
                amount.Value = (double)item.Amount;
                balance.Value = (double)item.Balance;
                category.Value = item.Category;
                group.Value = item.Group;
                flow.Value = item.Flow;
                merchant.Value = item.Merchant;

                command.ExecuteNonQuery();
            }

            transaction.Commit();
        }

        var total = Count(connection);
        var inserted = total - before;
        return new DatabaseResult(inserted, transactions.Count - inserted, total);
    }

    /// <summary>Reads every stored row, for re-classification and reporting.</summary>
    public static List<StoredTransaction> Load(string path)
    {
        using var connection = Open(path);
        EnsureSchema(connection);
        return ReadAll(connection);
    }

    /// <summary>
    /// Re-runs the classification over the rows already stored, so a rule change reaches the whole
    /// history without re-parsing a single PDF. Only the derived columns are rewritten.
    /// </summary>
    public static DatabaseResult Recategorize(string path, CategoryClassifier classifier)
    {
        using var connection = Open(path);
        EnsureSchema(connection);

        var rows = ReadAll(connection);
        var updated = 0;

        using (var transaction = connection.BeginTransaction())
        {
            using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = """
                UPDATE Transactions
                SET Category = $category, CategoryGroup = $group, Flow = $flow, Merchant = $merchant
                WHERE Id = $id;
                """;

            var category = command.Parameters.Add("$category", SqliteType.Text);
            var group = command.Parameters.Add("$group", SqliteType.Text);
            var flow = command.Parameters.Add("$flow", SqliteType.Text);
            var merchant = command.Parameters.Add("$merchant", SqliteType.Text);
            var id = command.Parameters.Add("$id", SqliteType.Integer);

            foreach (var row in rows)
            {
                var classification = classifier.Classify(
                    Classification.Text(row.Type, row.Note, row.Description), (decimal)row.Amount);
                var name = Merchants.Extract(row.Type, row.Note, row.Description);

                if (classification.Category == row.Category
                    && classification.Group == row.CategoryGroup
                    && classification.Flow == row.Flow
                    && name == row.Merchant)
                {
                    continue;
                }

                category.Value = classification.Category;
                group.Value = classification.Group;
                flow.Value = classification.Flow;
                merchant.Value = name;
                id.Value = row.Id;

                command.ExecuteNonQuery();
                updated++;
            }

            transaction.Commit();
        }

        return new DatabaseResult(0, updated, rows.Count);
    }

    private static List<StoredTransaction> ReadAll(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = SelectAll;

        var rows = new List<StoredTransaction>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            rows.Add(new StoredTransaction(
                reader.GetInt64(0),
                reader.GetString(1),
                reader.GetString(2),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetString(5),
                reader.GetString(6),
                (decimal)reader.GetDouble(7),
                (decimal)reader.GetDouble(8),
                reader.GetString(9),
                reader.GetString(10),
                reader.GetString(11),
                reader.GetString(12)));
        }

        return rows;
    }

    private static SqliteConnection Open(string path)
    {
        var folder = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate,
        }.ToString());

        connection.Open();
        return connection;
    }

    /// <summary>Creates the table when the file is new and adds the derived columns an older file lacks.</summary>
    private static void EnsureSchema(SqliteConnection connection)
    {
        using (var command = connection.CreateCommand())
        {
            command.CommandText = Schema;
            command.ExecuteNonQuery();
        }

        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "PRAGMA table_info(Transactions);";
            using var reader = command.ExecuteReader();
            while (reader.Read()) existing.Add(reader.GetString(1));
        }

        foreach (var (column, definition) in DerivedColumns)
        {
            if (existing.Contains(column)) continue;

            using var command = connection.CreateCommand();
            command.CommandText = $"ALTER TABLE Transactions ADD COLUMN {column} {definition};";
            command.ExecuteNonQuery();
        }

        // The indexes cover the derived columns, so they are created after the columns exist.
        using (var command = connection.CreateCommand())
        {
            command.CommandText = Indexes;
            command.ExecuteNonQuery();
        }
    }

    private static int Count(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM Transactions;";
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    // The statement prints dates as yyyy/MM/dd; ISO 8601 (yyyy-MM-dd) sorts and compares correctly
    // in SQL, so the table stores that form.
    private static string IsoDate(string value)
        => TryDate(value)?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? value;

    private static DateTime? TryDate(string value)
        => DateTime.TryParseExact(value, "yyyy/MM/dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;

    private static string Resolve(string path, string? configPath)
    {
        var expanded = Environment.ExpandEnvironmentVariables(path);
        if (Path.IsPathRooted(expanded)) return Path.GetFullPath(expanded);

        // A relative path is anchored where the setting lives, so the database stays next to the
        // category file that names it.
        var baseDirectory = configPath is null
            ? Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory)
            : Path.GetDirectoryName(Path.GetFullPath(configPath)) ?? AppContext.BaseDirectory;

        return Path.GetFullPath(Path.Combine(baseDirectory, expanded));
    }

    private static string? ConfiguredFolder(string? configPath)
    {
        var folder = ReadDatabaseSetting(configPath, "Folder");
        return folder is null ? null : Resolve(folder, configPath);
    }

    private static string? ReadConfiguredFile(string? configPath)
        => ReadDatabaseSetting(configPath, "File");

    private static string? ReadDatabaseSetting(string? configPath, string property)
    {
        if (configPath is null) return null;

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(configPath), new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });

            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("Database", out var database)
                || database.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            foreach (var setting in database.EnumerateObject())
            {
                if (!setting.Name.Equals(property, StringComparison.OrdinalIgnoreCase)) continue;
                if (setting.Value.ValueKind != JsonValueKind.String) return null;

                var value = setting.Value.GetString()?.Trim();
                return string.IsNullOrEmpty(value) ? null : value;
            }
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            // The category loader has already read the same file; if the database section cannot be
            // read the default location is used instead of failing the run.
        }

        return null;
    }
}

internal sealed record DatabaseResult(int Inserted, int Updated, int Total);

/// <summary>One row of the Transactions table, including the derived analytics columns.</summary>
internal sealed record StoredTransaction(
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
