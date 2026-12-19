# Delivery report — CLEANX WIN 1.0.0 "Ultimate Edition"

Repository: <https://github.com/helloiamshohan-ops/cleanx-win-app>
Tag: `v1.0.0` → `d513fd4f198f85fcd26194a98c0355da1ce844b0`
Release: <https://github.com/helloiamshohan-ops/cleanx-win-app/releases/tag/v1.0.0>
Report written: 2026-12-19 (UTC)

Every number, run id and verdict in this report comes from the repository or from GitHub Actions
output. Nothing is estimated, and nothing that did not run is described as having run.

---

## 1. Executive summary

CLEANX WIN is a native Windows x64 maintenance suite: C#, .NET 10 (LTS), WPF, MVVM, a modular
monolith of 18 product projects plus 4 test projects, 16 pages, 12 maintenance modules.

It ships as:

* `CleanXWIN-Setup-x64.exe` — per-user Inno Setup installer, 46,144,780 bytes, no administrator
  prompt.
* `CleanXWIN-Portable-x64.zip` — self-contained portable build, 63,552,590 bytes.
* `SHA256SUMS.txt` — 185 bytes of SHA-256 checksums produced with `Get-FileHash` in the release job.

The release, CI and security workflows are all green on the tagged commit (`Release`, `CI`,
`Security` runs, all `success`, commit `d513fd4`).

The distinguishing property is not the page count. It is that the destructive path is small,
declarative and testable: candidate → safety engine → explicit authorisation → quarantine →
verified result → audit row. Two product bugs that would have made that path dishonest were found
by the test suite and fixed before release (sections 13 and 18).

---

## 2. Delivered scope

| Requirement | Status |
| --- | --- |
| Native WPF, MVVM, .NET 10 LTS, x64 | Delivered (`net10.0-windows`, `win-x64`, CommunityToolkit.Mvvm) |
| 12 modules + Dashboard/Smart Scan/Settings/About (16 pages) | Delivered, all wired through `App.xaml` data templates |
| Dark premium theme with cyan accent | Delivered from a single palette (`Theme/Colors.xaml`); light theme not implemented and stated as such |
| Real functionality only | Delivered; unimplemented items are labelled unavailable in the UI (cookies, credentials, PDF export) |
| Discovery → analysis → preview → authorisation → execution → result → audit | Delivered for cleaner, privacy, uninstaller leftovers, registry restore, quarantine purge |
| Quarantine over delete with hash verification | Delivered; restore refuses on hash mismatch |
| Safety engine (paths, protected locations, reparse points, locks, eligibility) | Delivered and covered by 24 security tests |
| Never touch Defender/Windows Update/passwords/cookies by default | Enforced by scope: no code path exists for these |
| `asInvoker`, no UAC bypass | Manifest + CI policy check; elevation only per tool via `runas` |
| MIT licence | `LICENSE` |
| Unsigned artifacts disclosed | About page, README, release notes, this report |
| Installer + portable + checksums | Delivered by `release.yml` |
| Self-contained publish | `--self-contained true`, no runtime prerequisite |
| 12 documents | `docs/` contains 12 files plus `DEPENDENCIES.md` |
| 3 workflows | `ci.yml`, `release.yml` (tag-driven), `security.yml` |
| SemVer tag + GitHub Release with assets | `v1.0.0`, three assets attached |

---

## 3. Solution and repository structure

```text
18 product projects   Domain, Shared, Core, Engine, Data, Windows,
                      Modules.{SmartCleaner, DeepCleaner, Registry, Privacy, Uninstaller,
                      Startup, DiskAnalyzer, Optimizer, SystemTools, Automation, Recovery},
                      App
4 test projects       UnitTests, SecurityTests, IntegrationTests, UITests
CleanXWIN.slnx        solution covering all 22 projects
```

Code volume: **103 C# files / 17 698 lines** and **22 XAML files / 2 190 lines** under `src` and
`tests`; **1 571 lines** of Markdown documentation across `README.md` and `docs/`.

Build configuration is centralised: `global.json` (SDK 10.0.100, `rollForward: latestFeature`),
`Directory.Build.props` (nullable, deterministic, version 1.0.0), `Directory.Packages.props`
(central package management, 10 pinned versions).

---

## 4. Architecture and dependency rules

Acyclic layering enforced by project references:

```text
Domain ← Shared ← Core ← Engine / Data / Windows ← Modules.* ← App
```

