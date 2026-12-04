# 03 — Phase 1a: WPF shell and import

**Estimate:** 2–3 days. **Depends on:** Phase 0 complete (CLI parity green).

## Project setup

`AlRajhiParser.App/AlRajhiParser.App.csproj`

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
	<OutputType>WinExe</OutputType>
	<TargetFramework>net8.0-windows</TargetFramework>
	<UseWPF>true</UseWPF>
	<Nullable>enable</Nullable>
	<ImplicitUsings>enable</ImplicitUsings>
	<ApplicationIcon>Assets\app.ico</ApplicationIcon>
  </PropertyGroup>
  <ItemGroup>
	<PackageReference Include="CommunityToolkit.Mvvm" Version="8.4.0" />
	<PackageReference Include="OxyPlot.Wpf" Version="2.2.0" />
  </ItemGroup>
  <ItemGroup>
	<ProjectReference Include="..\AlRajhiParser.Core\AlRajhiParser.Core.csproj" />
	<ProjectReference Include="..\AlRajhiParser.Pdf\AlRajhiParser.Pdf.csproj" />
  </ItemGroup>
</Project>
```

## Folder structure

```
AlRajhiParser.App/
├── App.xaml / App.xaml.cs          composition root
├── Views/
│   ├── ShellWindow.xaml            nav rail + top bar + content host
│   ├── ImportView.xaml
│   └── ... (report views, see 04)
├── ViewModels/
│   ├── ShellViewModel.cs
│   ├── ImportViewModel.cs
│   └── ...
├── Controls/                       KpiCard, ChartHost, FilterBar
├── Converters/                     MoneyConverter, FlowToBrushConverter
├── Services/                       SettingsService, DialogService, DispatcherService
├── Themes/
│   ├── Colors.xaml                 palette copied from ReportCanvas
│   └── Controls.xaml               button/DataGrid/card styles
└── Assets/
```

## Shell

**Left nav rail** (icon + label, collapsible):

`Import · Overview · Expenses · Categories · Merchants · Monthly · Savings & Transfers · Worklist · Rows`

**Top bar:**

- Database combo — defaults to `DatabaseExporter.FindDefault(categoryPath)`; "Browse…" item opens
  `OpenFileDialog { Filter = "SQLite database (*.db)|*.db" }`.
- Category file picker — defaults to `CategoryClassifier.Locate()`; shows the rule count.
- **Reclassify** button — runs `IStatementStore.RecategorizeAsync`, then refreshes the current page.
- **Refresh** — reloads rows from the database.

**Status strip (bottom):**

`1,240 rows · 2021-02-14 → 2026-12-02 · 3 accounts · filters: none · last import: 12 new, 3 updated`

Nav items are disabled with a tooltip when no database is loaded.

## Import page — the "files or same folder" requirement

| Control | Behaviour |
|---|---|
| **Drop zone** | Accepts PDF **files** and **folders**. A folder expands to its `*.pdf` files (honouring the *Include subfolders* checkbox). Shows the count before parsing. |
| **Add PDFs…** | `OpenFileDialog { Multiselect = true, Filter = "PDF (*.pdf)|*.pdf" }` |
| **Parse folder…** | `OpenFolderDialog` (WPF, .NET 8) → adds the folder's PDFs |
| **Include subfolders** | Checkbox, persisted in settings; used by folder drops and Parse folder |
| **Newest N** | Numeric spinner, blank = all; mirrors `--to-db-all 3` |
| **Preview grid** | File · Size · Modified · Status · Rows · Duplicates · Warnings |
| **Parse** | Starts the parse; becomes **Cancel** while running |
| **Save to database** | Enabled when `ReadyToSave`; shows "12 new, 3 updated, 1,240 total" |
| **Auto-save after parse** | Checkbox, persisted; when on, Save happens automatically on `ReadyToSave` |

### Preview grid columns and states

| Status | Meaning |
|---|---|
| `Queued` | Added, not parsed |
| `Reading` | Currently being read (animated) |
| `Parsed` | N rows extracted |
| `No transactions` | Read fine, held no transaction rows → warning |
| `Failed` | Unreadable → error, with the reason |

### Rules

- Scan order matches today's `--to-db-all`: oldest-last-modified first so rows stay chronological,
  with *Newest N* keeping the newest files.
- Reject non-`.pdf` by extension **and** by magic bytes (`%PDF-`) — a renamed `.txt` must not crash
  the reader.
- A file with no transactions is a **warning**, not an error; the rest still parse.
- Nothing touches the database until **Save** (or auto-save).
- Re-importing the same files is a no-op — the natural-key upsert already guarantees it. The result
  line proves it: `0 new, 12 updated`.
- Balance mismatches from `StatementParser` surface in a collapsible **Warnings** panel with the
  file name and date, exactly as stderr shows them today.

### State machine

```
Idle ──AddFiles──▶ Queued ──Parse──▶ Scanning ──▶ Parsing(n/N) ──▶ ReadyToSave
																		│
													┌───────────────────┤
													▼                   ▼
												 Saving ──▶ Done     Cancelled
													│
													└──▶ Failed (banner)
