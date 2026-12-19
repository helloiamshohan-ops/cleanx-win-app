# CLEANX WIN 1.0.1 — Ultimate Edition

Release date: 2026-12-19
Tag: `v1.0.1`
Previous release: `v1.0.0`

This is a **stabilization and release-hardening** release. The 1.0.1 source tree contains no
behavioural changes to the cleaner, the safety engine, the database or the user interface; the
audit that produced it found no defect that justified changing behaviour. What did change is how
the release is built, packaged and proven.

## Fixed

* **WPF two-way binding crash (from 1.0.0, reported as issue #4).** `ProgressBar.Value` binds
  two-way by default, so a binding to a get-only view-model property threw while the view loaded
  and took the application down at start-up. `DashboardView.xaml` and `SmartCleanerView.xaml` now
  declare `Mode=OneWay` on every progress bar, and two automated guards prevent a regression:
  `XamlBindingValidationTests` (static markup validation against the real dependency-property
  metadata) and `ViewBindingRuntimeTests` (loads the real views on an STA thread with real view
  models).

## Added

* **Navigation sweep test** (`NavigationSweepTests`). Every one of the 16 pages is constructed with a
  real view model, loaded through its real view, laid out, and the shell window is built on top of
  all of them with a navigation pass over every sidebar entry. A page that throws or renders nothing
  now fails CI instead of failing a manual smoke test.
* **Installer and portable-package smoke test** (`installer-smoke` job). On every push and pull
  request CI compiles the Inno Setup installer, installs it silently into a scratch directory,
  checks the installed file version, launches the installed application and waits for its main
  window, then uninstalls it and verifies the files are gone. The portable ZIP is extracted and
  checked for a self-contained payload before that.
* **Start-up dwell check.** The Windows start-up job now verifies that the application is still
  alive eight seconds after its main window appeared, which catches deferred dispatcher and binding
  failures that a one-shot title check misses.
* **Source formatting gate.** The policy job rejects byte-order marks, CRLF endings, tab
  indentation and trailing whitespace in `src/` and `tests/`.
* **Two more release assets.** `RELEASE-NOTES.md` and `BUILD-INFO.txt` are now published with every
  release, and `SHA256SUMS.txt` covers every published file instead of only the installer and ZIP.

## Changed

* Version identity moved to `1.0.1` across the assembly, file and informational versions and the
  installer script.
* Documentation: `CHANGELOG.md`, `CONTRIBUTING.md` and `SECURITY.md` were added at the repository
  root, and `docs/FINAL_AUDIT_REPORT.md`, `docs/FINAL_SECURITY_REPORT.md` and
  `docs/FINAL_RELEASE_REPORT.md` record this release's audit, security review and evidence.

## Verification

* Full solution build, unit, security, integration and UI test suites: run in CI on Windows.
* Static XAML binding validation and runtime view-binding tests: part of the UI suite.
* Windows start-up: the packaged executable is launched on a Windows runner and its main window is
  verified.
* Installer and portable package: installed, launched and uninstalled on a Windows runner.

## Known limitations

* **Unsigned build.** No trusted code-signing certificate. SmartScreen may warn. No bypass is
  attempted. Verify `SHA256SUMS.txt`.
* **Windows 10 / Windows 11 desktop runtime validation is not verified by this release.** CI runs on
  a Windows Server image; it proves the application starts and renders there, not on a desktop
  Windows 10 22H2 or Windows 11 machine.
* **Display scaling (100 %–200 %) is not verified by automation.** No DPI matrix is run; this is a
  manual check.
* **Interactive UI automation is not implemented.** Navigation, page construction and start-up are
  automated; clicking through live operations (scan, clean, restore) is not.
* Light theme, cookie/password cleaning, PDF reports, driver and power-plan changes remain
  unimplemented and are still described as unavailable inside the application.

Full evidence: [`docs/FINAL_RELEASE_REPORT.md`](docs/FINAL_RELEASE_REPORT.md).