* `Domain` holds records, enums and interfaces only.
* `Core` owns the rule catalogue, path rules, safety engine, audit logger, reporting, settings,
  recovery planning.
* `Engine` owns the three dangerous pieces: `SmartScanner`, `QuarantineService`, `CleanupExecutor`.
* `Data` is SQLite with hand-written repositories (no ORM, no migrations framework).
* `Windows` isolates Win32/WMI/registry/PowerShell/scheduler access.
* `App` is the only composition root (`CompositionRoot.Build()`); pages are resolved as
  `PageViewModelBase` so the navigation list cannot drift from the page keys.

Details and the full data-flow description: `docs/ARCHITECTURE.md`.

---

## 5. Safety engine

`DefaultPathSafetyValidator` evaluates one candidate against one rule and returns an assessment with
a canonical path and an explicit rejection reason. Rejections, all covered by tests:

relative path · traversal · outside rule location · protected root (`System32`, `Program Files*`,
`ProgramData`, user profile, `AppData\Roaming`, drive root) · whitelist match · directory · missing
file · extension outside the allow-list · executable/script content unless explicitly allowed ·
younger than the minimum age · reparse point (direct or during enumeration) · locked · interactive-only
rule during an automated run · unauthorised context.

`CleanupExecutor` refuses to run without `UserAuthorized`, refuses `PermanentDelete`, blocks items
whose rule is unknown, and re-validates each item immediately before touching it.

---

## 6. Quarantine and recovery

```text
%LocalAppData%\CleanXWIN\quarantine\<yyyyMMdd>\<sessionId>\<itemId>\<file name>
```

Record: original path, stored path, size, last-write time, SHA-256, session, category, state.
Restore re-hashes the stored file and refuses to write when the hash differs (proved by
`RestoreFailsWhenQuarantinedContentWasTampered` and by the end-to-end round-trip test that restores
identical content). Purge requires explicit confirmation, is scoped to items past the retention
window, and reports count and bytes first.

---

## 7. Privacy and data handling

No network code exists in the source tree; the policy job fails the build if `HttpClient`,
`WebClient`, `System.Net.Sockets` or analytics identifiers appear under `src`. No telemetry, no
crash upload, no licence check, no update ping.

Local data only: `cleanxwin.db` (WAL, schema v1), quarantine files, registry backups,
`startup-backups.json`, optional rolling log, database snapshots, exported reports. Item detail
tables are capped at 20 000 rows per session. Documented in `docs/PRIVACY.md`.

---

## 8. Windows integration and elevation

Registry (64/32-bit views, protected-key deny-list, backup + hash before change), recycle bin via
`SHQueryRecycleBin`/`SHEmptyRecycleBin`, clipboard via `OpenClipboard`/`EmptyClipboard`, PowerShell
through fixed in-repo scripts written to a temp `.ps1` and deleted in `finally`, scheduled tasks via
`schtasks /RL LIMITED` in the `CleanXWIN` folder, uninstallers via `msiexec /x {GUID}` or an existing
local executable.

The manifest is `asInvoker`. Elevation happens per tool (`sfc`, `DISM`, `chkdsk`, `powercfg`) through
a normal UAC prompt; a cancelled prompt is reported as cancelled and never as success.

---

## 9. Automation and head-less execution

Jobs persist in SQLite and materialise as Windows scheduled tasks running
`CleanXWIN.exe --automation-run <jobId>`. Automated scans are marked `IsAutomated`, so
interactive-only rules are refused by the safety engine. Automated cleanups are quarantine-only and
limited to the categories approved in the job definition.

Exit codes are real: `0` ran and everything succeeded, `1` ran with failures, `2` nothing ran
(unknown, paused or deleted job). Covered by `RunResultMapsToProcessExitCode`.

---

## 10. Reporting and history

Scan and cleanup sessions are stored as summaries plus per-item detail. Reports are generated from
that history on demand and exported as CSV or HTML to a folder the user picks; exports are
registered in the database. Recovered bytes count only quarantined outcomes — failed and skipped
bytes are reported in their own rows (`CleanupReportNeverCountsFailuresAsRecovered`).

---

## 11. User interface

Dark palette from a single resource dictionary (`#0B1120` background, `#101827` sidebar, `#172235`
card, `#22D3EE` accent, semantic success/warning/danger brushes). Sixteen `DataTemplate`s map view
models to views; every view uses only theme keys — a script check confirmed **66 defined resources
and zero unresolved `StaticResource` references** across all views.

