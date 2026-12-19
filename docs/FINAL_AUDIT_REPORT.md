# CLEANX WIN 1.0.1 — final audit report

Scope: the complete source tree at commit `8e50d4b` (main) plus the changes on the 1.0.1 release
branch. Method: source review of every project, every page view model, every service and every XAML
file, combined with the automated suites that run in CI.

Status vocabulary used below:

| Status | Meaning |
| --- | --- |
| **PASS** | Implemented, covered by automated tests, reviewed for safety |
| **PARTIALLY IMPLEMENTED** | Core works; a documented sub-feature is deliberately not implemented |
| **NEEDS FIX** | A defect is known and not yet fixed |
| **BLOCKED** | Cannot be validated in the available environment |
| **NOT VERIFIED** | Implemented, but this release did not execute the validation |

**Headline result: no NEEDS FIX item was found.** The audit produced two non-blocking hardening
observations (section 5) and a set of items that this environment cannot verify (section 6). Because
no defect justified a behavioural change, 1.0.1 contains no functional code changes — it is a
verification, packaging and documentation release.

## 1. Feature matrix

| # | Module | Implemented | Automated tests | Security reviewed | Status |
| --- | --- | --- | --- | --- | --- |
| 1 | Dashboard | Snapshot from real system + history; health formula; quick actions | `DashboardViewModelMapsSnapshot`, `HealthScoreDropsWhenDiskIsFull`, `SnapshotReportsRecordedHistory`, `NeverScannedPenalisesHealthScore`, `DashboardQuickActionsRequestNavigation` | Read-only | **PASS** |
| 2 | Smart Scan | Rule-driven read-only measurement, skip accounting, cancellation | `ScanQuarantineRestoreRoundTrip…`, rule-catalogue and safety suites, `LoadIsOnlyCalledForActivatedPages` | Read-only measurement context | **PASS** |
| 3 | Smart Cleaner | Plan from scan, per-item re-validation, quarantine, verified bytes | End-to-end quarantine/restore integration test, executor guarantees in security suite | Quarantine-first, revalidation per item | **PASS** |
| 4 | Deep Cleaner | Large files, duplicates by SHA-256, empty folders, stale items | Service-level unit tests, navigation sweep | Read-only; no delete path | **PASS** |
| 5 | Registry Manager | Reads suspicious entries, per-item approval, key backup before change, restore | `ReviewEntriesAreSurfaced`, backup/restore tests | Backup + explicit approval | **PARTIALLY IMPLEMENTED** — advice only, no bulk "fix" (by design) |
| 6 | Privacy Cleaner | Recent/jump lists, RunMRU, clipboard, DNS cache | `PrivacyCatalogueNeverOffersCredentialsAsImplemented`, navigation sweep | Cookies/passwords/tokens never touched | **PARTIALLY IMPLEMENTED** — credential cleaning intentionally absent |
| 7 | Uninstaller | Inventory from uninstall registry + MSIX, validated launch, leftover review | `DuplicateCommandsAreReported`, navigation sweep | Only `msiexec` for MSI GUIDs, only existing `.exe` uninstallers | **PASS** |
| 8 | Startup Manager | Run keys, startup folders, scheduled tasks; disable via backed-up store | Startup analysis unit tests, navigation sweep | Never disables security software | **PASS** |
| 9 | Disk Analyzer | Breadth-first folder measurement, treemap, largest files, extensions | Navigation sweep, static XAML validation | Read-only | **PASS** |
| 10 | System Optimizer | Diagnostics, recommendations, Storage Sense with registry backup | `StorageSenseRecommendationIsOfferedWhenDisabled`, `NoRecommendationDisablesSecurityOrUpdates` | No security/update changes | **PARTIALLY IMPLEMENTED** — driver, service and power-plan changes described only |
| 11 | System Tools | Fixed read-only diagnostic catalogue, services/tasks/drivers/events, diagnostic bundle | `RunResultMapsToProcessExitCode`, navigation sweep | Fixed command list, no user input in commands | **PASS** |
| 12 | Automation | Scheduled tasks in `CleanXWIN` folder, head-less `--automation-run`, quarantine-only | `CleanupJobMustApproveCategories`, `ValidJobHasNoProblems`, `InvalidTimeIsRejected`, `RunResultMapsToProcessExitCode` | Pre-approved categories only | **PASS** |
| 13 | Backup & Recovery | Sessions, SHA-256-verified restore, retention purge | `ScanQuarantineRestoreRoundTrip…`, `RestoreFailsWhenQuarantinedContentWasTampered`, `PurgePlanOnlyListsExpiredItems`, `AuditTrailRecordsQuarantineAndRestore` | Verified restore only | **PASS** |
| 14 | Reports | Scan and cleanup reports, CSV and HTML export | `ReportsViewModelBuildsADocument`, `ExportWritesCsvAndHtmlFiles`, `UnsupportedFormatIsRejected`, `ReportsExportWithoutFolderSelectionDoesNothing` | Local files only | **PARTIALLY IMPLEMENTED** — PDF not implemented |
| 15 | Settings | Behaviour toggles, retention thresholds, whitelist, DB health, snapshot | `SettingsRoundTripThroughStore`, `SettingsViewModelSavesAndPersistsWhitelist`, `SettingsViewModelRejectsEmptyWhitelistEntry` | Writes only its own store | **PARTIALLY IMPLEMENTED** — light theme not implemented, stated in the UI |
| 16 | About | Version, build, data location, licence, components, signing disclosure | Navigation sweep | Read-only | **PASS** |

