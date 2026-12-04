namespace AlRajhiParser.Tests.Support;

/// <summary>
/// The smallest rule file the classifier accepts. A view-model test that needs rules loaded should not
/// depend on the shipped <c>appsettings.json</c>, which grows with every merchant.
/// </summary>
internal static class TestRules
{
    public const string Json = """
        {
          "Categories": {
            "Rules": [
              {
                "Name": "بقالة",
                "Group": "بقالة",
                "Flow": "Expense",
                "Side": "Debit",
                "Pattern": [ "othaim" ]
              }
            ]
          }
        }
        """;

    public static string Write(TempFolder folder) => folder.Write("appsettings.json", Json);
}
