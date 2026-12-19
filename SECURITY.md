# Security policy

## Reporting a vulnerability

Please do not open a public issue for a security problem. Use GitHub's private vulnerability
reporting on this repository (Security tab → *Report a vulnerability*). Include the version, the
affected component and the smallest reproduction you can manage.

This is a volunteer project: expect an initial answer within a week. There is no bug bounty.

## Supported versions

| Version | Supported |
| --- | --- |
| 1.0.x | Yes |
| < 1.0 | No |

## What the application is allowed to do

* Run as the invoking user (`asInvoker`). Elevation is only requested by an explicit system tool.
* Read file metadata and file content below allowlisted cleaner locations, quarantine approved
  files into `%LocalAppData%\CleanXWIN\quarantine`, and restore them after a SHA-256 check.
* Read and write its own SQLite database in `%LocalAppData%\CleanXWIN`.
* Read the registry for uninstall, startup and diagnostics information; back up a key before any
  approved registry change.
* Launch the uninstall command that Windows itself registered for a product, and the fixed
  diagnostic commands listed in `docs/FEATURES.md`.

## What it never does

* No network access of any kind, no telemetry, no update check.
* No collection of passwords, cookies, tokens or browser credentials.
* No modification of Windows Defender, SmartScreen, antivirus exclusions or Windows Update.
* No silent deletion: every removal is previewed, confirmed, quarantined first and audited.
* No elevation at start-up, no service installation, no kernel driver.

The detailed threat model, the safety engine's guarantees and its limitations are in
[docs/SECURITY.md](docs/SECURITY.md). The review performed for this release, including the
dependency and static-analysis status, is in
[docs/FINAL_SECURITY_REPORT.md](docs/FINAL_SECURITY_REPORT.md).

## Release integrity

Release binaries are unsigned. Every release publishes `SHA256SUMS.txt`, `BUILD-INFO.txt` and
`RELEASE-NOTES.md`; verify the hash before running an installer. Do not trust a build from any
source other than this repository's releases.
