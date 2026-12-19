# Architecture

CLEANX WIN is a **modular monolith**: one process, one window, eighteen projects, and a strict
dependency direction. The goal is that the dangerous code is small, boring and testable, while the
UI stays a thin projection of state.

## Layers and dependency direction

```text
        CleanXWIN.App  (WPF shell, view models, views)
              |
      CleanXWIN.Modules.*  (ten services: one capability each)
              |
   +----------+-----------+-----------+
   |          |           |           |
Engine      Data      Windows       Core
   |          |           |           |
   +----------+-----------+-----------+
              |
        CleanXWIN.Shared
              |
       CleanXWIN.Domain
```

Rules that the build enforces by construction:

* `Domain` references nothing. It holds records, enums and interfaces.
* `Shared` references `Domain` only.
* `Core` references `Shared`/`Domain`.
* `Engine`, `Data` and `Windows` reference `Core`/`Shared`/`Domain` and never each other.
* `Modules.*` reference `Engine`, `Data`, `Core`, `Domain` (some also `Windows` for OS calls).
* `App` is the only project that references everything; nothing references `App`.

No project uses reflection-based scanning, no IoC container is constructed inside a module, and
there are no static service locators. Everything resolves through `CompositionRoot`.

## Execution pipeline

Every destructive operation follows the same seven stages:

```text
discover → analyse → preview → explicit authorisation → execute → result → audit
```

1. **Discover** — `SmartScanner` walks only the directories declared by a rule.
2. **Analyse** — a candidate becomes a `ScanItem` only if the safety engine approves it; the
   measurement (`SizeBytes`, `FilesFound`, `FilesSkipped`) is recorded, never estimated.
3. **Preview** — the page shows categories, counts and the exact file list.
4. **Authorise** — `CleanupPlan.UserAuthorized` is set only from an explicit confirm dialog, and
   only after the plan has been displayed.
5. **Execute** — `CleanupExecutor` re-validates each item immediately before touching it, then
   hands it to `QuarantineService`.
6. **Result** — only verified outcomes are counted; failures and skips are reported separately.
7. **Audit** — an `AuditEntry` is appended to SQLite with action, outcome, byte count and detail.

`CleanupExecutor` refuses to run at all when `UserAuthorized` is false, and refuses
`CleanupMode.PermanentDelete`. Permanent removal is quarantine followed by an explicit purge.

## Safety engine

`DefaultPathSafetyValidator` answers one question per candidate: *may this exact file be touched
under this exact rule?* It checks, in order:

| Check | Rejection reason |
| --- | --- |
| Absolute, canonical path (no `..`, no relative path) | `InvalidPath` |
| Not under a protected root (`Windows`, `System32`, `Program Files`, `ProgramData`, user profile, `AppData\Roaming`, drive root) | `ProtectedPath` |
| Inside one of the rule's own location templates | `OutsideRuleLocation` |
| Not a whitelisted path or descendant | `Excluded` |
| Existing regular file (not a directory) | `NotAFile` / `NotFound` |
| Extension in the rule's allow-list, or include pattern matched | `PatternNotAllowed` |
| Not an executable/script type unless the rule explicitly allows it | `DisallowedContent` |
| Older than the rule's minimum age | `TooNew` |
| Not a reparse point and not under one | `ReparsePoint` |
| Not locked by another process | `Locked` |
| Rule is not interactive-only when running automated | `RuleNotAutomated` |
| Context is user-authorised | `Unauthorized` |

The validator is stateless and pure with respect to the file system; it is unit tested directly
(tests/CleanXWIN.SecurityTests).

## Quarantine

```text
%LocalAppData%\CleanXWIN\quarantine\<yyyyMMdd>\<sessionId>\<itemId>\<file name>
```

Each `QuarantineItem` stores original path, stored path, size, last-write time, SHA-256, session and
category. Restore re-hashes the stored file and refuses to write when it differs from the recorded
hash. Purge is only reachable through an explicit confirmation and only targets items older than the
configured retention period.

## Persistence

SQLite via `Microsoft.Data.Sqlite` (no ORM):

```text
%LocalAppData%\CleanXWIN\cleanxwin.db
```

* WAL journal, foreign keys on, schema version table (`schema_version` = 1).
* Settings are stored as JSON under the `AppSettings` key.
* Scan and cleanup sessions are stored as summaries plus per-item detail (capped at 20 000 rows per
  session so the database cannot grow without bound).
* Multi-table writes run inside one `SqliteTransaction`.
* `VACUUM INTO` creates consistent snapshots; `PRAGMA integrity_check` backs the settings page.

## UI

* MVVM with `CommunityToolkit.Mvvm`. `PageViewModelBase` provides `Key`, `Title`, `Subtitle`,
  `Glyph`, `IsBusy`, `Status`, `ErrorMessage`, `LoadAsync` and `RunGuardedAsync`.
* `ShellViewModel` owns navigation; pages are discovered from injected `PageViewModelBase`
  instances, so the navigation list and the page keys cannot drift apart.
* Views are `UserControl`s mapped to view models by `DataTemplate` in `App.xaml`.
* All colours and control styles come from `Theme/Colors.xaml` and `Theme/Styles.xaml`. No page
  hardcodes a hex colour except the treemap fill, which is generated from a palette ramp.
* `IUiDispatcher` isolates `Dispatcher` usage so view models can be tested without a WPF message
  loop.

## Command line

`CleanXWIN.exe --automation-run <jobId>` runs a scheduled job head-less:

* exit `0` — job ran and every operation succeeded;
* exit `1` — job ran with failures;
* exit `2` — job unknown, paused or invalid.

## Third-party components

| Package | Licence | Used for |
| --- | --- | --- |
| .NET 10 runtime | MIT | platform |
| CommunityToolkit.Mvvm | MIT | observable objects, commands |
| Microsoft.Extensions.DependencyInjection | MIT | composition root |
| Microsoft.Extensions.Configuration(.Json) | MIT | configuration binding |
| Microsoft.Extensions.Logging + Serilog (+File) | MIT / Apache-2.0 | local diagnostic log |
| Microsoft.Data.Sqlite | MIT | persistence (SQLite itself is public domain) |
| xunit, Microsoft.NET.Test.Sdk, coverlet, Moq | Apache-2.0 / MIT | tests only |
| Inno Setup | Inno Setup licence | build-time installer compiler |

No dependency performs network calls at runtime, and no analytics, crash-reporting or advertising
SDK is present.
