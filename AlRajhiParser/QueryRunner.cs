using System.Globalization;
using Microsoft.Data.Sqlite;

namespace AlRajhiParser;

/// <summary>
/// Runs the *.sql files in the Queries folder against the statement database. Every file is one
/// SELECT, so its rows can be printed as they come back; a file whose name starts with 01_ is run as
/// setup instead, which is where the views the other queries share are created.
/// </summary>
internal static class QueryRunner
{
    public const string FolderName = "Queries";

    /// <summary>Queries that are executed for their effect instead of being printed.</summary>
    private const string SetupPrefix = "01_";

    /// <summary>Queries in the folder, current directory first so a local copy wins.</summary>
    public static IReadOnlyList<string> Locate()
    {
        var folders = new[] { Directory.GetCurrentDirectory(), Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory) }
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(folder => Path.Combine(folder, FolderName))
            .Where(Directory.Exists);

        foreach (var folder in folders)
        {
            var files = Directory.GetFiles(folder, "*.sql")
                .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (files.Count > 0) return files;
        }

        return [];
    }

    /// <summary>
    /// The queries to run: all of them when no name was given, otherwise every file whose name
    /// contains one of the requested words. '01_' setup files are always included.
    /// </summary>
    public static IReadOnlyList<string> Select(IReadOnlyList<string> queries, IReadOnlyList<string> requested)
    {
        if (requested.Count == 0 || requested.Any(name => name.Equals("all", StringComparison.OrdinalIgnoreCase)))
            return queries;

        return queries
            .Where(query =>
            {
                var name = Path.GetFileNameWithoutExtension(query);
                return name.StartsWith(SetupPrefix, StringComparison.Ordinal)
                       || requested.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));
            })
            .ToList();
    }

    /// <summary>Runs the setup scripts so the views the reporting queries share exist.</summary>
    public static void Prepare(string databasePath)
    {
        foreach (var query in Locate().Where(path => Path.GetFileName(path).StartsWith(SetupPrefix, StringComparison.Ordinal)))
        {
            Execute(databasePath, File.ReadAllText(query));
        }
    }

    public static QueryResult Run(string databasePath, string queryPath)
    {
        using var connection = Connect(databasePath);
        using var command = connection.CreateCommand();
        command.CommandText = File.ReadAllText(queryPath);

        var columns = new List<string>();
        var rows = new List<string[]>();

        using var reader = command.ExecuteReader();
        for (var i = 0; i < reader.FieldCount; i++) columns.Add(reader.GetName(i));

        while (reader.Read())
        {
            var row = new string[reader.FieldCount];
            for (var i = 0; i < reader.FieldCount; i++)
            {
                row[i] = reader.IsDBNull(i) ? string.Empty : Cell(reader.GetValue(i));
            }

            rows.Add(row);
        }

        return new QueryResult(Path.GetFileNameWithoutExtension(queryPath), Title(queryPath), columns, rows);
    }

    /// <summary>
    /// Tab-separated output: it lines up in the console and pastes into a spreadsheet as columns,
    /// which is where these numbers usually end up.
    /// </summary>
    public static void Write(QueryResult result, TextWriter writer)
    {
        writer.WriteLine($"== {result.Title} ==");

        if (result.Rows.Count == 0)
        {
            writer.WriteLine("(no rows)");
            return;
        }

        writer.WriteLine(string.Join('\t', result.Columns));
        foreach (var row in result.Rows) writer.WriteLine(string.Join('\t', row));
    }

    private static void Execute(string databasePath, string sql)
    {
        using var connection = Connect(databasePath);
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private static SqliteConnection Connect(string databasePath)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWrite,
        }.ToString());

        connection.Open();
        return connection;
    }

    // The first comment line of the file is its title, so a query explains itself where it is written.
    private static string Title(string queryPath)
    {
        foreach (var line in File.ReadLines(queryPath))
        {
            var text = line.Trim();
            if (text.Length == 0) continue;
            if (!text.StartsWith("--", StringComparison.Ordinal)) break;

            var title = text.TrimStart('-').Trim();
            if (title.Length > 0) return title;
        }

        return Path.GetFileNameWithoutExtension(queryPath);
    }

    private static string Cell(object value) => value switch
    {
        double number => number.ToString("0.00", CultureInfo.InvariantCulture),
        float number => number.ToString("0.00", CultureInfo.InvariantCulture),
        decimal number => number.ToString("0.00", CultureInfo.InvariantCulture),
        byte[] bytes => Convert.ToHexString(bytes),
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? string.Empty,
    };
}

internal sealed record QueryResult(
    string Name,
    string Title,
    IReadOnlyList<string> Columns,
    IReadOnlyList<string[]> Rows);