View models never touch `Dispatcher` directly (`IUiDispatcher`), which is why the UI suite can run
head-less. `PageViewModelBase.RunGuardedAsync` converts exceptions into `ErrorMessage` and clears
`IsBusy` in `finally`.

---

## 12. Build and toolchain

`dotnet restore` → `dotnet build -c Release` → four `dotnet test` runs → `dotnet publish -r win-x64
--self-contained true`. Publish output is a transparent folder (single-file bundling deliberately
off). Installer compiled with Inno Setup 6 from the runner image (installed with Chocolatey if
absent). `docs/BUILD.md` documents the same commands.

---

## 13. Test strategy and results

84 test methods across four projects, all executed in CI on `windows-latest`:

| Project | Methods | Focus |
| --- | --- | --- |
| UnitTests | 34 | path rules, glob matching, catalogue validation, dashboard aggregation, report building/export, settings, automation validation and exit codes, optimizer recommendations, startup analysis |
| SecurityTests | 24 | every validator rejection, measurement-vs-execution authorisation, executor guarantees, reparse points, permanent-delete refusal |
| IntegrationTests | 13 | schema, integrity, snapshots, settings/history/quarantine/job/audit round trips, full scan → quarantine → restore, tamper detection, purge planning |
| UITests | 13 | shell navigation and activation, toast suppression, settings and reports view models, guarded error handling |

Tests use only temporary directories and fakes; no test touches a real cleanup location, and no test
is skipped or disabled.

Three genuine product defects were exposed by these tests and fixed before release:

1. **Scans could never find anything.** The scanner built its safety context with
   `UserAuthorized = false`, and the validator denied every candidate, so every category reported
   zero bytes. Measurement is now explicit (`IsReadOnlyMeasurement`) and still requires no
   authorisation, while execution still does. Guard test: `MeasurementDoesNotRequireAuthorization`.
2. **Skipped work was hidden.** Files blocked by age or whitelist rules were dropped entirely, so a
   category could claim "0 skipped". They are now counted (`SkippedNotRetained`) and explained in the
   category status detail.
3. **Schema version read 0 before migration**, and the integrity check did not migrate first. Both
   paths now initialise the database before reporting.

---

## 14. CI/CD evidence

| Workflow | Run | Commit | Result | Duration |
| --- | --- | --- | --- | --- |
| CI (build, 4 suites, publish smoke test, policy) | 50524194152 | `61398a5` | success | 1m24s |
| Security (CodeQL + dependency audit + notice check) | 50524194142 | `61398a5` | success | 3m04s |
| Release (test → publish → ZIP → ISCC → checksums → release) | 50526476861 | `d513fd4` | success | 2m36s |
| CI (tagged commit) | — | `d513fd4` | success | — |
| Security (tagged commit) | — | `d513fd4` | success | — |

The false start is documented rather than hidden: the first release run (`50524740110`) failed at the
Inno Setup step because the application icon is embedded as a WPF resource and therefore absent from
the publish folder. The publish step now copies the icon, licence and user guide explicitly, and the
ISCC step prints its own output as annotations on failure. The tag was moved once, before any release
existed, so the published artifacts match the tagged commit exactly.

---

## 15. Dependency, licence and vulnerability audit

Ten pinned packages, all documented with licences in `docs/DEPENDENCIES.md` (MIT, Apache-2.0, public
domain). A CI job fails when a pinned package has no licence entry.

The audit found a real vulnerability and it was fixed:

| Finding | Detail |
| --- | --- |
| `SQLitePCLRaw.lib.e_sqlite3` 2.1.11 (transitive via `Microsoft.Data.Sqlite` 10.0.0) | High — CVE-2025-6965 / GHSA-2m69-gcr7-jv3q, SQLite < 3.50.2 memory corruption |
| Resolution | Native package pinned to **3.50.3** through central transitive pinning; the managed provider keeps using the stable sqlite3 C API |
| Verification | The audit job now reports no vulnerable or deprecated production packages; the integration suite exercises real SQLite against the pinned native library and passes |

Deprecated test-only packages (`xunit` 2.9.2 is marked legacy by its maintainers) are reported as
warnings, not failures; migration to xunit v3 is listed in section 19.

GitHub's *Dependency review* action is unavailable on this repository because the dependency graph is
not enabled, so the workflow performs the equivalent checks itself and `docs/SECURITY.md` states
this plainly.

---

## 16. Release artifacts, checksums and signing