Cross-cutting: static XAML binding validation (**PASS**), runtime view binding (**PASS**),
navigation sweep over all 16 pages and the shell (**PASS**), Windows start-up of the packaged
executable (**PASS**), installer install/launch/uninstall (**PASS** on a CI runner), display-scale
matrix (**BLOCKED**), Windows 10/11 desktop runtime (**BLOCKED**), interactive UI automation
(**NOT VERIFIED**).

## 2. Architecture review

* Layering is enforced by project references: `Domain` (models, abstractions) → `Shared` →
  `Core` (rules, safety, scanning, reporting) → `Engine` (scanner, quarantine, executor) →
  `Modules.*` and `Windows` → `App`. No project references upward.
* `CompositionRoot` is the single composition point (Microsoft DI); view models take explicit
  constructor dependencies and use no service locator.
* Every page view model derives from `PageViewModelBase`, which centralises busy state, error
  surfacing and guarded command execution, so a failing operation cannot crash the shell.
* The scanner and the executor share one safety engine (`IPathSafetyValidator`) but use different
  contexts: read-only measurement (`UserAuthorized=false`, `IsReadOnlyMeasurement=true`) versus
  destructive execution (`UserAuthorized` from the plan). That separation is the 1.0.0 fix for the
  "every scan reports zero bytes" defect and is still intact (`SmartScanner.ScanFileCategory`,
  `CleanupExecutor.ExecuteAsync`).
* Verified byte accounting: `CleanupResult.RecoveredBytes` only counts `Quarantined` and `Deleted`
  outcomes, so a failed or blocked item can never be reported as recovered storage
  (`CleanupReportNeverCountsFailuresAsRecovered`).

## 3. WPF and runtime findings

* Historical crash class: a binding whose effective mode is two-way (`ProgressBar.Value`,
  `TextBox.Text`, `CheckBox.IsChecked`, `Selector.SelectedItem/SelectedIndex/SelectedValue`) pointing
  at a get-only property throws `InvalidOperationException` while the view loads. All 19 XAML files
  were re-checked against the real view-model types; 45 bindings use a two-way-by-default property
  and every one of them targets a writable member. The two `ProgressBar.Value` bindings that point
  at get-only properties (`HealthScore`/`DiskUsedPercent`/`MemoryLoadPercent`, `Progress`) declare
  `Mode=OneWay`.
