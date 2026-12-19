# Windows compatibility

## Supported

| Version | Build | Status |
| --- | --- | --- |
| Windows 11 24H2 / 25H2 | 26100+ | Supported, primary target |
| Windows 11 23H2 | 22631 | Supported |
| Windows 11 22H2 | 22621 | Supported |
| Windows 10 22H2 | 19045 | Supported (end of mainstream support, still tested) |
| Windows 10 21H2 / 20H2 | 19044 / 19042 | Best effort |
| Windows Server 2022 / 2025 (Desktop Experience) | 20348 / 26100 | Best effort; WPF shell works, consumer caches may not exist |
| Windows 8.1 and older | — | Not supported (.NET 10 and WPF theming requirements) |
| Windows 10/11 on ARM64 | — | Not supported: release artifacts are `win-x64` only |
| Windows 10/11 S mode | — | Not supported: signed-store policy blocks unsigned desktop apps |

## Validation status for 1.0.1

What CI actually executes, and what it therefore proves:

| Check | Environment | Proves |
| --- | --- | --- |
| Full build, unit, security, integration and UI tests | `windows-latest` (Windows Server image) | The code compiles and behaves as tested on a modern Windows Server build with WPF available |
| Start-up smoke test | `windows-latest` | The packaged `CleanXWIN.exe` starts, shows its main window and stays alive |
| Installer smoke test | `windows-latest` | The installer installs, the installed application starts, the uninstaller removes the files |
| Portable package check | `windows-latest` | The ZIP extracts and contains a self-contained runtime |

What CI does **not** prove, because it cannot:

| Check | Status | Note |
| --- | --- | --- |
| Desktop Windows 11 runtime | **Not verified for 1.0.1** | No Windows 11 test machine or VM is attached to this project |
| Desktop Windows 10 22H2 runtime | **Not verified for 1.0.1** | Same reason; the runner image is not Windows 10 |
| Display scaling 100–200 % | **Blocked** | Needs an interactive desktop whose DPI can be changed |
| Interactive UI automation | **Not verified** | No controllable desktop session for UI Automation in the release environment |

The support matrix above describes the intended targets. It is not a claim that this release was
executed on each of those operating systems.

## Architecture

* Release artifacts: **`win-x64`, self-contained**. No runtime prerequisite.
* 32-bit Windows is not supported.
* ARM64 devices run the x64 build under emulation at reduced performance; this is not tested and not
  claimed as supported.

## Elevation behaviour

* The application manifest requests `asInvoker`. The process never self-elevates.
* Elevation happens per tool, on demand, with an explicit confirmation and a normal UAC prompt:
  `sfc`, `DISM`, `chkdsk`, `powercfg /energy`.
* A cancelled prompt returns "cancelled at the Windows prompt" and the operation is not marked as
  successful.
* Scheduled tasks are created with `/RL LIMITED` for the current user.
* Running the whole app as administrator is possible but not required; results differ only in which
  system locations are readable (for example more services and event logs).

## Feature availability by Windows version

| Feature | Note |
| --- | --- |
| Storage Sense toggle | Windows 10 1809+ (`HKCU\...\StorageSense\Parameters\StoragePolicy`) |
| Recycle bin query/empty | `SHQueryRecycleBin` / `SHEmptyRecycleBin`, fixed drives |
| Jump list cleaning | Windows 10/11 `AutomaticDestinations` |
| Delivery Optimisation cache | Present on Windows 10 1809+ |
| Windows Update download cache | Requires elevation to free locked files; reported, not forced |
| `chkdsk /scan` | Windows 8+; read-only, never repairs |
| `DISM /CheckHealth` | Windows 8+ |
| Treemap / font rendering | Segoe UI and Segoe Fluent/MDL2 icons; Windows 10 falls back to Segoe MDL2 glyphs |

## Paths and locale

* All Windows paths are handled as UTF-16 strings; long paths beyond `MAX_PATH` are enumerated with
  the extended prefix where the API requires it.
* Known folders come from the shell API, not from hardcoded `C:\Users\...` strings, so redirected
  profiles and OneDrive-backed folders are respected.
* The UI is English-only (`NeutralLanguage=en`); number and byte formatting follows the system
  culture for separators, with binary units (KB/MB/GB) so values match Explorer.

## Security products

* Windows Defender: read-only status checks; configuration is never modified.
* Third-party antivirus: unsigned binaries may be flagged heuristically. Do not disable protection;
  verify checksums instead.
* Controlled Folder Access may block quarantine operations in protected locations; such items are
  reported as failed rather than forced.

## Virtual machines and containers

Works in Hyper-V/VMware/VirtualBox guests. Windows containers and Windows Sandbox lack the WPF
desktop session for interactive use, but the head-less `--automation-run` mode works.

## Compatibility verification

The CI workflow runs on `windows-latest` (currently Windows Server 2025 image) for build, tests and
publish. Interactive UI checks and the manual checklist are performed on Windows 11 24H2 and
Windows 10 22H2 virtual machines before a release. Where a feature is version-dependent, the app
reports what it found instead of assuming.
