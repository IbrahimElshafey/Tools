# 02 — Phase 0: Core extraction

**Goal:** make every existing capability callable from code, and prove the CLI did not change.
**Estimate:** 1–2 days. **Out of scope:** any UI, any behaviour fix, any new feature.

## Why this comes first

Every piece of logic the WPF app needs already exists — but it lives inside local functions in
`Program.cs`, writes to `Console.Error`, and returns process exit codes. If the UI is built on a copy
of that code, the two copies will drift and the balance reconciliation that protects the numbers will
be maintained twice. Extraction is the safety gate that makes Phase 1 mechanical.

## File moves (mechanical, verbatim first)

| From `AlRajhiParser/` | To |
|---|---|
| `ArabicText.cs`, `Numbers.cs`, `Details.cs`, `Merchants.cs` | `AlRajhiParser.Core/Text/` |
| `Categories.cs` | `AlRajhiParser.Core/Classification/` |
| `PdfRows.cs` | `AlRajhiParser.Core/Parsing/` |
| `DatabaseExporter.cs` | `AlRajhiParser.Core/Storage/` |
| `QueryRunner.cs` | `AlRajhiParser.Core/Reports/` |
| `ExcelExporter.cs` | `AlRajhiParser.Core/Export/` (CLI-only for now) |
| `ReportCanvas.cs`, `PdfReporter.cs` | `AlRajhiParser.Pdf/` |
| `ParseStatement`, `Deduplicate`, `PrintSummary`, `PrintWorkList` | `Core/Services/StatementParser.cs`, `Core/Reports/ReportModelBuilder.cs` |
| Aggregates inside `PdfReporter.Write` | `Core/Reports/ReportModelBuilder.cs` |

**Order of operations:** move files and namespaces first, run the CLI, confirm identical output;
*then* extract the services; run the CLI again. Two small diffs instead of one unreadable one.

## New types

```csharp
public sealed record ParseOptions(
	bool ApplyExclusions = false,
	int? Newest = null,
	bool Recursive = false);

public sealed record ParseProgress(
	string File,
	int Index,
	int Total,
	ParseStage Stage);

public enum ParseStage { Scanning, Reading, Extracting, Classifying }

public enum WarningSeverity { Info, Warning, Error }

public sealed record ParseWarning(
	WarningSeverity Severity,
	string File,
	string Message);

public sealed record ParseResult(
	IReadOnlyList<Statement> Statements,
	IReadOnlyList<Transaction> Transactions,
	IReadOnlyList<ParseWarning> Warnings,
	int DuplicatesSkipped,
	int FilesFailed);
```

## `StatementParser` responsibilities

Moved verbatim from `Program.cs` (the block around lines 470–620):

1. **Path resolution** — bare name is looked up next to the executable first, then in the current
   directory; anything containing a separator is used as a path.
2. **Folder scan** — for `--to-db-all` semantics: `*.pdf`, newest-last-modified first, then reversed
   so rows stay chronological; optional `Newest` limit; optional recursion.
3. **Furniture filtering** — `IsFurniture` (page headers, page numbers, column headers, footer).
4. **Anchor detection** — `IsTransactionRow`.
5. **Block assembly** — the row above the anchor is the classification; rows below belong to the
   transaction; wrapped merchant fragments rejoin with `-`.
6. **Balance reconciliation** — opening balance, per-row expected balance, closing balance.
7. **Classification and merchant extraction** — via `ICategoryClassifier` and `Merchants`.
8. **Deduplication** — natural key `(Account, Date, Time, Note, Amount, Balance)`.
9. **Exclusion filters** — applied only when `ApplyExclusions` is true (the `--parse-old` path).

Every `Console.Error.WriteLine` in that block becomes a `ParseWarning`. Every `continue` on a bad file
becomes a counted `FilesFailed`.

## `ReportModel` and builder

```csharp
public sealed record ReportModel(
	ReportHeader Header,
	FlowSummary Flows,
	IReadOnlyList<CategoryTotal> Categories,
	IReadOnlyList<GroupTotal> Groups,
	MonthMatrix Monthly,
	IReadOnlyList<MerchantTotal> Merchants,
	SavingsTransfers Savings,
	IReadOnlyList<TransferTotal> Abroad,
	IReadOnlyList<PairTotal> OppositePairs,
	IReadOnlyList<YearTotal> Years,
	Reconciliation Reconciliation,
	IReadOnlyList<WorkItem> Worklist);

public sealed record ReportHeader(
	string DatabaseFile,
	string From,
	string To,
	int Accounts,
	int RowCount,
	DateTime GeneratedAt);
```

The builder is a pure function of `(rows, classifier)` — no SQL, no I/O, no formatting beyond money.
`PdfReporter.Write` is then rewritten to consume the model; **no aggregate may remain inside it**.

## CLI parity gate

This is the acceptance criterion for the whole phase.

