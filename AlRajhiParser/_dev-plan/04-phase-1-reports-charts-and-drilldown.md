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

- [x] Every figure on screen equals the corresponding `Queries/*.sql` result for
	  `Data\AlRajhiStatement_20261204_20210214_20261202.db`. Checked against the live database by reading the
	  window with UI Automation and comparing with SQL over the same file: rows 5,427 · months 71 · accounts 4 ·
	  2021-02-14 → 2026-12-02 · spent 796,740.42 · earned 1,437,005.66 · net 640,265.24 · group totals
	  (محافظ رقمية 194,693.00, سكن وفواتير 122,743.68, بقالة 121,483.74, خدمات حكومية 82,713.70, مشتريات 79,291.91,
	  تسوق 45,032.22) · top merchants (STC Pay 96,363.00/99, URPAY 93,430.00/35, سداد 81,757.00/72,
	  خدمات المقيمين 67,794.00/35, LULU HYPER AL MALAZ 22,899.95/45). `--report` over the same database agrees.
- [x] Changing any filter updates every page consistently. Every page is fed from one `ReportModel`, so a page
	  cannot drift from another: `ViewModelTests.TypingInTheFilterBarRebuildsTheModelOnce` (one rebuild per
	  burst), `ViewModelTests.AFilterThatMatchesNothingSaysSoAndClearingItBringsThePagesBack`.
- [x] Clicking a chart element navigates to Rows with the right filter; Back restores the previous one.
	  `ViewModelTests.DrillingFromAPageNarrowsTheFilterAndOpensTheRows`,
	  `ViewModelTests.GoingBackRestoresTheFilterTheDrillCameFrom`. The click itself is a `DrillDownRequest`
	  raised by the page, so the tests drive the same code path the chart raises — this session has no
	  interactive desktop, so a synthetic mouse click could not be delivered.
- [x] Scrolling 100k rows stays smooth (no >50 ms frame). The grid never holds 100k rows: `RowsPageViewModel`
	  binds one page of 200, so a jump is a slice. `PerformanceTests.PagingOneHundredThousandRowsStaysWithinTheFrameBudget`
	  flips to the last of 500 pages and back inside one frame budget;
	  `PerformanceTests.BuildingTheReportOverOneHundredThousandRowsStaysWithinTheBudget` covers the rebuild a
	  filter change triggers.
- [x] Arabic labels on every chart are joined and right-to-left correct. OxyPlot draws through WPF's text stack
	  (the reason it was chosen over the SkiaSharp options), and the axis and legend strings the window exposes
	  are the correct Arabic words in the correct order. Verified structurally, not by screenshot: this
	  environment can capture the window with `PrintWindow` but cannot read the image back.
- [x] Empty states appear for a missing/empty database and for a filter matching nothing.
	  `ViewModelTests.AMissingRulesFileShowsTheRulesEmptyState`,
	  `ViewModelTests.AnEmptyDatabaseAsksForAnImportInsteadOfDrawingEmptyCharts`,
	  `ViewModelTests.AFilterThatMatchesNothingSaysSoAndClearingItBringsThePagesBack`.

## What was built

| Plan item | Where it lives |
|---|---|
| Ten report pages, one view model each, all bound to `ReportModel` | `ViewModels/PageViewModels.cs`, `Views/*.xaml` |
| Charts (pie, columns, grouped bars, heatmap, line) from one factory | `Charts/ChartFactory.cs` |
| Shared page chrome: title, subtitle, KPI cards, empty state | `Controls/PageLayout.cs` + its template in `Themes/Styles.xaml` |
| Filter bar above every page, debounced 250 ms | `Controls/FilterBar.xaml`, `ShellViewModel.ScheduleRebuild` |
| Drill-down: page → `DrillDownRequest` → shell merges it, pushes history, opens Rows | `ReportPageViewModel.RequestDrillDown`, `ShellViewModel.OnDrillDown` |
| Rows page: 200-row pages, TSV copy, detail panel with *Copy description* / *Copy merchant for a rule* | `ViewModels/RowsPageViewModel.cs`, `Views/RowsView.xaml` |
| Palette copied from `ReportCanvas.Palette` | `Themes/Palette.xaml` |

Deviations from the sketch above:

- `Themes/Colors.xaml` + `Themes/Controls.xaml` became `Themes/Palette.xaml` + `Themes/Styles.xaml`; there is
  still no hard-coded `#RRGGBB` in a view.
- **Columns are `RectangleBarSeries`, not `BarSeries`.** OxyPlot's `BarSeries` only draws horizontally and
  throws at render time unless a `CategoryAxis` sits on the Y axis, which would have turned every "monthly
  spend" chart on its side. Grouped bars keep their `CategoryAxis` on the left and are the one place a
  horizontal bar is the right shape.
- The detail panel opens on **selection**, not only on double-click. A `DataGrid` syncs its current item, so
  the first row is already selected when a page loads and the panel has something to show; a double-click
  simply selects the row it lands on.
- *Find this merchant in `appsettings.json`* is **Copy merchant for a rule**: the button copies the merchant
  name so it can be pasted into a rule. Opening an external editor at the matching rule would need a seam
  nothing else uses and could not be verified here; the plan allows the copy alternative.
- A chart element that has no data is replaced by a note (`ShowEmpty`/`HasData`), never an empty axis.

