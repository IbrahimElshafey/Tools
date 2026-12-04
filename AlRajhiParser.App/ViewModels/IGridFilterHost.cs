using System.Collections;

namespace AlRajhiParser.App.ViewModels;

/// <summary>
/// A page that narrows its own rows before paging. A grid filter on such a page reaches every row instead
/// of only the page that happens to be showing.
/// </summary>
public interface IGridFilterHost
{
    /// <summary>All rows available to the grid before column filtering and paging.</summary>
    IEnumerable FilterRows { get; }

    /// <summary>Keeps the rows the predicate accepts; <c>null</c> shows them all again.</summary>
    void SetRowFilter(Predicate<object?>? filter);
}
