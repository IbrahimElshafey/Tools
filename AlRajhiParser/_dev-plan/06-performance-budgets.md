# 06 — Performance budgets

Performance is a **must**, not a nice-to-have. Every budget below is asserted in CI with a 2×
tolerance so the build stays stable on shared runners.

## Budgets

| # | Metric | Budget | Measured by |
|---|---|---|---|
| 1 | App cold start → shell interactive | ≤ 1.5 s | `Stopwatch` in `App.OnStartup`, logged |
| 2 | Parse one PDF (~1,000 rows) | ≤ 1.5 s | BenchmarkDotNet on `smaple.pdf` |
| 3 | Upsert 10,000 rows | ≤ 2 s | BenchmarkDotNet, temp DB |
| 4 | `ReportModel.Build` on 100k rows | ≤ 300 ms | BenchmarkDotNet |
| 5 | Filter change → charts redrawn | ≤ 400 ms | UI instrumentation (Debug build) |
| 6 | Longest UI-thread block | ≤ 50 ms | Debug assertion around every `await` boundary |
| 7 | Peak working set, 100k rows | ≤ 300 MB | `GC.GetTotalMemory` + Task Manager |
| 8 | Database open + first page of rows | ≤ 250 ms | Stopwatch in `ShellViewModel` |

## Techniques already in place — keep them

- Single-transaction prepared upsert (one `SqliteCommand`, parameters reused).
- Unique natural-key index `IX_Transactions_NaturalKey` makes re-import idempotent and fast.
- Indexes on `Date`, `Category`, `CategoryGroup`.
- ISO dates (`yyyy-MM-dd`) stored as sortable text, not `DateTime` round-trips.
- Per-call connections — no long-lived connection, no locking surprises.
- `ReportModel` built once per filter change, not per page.

## Additions required by this plan

| Technique | Where | Why |
|---|---|---|
| `PRAGMA journal_mode=WAL; PRAGMA cache_size=-32000; PRAGMA synchronous=NORMAL;` | `SqliteStatementStore.Open` | CLI and app coexist; fewer fsyncs |
| Parse cache keyed by `(fullPath, length, lastWriteUtc)` | `StatementParser` | Re-adding the same file is instant |
| `StringBuilder` for block/description assembly | `StatementParser` | Avoids O(n²) concatenation |
| Return `IReadOnlyList<T>` without copying | all services | No defensive copies on hot paths |
| `record struct` for `CategoryTotal`, `MonthCell`, `FlowLine` | `ReportModel` | Fewer allocations |
| `ArrayPool<T>` / `Span<T>` | only where profiling proves a win | Do not pre-optimise |
| Paged, virtualised row grid (200/page) | `RowsView` | Never materialise 100k rows in a `DataGrid` |
| Debounced filter rebuild (250 ms) | `ShellViewModel` | One rebuild per pause, not per keystroke |
| `ConfigureAwait(false)` in Core only | Core services | Not needed in WPF; harmless in Core |

## Banned patterns (review will reject these)

- LINQ inside a per-row loop (`.Where(...)` called once per transaction).
- `.ToList()` / `.ToArray()` on a hot path without a reason.
- `string +=` in a loop — use `StringBuilder`.
- Re-running SQL per keystroke or per binding evaluation.
- `ObservableCollection<T>` for more than 5,000 rows.
- Loading the entire history into a `DataGrid`.
- `async void` outside UI event handlers.
- `.Result` / `.Wait()` anywhere.
- `Thread.Sleep` (tests or production).
- Formatting money with `ToString("C")` or any culture-dependent format.

## Measurement process

1. **`AlRajhiParser.Benchmarks`** (BenchmarkDotNet) with classes:
   - `ParserBenchmarks.ParseSamplePdf`
   - `StoreBenchmarks.Upsert10k`
   - `ModelBenchmarks.Build100k`
2. **`[TestCategory("Performance")]`** MSTest cases assert the budget with 2× tolerance so they can
   run in CI without flaking. They are excluded from the default `dotnet test` run
   (`--filter TestCategory!=Performance`) and run in a separate nightly job.
3. **Profile before optimising.** `dotnet-trace collect --providers Microsoft-Windows-DotNETRuntime`
   plus `dotnet-counters monitor`. No optimisation lands without a before/after trace.
4. **UI responsiveness** measured with `Stopwatch` instrumentation compiled in Debug only
   (`#if DEBUG`), asserting the 50 ms rule around each `await`.

## Regression policy

A change that moves a metric past its budget is a **build break**, not a follow-up ticket. If a budget
proves unrealistic after measurement, change the budget in this file **and** justify it in the PR —
never silently loosen it.
