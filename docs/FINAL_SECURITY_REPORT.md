# CLEANX WIN 1.0.1 — security report

This report records the security review performed for the 1.0.1 release. It states what was
executed, by which mechanism, and what remains unverified. Nothing here is asserted without an
artefact behind it.

## 1. Automated gates

| Gate | Mechanism | Result |
| --- | --- | --- |
| CodeQL static analysis (C#, `security-extended` queries) | `.github/workflows/security.yml` job `CodeQL analysis (C#)` | Passed on `8e50d4b` and on the 1.0.1 release branch |
| NuGet vulnerability and deprecation audit | `security.yml` job `dependency-audit`, `dotnet list package --vulnerable --include-transitive` | Passed — no known vulnerable package |
| Package licence coverage | `security.yml` `dependency-audit`, every package must be listed in `docs/DEPENDENCIES.md` | Passed |
| Third-party notices | `security.yml` job `licence-notes` (`THIRD_PARTY_NOTICES.md` present and non-trivial) | Passed |
| Outbound network / analytics ban | `ci.yml` policy job greps `src/` for `HttpClient`, `WebClient`, `System.Net.Sockets`, `google-analytics`, `applicationinsights`, `segment.io`, `mixpanel` | Passed |
| Security-product tampering ban | `ci.yml` policy job greps `src/` for `MpPreference`, `DisableAntiSpyware`, `Set-MpPreference`, `Add-MpPreference`, `ExclusionPath` | Passed |
| Elevation ban at start-up | `ci.yml` policy job requires `asInvoker` and rejects `requireAdministrator` in `app.manifest` | Passed |
| Progress-bar binding safety | `ci.yml` policy grep plus `XamlBindingValidationTests` | Passed |
| Formatting hygiene (BOM/CRLF/tabs/trailing whitespace) | `ci.yml` policy job | Passed |
| Cleanup safety invariants | `CleanXWIN.SecurityTests` (24 test methods) | Passed |
| End-to-end quarantine/restore/tamper pipeline | `CleanXWIN.IntegrationTests` | Passed |

Evidence for each gate is the corresponding job in the CI and Security workflow runs of the release
commit; the runs are linked from the release report.

## 2. Dependency inventory

Centrally pinned in `Directory.Packages.props`; every entry is documented with its licence in
`docs/DEPENDENCIES.md`.

| Package | Version | Role | Licence |
| --- | --- | --- | --- |
| Microsoft.Extensions.DependencyInjection | 10.0.0 | Composition root | MIT |
| CommunityToolkit.Mvvm | 8.4.0 | MVVM primitives | MIT |
| Serilog | 4.2.0 | Local file logging | Apache-2.0 |
| Serilog.Sinks.File | 6.0.0 | File sink | Apache-2.0 |
| Microsoft.Data.Sqlite | 10.0.0 | Local database | MIT |
| SQLitePCLRaw.lib.e_sqlite3 | 3.50.3 | Native SQLite (pinned to move off a flagged build) | Apache-2.0 |
| Microsoft.NET.Test.Sdk | 17.12.0 | Test host | MIT |
| xunit | 2.9.2 | Test framework | Apache-2.0 |
| xunit.runner.visualstudio | 2.8.2 | Test adapter | Apache-2.0 |
| coverlet.collector | 6.0.2 | Coverage collection | MIT |

No package has an unresolved advisory affecting the shipped functionality. No package performs
network access.

## 3. Privilege model

* `app.manifest` requests `asInvoker`; the process never asks for administrator rights at start-up.
* Only the explicit system tools (`sfc`, `DISM`, `chkdsk`, `powercfg`) can request elevation, and the
  application treats a declined UAC prompt as a normal outcome (`ERROR_CANCELLED` → message, no
  retry loop).
* No service, driver, scheduled-task service account or kernel component is installed. Automation
  tasks run as the current user.
* The per-user Inno Setup installer (`PrivilegesRequired=lowest`) installs under
  `%LocalAppData%\Programs` and never writes to machine-wide locations.

## 4. Destructive-path controls

* Cleanup is rule-driven only. A rule declares the location templates, include patterns, extension
  allow-list, minimum age and safety level; nothing in the executor deletes a path that a rule did
  not declare.
* `CleanupExecutor.ExecuteAsync` refuses to run without `UserAuthorized`, refuses `PermanentDelete`
  without an explicit purge confirmation, re-validates every individual path immediately before the
  move (the scan may be minutes old), and treats a file that still exists after the move as a
  failure.
* `DefaultPathSafetyValidator` rejects relative paths, traversal segments, paths outside the rule's
  own roots, protected Windows locations, reparse points, whitelist matches, extension violations,
  executable content, fresh files and locked files.
* Recovered bytes are computed only from verified `Quarantined`/`Deleted` results.
* The scanner runs with a read-only measurement context, so it can never mutate anything even when
  the user has not authorised a cleanup.

## 5. Data handling

* All state is local: `%LocalAppData%\CleanXWIN` (SQLite database, quarantine, logs). Nothing is
  transmitted; there is no HTTP client in the source tree (enforced by CI).
* No credentials, cookies, tokens, autofill data or payment data are collected. Browser credential
  stores are out of scope by rule definition, and a unit test asserts that the privacy catalogue
  never offers them as implemented.
* Logs are opt-in (Settings → *Write local diagnostics logs*), local, and contain operation
  metadata, not file contents.
* Uninstall keeps `%LocalAppData%\CleanXWIN` (history, quarantine) by policy; the installer and the
  uninstaller never touch it.

## 6. Supply chain and distribution

* Release binaries are **unsigned**; there is no Authenticode certificate. This is disclosed in the
  README, in the release notes, in `BUILD-INFO.txt` and on the About page. No SmartScreen bypass is
  attempted or suggested.
* Every release publishes `SHA256SUMS.txt` covering all five assets, plus `BUILD-INFO.txt` with the
  exact source commit and the workflow run that produced it.
* Workflows use least privilege (`contents: read` for CI, `contents: write` only for the release job,
  `security-events: write` only for CodeQL) and never run privileged actions on pull-request data.
* No signing key, token or secret is stored in the repository.

## 7. Findings

| Severity | Finding | Status |
| --- | --- | --- |
| — | No critical or high-severity issue was identified in the source, dependencies or workflow configuration | — |
| Low (documented) | `UninstallService.BuildCommand` accepts a relative uninstall command path | Open, documented in `docs/FINAL_AUDIT_REPORT.md` §5; narrow theoretical risk |
| Low (documented) | `PowerShellHelper` writes its script to a random GUID file in `%TEMP%` and deletes it afterwards | Open, documented; scripts are compiled constants, never user input |
| Info | Release artifacts are unsigned | By design, disclosed |

## 8. Not verified

* Interactive UI automation and desktop DPI behaviour (no controllable desktop in the release
  environment).
* Windows 10 22H2 and Windows 11 desktop runtime behaviour (CI runs on a Windows Server image).
* Runtime behaviour against live user data outside the temp-directory integration tests.

These are stated as unverified rather than assumed safe. The manual checklist that covers them for a
human reviewer is in `docs/TESTING.md`.
