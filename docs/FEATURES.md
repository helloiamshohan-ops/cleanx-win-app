# Features

Everything below runs locally against real Windows APIs. If a capability is missing, it is listed
in [Limitations](#limitations) rather than simulated.

## Dashboard

* Health score (0–100) computed from: free space ratio on the system drive, memory load, whether a
  scan has ever been recorded, and whether a cleanup has been recorded. Every input is measured.
* Storage and memory readouts with real byte counts from `SystemSnapshot`.
* Last scan / last cleanup / lifetime recovered bytes, quarantined item count and size.
* Highlights list: disk warnings, memory warnings, Defender service state, Windows Update service
  state, pending reboot, long uptime — each with a measured detail string.
* Recent cleanups table from SQLite history.

## Smart Scan

* Scan by category set or by selection (`ScanRequest.CategoryIds`), with a live progress report
  (`ScanProgress` with category, current path, processed item count).
* Cancellable at any point; a cancelled scan is recorded as cancelled, not as empty.
* Per-category result: files found, files skipped (with the reason), bytes, status and status detail.
* Skipped items are counted, never hidden: unreadable directories, blocked paths and age rules all
  appear in the numbers.

## Smart Cleaner

* Category list with selectable rows, safety level and measured size per category.
* Detail grid for the selected category (path, size, last write).
* Select-all / select-none, rescan and review-from-scan.
* Confirmation dialog states the category count, byte total and the quarantine destination before
  anything happens.

## Deep Cleaner

* Four analyses, chosen explicitly:
  * **Large files** — above a size threshold, inside the folder you pick.
  * **Duplicate files** — grouped by size first, then confirmed with SHA-256.
  * **Empty folders** — directories with no files below them.
  * **Stale items** — files not modified for N days.
* Duplicate groups show the hash, the member paths and the potential saving.
* **There is no delete action on this page.** Findings are informational; removal happens only
  through the cleaner pipeline with explicit authorisation.

## Registry Manager

* Read-only findings for empty/uninstall leftovers and orphaned file associations, each with key
  path, reason and severity.
* Backup: `reg export` of an explicitly entered key into
  `%LocalAppData%\CleanXWIN\registry-backups\`, indexed in `index.json` with a SHA-256.
* Restore: re-verifies the file header and hash **before** `reg import`.
* Protected-key deny-list: `HKLM\SYSTEM`, `HKLM\SECURITY`, `HKLM\SAM`, Defender, Windows Update,
  services and policy roots are never written, even when a rule matches.

## Privacy Cleaner

| Category | Mechanism |
| --- | --- |
| Recent items | Deletes `Recent\*.lnk` through the quarantine pipeline |
| Jump lists | Deletes `AutomaticDestinations` / `CustomDestinations` entries through quarantine |
| Run dialog history | Removes `HKCU\...\Explorer\RunMRU` values after a backup |
| Clipboard | `OpenClipboard` / `EmptyClipboard` / `CloseClipboard` |
| DNS cache | `ipconfig /flushdns` |

Unavailable on purpose (shown as such in the UI): saved credentials, activity history, browser
cookies, passwords, tokens, autofill and payment data.

## Uninstaller

* Inventory from `Uninstall` keys (64-bit and 32-bit views) with name, publisher, version, install
  date, estimated size and source.
* Search filter and a system-components toggle.
* Uninstall launches `msiexec /x {GUID}` for MSI products, or an existing local uninstaller
  executable. Remote paths, script hosts and missing files are refused.
* Optional silent switch.
* Leftover analysis returns candidate folders and registry keys with an explanation, all
  `IsSelectedByDefault = false`.

## Startup Manager

* Inventory of `Run`/`RunOnce` keys (HKCU, HKLM, both registry views), startup folders and
  scheduled tasks.
* Missing targets, duplicate commands and security-vendor entries are flagged; security vendors are
  marked `CanToggle = false`.
* Enable/disable moves the entry into `startup-backups.json` and restores it exactly; no entry is
  deleted.

## Disk Analyzer

* Breadth-first folder measurement with a depth limit and cancellation.
* Treemap of the largest folders, largest files table and a per-extension breakdown.
* Read-only. There is no delete button anywhere on this page.

## System Optimizer

* Diagnostics table (memory, disk, power plan, background apps, Windows Update service, network)
  with an explanation per row.
* Recommendation list with severity, rationale, side effects and how to reverse each suggestion.
* The only in-app change: **Storage Sense** on/off, applied to
  `HKCU\...\StorageSense\Parameters\StoragePolicy` after a registry backup.
* The memory-boost myth is refused in copy: the page explains why "freeing RAM" is not a thing.

## System Tools

Fixed, auditable catalogue (`SystemToolDefinition` per tool):

| Id | Command | Elevation |
| --- | --- | --- |
| `dns-flush` | `ipconfig /flushdns` | no |
| `ipconfig` | `ipconfig /all` | no |
| `sfc-scan` | `sfc /verifyonly` | yes |
| `dism-health` | `DISM /Online /Cleanup-Image /CheckHealth` | yes |
| `chkdsk` | `chkdsk C: /scan` (read-only) | yes |
| `systeminfo` | `systeminfo` | no |
| `powercfg` | `powercfg /energy` | yes |

Elevated tools ask for confirmation first and then launch elevated through a separate process; a
cancelled UAC prompt is reported as "cancelled at the Windows prompt", never as success.
Additional read-only views: services, scheduled tasks, drivers, network adapters and the 20 most
recent error events. The diagnostic bundle exporter writes a text/JSON report to a folder you pick.

## Automation

* Jobs stored in SQLite and materialised as Windows scheduled tasks in the `CleanXWIN` folder:
  `schtasks /Create … /RL LIMITED /F` with `--automation-run <jobId>`.
* Triggers: daily, weekly (with day of week), monthly (1–28) and custom interval in hours.
* Validation refuses empty names, malformed `HH:mm`, cleanup jobs without approved categories,
  out-of-range days and absurd intervals.
* Automated runs are quarantine-only and fail closed: an unapproved category is skipped, not
  cleaned. Startup entries are marked `IsAutomated`.

## Backup & Recovery

* Quarantine sessions with item count, size and timestamp.
* Item grid with original path, size, state and quarantine date.
* Restore verifies SHA-256 first; a tampered file is refused with an explicit message.
* Purge-expired shows the plan (count, bytes) before deletion and only targets items past the
  retention window.
* Database snapshot action (`VACUUM INTO`) plus integrity check.

## Reports

* Cleanup report built from stored history: recovered, failed and skipped bytes, plus per-category
  breakdown.
* Scan report: per-category measured size and file counts.
* Export to CSV or HTML into the folder you choose; exported reports are registered in the database
  and listed on the page.

## Settings

* Notifications, confirm-before-cleanup, quarantine-over-delete, include-caution-categories and
  diagnostic logging.
* Quarantine retention (days), max items per category, large-file threshold.
* Whitelist entries (added and removed here, enforced by the safety engine).
* Database health check and snapshot creation.

## About

* Version, build configuration, runtime and data directory.
* Signing disclosure and licence.
* Third-party component list.

## Cross-cutting behaviour

* **Local only.** No network calls exist in the codebase.
* **Auditable.** Every destructive action writes an audit entry with action, outcome, bytes and
  detail; the audit table is readable from the Reports page and SQLite.
* **Honest numbers.** Recovered bytes count only verified quarantine outcomes.
* **Cancellable.** Scanning, analysing and cleaning all honour `CancellationToken`.

## Limitations

* Light theme not implemented (dark only).
* Cookies, passwords, credentials and browser-session cleaning not implemented.
* No PDF report export, no email/share integration.
* No driver installation, no Windows Update management, no Defender configuration.
* Deep Cleaner does not delete duplicates for you, by design.
* Registry "optimisation" beyond informational findings is out of scope, by design.
