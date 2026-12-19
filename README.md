# CLEANX WIN — Ultimate Edition

A native Windows maintenance suite for people who want their disk space back **without** handing
their machine to a black box. Every destructive action is rule-driven, previewed, explicitly
authorised, quarantined first, and written to a local audit log.

Built in C# on **.NET 10 (LTS)** with **WPF** and **MVVM**. No Electron, no web wrapper, no
telemetry, no bundled offers, no "1,024 problems found" theatre.

[![CI](https://github.com/helloiamshohan-ops/cleanx-win-app/actions/workflows/ci.yml/badge.svg)](https://github.com/helloiamshohan-ops/cleanx-win-app/actions/workflows/ci.yml)
[![Security](https://github.com/helloiamshohan-ops/cleanx-win-app/actions/workflows/security.yml/badge.svg)](https://github.com/helloiamshohan-ops/cleanx-win-app/actions/workflows/security.yml)
[![License: MIT](https://img.shields.io/badge/License-MIT-22D3EE.svg)](LICENSE)

---

## What it does

| Page | What actually happens |
| --- | --- |
| **Dashboard** | Reads real disk, memory, OS and history data. Health score is a formula over measured values, not a marketing number. |
| **Smart Scan** | Walks the folders declared by cleaner rules, passes every candidate through the safety engine, reports bytes and files that were verified. |
| **Smart Cleaner** | Builds a cleanup plan from the scan, shows the exact file list per category, then quarantines the selection after confirmation. |
| **Deep Cleaner** | Finds large files, duplicate files (SHA-256 grouped), empty folders and stale items. Duplicates are **never** removed automatically — there is no delete button. |
| **Registry Manager** | Reports suspicious registry leftovers for information. Any change requires an individual approval and a verified backup first. |
| **Privacy Cleaner** | Recent-item lists, jump lists, RunMRU, clipboard and DNS cache. Cookies, passwords, tokens and autofill are never touched. |
| **Uninstaller** | Lists installed applications from the uninstall registry, launches only `msiexec` for MSI GUIDs or a local existing uninstaller executable, and reports leftover candidates for manual review. |
| **Startup Manager** | Inventories Run keys, startup folders and scheduled tasks; disables entries by moving them into a backed-up store that can be restored. |
| **Disk Analyzer** | Breadth-first folder measurement with a treemap of the largest folders, largest files and extension breakdown. Read-only. |
| **System Optimizer** | Diagnostics plus a recommendation list. The only change it can apply in-app is Storage Sense, after a registry backup. |
| **System Tools** | Runs a fixed catalogue of read-only diagnostics (`sfc /verifyonly`, `DISM /CheckHealth`, `chkdsk` read-only, `systeminfo`, `powercfg /energy`, DNS flush, `ipconfig`), lists services, tasks, drivers, adapters and recent error events. |
| **Automation** | Creates real Windows scheduled tasks in the `CleanXWIN` folder that run `CleanXWIN.exe --automation-run <jobId>`. Automated cleanups are quarantine-only and limited to categories you approved. |
| **Backup & Recovery** | Lists quarantine sessions, restores a file only after its SHA-256 matches the recorded hash, and purges expired items on request. |
| **Reports** | Builds scan and cleanup reports from stored history and exports CSV or HTML to a folder you choose. |
| **Settings** | Behaviour toggles, retention thresholds, whitelist entries and local database health/snapshot actions. |
| **About** | Version, build and data location information, licence, third-party components and the signing disclosure. |

Full detail: [docs/FEATURES.md](docs/FEATURES.md).

---

## Safety model in one paragraph

Cleaners are **declarative rules** — a location template, an include pattern, an extension
allow-list, a minimum age and a safety level. Nothing is deleted by path: the safety engine
validates every single candidate for canonical absolute path, containment inside the rule's own
location, protected system locations, reparse points, whitelist entries, extension allow-list,
executable content, age and locks. Approved items are **moved into quarantine** with their original
path, size, timestamp and SHA-256 preserved, so a restore can be proven byte-identical. Windows
Defender, Windows Update, credentials, cookies, payment data and autofill are out of scope by
design, not by checkbox.

Read [docs/SECURITY.md](docs/SECURITY.md) before you trust anyone's cleaner, including this one.

---

## Requirements

* Windows 10 22H2 / Windows 11 (x64)
* No .NET installation required — release builds are **self-contained**
* Administrator rights are **optional**, and are only prompted for by the specific system tools
  that need them (`sfc`, `DISM`, `chkdsk`, `powercfg`). The application itself runs `asInvoker`.

---

## Download

Latest release: **[CLEANX WIN 1.0.1 — Ultimate Edition](../../releases/latest)**

| File | What it is |
| --- | --- |
| `CleanXWIN-Setup-x64.exe` | Per-user installer, no administrator prompt |
| `CleanXWIN-Portable-x64.zip` | Portable self-contained build |
| `SHA256SUMS.txt` | SHA-256 for every published file |
| `RELEASE-NOTES.md` / `BUILD-INFO.txt` | What changed, and the exact commit and build configuration |

## Install

**Installer (recommended, per-user, no admin prompt):**

```text
CleanXWIN-Setup-x64.exe
```

**Portable:** extract `CleanXWIN-Portable-x64.zip` anywhere and run `CleanXWIN.exe`.

Verify the download first:

```powershell
Get-FileHash .\CleanXWIN-Setup-x64.exe -Algorithm SHA256
Get-Content .\SHA256SUMS.txt
```

More: [docs/INSTALLATION.md](docs/INSTALLATION.md).

---

## Build from source

```powershell
git clone https://github.com/helloiamshohan-ops/cleanx-win-app.git
cd cleanx-win-app
dotnet build CleanXWIN.slnx -c Release
dotnet test  CleanXWIN.slnx -c Release
dotnet run   --project src/CleanXWIN.App
```

Details, including the self-contained publish and installer commands, live in
[docs/BUILD.md](docs/BUILD.md).

---

## Project layout

```text
src/
  CleanXWIN.Domain      models, enums, abstractions (no dependencies)
  CleanXWIN.Shared      small primitives: humanise, glob matching, guards
  CleanXWIN.Core        path rules, rule catalogue, safety engine, scanning, audit, reporting
  CleanXWIN.Engine      scanner, quarantine service, cleanup executor
  CleanXWIN.Data        SQLite schema, repositories, migrations, backup
  CleanXWIN.Windows     Win32 / WMI / registry / PowerShell integration
  CleanXWIN.Modules.*   ten module services (smart cleaner, deep cleaner, registry, privacy,
                        uninstaller, startup, disk analyzer, optimizer, system tools, automation, recovery)
  CleanXWIN.App         WPF shell, view models, views, theming, composition root
tests/
  CleanXWIN.UnitTests        rule catalogue, path rules, reporting, settings, automation validation
  CleanXWIN.SecurityTests    safety engine and executor guarantees
  CleanXWIN.IntegrationTests SQLite repositories and the full scan → quarantine → restore pipeline
  CleanXWIN.UITests          view-model behaviour without a window
docs/                        twelve documents, listed below
installer/                   Inno Setup script for the per-user installer
scripts/                     asset generation helpers
```

Architecture, layering rules and data flow: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

---

## Documentation

| Document | Purpose |
| --- | --- |
| [ARCHITECTURE](docs/ARCHITECTURE.md) | Layers, dependency rules, execution pipeline, data model |
| [FEATURES](docs/FEATURES.md) | Every page and what it really does |
| [SECURITY](docs/SECURITY.md) | Safety engine, threat model, guarantees, limitations |
| [PRIVACY](docs/PRIVACY.md) | What is stored, where, and what never leaves the machine |
| [BUILD](docs/BUILD.md) | Toolchain, restore/build/test/publish, installer |
| [INSTALLATION](docs/INSTALLATION.md) | Installer, portable, upgrade, uninstall, checksums |
| [TESTING](docs/TESTING.md) | Test layout, how to run, what is covered and not covered |
| [TROUBLESHOOTING](docs/TROUBLESHOOTING.md) | Known failure modes and their fixes |
| [WINDOWS_COMPATIBILITY](docs/WINDOWS_COMPATIBILITY.md) | Supported builds, behaviours, elevation |
| [RELEASE_PROCESS](docs/RELEASE_PROCESS.md) | Versioning, CI/CD, tagging, checksums |
| [USER_GUIDE](docs/USER_GUIDE.md) | Walk-through for end users |
| [DEPENDENCIES](docs/DEPENDENCIES.md) | Package versions, licences and the CI audit |
| [CHANGELOG](CHANGELOG.md) | Every release and what changed in it |
| [CONTRIBUTING](CONTRIBUTING.md) | Ground rules, build, test, pull-request checklist |
| [SECURITY](SECURITY.md) | Vulnerability reporting and the security policy |
| [FINAL AUDIT REPORT](docs/FINAL_AUDIT_REPORT.md) | 1.0.1 module-by-module audit and feature matrix |
| [FINAL SECURITY REPORT](docs/FINAL_SECURITY_REPORT.md) | 1.0.1 security gates, dependencies, findings |
| [FINAL RELEASE REPORT](docs/FINAL_RELEASE_REPORT.md) | 1.0.1 evidence: runs, assets, checksums, limitations |

Release evidence for 1.0.0 is recorded in [DELIVERY_REPORT.md](DELIVERY_REPORT.md); 1.0.1 is
documented in the final release report above.

---

## Signing disclosure

The published binaries are **not code signed**. There is no Authenticode certificate behind this
project, so:

* Windows SmartScreen may show *"Windows protected your PC"*. Choose **More info → Run anyway**
  only after you have verified the SHA-256 checksum.
* Some antivirus engines may flag an unsigned cleaner heuristically. CleanX WIN does not ask you to
  disable, exclude or bypass any security product, and it never modifies Defender or Windows Update
  configuration.

---

## What is verified, and what is not

Verified by automated tests and the CI workflows on every push: full build, unit, security,
integration and UI suites; static XAML binding validation; runtime view binding; a navigation sweep
over all 16 pages and the shell window; start-up of the packaged executable on Windows; silent
install, launch and uninstall of the installer; extraction and self-contained payload check of the
portable ZIP.

**Not verified:** interactive UI automation (clicks through live operations), display scaling at
100–200 %, and desktop Windows 10 22H2 / Windows 11 runtime — CI runs on a Windows Server image and
this project has no desktop test machines. Details in
[docs/WINDOWS_COMPATIBILITY.md](docs/WINDOWS_COMPATIBILITY.md#validation-status-for-101).

## Limitations (stated up front)

* The dark theme is complete; the light theme is **not implemented** — the settings page says so.
* Cookie, password and credential cleaning are **not implemented**; the corresponding privacy
  categories are shown as unavailable with an explanation instead of pretending.
* Registry advice is informational. There is no "one-click registry fix" and there never will be.
* Decision records, service optimisation and power-plan switching are described, not applied.
* Reports are CSV and HTML only; PDF is not implemented.

---

## Licence

MIT — see [LICENSE](LICENSE). Third-party components and their licences are listed in
[docs/ARCHITECTURE.md](docs/ARCHITECTURE.md#third-party-components) and on the About page.
