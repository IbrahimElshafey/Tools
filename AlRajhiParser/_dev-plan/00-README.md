# AlRajhiParser — Development Plan

Turning `AlRajhiParser` from a console REPL into an interactive WPF application **without forking the
parsing logic**. This folder is the source of truth for scope, architecture and the two
non-negotiables: **clean code (SOLID)** and **performance**.

## Phases

| Phase | Deliverable | Exit criteria | Status |
|---|---|---|---|
| 0 | `AlRajhiParser.Core` + `AlRajhiParser.Pdf` extracted; CLI rewritten on top of them | CLI output byte-identical for `--to-db-all`, `--report all`, `--report-pdf` | **Done** |
| 1 | `AlRajhiParser.App` (WPF): shell, import page, 9 report pages, filters, drill-down | Parse a folder and read every report without touching the console | **Done** — see `03` and `04` for what was built and the deviations |
| 2 | HTML export rendered from the same report model | One self-contained `.html`, Arabic correct, no JavaScript required | Not started |

Phase 2 is out of scope for the first delivery but is designed for from day one — see
`05-phase-2-html-export.md`.

## Definition of done (every phase)

- Builds with **zero warnings** (`TreatWarningsAsErrors` on).
- `dotnet test` green.
- Performance budgets in `06-performance-budgets.md` met.
- No new `TODO`/`HACK` comments left behind.
- No logic duplicated between the CLI and the app.
- No `Console.*` outside the CLI project.

## Documents

| File | Contents |
|---|---|
| `01-architecture-and-rules.md` | Project layout, dependency direction, interfaces, SOLID mapping, conventions |
| `02-phase-0-core-extraction.md` | File moves, new types, CLI parity gate |
| `03-phase-1-wpf-shell-and-import.md` | WPF shell, import page, state machine, settings |
| `04-phase-1-reports-charts-and-drilldown.md` | Report pages, chart library decision, filters, drill-down |
| `05-phase-2-html-export.md` | `IReportRenderer` implementation, output shape, acceptance |
| `06-performance-budgets.md` | Budgets, techniques, banned patterns, measurement process |
| `07-testing-and-verification.md` | Test suites, rules, manual release checklist |
| `08-risks-and-decisions.md` | ADRs, risks, open questions |

## Domain vocabulary (fixed — do not rename)

| Term | Meaning |
|---|---|
| `Flow` | `Expense`, `Income`, `Transfer`, `Savings`, `Refund`, `Fee`, `Cash`, `Uncategorized` |
| `CategoryGroup` | The bucket opposite categories share, so a payment and its refund net out |
| `Category` | What the money was for, as derived from the statement description |
| `Merchant` | Merchant name extracted from the note |
| `Fallback` | The two catch-all categories (credit / debit) no rule named |
| `Review` | Channel-only categories (`مشتريات نقاط البيع`) that are spending but still need a merchant rule |
| `Worklist` | Rows awaiting a rule — the input to writing the next rule in `appsettings.json` |

## Non-negotiables

1. **Core has no UI dependency.** No WPF, no `System.Drawing`, no PdfSharp.
2. **Expected failures are warnings, not exceptions.** A folder of statements is expected to contain
   junk; the parser collects it and keeps going.
3. **No report aggregation in a View or a ViewModel.** Aggregation lives in `ReportModelBuilder`.
4. **One source of numbers.** WPF, PDF and HTML all read the same `ReportModel`.
5. **`decimal` for money, `InvariantCulture`, `N2`.** Never `double`, never a culture-dependent format.

## Current state (as of this plan)

`AlRajhiParser/` is a single `net8.0` console project. Every capability already exists but is
unreachable from a UI because it is trapped inside local functions in `Program.cs`:

| Layer | Files | Reusable as-is |
|---|---|---|
| PDF → rows | `PdfRows.cs` | Yes — pure, single file read |
| Normalisation | `ArabicText.cs`, `Numbers.cs`, `Details.cs`, `Merchants.cs` | Yes |
| Classification | `Categories.cs` + `appsettings.json` | Yes |
| Storage | `DatabaseExporter.cs` | Yes |
| Report data | `QueryRunner.cs` + 17 `Queries/*.sql` | Yes |
| Report drawing | `ReportCanvas.cs`, `PdfReporter.cs` | Aggregations yes, GDI+ canvas is PDF-only |
| Orchestration | `Program.cs` | No — local functions, `Console` writes, exit codes |
