# 07 — Testing and verification

## Test project

`AlRajhiParser.Tests` — matches the existing `GitPngTool.Tests` stack.

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
	<TargetFramework>net8.0-windows</TargetFramework>
	<Nullable>enable</Nullable>
	<ImplicitUsings>enable</ImplicitUsings>
	<IsPackable>false</IsPackable>
	<UseWPF>true</UseWPF>
  </PropertyGroup>
  <ItemGroup>
	<PackageReference Include="Microsoft.NET.Test.Sdk" Version="18.7.0" />
	<PackageReference Include="MSTest.TestAdapter" Version="4.2.3" />
	<PackageReference Include="MSTest.TestFramework" Version="4.2.3" />
  </ItemGroup>
  <ItemGroup>
	<ProjectReference Include="..\AlRajhiParser.Core\AlRajhiParser.Core.csproj" />
	<ProjectReference Include="..\AlRajhiParser.Pdf\AlRajhiParser.Pdf.csproj" />
	<ProjectReference Include="..\AlRajhiParser\AlRajhiParser.csproj" />
  </ItemGroup>
</Project>
```

## Suites

| Suite | Covers |
|---|---|
| `ParserGoldenTests` | `smaple.pdf` → expected rows, categories, balances from a checked-in golden file |
| `ParserWarningTests` | Unreadable PDF, no transactions, balance mismatch, duplicate across two statements |
| `ParserFolderTests` | Folder scan order, *Newest N*, recursion, non-PDF rejection |
| `ClassifierTests` | First-match-wins, `Side` handling, fallbacks, placeholders, internal accounts, exclusions |
| `StoreTests` | Idempotent upsert, schema migration of an old DB, recategorize rewrites only changed rows |
| `ReportModelTests` | Each aggregate equals the matching `Queries/*.sql` result on a fixed DB |
| `QueryRunnerTests` | `00_views` setup, selection by keyword, `all` |
| `CliParityTests` | Baseline snapshots from Phase 0 still match (text + exit codes) |
| `PerformanceTests` | Budgets from `06`, `[TestCategory("Performance")]` |
| `ViewModelTests` | Import state machine, cancel, auto-save, the paged rows grid and its detail panel, filter debounce, drill-down and Back, empty states, settings round-trip |
| `ImportIntegrationTests` | Five copies of `smaple.pdf` through the real parser and the real SQLite store: each row written once, a re-import reports `0 new` |
| `HtmlRendererTests` | Every figure in the HTML matches the model; HTML-encoded merchant names; size cap |

## Rules

- **No test touches the repo's real `Data/*.db`.** Copy to a temp file in `[TestInitialize]`, delete
  in `[TestCleanup]`.
- **No `Thread.Sleep`.** Determinism comes from injected `TimeProvider` and fixed inputs.
- **One assertion concept per test.** A test name states the arrangement and the expectation:
  `Parse_TwoOverlappingStatements_SkipsDuplicate`.
- **No network, no clock, no culture.** `CultureInfo.CurrentCulture` is pinned in a global fixture.
- Test data lives in `AlRajhiParser.Tests/TestData/` and is copied to output; the golden files are
  human-readable (`.tsv` / `.json`) so a diff explains what changed.
- Fakes implement the same interfaces as production (`IStatementStore`, `IReportSource`).

## Verification loop per phase

1. `dotnet build -warnaserror` — zero warnings. The whole solution trips on `GitPngTool`'s `NU1510`
   (`System.Drawing.Common` is now supplied by the SDK); that project predates the parser work, so build the
   `AlRajhiParser*` projects instead: `dotnet build AlRajhiParser.Tests\AlRajhiParser.Tests.csproj -warnaserror`
   pulls in Core, Pdf and App.
2. `dotnet test --filter TestCategory!=Performance` — green.
3. Phase 0 only: run the CLI parity gate from `02-phase-0-core-extraction.md`.
4. Phase 1: manual checklist below on the real database.
5. Nightly: `dotnet test --filter TestCategory=Performance`.

## Manual release checklist

| Check | Pass criterion |
|---|---|
| RTL rendering | Every page right-to-left; Arabic labels joined; numbers not mirrored |
| DPI 100 / 150 / 200 % | No clipped text, no blurry charts |
| OS theme light / dark | Readable in both (dark theme may be deferred, but nothing unreadable) |
| 4K monitor | Layout holds; charts scale |
| Empty database | Explanatory state, not an empty chart |
| Database locked by another process | Clear message, retry once, no crash |
| 10k-row grid scroll | Smooth, virtualised |
| Cancel mid-parse | DB untouched, UI responsive |
| Re-import same files | `0 new`, row count unchanged |
| CLI parity | `--report all`, `--report-pdf` unchanged |

## What "verified" means before a phase is called done

- The phase's acceptance criteria in its own document are all ticked.
- The manual checklist above was run on `Data\AlRajhiStatement_20261204_20210214_20261202.db`.
- No budget in `06-performance-budgets.md` regressed.
- `git status` is clean apart from intended changes; no temp files, no `bin/obj` additions to source
  control.