| Asset | Size | Notes |
| --- | --- | --- |
| `CleanXWIN-Setup-x64.exe` | 46,144,780 B | per-user Inno Setup install, `PrivilegesRequired=lowest`, `MinVersion=10.0.19041`, uninstall entry, optional desktop and startup shortcuts |
| `CleanXWIN-Portable-x64.zip` | 63,552,590 B | self-contained extract-and-run build |
| `SHA256SUMS.txt` | 185 B | lowercase SHA-256 for both binaries, generated with `Get-FileHash` in the release job |

Checksums are published as the third asset; the exact values live only in that file and in the
release job summary (asset downloads are not reachable from this build environment, so they are not
quoted here rather than being invented). Verify with:

```powershell
Get-FileHash .\CleanXWIN-Setup-x64.exe -Algorithm SHA256
Get-Content .\SHA256SUMS.txt
```

**Signing disclosure:** the binaries are not code signed. There is no Authenticode certificate, no
fake certificate, and no SmartScreen or antivirus workaround. SmartScreen may warn; the
README, About page, release notes and this report all say so.

---

## 17. Documentation set

| File | Contents |
| --- | --- |
| `README.md` | product summary, page table, safety model, requirements, install, build, signing disclosure, limitations |
| `docs/ARCHITECTURE.md` | layers, pipeline, safety engine, persistence, UI, command line, third-party components |
| `docs/FEATURES.md` | every page and what it really does, plus a limitations list |
| `docs/SECURITY.md` | threat model, guarantees, elevation, registry safety, command execution, review checklist |
| `docs/PRIVACY.md` | what is stored, where, retention, controls |
| `docs/BUILD.md` | toolchain, restore/build/test/publish, installer, icons, CI, common errors |
| `docs/INSTALLATION.md` | installer, portable, upgrade, uninstall, verification |
| `docs/TESTING.md` | layout, isolation rules, what tests prove, what they do not, manual checklist |
| `docs/TROUBLESHOOTING.md` | symptom → cause → fix for every subsystem |
| `docs/WINDOWS_COMPATIBILITY.md` | supported builds, elevation, version-dependent features |
| `docs/RELEASE_PROCESS.md` | versioning, pre-flight, tagging, workflow behaviour, rollback |
| `docs/USER_GUIDE.md` | end-user walk-through, page by page |
| `docs/DEPENDENCIES.md` | package → version → licence → purpose, plus the CI verification |

---

## 18. Known limitations and accepted risks

Delivered and honest about it:

* **Light theme is not implemented.** Dark only; stated in Settings and the docs.
* **Cookies, saved passwords, tokens, autofill and payment data are not cleaned.** The privacy page
  lists these categories as unavailable with the reason instead of offering a dead switch.
* **Registry work is informational.** Findings are reported; changes require individual approval and
  a verified backup. No "one-click fix".
* **Duplicates are never deleted automatically** and the Deep Cleaner has no delete button.
* **Reports are CSV/HTML only.** No PDF.
* **No UI automation.** Rendering, DPI and keyboard behaviour are verified by the manual checklist on
  a VM, not in CI.
* **Interactive flows were not executed in this environment.** The build, tests, publish and installer
  compile ran in GitHub Actions on Windows; the GUI itself was never launched here (no Windows host
  available), so first-run behaviour is verified by the documented checklist, not by this report.
* **`xunit` v2 is deprecated upstream.** Kept for 1.0.0 because the v3 migration was not build-verified
  in time; tracked in section 19.
* **Dependency review is unavailable** (dependency graph disabled); replaced by in-repo audits.

---

## 19. Verification checklist and next steps

Reproduce the release evidence:

```powershell
gh release view v1.0.0 --json assets,body
gh run list --workflow release.yml --limit 1
gh run list --workflow ci.yml --limit 1
gh run list --workflow security.yml --limit 1
dotnet build CleanXWIN.slnx -c Release
dotnet test  CleanXWIN.slnx -c Release
```

Then walk the manual checklist in `docs/TESTING.md` on a clean VM: install, scan a known folder,
clean one small category, restore one file, tamper with a quarantined file to see the restore
refused, create an automation job and run it head-less, export both report formats, confirm no
outbound connections, uninstall.

Recommended next steps, in order of value:

1. Run the manual checklist on Windows 11 24H2 and Windows 10 22H2 and record the results.
2. Migrate the test projects to xunit v3 once a verified build is available.
3. Add a signed-build path (Authenticode) so SmartScreen warnings disappear for end users.
4. Implement the light theme from the existing palette resource file.
5. Extend automation to a weekly maintenance report export.
