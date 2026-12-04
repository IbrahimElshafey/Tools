# 01 — Architecture and rules

## Projects and dependency direction

```
AlRajhiParser.Core      net8.0          parsing, classification, storage, report model     (no UI)
AlRajhiParser.Pdf       net8.0-windows  ReportCanvas + PdfReporter (GDI+ / PDFsharp)      → Core
AlRajhiParser           net8.0          CLI shell (today's Program.cs, trimmed)            → Core, Pdf
AlRajhiParser.App       net8.0-windows  WPF application                                     → Core, Pdf
AlRajhiParser.Tests     net8.0-windows  MSTest 4.2.3                                        → Core, Pdf, CLI
AlRajhiParser.Benchmarks net8.0         BenchmarkDotNet                                      → Core
```

**Hard rule:** `AlRajhiParser.Core` never references WPF, `System.Drawing` or PdfSharp. PDF
generation is deliberately isolated so Core stays testable on any runtime and CI can run it without a
desktop.

```
				 ┌───────────────────────┐
				 │ AlRajhiParser.Core    │
				 │ (no UI, no GDI+)      │
				 └──────────┬────────────┘
		┌───────────────────┼────────────────────┐
		│                   │                    │
┌───────▼──────┐   ┌────────▼───────┐   ┌────────▼────────┐
│ AlRajhiParser│   │ AlRajhiParser  │   │ AlRajhiParser   │
│ (CLI)        │   │ .Pdf           │   │ .App (WPF)      │
└──────────────┘   └────────────────┘   └─────────────────┘
```

## Interfaces (ISP — small, role-shaped, no god-service)

```csharp
public interface IStatementReader
{
	IReadOnlyList<IReadOnlyList<string>> Read(string path);
}

public interface IStatementParser
{
	ParseResult Parse(
		IReadOnlyList<string> files,
		ParseOptions options,
		IProgress<ParseProgress>? progress = null,
		CancellationToken cancellationToken = default);
}

public interface IStatementStore
{
	Task<DatabaseResult> SaveAsync(string path, IReadOnlyList<Transaction> rows, CancellationToken ct);
	Task<IReadOnlyList<StoredTransaction>> LoadAsync(string path, CancellationToken ct);
	Task<DatabaseResult> RecategorizeAsync(string path, ICategoryClassifier classifier, CancellationToken ct);
}

public interface ICategoryClassifier
{
	Classification Classify(string text, decimal amount);
	bool IsFallback(string category);
	bool IsReview(string category);
	bool IsCategoryExcluded(string category);
	bool IsDescriptionExcluded(string description);
	IReadOnlyList<string> CategoryExclusions { get; }
	IReadOnlyList<string> DescriptionExclusions { get; }
	bool ExcludeNonNegative { get; }
	string FallbackLabel { get; }
	int RuleCount { get; }
}

public interface IReportSource
{
	Task<IReadOnlyList<QueryResult>> RunAsync(string databasePath, IReadOnlyList<string> selection, CancellationToken ct);
}

public interface IReportModelBuilder
{
	ReportModel Build(IReadOnlyList<StoredTransaction> rows, ICategoryClassifier classifier);
}

public interface IReportRenderer
{
	Task<string> RenderAsync(ReportModel model, string outputPath, CancellationToken ct);
}
```

`IReportRenderer` is the **open/closed seam**. Phase 2 adds `HtmlReportRenderer` with zero changes
to Core or to any ViewModel. Phase 1's `PdfReporter` also implements it.

## SOLID mapping

| Principle | Concrete rule in this codebase |
|---|---|
| **S** — Single responsibility | `PdfRows` reads, `StatementParser` parses, `CategoryClassifier` classifies, `StatementStore` persists, `ReportModelBuilder` aggregates, ViewModels orchestrate and hold UI state only. One reason to change each. |
| **O** — Open/closed | New classification rule → `appsettings.json`. New export format → new `IReportRenderer`. New report page → new `IReportPage` registration, no shell edit. |
| **L** — Liskov | Test fakes must honour the same contract as the real implementation (`InMemoryStatementStore` behaves like the SQLite one for save/load/recategorize semantics). |
| **I** — Interface segregation | Six narrow interfaces above. No `IAlRajhiService` with 30 members. A ViewModel takes only what it uses. |
| **D** — Dependency inversion | ViewModels depend on interfaces only. Composition root is `App.xaml.cs` (`OnStartup`), the only place concretes are named. |

## Conventions

- `record` for immutable DTOs; `record struct` for hot, small aggregates (`CategoryTotal`, `MonthCell`).
- `IReadOnlyList<T>` in public signatures; return the same instance rather than copying.
- `async`/`await` end to end. **No `.Result`, no `.Wait()`, no `async void`** except UI event handlers.
- `CancellationToken` on every operation that can exceed ~100 ms.
- `ArgumentNullException.ThrowIfNull` at public boundaries; validate arguments, not internal state.
- File-scoped namespaces; no `#region`; no commented-out code.
- XML doc comments only on public types and non-obvious members — the "why", not the "what".
- Naming: `Method_State_Expectation` for tests; `Async` suffix only when a sync counterpart exists.

## Threading model

- Parsing, SQLite I/O and aggregation run on `Task.Run` from the ViewModel.
- ViewModels marshal back with `await` (the `SynchronizationContext` does the rest).
- `ObservableCollection` is created and mutated on the UI thread only.
- `ReportModel` is immutable, so it can be built off-thread and swapped in one assignment.
- The previous `ReportModel` stays visible while the next is built (no flicker, no spinner flash).

## Error handling

| Category | Treatment |
|---|---|
| Expected failure (missing file, unreadable PDF, no transactions, balance mismatch) | `ParseWarning(Severity, File, Message)` collected into `ParseResult.Warnings`; surfaced in the UI and on stderr in the CLI |
| Recoverable infrastructure failure (DB locked, folder not writable) | Retry once, then a warning plus a disabled action |
| Programmer error | Throw; caught once by the top-level handler, logged to `%LOCALAPPDATA%\AlRajhiParser\logs\`, shown as a banner |

The CLI maps `ParseResult` to today's exact exit codes: `0` success, `1` failure, `2` no
transactions.

## Composition root

```csharp
// AlRajhiParser.App/App.xaml.cs
protected override void OnStartup(StartupEventArgs e)
{
	var reader      = new PdfStatementReader();
	var classifier  = CategoryClassifier.LoadOrThrow(CategoryClassifier.Locate());
	var parser      = new StatementParser(reader, classifier);
	var store       = new SqliteStatementStore();
	var modelBuilder= new ReportModelBuilder();
	var shell       = new ShellViewModel(parser, store, modelBuilder, classifier, new SettingsService());
	new ShellWindow { DataContext = shell }.Show();
}
```

No DI container at this size — the graph is five objects deep. If it grows past ~20 registrations,
introduce `Microsoft.Extensions.DependencyInjection` in one commit.

## What must NOT appear in Core

- `MessageBox`, `Dispatcher`, `Application.Current`
- `System.Drawing`, `Bitmap`, `Graphics`
- `PdfSharp.*`
- `Console.WriteLine` / `Console.Error` (use `ILogger` or collected warnings)
- `DateTime.Now` in pure logic (inject `TimeProvider`)