```

`ImportViewModel` owns the state; every button's `CanExecute` is a function of it. Cancellation is
cooperative (`CancellationTokenSource`), leaves the database untouched, and keeps the parsed results
of completed files on screen for a retry.

### Implementation sketch

```csharp
[RelayCommand(CanExecute = nameof(CanParse))]
private async Task ParseAsync(CancellationToken ct)
{
	State = ImportState.Parsing;
	var options = new ParseOptions(Newest: NewestCount, Recursive: IncludeSubfolders);
	var progress = new Progress<ParseProgress>(p => Apply(p));   // UI thread

	var result = await Task.Run(
		() => _parser.Parse(Files.Select(f => f.Path).ToList(), options, progress, ct), ct);

	Warnings.ReplaceRange(result.Warnings);
	Files.ApplyResult(result);
	PendingRows = result.Transactions;
	State = ImportState.ReadyToSave;

	if (AutoSave) await SaveAsync(ct);
}
```

## Settings

`%LOCALAPPDATA%\AlRajhiParser\settings.json`

```jsonc
{
  "DatabasePath": "D:\\MySrc\\Tools\\AlRajhiParser\\Data\\AlRajhiStatement_....db",
  "CategoryPath": "D:\\MySrc\\Tools\\AlRajhiParser\\appsettings.json",
  "LastImportFolder": "D:\\statements",
  "IncludeSubfolders": true,
  "AutoSave": false,
  "WindowBounds": { "Left": 100, "Top": 80, "Width": 1400, "Height": 900, "State": "Normal" },
  "LastPage": "Overview",
  "ChartPalette": "Default"
}
```

Loaded once at startup, saved on close and on every setting change (debounced 500 ms). A corrupt
settings file is ignored (logged) and defaults are used — never a crash on launch.

## Acceptance criteria

- [x] Drag 5 PDFs onto the drop zone → all 5 appear → Parse → rows counted → Save → DB row count grows by the expected amount.
      Covered by `ImportIntegrationTests.ImportingFiveCopiesOfAStatementWritesEachRowOnce` (five copies of
      `smaple.pdf` through the real parser and the real SQLite store); only the mouse-drop gesture itself is
      UI-only.
- [x] Drop the same 5 again → `0 new`, row count unchanged. Same test; `StoreTests` proves the upsert.
- [x] Drag a folder → expands to its PDFs; *Include subfolders* respected. `StatementFiles.Scan` is what the
      drop zone and **Parse folder…** both call (`ParserFolderTests`).
- [x] *Newest N = 3* parses only the 3 newest. `ParserFolderTests.ScanKeepsOnlyTheNewestStatements`; the spinner
      is bound to `ImportViewModel.NewestCount`.
- [x] Cancel mid-parse leaves the DB untouched and the app responsive.
      `ViewModelTests.CancellingAParseLeavesTheDatabaseUntouched` — the fake store records zero saves.
- [x] A corrupt PDF shows `Failed` with a reason; the other files still parse.
      `ViewModelTests.AddPathsReportsARenamedTextFileInsteadOfFailing`, `ParserWarningTests`.
- [ ] No UI-thread block longer than 50 ms (instrumented in Debug). The parse runs in `Task.Run` and the model
      is built off the UI thread, but nothing measures the frame time yet.
- [x] Window size/position and last page restored on restart. `SettingsService` round-trip
      (`ViewModelTests.SettingsRoundTripAnUnsetWindowPosition`) and a smoke run that reopened on the page the
      previous session left.

## What was built

| Plan item | Where it lives |
|---|---|
| Shell: nav rail, command bar, status strip, content host | `Views/ShellWindow.xaml`, `ViewModels/ShellViewModel.cs` |
| Import page: drop zone, add/parse-folder, preview grid, warnings panel | `Views/ImportView.xaml`, `ViewModels/ImportViewModel.cs` |
| Settings (debounced, crash-proof, `%LOCALAPPDATA%\AlRajhiParser\settings.json`) | `Services/SettingsService.cs` |
| Dialogs, clipboard, rules, model factory, parser factory | `Services/` (`IDialogService`, `IClipboardService`, `ClassifierService`, `IReportModelFactory`, `IStatementParserFactory`) |
| Palette and styles | `Themes/Palette.xaml`, `Themes/Styles.xaml` (one file each instead of `Colors.xaml` + `Controls.xaml`) |
| Shared page chrome (title, subtitle, KPI cards, empty state) | `Controls/PageLayout.cs` + the implicit `PageLayout` template in `Styles.xaml` |
| Filter bar | `Controls/FilterBar.xaml` |

Deviations from the sketch above:

- `ApplicationIcon`/`Assets/app.ico` was dropped: there is no icon asset in the repository, and inventing one
  is not this phase's job. `ApplicationManifest` (`app.manifest`) is set instead for per-monitor DPI.
- `WindowBounds` is nested under `"Window"` in `settings.json`, and an unsaved position is written as `"NaN"`
  (`JsonNumberHandling.AllowNamedFloatingPointLiterals`). Without that the debounced writer threw on the
  timer thread and took the process down on a first run — found by `ViewModelTests`.
- `ImportViewModel` never computes a total: it hands `ParseResult.Transactions` to `IStatementStore`, which
  reports `DatabaseResult`, and the status strip shows that.
