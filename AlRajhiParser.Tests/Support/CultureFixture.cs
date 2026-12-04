using System.Globalization;

namespace AlRajhiParser.Tests.Support;

/// <summary>
/// Pins the culture for the whole run. Money is formatted with <see cref="CultureInfo.InvariantCulture"/>
/// in the tool itself, and a test that depends on the machine's culture would fail on a different one.
/// </summary>
[TestClass]
public static class CultureFixture
{
    [AssemblyInitialize]
    public static void PinCulture(TestContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
    }
}
