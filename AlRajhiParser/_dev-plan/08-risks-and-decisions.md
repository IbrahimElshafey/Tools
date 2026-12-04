# 08 — Risks and decisions

## Architecture Decision Records

| ID | Decision | Rationale |
|---|---|---|
| ADR-001 | Extract `AlRajhiParser.Core` **before** any UI work | Otherwise the parser exists twice and drifts; the CLI parity gate is the proof it did not |
| ADR-002 | Use `OxyPlot.Wpf` for charts | It renders through WPF's text stack, so Arabic glyphs are shaped and joined correctly; no native dependency |
| ADR-003 | Reject SkiaSharp-based chart libraries (LiveCharts2, ScottPlot 5) | Arabic shaping is unreliable; a report that cannot be read is worse than no chart |
| ADR-004 | Keep the CLI, thin, over the same services | Scripting stays available and the parity tests come for free |
| ADR-005 | One `ReportModel` shared by WPF, PDF and HTML | One source of numbers; three renderers cannot disagree |
| ADR-006 | `ReportCanvas`/`PdfReporter` live in `AlRajhiParser.Pdf` | `System.Drawing` is Windows-only; keeping it out of Core keeps Core cross-platform and CI-friendly |
| ADR-007 | Expected failures are warnings, not exceptions | A folder of statements is expected to contain junk; one bad file must not stop the batch |
| ADR-008 | Enable SQLite WAL mode | The CLI and the app can read/write the same file without `database is locked` |
| ADR-009 | `CommunityToolkit.Mvvm`, no DI container | Five-object graph; a container is overhead here. Revisit past ~20 registrations |
| ADR-010 | No rule editing in Phase 1 | Scope control: Phase 1 imports, reports and reclassifies; editing rules is Phase 3 |
| ADR-011 | `decimal` + `InvariantCulture` + `N2` everywhere | Money must never depend on the machine's culture |
| ADR-012 | Pin app/core to `net8.0-windows` / `net8.0` | Sibling projects in this repo use `net10.0`; mixing them in one build is confusing. Note it in the root README |

## Risks

| Risk | Likelihood | Impact | Mitigation |
|---|---|---|---|
| Arabic shaping broken in charts | Medium | High — report unreadable | ADR-002/003; **visual check in M2, not at the end**; `DrawingContext` fallback budgeted |
| `Program.cs` logic entangled in local functions | High | Medium — Phase 0 slips | Move verbatim first, run parity gate, refactor second |
| `DataGrid` on 100k rows freezes UI | Medium | High | Virtualisation + 200-row paging + background filter rebuild |
| Concurrent DB access (CLI + app) | Medium | Medium | WAL mode, per-call connections, retry once |
| Scope creep into in-app rule editing | High | High — Phase 1 never ships | ADR-010; rule editing explicitly Phase 3 |
| `net8.0` vs `net10.0` build confusion | Low | Low | ADR-012; documented in README |
| `internal` → `public` widening the API surface | Medium | Low | Records stay immutable; expose only what the UI binds |
| Settings file corruption crashes startup | Low | Medium | Ignore + log + defaults |
| PDF parser regression during extraction | Medium | High | Golden-file tests + CLI parity gate |

## Open questions (need a decision before the named phase)

1. **Default entry point.** Should the WPF app become what double-clicking the exe opens, with the CLI
   requiring `--cli` (or a separate exe name)? — affects Phase 1 packaging. *Assumption if unanswered:
   keep the CLI exe as-is and ship the app as a second exe.*
2. **Rule editing in-app.** Is a visual rule editor wanted later (Phase 3), or is `appsettings.json`
   the permanent interface? — affects how much of `CategoryClassifier` becomes editable state.
   *Assumption: Phase 3, not now.*
3. **PDF vs HTML.** Once HTML export exists, is the PDF report kept or retired? — affects maintenance
   of `ReportCanvas`. *Assumption: keep both; they share `ReportModel` so cost is low.*
4. **Multi-currency.** Statements are SAR today. If other currencies appear, `Amount` needs a currency
   column and the reports need a per-currency split. *Assumption: single currency for now; note the
   seam in `DatabaseExporter`.*
5. **Dark theme.** Required at launch or later? *Assumption: light theme first, structure allows dark
   later without touching views.*

## Deferred (explicitly out of scope for this plan)

- Editing classification rules inside the app (Phase 3 candidate).
- Multi-currency and multi-bank statement formats.
- Cloud sync or a server-side component.
- Automated statement download from the bank.
- Localisation of the UI chrome itself (the data is Arabic; the chrome can stay English/Arabic mixed).