1. **Capture baseline** (before any change) into `_dev-plan/baseline/`:

   ```
   AlRajhiParser --report all            > baseline/report-all.txt
   AlRajhiParser --uncategorized         > baseline/uncategorized.txt
   AlRajhiParser --report-pdf           # keep the PDF
   AlRajhiParser --to-db-all 3           # keep the .db row dump
   ```

   Use `Data\AlRajhiStatement_20261204_20210214_20261202.db` and `smaple.pdf`.

2. **Re-run after extraction**, `fc` / `git diff --no-index` the text outputs.

3. **Allowed differences:** the generated timestamp and the output file name only.

4. **Exit codes must match exactly:** `0` success, `1` failure, `2` no transactions.

A `CliParityTests` MSTest case freezes this by asserting the parsed rows and warnings for
`smaple.pdf` against a checked-in golden file (see `07-testing-and-verification.md`).

## Supporting changes in this phase

- Add `Directory.Build.props` at the repo root with `Nullable=enable`,
  `TreatWarningsAsErrors=true`, `EnforceCodeStyleInBuild=true`, `AnalysisLevel=latest-recommended`.
- Add `.editorconfig` (file-scoped namespaces, `var` where apparent, no `this.`, sorted usings).
- Make Core types `public` (preferred) rather than `InternalsVisibleTo` — the UI needs them anyway.
- Create `AlRajhiParser.Tests` and `AlRajhiParser.Benchmarks` (see `07` and `06`).
- Keep `AlRajhiParser` as `net8.0` `Exe` and reduce `Program.cs` to: argument parsing → call services
  → format results to the console. Target under 250 lines.

## Risks specific to this phase

| Risk | Mitigation |
|---|---|
| Local functions capture `parsed`, `classifier`, `pathInputs` — extraction invites subtle changes | Move code verbatim, run the parity gate, *then* refactor |
| `internal` records become `public`, widening the surface | Keep setters absent (records are immutable), expose only what the UI binds |
| `ReportCanvas` uses `System.Drawing` which is Windows-only | That is why it lives in `AlRajhiParser.Pdf`, not Core |

## Done checklist

- [x] Files moved, namespaces updated, solution builds with zero warnings
- [x] `StatementParser`, `SqliteStatementStore`, `ReportModelBuilder` implemented and unit-tested
- [x] `PdfReporter` consumes `ReportModel` and holds no aggregates
- [x] CLI parity gate passes (text diff + exit codes + PDF visually identical)
- [x] `AlRajhiParser.Tests` green
- [x] `Program.cs` under 250 lines, no parsing logic left in it

### What was built, and where it differs from this plan

| Item | Outcome |
|---|---|
| Projects | `AlRajhiParser` (CLI), `AlRajhiParser.Core`, `AlRajhiParser.Pdf`, `AlRajhiParser.Tests`, `AlRajhiParser.Benchmarks` |
| Target framework | `net8.0` as this plan says, not the `net10.0` of ADR-012; the three `AlRajhiParser*` runtime projects agree, so nothing multi-targets |
| CLI project | Had to be `net8.0-windows` rather than plain `net8.0`: it references `AlRajhiParser.Pdf`, which draws with `System.Drawing` and `PDFsharp` |
| `Program.cs` | 95 lines: top-level statements, with `ParseCommand`, `DatabaseCommands` and `Usage` holding the rest |
| Parity gate | Baseline captured before the move (kept out of the repository: `AlRajhiParser.Tests\TestData\cli-*.golden.txt` freezes the same output). After extraction every text output, every exit code and the 5,427-row dump are byte-identical. The only allowed differences remain the output path in stderr and the exe folder name in the "looked next to the executable" warning |
| PDF parity | Not byte-comparable between runs: `PDFsharp` writes a random `xmpMM:DocumentID` / `InstanceID` and the cover prints the generation time. Verified instead by rendering the same 5,427-row model through the pre-extraction and post-extraction builders with a pinned clock: all 122 differing bytes are those two GUIDs, every page is otherwise identical |
| `ReportModelBuilder` | Sorts once and then walks the rows once, accumulating every figure into dictionaries, instead of one LINQ scan per figure. 100k rows: 391 ms to 112 ms warmed, inside the 300 ms budget of `06` |
| `ReportCanvas` | Its PDF creation and modification dates now come from `ReportHeader.GeneratedAt`, so the metadata agrees with the cover and a render of one model is reproducible apart from the random IDs `PDFsharp` writes |
| Tests | 89 MSTest cases: parser goldens, warnings, folder scan, classifier, store, model, queries, CLI parity and the three budgets of `06` (tagged `Performance`, excluded from the default run) |
| Benchmarks | `ParserBenchmarks.ParseSamplePdf`, `StoreBenchmarks.Upsert10k`, `ModelBenchmarks.Build100k` behind `BenchmarkSwitcher` |