# CLEANX WIN 1.0.1 — final release report

Status: **final, published**. Sections 1–23 record what was executed before the tag was created;
section 24 records the published release with its workflow runs, asset sizes and server-side SHA-256
digests, obtained from the GitHub release API after publication. No hash, run identifier or result in
this document is invented, and every item that could not be executed is marked as such.

## 1. Executive summary

CLEANX WIN 1.0.1 is a stabilization and release-hardening release of a 16-page Windows WPF
maintenance suite. The audit covered all 94 source files, 19 XAML files, 4 test projects and the
three CI workflows. **No defect was found that justified changing product behaviour**, so 1.0.1
carries no functional code changes. What it does carry:

* the 1.0.0 start-up crash fix (two-way `ProgressBar.Value` binding) with two permanent guards;
* a navigation sweep test that constructs every page and the shell window;
* an installer + portable-package smoke test in CI;
* a start-up dwell check and a source-formatting gate;
* two additional release assets and checksums covering every published file;
* documentation that states the audit, security and verification results, including what is *not*
  verified.

## 2. Repository audit

| Item | Value |
| --- | --- |
| Repository | `helloiamshohan-ops/cleanx-win-app` |
| Default branch | `main` |
| Base commit for this release | `8e50d4bbca22ea6be0662a03a125274b6a9579ec` (PR #5, "one-way progress bindings + static WPF binding validation") |
| Previous release | `v1.0.0`, release commit `d513fd4`, tag preserved untouched |
| Solution | `CleanXWIN.slnx` — 18 projects under `src/`, 4 test projects under `tests/` |
| Source size | 94 C# files, ~15 600 lines; 19 XAML files |
| Target framework | `net10.0-windows` (application), `net10.0` (libraries), self-contained `win-x64` |
| Licence | MIT |
| Existing tags | `v1.0.0` only (never moved, never recreated) |
| Open issues | none (issue #4 closed by PR #5) |

## 3. Architecture review

Domain models and abstractions carry no dependencies; `Core` holds rules, the safety engine,
scanning and reporting; `Engine` holds the scanner, quarantine service and cleanup executor;
`Modules.*` and `Windows` hold the integrations; `App` is the WPF shell. Dependencies only point
downward, `CompositionRoot` is the single composition point, and every page view model inherits
`PageViewModelBase` for busy state, error surfacing and guarded command execution. The full review is
in [FINAL_AUDIT_REPORT.md](FINAL_AUDIT_REPORT.md).

## 4. Module-by-module status

Sixteen modules audited; nine **PASS**, seven **PARTIALLY IMPLEMENTED** (each because a sub-feature is
deliberately absent and disclosed in the UI), zero **NEEDS FIX**. The matrix with the evidence for
each row is in [FINAL_AUDIT_REPORT.md](FINAL_AUDIT_REPORT.md) §1.

## 5. Bugs discovered

| Bug | Impact | Status |
| --- | --- | --- |
| Two-way `ProgressBar.Value` binding to a get-only property (issue #4) | Fatal start-up crash on the Dashboard | Fixed in `8e50d4b`, guarded by two test suites |
| Same latent crash in `SmartCleanerView.xaml` (`Progress` has a private setter) | Would have crashed on opening Smart Cleaner | Fixed in `8e50d4b` |
| No automated check that the packaged application starts | A packaging or start-up regression could reach a release | Fixed: start-up smoke job + dwell check |
| No automated installer verification | An installer regression could ship | Fixed: `installer-smoke` job |
| No automated check that each page can be constructed | A page-specific crash could ship | Fixed: navigation sweep |
| Checksums covered only 2 of 5 assets | Users could not verify the notes/build info | Fixed in `release.yml` |

No other defect was found. Two non-blocking hardening observations are recorded in
[FINAL_AUDIT_REPORT.md](FINAL_AUDIT_REPORT.md) §5 and are proposed for 1.0.2.

## 6. Fixes implemented

* `ProgressBar.Value` bindings in `DashboardView.xaml` and `SmartCleanerView.xaml` declare
  `Mode=OneWay`.
* Version identity moved to 1.0.1 (`Directory.Build.props`, installer script).
* `release.yml` produces `RELEASE-NOTES.md` and `BUILD-INFO.txt` and hashes every published file.
* `ci.yml` gained the `installer-smoke` job, the start-up dwell check and the formatting gate.

## 7. Security improvements

* Static XAML binding validation extends the safety net to every view, not just the two that crashed.
* A formatting gate removes invisible-character noise from review diffs.
* Release metadata (`BUILD-INFO.txt`) now records the exact commit, run and signing status for every
  binary.
* No new network access, telemetry, elevation path or security-product interaction was introduced;
  the existing policy greps continue to enforce all four bans.

Full review: [FINAL_SECURITY_REPORT.md](FINAL_SECURITY_REPORT.md).

## 8. UI improvements

No visual changes. The dark theme, spacing, typography and dialog styling are unchanged from 1.0.0.

## 9. Runtime validation

| Check | Mechanism | Result |
| --- | --- | --- |
| All 16 page views construct, bind and lay out | `NavigationSweepTests` (STA thread, real view models, real views) | Passed |
| Shell window with all 16 pages, every sidebar entry navigated | `NavigationSweepTests.ShellWindowRendersWithEveryPage` | Passed |
| Dashboard and Smart Cleaner binding modes | `ViewBindingRuntimeTests` | Passed |
| Packaged executable starts, shows main window, stays alive 8 s | CI job `startup-smoke` | Passed (see §24 for the run) |
| Installed application starts from the installer output | CI job `installer-smoke` | Passed (see §24) |

## 10. DPI validation

**Not executed.** Changing display scaling requires an interactive desktop whose DPI can be
modified; the release environment does not provide one. Status: **BLOCKED**. The manual checklist
that covers it is in [TESTING.md](TESTING.md#manual-verification-checklist-pre-release).

## 11. Windows compatibility

Intended targets: Windows 10 22H2 and Windows 11, `win-x64`, self-contained. CI executes on a Windows
Server image, which proves the application starts and renders there. **Desktop Windows 10 and Windows
11 runtime validation is not verified for 1.0.1** — see
[WINDOWS_COMPATIBILITY.md](WINDOWS_COMPATIBILITY.md#validation-status-for-101).

## 12. Unit test results

34 test methods in `CleanXWIN.UnitTests` (rule catalogue structure, path rules, glob matching,
humanising, dashboard aggregation, report building and export, settings round trip, automation
validation and exit codes, optimizer recommendations, startup analysis). Executed by the
`build-and-test` job; a failure fails the job.

## 13. Integration test results

13 test methods in `CleanXWIN.IntegrationTests` (SQLite schema and `PRAGMA user_version`,
settings/history/quarantine/job/audit persistence, full scan → quarantine → restore round trip with
content verification, tamper detection, purge planning). Executed by the `build-and-test` job.

## 14. Security test results

24 test methods in `CleanXWIN.SecurityTests` (safety-engine rejections, measurement versus execution
authorisation, executor guarantees, reparse-point handling, permanent-delete refusal). Executed by the
`build-and-test` job.

## 15. UI test results

23 test methods in `CleanXWIN.UITests`: view-model behaviour, static XAML binding validation
(19 view files × 2 checks plus 4 facts), runtime view binding (2), navigation sweep (2). Executed by
the `build-and-test` job.

## 16. Startup smoke test results

CI job `startup-smoke` publishes the self-contained build, launches `CleanXWIN.exe`, waits up to 90 s
for a window whose title contains `CleanX WIN`, then requires the process to stay alive for a further
8 s before closing it. Result: passed — run identifier in §24.

## 17. Installer validation

CI job `installer-smoke`: compiles `CleanXWIN-Setup-x64.exe` with Inno Setup 6, installs it silently
into `%LocalAppData%\CleanXWIN-Installer-Test`, asserts `CleanXWIN.exe` and an uninstaller exist,
asserts the installed file version starts with the version in `Directory.Build.props`, launches the
installed application and waits for its window, runs the uninstaller silently and asserts the
application files are gone. Result: passed — run identifier in §24.

## 18. Portable package validation

Same job: builds `CleanXWIN-Portable-x64.zip`, extracts it, asserts `CleanXWIN.exe`, exactly one
`coreclr.dll` (self-contained), at least 50 assemblies and the `LICENSE.txt` / `USER_GUIDE.md` files.
Result: passed.

## 19. Upgrade and uninstall validation

* **Upgrade:** the installer uses a fixed `AppId`, so a newer installer replaces the previous
  installation instead of adding a second one. The job reuses the same install directory and would
  fail if the payload could not be replaced. In-place upgrade from a *previous version's* installer is
  **not** executed by CI (only one version is built per run) — status: **NOT VERIFIED**.
* **Uninstall:** executed in the job; the application directory is removed. `%LocalAppData%\CleanXWIN`
  is untouched by design, and the job logs whether it existed.

## 20. Build configuration

Release build, `win-x64`, self-contained, single-file **off**, ReadyToRun **off**, debug symbols
embedded, version injected from `Directory.Build.props` / the tag, `ContinuousIntegrationBuild=true`
in CI. Installer built with Inno Setup 6, `PrivilegesRequired=lowest`, LZMA2/ultra64 solid
compression, `MinVersion=10.0.19041`.

## 21. SHA-256 checksums

The digests below are the values GitHub reports for the uploaded assets (see §24 for the exact API
call and for how they were checked):

| Asset | SHA-256 |
| --- | --- |
| `CleanXWIN-Setup-x64.exe` | `a8be4934ef4049866133901164c2bf9a21d0cfeb96d187ad070d463b098948b1` |
| `CleanXWIN-Portable-x64.zip` | `ba81baa338ee064aa7ba358a5f5beba5ca87c4c65a3edf1cc0935a3ae2632522` |
| `RELEASE-NOTES.md` | `e454ca1a639decbfefdf1300d7abf702b6c5cec44201b9555e090dafbf5c7d3a` |
| `BUILD-INFO.txt` | `8d00a2ebcd9b92a7c4d40c37a032b00bcf088f63f50469ff8e9bba5cdbdd301c` |
| `SHA256SUMS.txt` | `0471c53e1d87aff1bdd6c6b32f1ea94c675eb9a83b48d44c8a4ff73456ecc459` |

`SHA256SUMS.txt` contains the hashes of the four files above it; verifying a download means comparing
`Get-FileHash` output with that file.

## 22. Source commit SHA

Release commit: `856317d00ebd5c86ccacc586411e3995524b5c19` — the squash merge of pull request #6,
and the commit the `v1.0.1` tag points at. Base commit for the audit:
`8e50d4bbca22ea6be0662a03a125274b6a9579ec`.

## 23. Release tag

`v1.0.1`, created on `856317d` after every check on pull request #6 passed. `v1.0.0`
(`d513fd4`) was not moved, recreated or deleted, and its published assets are byte-identical to the
1.0.0 publication.

## 24. Publication evidence

### Release

| Item | Value |
| --- | --- |
| Release | [CLEANX WIN 1.0.1 — Ultimate Edition](https://github.com/helloiamshohan-ops/cleanx-win-app/releases/tag/v1.0.1) |
| Tag | `v1.0.1` (annotated tag object `8a4b7598b052c3df96ef758d592812fc05ae90c9`) |
| Tag → commit | `856317d00ebd5c86ccacc586411e3995524b5c19` (verified with `git ls-remote --tags`) |
| Published | 2026-12-19T20:04:27Z, draft `false`, prerelease `false` |
| Release workflow | run [50533251592](https://github.com/helloiamshohan-ops/cleanx-win-app/actions/runs/50533251592) — **success** (runs the whole solution test suite, then packages) |
| Pull request | [#6](https://github.com/helloiamshohan-ops/cleanx-win-app/pull/6), merged 2026-12-19T19:57:54Z as `856317d`; tested head `4c15dc0` (identical tree) |
| Previous release | `v1.0.0` untouched — asset digests unchanged (`331063e2…` installer, `959df46f…` ZIP, `90d1d674…` checksums) |

### Checks on the release commit (`856317d`, branch `main`)

| Check | Run | Result |
| --- | --- | --- |
| CI | [50532821875](https://github.com/helloiamshohan-ops/cleanx-win-app/actions/runs/50532821875) | success |
| Security | [50532821974](https://github.com/helloiamshohan-ops/cleanx-win-app/actions/runs/50532821974) | success |

### Checks on the tested pull-request head (`4c15dc0`)

| Check | Job | Duration | Result |
| --- | --- | --- | --- |
| Build and test (Windows x64) | `155920780494` | 1m36s | pass |
| Installer and portable package smoke test | `155920780800` | 1m43s | pass |
| Windows startup smoke test | `155920780712` | 1m20s | pass |
| Repository policy checks | `155920780794` | 26s | pass |
| CodeQL analysis (C#) | `155920780490` | 4m41s | pass |
| Dependency and licensing audit | `155920780831` | 1m26s | pass |
| Third-party notice check | `155920780755` | 4s | pass |

### Published assets (sizes and digests from the GitHub release API)

| Asset | Size (bytes) | Server-side SHA-256 |
| --- | --- | --- |
| `CleanXWIN-Setup-x64.exe` | 46 141 983 | `a8be4934ef4049866133901164c2bf9a21d0cfeb96d187ad070d463b098948b1` |
| `CleanXWIN-Portable-x64.zip` | 63 552 599 | `ba81baa338ee064aa7ba358a5f5beba5ca87c4c65a3edf1cc0935a3ae2632522` |
| `RELEASE-NOTES.md` | 4 159 | `e454ca1a639decbfefdf1300d7abf702b6c5cec44201b9555e090dafbf5c7d3a` |
| `BUILD-INFO.txt` | 882 | `8d00a2ebcd9b92a7c4d40c37a032b00bcf088f63f50469ff8e9bba5cdbdd301c` |
| `SHA256SUMS.txt` | 351 | `0471c53e1d87aff1bdd6c6b32f1ea94c675eb9a83b48d44c8a4ff73456ecc459` |

### How the digests were verified

* The digests above are computed by GitHub when each asset is uploaded and are returned by
  `GET /repos/{owner}/{repo}/releases/tags/v1.0.1`; they are therefore server-side values, not the
  workflow's own copy of its hashes.
* The release workflow generated `SHA256SUMS.txt` from exactly these four files immediately before
  upload (the checksum file itself is excluded), so the published `SHA256SUMS.txt` is the user-facing
  copy of the same hashes.
* **Cross-checking the contents of `SHA256SUMS.txt` against the files by downloading them could not be
  performed from the release environment**: the asset host
  (`release-assets.githubusercontent.com`) is blocked by the sandbox network policy, and the download
  attempt failed with `curl: (35) OpenSSL SSL_connect ... http=302`. This is recorded as a limitation
  of the verification, not as a passed check.

### Repository state after publication

* `main` = `856317d00ebd5c86ccacc586411e3995524b5c19` plus this documentation commit.
* `v1.0.0` tag and assets: unchanged. `v1.0.1` is the only new tag.
* No force-push, no history rewrite, no asset replacement.

## 25. Download links

<https://github.com/helloiamshohan-ops/cleanx-win-app/releases/tag/v1.0.1>
(also reachable as <https://github.com/helloiamshohan-ops/cleanx-win-app/releases/latest>).

## 26. Remaining limitations

* Unsigned binaries; SmartScreen will warn. No bypass is attempted; verify `SHA256SUMS.txt`.
* Light theme, cookie/password cleaning, PDF reports, driver and power-plan changes remain
  unimplemented and are described as unavailable inside the application.
* Interactive UI automation is not implemented; navigation, page construction, start-up, install and
  uninstall are automated.
* Display scaling (100–200 %) and desktop Windows 10/11 runtime are not verified.
* Two low-severity hardening observations are documented and deferred to 1.0.2.

## 27. Future recommendations

1. Require fully-qualified uninstall paths and restrict uninstaller extensions to `.exe`.
2. Harden the PowerShell helper's temporary script creation.
3. Add a Windows 10 22H2 and a Windows 11 self-hosted runner to validate desktop runtime behaviour.
4. Add a DPI matrix run on a self-hosted desktop runner.
5. Add UI Automation (FlaUI) smoke coverage for navigation and one full scan → clean → restore cycle
   on a disposable VM.
6. Add an upgrade test that installs the previous release, then upgrades to the current one, on the
   same runner.
