# Security

This document describes what CLEANX WIN guarantees, how it enforces those guarantees, and where the
boundaries are. It is written to be verifiable against the source, not to sound reassuring.

## Threat model

Assets:

1. The user's files (documents, photos, source code, mail stores).
2. System integrity (OS files, drivers, services, registry hives).
3. Security posture (Defender, Windows Update, firewall, UAC).
4. Local data (history, quarantine metadata, settings).

Adversaries and failure modes:

| Threat | Mitigation |
| --- | --- |
| A bug deletes the wrong file | Declarative rules, containment checks, quarantine-first, re-validation before every operation |
| A rule is written too broadly | Catalogue validation at startup; rules must declare patterns/extensions; risky rules cannot be default-selected |
| Path traversal via `..` or symlink | Canonical absolute path requirement, reparse-point rejection, no recursion through reparse points |
| Cleaning a protected system area | Protected-root deny-list plus rule-scope check (both must pass) |
| User is tricked by a scary number | Measurements only; skipped and failed items are reported, never counted as recovered |
| Data leaves the machine | No network code, no telemetry, no crash reporting |
| Elevation is abused | `asInvoker` manifest, no self-elevation, elevation only per-tool via `runas` with explicit confirmation |
| Restore writes corrupted data | SHA-256 re-verified against the quarantine record before writing |
| Automation cleans more than approved | Quarantine-only mode, approved-category allow-list, interactive-only rules refused |

Supply-chain checks in CI: CodeQL (`security-extended`), `dotnet package list --vulnerable
--deprecated` for every project, and a check that every pinned package has a licence entry in
[docs/DEPENDENCIES.md](DEPENDENCIES.md). GitHub's dependency-review action is not available because
the repository dependency graph is disabled, so those checks run without that feature.

Not defended against: an attacker who already has code execution as the user, a compromised
Windows installation, or a malicious NuGet package that passes review. Supply-chain review is
manual (pinned versions, central package management, `dotnet list package --vulnerable` in CI).

## Safety engine guarantees

`DefaultPathSafetyValidator.Validate(path, context)` must approve a candidate before any operation.
The following are hard rejections in every build:

* relative paths, empty paths, paths containing `..` segments;
* paths outside the rule's `LocationTemplates`;
* paths under `%SystemRoot%`, `System32`, `SysWOW64`, `Program Files*`, `ProgramData`,
  the user profile root, `AppData\Roaming`, or a drive root;
* whitelist entries and any descendant of one;
* directories (only regular files are ever cleaned);
* extensions not in the rule's allow-list (unless the rule explicitly lists all extensions, which
  no default rule does);
* executable and script extensions (`.exe`, `.dll`, `.msi`, `.ps1`, `.bat`, `.cmd`, `.vbs`, `.js`,
  `.scr`, `.sys`) unless a rule names them explicitly — no default rule does;
* files newer than the rule's minimum age;
* reparse points, and anything reached through one;
* files locked by another process;
* interactive-only rules during automated runs;
* any operation with `SafetyContext.UserAuthorized == false`.

Additionally, `CleanupExecutor`:

* throws `InvalidOperationException` when `CleanupPlan.UserAuthorized` is false;
* throws when the plan mode is `PermanentDelete`;
* resolves the rule for each item and blocks the item when the rule is unknown;
* re-validates immediately before execution, so a file that changed between preview and execution
  is blocked rather than assumed safe.

## Quarantine instead of delete

```text
%LocalAppData%\CleanXWIN\quarantine\<yyyyMMdd>\<sessionId>\<itemId>\<file>
```

Every record keeps: original path, stored path, size, last-write timestamp, SHA-256, session id,
category id, state. Restore:

1. loads the record;
2. refuses when the stored file is missing;
3. re-hashes the stored file and compares with the recorded hash;
4. only then writes back to the original path.

A mismatch returns `Success = false` with a message and changes nothing. This is covered by
`RestoreFailsWhenQuarantinedContentWasTampered`.