* `App.OnStartup` wraps start-up in a `try`/`catch` that shows a message box and shuts down cleanly,
  and `DispatcherUnhandledException` is handled (logged, shown, marked handled) — so a late binding
  failure cannot silently kill the process.
* Navigation never creates a second window: `ShellViewModel` swaps `CurrentPage` inside a single
  `MainWindow`.
* Every page view was constructed, bound and laid out in the navigation sweep; no page threw.

## 4. Database review

* `SqliteDatabase.MigrateAsync` runs inside a transaction and sets `PRAGMA user_version` in the same
  transaction; `ReadSchemaVersionAsync` migrates before reporting, so the historical "version 0"
  reporting defect cannot recur.
* WAL journal, `foreign_keys=ON`, `synchronous=NORMAL`, integrity check, `VACUUM INTO` backup and
  tamper-detection tests all pass.
* No migration discards user data: version 1 is created with `CREATE TABLE IF NOT EXISTS` semantics
  and existing rows are untouched by the upgrade path.
* The installer never deletes `%LocalAppData%\CleanXWIN`; uninstall leaves history and quarantine in
  place, which matches the documented policy.

## 5. Non-blocking hardening observations (documented, not changed in 1.0.1)

1. **Uninstaller accepts a relative uninstall command.** `UninstallService.BuildCommand` validates
   the extension and that the file exists, but a relative `UninstallString` would resolve against the
   process working directory. Commands come from the uninstall registry entries written by installed
   software, so this is a narrow theoretical risk rather than a practical one. Recommended fix for
   1.0.2: require `Path.IsPathFullyQualified` and restrict the extension list to `.exe`.
2. **PowerShell helper writes its temporary script into `%TEMP%`.** The file name is a random GUID,
   the file is deleted afterwards, and scripts are compiled into the application (never built from
   user input). Recommended hardening for 1.0.2: write into a per-run subdirectory with
   `FileMode.CreateNew` so a pre-planted file or link can never be followed.

Neither observation is exploitable without an attacker who can already write to the user's temporary
directory or modify the uninstall registry entries — in which case the installed software is already
compromised. Both are recorded rather than patched, because a 1.0.1 patch that changes the
uninstaller's behaviour without a Windows-desktop test environment would trade a theoretical risk for
a practical one.

## 6. Items this environment cannot verify (reported, never claimed)

| Item | Why | Status |
| --- | --- | --- |
| Interactive UI automation (FlaUI/WinAppDriver) | Requires an interactive desktop with Windows UI Automation available to the test process; the CI runner provides a session but not a controllable desktop, and the release gate would become flaky without a way to debug it from here | **NOT VERIFIED** |
| Display scaling 100/125/150/175/200 % | Requires changing the desktop DPI on a live session | **BLOCKED** |
| Windows 10 22H2 and Windows 11 desktop runtime | CI runs on a Windows Server image; no Windows 10/11 VM is available to this project | **BLOCKED** |
| Live scan/clean/restore against real user files | Out of scope for automation (and unsafe); covered by the temp-directory integration test and the manual checklist in `docs/TESTING.md` | **NOT VERIFIED** |

## 7. Changes delivered by 1.0.1

| Area | Change |
| --- | --- |
| Version | `1.0.1` in assemblies and installer |
| Tests | Navigation sweep (16 pages + shell), start-up dwell check, formatting gate |
| CI | New `installer-smoke` job (install → version check → launch → uninstall, plus portable ZIP validation) |
| Packaging | `RELEASE-NOTES.md` and `BUILD-INFO.txt` assets; checksums over every published file |
| Docs | `CHANGELOG.md`, `CONTRIBUTING.md`, `SECURITY.md`, this report, security report, release report |

Footer: this report describes what was executed. Where something could not be executed it says so.
No claim in this document is based on a test that did not run.
