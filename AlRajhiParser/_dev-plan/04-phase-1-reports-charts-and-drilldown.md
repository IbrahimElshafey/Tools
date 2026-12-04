# 04 — Phase 1b: Report pages, charts and drill-down

**Estimate:** 4–5 days (Overview + Expenses first, then the rest). **Depends on:** `ReportModel`
from Phase 0, shell from Phase 1a.

## Principle

Every page binds to the immutable `ReportModel`. **No ViewModel computes a total.** If a number is not
in the model, it is added to `ReportModelBuilder` and covered by a test — never computed in a
converter, a code-behind or a binding expression.

The nine pages mirror the sections `PdfReporter` draws today, one for one, so nothing trusted is lost.

## Pages

| Page | Charts (OxyPlot) | Tables |
|---|---|---|
| **Overview** | Pie: outflows by `Flow` · 8 KPI cards | Flow summary: rows, out, in, net |
| **Expenses** | Pie: top-10 categories + Other · Bar: monthly spend | Category table with share % and per-month |
| **Categories** | Bar: `CategoryGroup` totals | Group table |
| **Monthly** | `HeatMapSeries`: month × group | Month table with biggest category |
| **Merchants** | Bar: top 20 by spend | Merchant table |
| **Savings & Transfers** | Line: cumulative savings · Bar: per month | Movement list |
| **Abroad** | Bar: per month · Pie: counterparties | Transfer table |
| **Refunds vs Payments** | Paired bars: paid vs returned per group | Pair table with net |
| **Worklist** | Bar: top uncategorised merchants | Worklist grid + *copy merchant name* |
| **Rows** | — | Virtualised `DataGrid`, 200 rows per page |

## Chart library decision — OxyPlot

**Use `OxyPlot.Wpf` 2.2.0.** Rationale:

| Option | Arabic labels | Verdict |
|---|---|---|
| **OxyPlot.Wpf** | Uses WPF's text stack → glyphs shaped and joined correctly | **Chosen** |
| LiveCharts2 | SkiaSharp-based; Arabic shaping unreliable | Rejected |
| ScottPlot 5 | SkiaSharp-based; same risk | Rejected |
| Hand-rolled `DrawingContext` | Correct, but every chart is custom code | Fallback only |

Series needed: `PieSeries`, `BarSeries`, `LineSeries`, `HeatMapSeries`, `AreaSeries` — all supported.
The palette is copied from `ReportCanvas.Palette` so the PDF and the app look like the same product.

If OxyPlot ever fails a visual check, the fallback is a small `DrawingContext` chart control using the
same palette and `FormattedText` with `FlowDirection.RightToLeft` — budget 2 extra days.

## Filter bar (shared, above every page)

```csharp
public sealed record ReportFilter(
	DateOnly? From = null,
	DateOnly? To = null,
	string? Account = null,
	string? Flow = null,
	string? Category = null,
	string? Group = null,
	string? Merchant = null,
	string? Text = null)
{
	public bool IsActive => this is not { From: null, To: null, Account: null, Flow: null,
										 Category: null, Group: null, Merchant: null, Text: null };
}
```

- Rendered as a `FilterBar` control: two date pickers, five combo boxes (populated from the model),
  one search box, and a **Clear** button.
- Any change raises a debounced (250 ms) rebuild: `ReportModelBuilder.Build(rows.Where(filter), classifier)`
  on a background thread; the previous model stays bound until the new one is ready.
- The filter lives in `ShellViewModel` so it applies to all pages simultaneously.
- Active filter count is shown in the status strip.

## Drill-down

- Click a pie slice, bar or heatmap cell → the page raises `DrillDownRequest(ReportFilter)`.
- The shell navigates to **Rows** with that filter applied and pushes the previous filter onto a
  10-deep back stack.
- Double-click a row → a detail panel showing every column, including the raw `Description`, plus
  *Copy description* and *Find this merchant in `appsettings.json`* (opens the file at the matching
  rule, or offers to copy the merchant name for a new rule).

## Binding rules (performance-critical)

- `IsReadOnly="True"` on every `DataGrid`; `EnableRowVirtualization="True"`,
  `VirtualizingPanel.IsVirtualizing="True"`, `VirtualizingPanel.VirtualizationMode="Recycling"`.
- `ItemsSource` is always a paged slice (`PagedCollectionView`), never the full 100k rows.
- Money cells: `StringFormat={}{0:N2}` and `FlowDirection="LeftToRight"` **on the cell only** — the
  grid stays RTL, the number does not mirror.
- The window sets `FlowDirection="RightToLeft"`; charts set it per-series where the library honours it.
- No `IValueConverter` that iterates a collection.
- Chart series are created once per model build, not per render pass.

## Empty and error states

| Situation | What the page shows |
|---|---|
| No database | "Choose or import a database" with a button to Import |
| Database with 0 rows | "No rows yet — import a statement" |
| Filter matches 0 rows | "No rows match these filters" + Clear button |
| One flow empty (e.g. no savings) | Chart replaced by a note, not an empty axis |

## Theming

`Themes/Colors.xaml` carries the palette and the semantic brushes (`Ink`, `Muted`, `Accent`, `Soft`,
`Line`, `Stripe`) from `ReportCanvas`. Light theme first; the structure (named brushes, no hard-coded
`#RRGGBB` in views) leaves room for a dark theme later without touching a single view.

## Acceptance criteria

- [ ] Every figure on screen equals the corresponding `Queries/*.sql` result for
	  `Data\AlRajhiStatement_20261204_20210214_20261202.db`.
- [ ] Changing any filter updates every page consistently.
- [ ] Clicking a chart element navigates to Rows with the right filter; Back restores the previous one.
- [ ] Scrolling 100k rows stays smooth (no >50 ms frame).
- [ ] Arabic labels on every chart are joined and right-to-left correct.
- [ ] Empty states appear for a missing/empty database and for a filter matching nothing.
