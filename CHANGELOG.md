# Changelog

All notable changes to CLEANX WIN are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses
[semantic versioning](https://semver.org/spec/v2.0.0.html).

## [1.0.1] - 2026-12-19

Stabilization and release-hardening release. No behavioural change to cleaning, safety, storage or
the interface; the audit behind it found no defect that justified one.

### Fixed

- WPF start-up crash from a two-way `ProgressBar.Value` binding to a get-only view-model property
  (issue #4). Dashboard and Smart Cleaner progress bars are explicitly `Mode=OneWay`.

### Added

- Static XAML binding validation (`XamlBindingValidationTests`) and runtime view-binding tests
  (`ViewBindingRuntimeTests`).
- Navigation sweep test (`NavigationSweepTests`): all 16 pages plus the shell window are constructed
  and laid out with real view models, and every sidebar entry is navigated to.
- `installer-smoke` CI job: builds the installer, installs it silently, verifies the installed
  version, launches the installed application, uninstalls it and checks the files are gone; also
  extracts and validates the portable ZIP.
- Start-up dwell check in the Windows start-up job (application must stay alive after its window
  appears).
- Source formatting gate in the policy job (no BOM, CRLF, tabs or trailing whitespace).
- `RELEASE-NOTES.md` and `BUILD-INFO.txt` are published as release assets; `SHA256SUMS.txt` now
  covers every published file.
- `CHANGELOG.md`, `CONTRIBUTING.md`, `SECURITY.md`, and the audit, security and release reports under
  `docs/`.

### Changed

- Version identity is `1.0.1` for assemblies and the installer.
- `docs/TESTING.md`, `docs/INSTALLATION.md`, `docs/WINDOWS_COMPATIBILITY.md`,
  `docs/RELEASE_PROCESS.md` and `README.md` were updated to describe the current state accurately.

### Security

- Dependency, licence and CodeQL checks continue to run on every push and pull request; no
  unresolved advisory affects the shipped build. See `docs/FINAL_SECURITY_REPORT.md`.
- No new network access, telemetry, elevation request or Defender interaction was added.

## [1.0.0] - 2026-12-19

First public release.

- 16 pages: Dashboard, Smart Scan, Smart Cleaner, Deep Cleaner, Registry Manager, Privacy Cleaner,
  Uninstaller, Startup Manager, Disk Analyzer, System Optimizer, System Tools, Automation,
  Backup & Recovery, Reports, Settings, About.
- Rule-driven scanner, central safety engine, quarantine-first cleanup with SHA-256 verification,
  restore, SQLite history, reports, scheduled-task automation, per-user Inno Setup installer and
  portable package.
- Unsigned build with SHA-256 checksums and a documented signing disclosure.
