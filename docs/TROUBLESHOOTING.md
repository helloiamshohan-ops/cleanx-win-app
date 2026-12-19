# Troubleshooting

## Start-up and installation

**SmartScreen blocks the installer**
Unsigned build. Verify the SHA-256 checksum against `SHA256SUMS.txt`, then *More info → Run anyway*.
There is no way to make this warning disappear without a code-signing certificate, and CLEANX WIN
does not pretend otherwise.

**Antivirus quarantines the portable ZIP**
Heuristic flags on unsigned self-contained .NET binaries are common. Restore the file only if the
hash matches the release. Do not add a permanent exclusion unless you have reviewed the build.

**The window is blank or the app crashes on start**
Open `%LocalAppData%\CleanXWIN\logs\` (if logging was enabled) or run from a terminal to see the
exception. Most often a corrupt `cleanxwin.db`: rename it and restart — a fresh database is created
with schema version 1. History is lost; quarantine files stay restorable manually.

**"Another instance is running" behaviour**
CLEANX WIN does not enforce single-instance. Two instances share the SQLite database, which is safe
(WAL) but can interleave cleanups. Prefer one window.

## Scanning

**A category reports 0 bytes**
Usually correct: the folder is empty, already cleaned, or every candidate failed the age/extension
check. The status detail of the category says which. Note that `%TEMP%` files newer than the rule's
minimum age are skipped on purpose.

**Files are being skipped**
The status column shows the reason (`TooNew`, `PatternNotAllowed`, `ProtectedPath`, `ReparsePoint`,
`Locked`, `Excluded`). This is the safety engine working, not a bug.

**Scan is slow**
The scan reads directory metadata only. Slow scans are typical on network drives, on drives with
many small files, or when a security product scans every access. Cancel and narrow the selection.

**Scan jumps to 100% and shows nothing**
Check the error banner on the page and `%LocalAppData%\CleanXWIN\cleanxwin.db` (`scan_sessions`
table). An empty category list means the request selected categories that do not exist — check
`ScanRequest.CategoryIds` if you drive the app programmatically.

## Cleaning

**"Nothing was cleaned" message**
Every item was blocked at execution time. Common causes: the file vanished between preview and
execution, it became locked, or it moved outside the rule location. Run a new scan.

**Cleaning fails with access denied**
Some files are held by a running process. Close the owning application and rescan. CLEANX WIN never
forces file handles closed; blocking progress is preferable to corrupting an application.

**Quarantine grows large**
Lower the retention period in Settings and use *Backup & Recovery → Delete expired*. Review the
plan shown in the confirmation dialog first.

**I cleaned something I need**
Open *Backup & Recovery*, select the item, restore it. The original path is recreated. If the
restore refuses with a hash mismatch, the stored copy changed after quarantine — do not force it.

## Registry

**Backup fails**
The entered key must exist and be exportable with your current rights. Hives under
`HKLM\SECURITY` / `HKLM\SAM` are refused by design.

**Restore fails**
The file header or SHA-256 check failed, or the `.reg` file was moved. Re-export and try again.
Restoring requires the same elevation level as the original export.

## Startup Manager

**An entry cannot be disabled**
Security-vendor entries are marked `CanToggle = false`. CLEANX WIN will not disable your antivirus
starter.

**A disabled entry does not come back**
Use *Enable* on the same row; the original value is stored in `startup-backups.json`. If the app was
reinstalled, that file still exists under `%LocalAppData%\CleanXWIN`.

## Automation

**Task does not run**
Check `Task Scheduler → Task Scheduler Library → CleanXWIN`. The task runs `CleanXWIN.exe
--automation-run <jobId>`. Common causes: the job is paused, its time is in the past for today, or
the exe was moved after the task was created (recreate the job).

**Exit code 2**
Unknown job id, paused job, or a job that fails validation (missing approved categories, malformed
time). Validation messages are shown in the app before saving.

**Task runs but nothing is cleaned**
Automated runs are quarantine-only and limited to approved categories. Categories not in the job's
allow-list are skipped. Check the audit log and the job history.

## Reports

**Export button does nothing**
No folder was selected in the picker. Choose a writable folder (not a protected location).

**Report is empty**
There is no history yet, or the selected report kind has no matching session. Run a scan or a
cleanup first.

## System tools

**"Cancelled at the Windows prompt"**
You dismissed the UAC dialog. The operation did not run and is not reported as successful. Press the
button again and accept the prompt.

**`sfc` or `DISM` reports errors**
Those are Windows repair findings, surfaced verbatim. CLEANX WIN does not repair system files.

## Database

**Integrity check fails**
Create a snapshot from Settings (this uses `VACUUM INTO`) and keep it, then rename the database and
restart. Restore history later by copying the snapshot back.

**History disappeared after an upgrade**
Check `schema_version`. Forward-only migrations mean an older build cannot read a newer database;
reinstall the newer build.

## Logs and support

1. Settings → enable *Write local diagnostics logs*.
2. Reproduce the problem.
3. Collect `%LocalAppData%\CleanXWIN\logs\` (and a diagnostic bundle from System Tools if relevant).
4. Open an issue with: version, Windows build, the page, the exact message and the reproduction
   steps. Review logs before posting — they contain local file paths.

## Manual verification checklist

See [TESTING.md](TESTING.md#manual-verification-checklist-pre-release) — the same checklist is used
to validate a release candidate on a clean virtual machine.
