# Privacy

CLEANX WIN is an offline desktop application. It does not have a server, an account, a licence
check, a telemetry pipeline or a crash reporter, because none of those exist in the code.

## What never happens

* No usage analytics, event tracking, session recording or A/B experiments.
* No automatic update check, no "phone home" on start, no licence validation call.
* No crash or diagnostic upload. Logs and bundles stay on disk until you delete them.
* No advertising, sponsored offers, bundled installers or affiliate links.
* No upload of file names, paths, hashes or sizes anywhere.
* No clipboard reading. The privacy module only *clears* the clipboard on request.
* No browser profile scraping beyond the cache directories named by cleaner rules.

The security workflow greps the source tree for telemetry keywords and fails the build if any
appear.

## What is stored locally

All paths are under `%LocalAppData%\CleanXWIN`:

| Path | Contents | Retention |
| --- | --- | --- |
| `cleanxwin.db` | Schema version, settings JSON, scan sessions and items, cleanup sessions and results, quarantine metadata, automation jobs, audit log, report records | Until you delete it |
| `quarantine\<date>\<session>\<id>\<file>` | The actual quarantined files | Until retention expires and you purge |
| `registry-backups\*.reg` + `index.json` | Registry exports and their SHA-256 | Until you delete them |
| `startup-backups.json` | Disabled startup entries (so they can be restored) | Until you delete it |
| `logs\` | Optional local diagnostic log (Serilog rolling file) | Until you delete it |
| `backups\` | Database snapshots created from Settings | Until you delete them |
| `reports\` | CSV/HTML reports you explicitly exported | Until you delete them |

Item-level tables are capped at 20 000 rows per session so history cannot grow unbounded.

## What is collected about the machine

Read-only system facts are collected into memory to render the Dashboard, Optimizer and System
Tools pages: OS version and build, machine name, CPU model and core count, installed memory,
disk capacities, service states, adapter names, scheduled task names, recent error event messages.

None of it is transmitted. It is written to the database only where a feature needs history (scan
and cleanup summaries, audit entries). The diagnostic bundle exporter writes a file **only** when
you press the button, and only to the folder you choose.

## Your controls

* **Delete everything:** close the app and remove `%LocalAppData%\CleanXWIN`. Nothing is left
  behind except the program files themselves.
* **Keep only quarantine:** delete `cleanxwin.db`; the files inside `quarantine\` are still
  restorable manually because each item folder contains the original file.
* **Disable logging:** Settings → *Write local diagnostics logs* off.
* **Whitelist:** any path added to the whitelist is never cleaned, and is enforced in the safety
  engine, not only in the UI.

## Third parties

No third-party SDK collects data. NuGet packages are compile-time dependencies; the only runtime
components are the .NET runtime, SQLite and Serilog (file sink only). Inno Setup runs at build time.

## Children / sensitive categories

CLEANX WIN does not clean browser cookies, saved passwords, tokens, autofill entries, payment data
or active sessions, and it does not read browser history content. The privacy page lists these
categories as unavailable with an explanation instead of offering a switch that does nothing.

## Changes

If a future version ever adds a network feature, it must be opt-in, documented here before release,
and visible in the UI. Until then, the claim stands: nothing leaves your machine.
