# Testing

## How to run

```powershell
dotnet test CleanXWIN.slnx -c Release
```

Single project with detail:

```powershell
dotnet test tests/CleanXWIN.SecurityTests/CleanXWIN.SecurityTests.csproj -c Release --logger "console;verbosity=detailed"
```

In CI each project runs separately and publishes TRX results as artifacts (`test-results`).

## Layout

| Project | Focus | Test methods |
| --- | --- | --- |
| `CleanXWIN.UnitTests` | Path rules, glob matching, humanising, rule catalogue validation, dashboard aggregation, report building/export, settings, automation validation and exit codes, optimizer recommendations, startup analysis | 34 |
| `CleanXWIN.SecurityTests` | Safety engine rejections, measurement-versus-execution authorisation, executor guarantees, reparse-point handling, permanent-delete refusal | 24 |
| `CleanXWIN.IntegrationTests` | SQLite schema, settings/history/quarantine/job/audit persistence, full scan → quarantine → restore pipeline, tamper detection, purge planning | 13 |
| `CleanXWIN.UITests` | Shell navigation and page activation, toast suppression, settings and reports view models, guarded error handling | 13 |

Theory methods expand into several cases, so the reported test count is higher than the method count.

## Isolation rules

* Every test that touches the file system creates a unique directory under `Path.GetTempPath()`
  (`cleanxwin-*`) and deletes it in `Dispose`.
* No test reads or writes a real cleanup location (`%TEMP%` contents, Windows folders, browser
  profiles, the registry).
* Platform access goes through `TestPlatformInfo`, so known folders and elevation are controlled by
  the test.
* Settings, history and quarantine stores are either in-memory fakes or a throw-away SQLite
  database in the temp directory.
* Symlink tests create the link inside the temp directory and return early if link creation is not
  permitted in the environment (it requires developer mode or elevation). They never fail silently
  in a way that hides a regression: the enumeration guard has its own assertion.

## What the security tests prove

* A relative path, a traversal path, a path outside the rule, a protected path
  (`System32`, `Program Files`, user profile, `AppData\Roaming`) and a whitelist match are all
  rejected.
* Extension allow-lists are enforced, executable content is refused unless explicitly allowed, and
  the minimum-age rule blocks fresh files.
* Directories are never validated as cleanable.
* Reparse points are rejected both when targeted directly and when they appear during enumeration.
* `CleanupExecutor` throws when a plan is not user-authorised or when `PermanentDelete` is
  requested, blocks items whose rule is unknown, and blocks files that fail re-validation at
  execution time.
* Plans only contain eligible items; categories with a risky safety level produce no items.

## What the integration tests prove

* Schema version is 1, `integrity_check` passes, and `VACUUM INTO` produces a readable copy.
* Settings, scan history, cleanup history, quarantine records, jobs, audit entries and report
  records survive a round trip.
* Lifetime recovered bytes only count quarantined/deleted operations.
* A synthetic temp tree is scanned, quarantined through SQLite-backed stores, and restored with
  identical content; the fresh file and the non-matching extension are left untouched.
* Tampering with a quarantined file makes restore fail and leaves the original path empty.
* Purge planning lists only expired items.
* The audit trail records quarantine and restore entries.

## What is not covered

* Real UI rendering (WPF windows, keyboard focus, DPI scaling, theming) — no UI automation is used;
  view models are tested head-less instead.
* Real quarantine of user files outside the temp directory.
* Real elevation flows (UAC prompt) and real Windows Update / Defender state transitions.
* Real scheduled-task creation (the scheduler is exercised manually, not in CI).
* Long-running scans over a real disk.

These are manual checks, listed in [TROUBLESHOOTING.md](TROUBLESHOOTING.md#manual-verification-checklist)
and performed against a virtual machine before a release.

## Manual verification checklist (pre-release)

1. Install the produced `CleanXWIN-Setup-x64.exe` on a clean Windows 11 VM; confirm no UAC prompt
   and that the Start menu entry launches the app.
2. Run Smart Scan on a machine with real temp data; compare the reported bytes with
   `Get-ChildItem` for one category.
3. Clean one small category; confirm the files are gone from their original location and present
   under `%LocalAppData%\CleanXWIN\quarantine`.
4. Restore one file from Backup & Recovery; confirm content and timestamp.
5. Tamper with a quarantined file manually; confirm restore is refused with a hash message.
6. Create an automation job, confirm it appears in Task Scheduler under `CleanXWIN`, run
   `CleanXWIN.exe --automation-run <id>` and check the exit code.
7. Export a CSV and an HTML report; open both.
8. Verify no outbound connections with Resource Monitor while the app is open.
9. Uninstall; confirm program files are removed and `%LocalAppData%\CleanXWIN` remains.

## Conventions for new tests

* One behaviour per test, named after the behaviour (`RestoreFailsWhenQuarantinedContentWasTampered`).
* No test order dependencies, no shared mutable statics.
* Assert on measured values, not on log text, unless the message is the contract.
* Never disable or skip a failing test to get a green build; fix the code or the test.