Retention is configurable (default 14 days). Purge requires an explicit confirmation, is scoped to
expired records, and is reported with the number of items and bytes before it runs.

## Elevation

* `app.manifest` requests `asInvoker`. The CI policy job fails the build if `requireAdministrator`
  appears in the manifest.
* No UAC bypass technique is used anywhere: no autostart elevation via scheduled task without
  consent, no borrowed COM elevation, no silent `runas` retry loop.
* System tools that need administrator rights start a separate elevated process with
  `Verb = "runas"`. Error 1223 (cancelled) is surfaced as "cancelled at the Windows prompt" and the
  operation is *not* reported as successful.
* Scheduled tasks are created with `/RL LIMITED` at the current user's privilege level.

## Registry safety

* Writes go through `RegistryAccessor`, which refuses keys on a deny-list (`HKLM\SYSTEM`,
  `HKLM\SECURITY`, `HKLM\SAM`, services, policy roots, Defender and Windows Update subtrees).
* Backup before change: `reg export` to a timestamped `.reg` file plus a SHA-256 entry in
  `registry-backups\index.json`.
* Restore re-checks the file header (`Windows Registry Editor`) and hash before `reg import`.
* 64-bit keys are read through `RegistryView.Registry64`; 32-bit keys through `RegistryView.Registry32`.
  The view is never mixed silently.

## Windows security features

Never touched, and the repository policy job greps for the usual tampering strings:

* `MpPreference`, `DisableAntiSpyware`, exclusion paths, Defender services;
* Windows Update service state, update policy keys, `WU` components;
* firewall profiles, UAC settings (`ConsentPromptBehavior*`, `EnableLUA`);
* BitLocker, Credential Manager, DPAPI-protected stores.

## Command execution

* `sfc`, `DISM`, `chkdsk`, `powercfg`, `systeminfo`, `ipconfig`, `schtasks`, `reg`, `msiexec` are
  invoked with fixed argument vectors and `UseShellExecute = false`.
* No `cmd /c` string concatenation with user data.
* The only PowerShell usage is fixed, in-repo scripts written to a temp `.ps1` file, executed with
  `-NoProfile -NonInteractive -ExecutionPolicy Bypass` (scoped to that file only) and deleted in a
  `finally` block. Script text is never built from user input.
* Uninstallers are launched with `UseShellExecute = true` only for existing local executables or
  `msiexec` GUIDs; remote paths and scripts are refused.

## Data protection

* Everything is stored under `%LocalAppData%\CleanXWIN` with normal user ACLs.
* No encryption at rest: the data is not secret, and pretending otherwise would add attack surface.
  Do not store secrets in whitelist entries or report folders.
* No clipboard content is read; the clipboard is only cleared.
* Report and diagnostic bundle exports contain file paths. Treat them as sensitive and review them
  before sharing.

## Code signing

The published binaries are **unsigned**. This is disclosed on the About page and in every release
note. No attempt is made to appear signed, to evade SmartScreen, or to instruct users to disable
security features. Verify `SHA256SUMS.txt` instead.

## Reporting a vulnerability

Open a private security advisory on the repository (`Security → Advisories → Report a
vulnerability`) rather than a public issue. Include the version, the page, the rule id if relevant,
and the shortest reproduction you can build using a synthetic folder tree.

## Review checklist for new cleaner rules

1. `LocationTemplates` point at a cache or temp location, never at a document folder.
2. `IncludePatterns` or `AllowedExtensions` are specific (no bare `*`).
3. `MinimumAge` is non-zero unless the location is a true scratch directory.
4. `SafetyLevel` is `Safe` or `Caution`; `Risky` rules are never default-selected.
5. `RecoveryPolicy` is `Quarantine`.
6. `Validate()` passes and the security tests still pass.

## Release review

The security review performed for a given release — the gates that ran, the dependency inventory,
the findings and the items that could not be verified — is recorded in
[FINAL_SECURITY_REPORT.md](FINAL_SECURITY_REPORT.md). Vulnerability reporting is described in the
repository-root [SECURITY.md](../SECURITY.md).
