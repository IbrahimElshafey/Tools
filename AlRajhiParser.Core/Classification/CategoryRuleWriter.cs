using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace AlRajhiParser.Core.Classification;

/// <summary>
/// Adds one merchant rule to the category file. The rule is inserted at the start of
/// <c>Categories:Rules</c>, so it wins over the broad channel rules that filed the merchant as
/// uncategorised. The file is edited as text rather than re-serialised, so every comment and blank line
/// it already had survives, and the result is parsed before it is written so a malformed edit is refused
/// instead of saved.
/// </summary>
public static class CategoryRuleWriter
{
    /// <summary>The category file is hand-edited, so a name is written as the user would type it.</summary>
    private static readonly JsonSerializerOptions Readable = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>Inserts a rule naming <paramref name="pattern"/> as <paramref name="name"/>.</summary>
    /// <param name="path">The category file to edit.</param>
    /// <param name="name">The category the new rule names.</param>
    /// <param name="pattern">The text the rule matches, a plain case-insensitive fragment.</param>
    /// <param name="group">The analytics bucket, copied from the category's existing rules.</param>
    /// <param name="flow">The money flow, copied from the category's existing rules.</param>
    /// <param name="side">The side the rule names; a work-list merchant is a debit.</param>
    public static void AddRule(
        string path,
        string name,
        string pattern,
        string? group = null,
        string? flow = null,
        string side = "Debit")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(pattern);

        var text = File.ReadAllText(path);
        var bracket = RulesArrayStart(text, path);
        var newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var ruleIndent = LineIndent(text, bracket) + "  ";
        var propertyIndent = ruleIndent + "  ";

        var rule = new StringBuilder();
        rule.Append(newline).Append(ruleIndent).Append('{').Append(newline);
        AppendProperty(rule, propertyIndent, "Name", name, newline);
        AppendProperty(rule, propertyIndent, "Side", side, newline);

        if (!string.IsNullOrWhiteSpace(group))
        {
            AppendProperty(rule, propertyIndent, "Group", group, newline);
        }

        if (!string.IsNullOrWhiteSpace(flow))
        {
            AppendProperty(rule, propertyIndent, "Flow", flow, newline);
        }

        rule.Append(propertyIndent)
            .Append("\"Pattern\": [ ")
            .Append(JsonSerializer.Serialize(pattern, Readable))
            .Append(" ]")
            .Append(newline);
        rule.Append(ruleIndent).Append("},");

        var updated = text.Insert(bracket + 1, rule.ToString());
        Validate(updated, path);
        File.WriteAllText(path, updated);
    }

    /// <summary>The index of the '[' that opens <c>Categories:Rules</c>.</summary>
    private static int RulesArrayStart(string text, string path)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions
        {
            CommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        });

        var depth = 0;
        var pendingCategories = false;
        var inCategories = false;
        var pendingRules = false;

        while (reader.Read())
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.StartObject:
                    depth++;
                    if (pendingCategories)
                    {
                        inCategories = true;
                        pendingCategories = false;
                    }

                    break;

                case JsonTokenType.EndObject:
                    if (inCategories && depth == 2)
                    {
                        inCategories = false;
                    }

                    depth--;
                    break;

                case JsonTokenType.PropertyName:
                    pendingRules = false;
                    if (inCategories && depth == 2 && reader.ValueTextEquals("Rules"))
                    {
                        pendingRules = true;
                    }
                    else if (depth == 1 && reader.ValueTextEquals("Categories"))
                    {
                        pendingCategories = true;
                    }

                    break;

                case JsonTokenType.StartArray:
                    if (pendingRules)
                    {
                        // TokenStartIndex counts UTF-8 bytes, but the caller edits the string, and the
                        // category file is full of Arabic text, so one char is often several bytes.
                        return Encoding.UTF8.GetCharCount(bytes, 0, checked((int)reader.TokenStartIndex));
                    }

                    pendingRules = false;
                    break;
            }
        }

        throw new InvalidDataException($"'{path}' has no 'Categories:Rules' array.");
    }

    private static void AppendProperty(StringBuilder text, string indent, string name, string value, string newline)
        => text.Append(indent)
            .Append('"')
            .Append(name)
            .Append("\": ")
            .Append(JsonSerializer.Serialize(value, Readable))
            .Append(',')
            .Append(newline);

    /// <summary>The whitespace that starts the line the given index sits on.</summary>
    private static string LineIndent(string text, int index)
    {
        var start = index;
        while (start > 0 && text[start - 1] is not ('\n' or '\r'))
        {
            start--;
        }

        var end = start;
        while (end < text.Length && text[end] is ' ' or '\t')
        {
            end++;
        }

        return text[start..end];
    }

    private static void Validate(string json, string path)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            });
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                $"The new rule would make '{path}' invalid: {exception.Message}",
                exception);
        }
    }
}
