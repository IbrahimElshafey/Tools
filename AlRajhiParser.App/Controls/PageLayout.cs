using System.Windows.Controls;

namespace AlRajhiParser.App.Controls;

/// <summary>
/// The frame every report page shares: its title, its headline figures, and either the page body or the
/// empty state. A page supplies only its body as <see cref="ContentControl.Content"/>, so no page
/// repeats the header or the KPI strip; the template lives in <c>Themes/Styles.xaml</c>.
/// </summary>
public class PageLayout : ContentControl
{
}
