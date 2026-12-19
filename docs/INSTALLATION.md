# Installation

## Before you install

1. Download from the repository's **Releases** page only.
2. Verify the checksum of every file you downloaded:

   ```powershell
   Get-FileHash .\CleanXWIN-Setup-x64.exe -Algorithm SHA256
   Get-FileHash .\CleanXWIN-Portable-x64.zip -Algorithm SHA256
   Get-Content .\SHA256SUMS.txt
   ```

   `SHA256SUMS.txt` lists the installer, the portable ZIP, `RELEASE-NOTES.md` and
   `BUILD-INFO.txt`. Each hash must match the line with the same file name.

3. Expect a SmartScreen warning. The binaries are unsigned (no Authenticode certificate), so
   Windows will say *"Windows protected your PC"*. After verifying the checksum, use
   **More info → Run anyway**. CleanX WIN does not bypass or disable SmartScreen.

## Installer

```text
CleanXWIN-Setup-x64.exe
```

* Per-user install, **no administrator prompt**.
* Default location: `%LocalAppData%\Programs\CLEANX WIN` (Inno Setup's `autopf` for a
  lowest-privilege install).
* Optional desktop shortcut and optional start-with-Windows entry (both unchecked by default).
* Start menu entry under **CLEANX WIN**.
* Uninstall from *Settings → Apps → Installed apps → CLEANX WIN*, or from the Start menu.

Silent install for managed machines:

```powershell
.\CleanXWIN-Setup-x64.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART
```

## Portable

1. Extract `CleanXWIN-Portable-x64.zip` to any folder you can write to (a USB stick works).
2. Run `CleanXWIN.exe`.
3. Data still goes to `%LocalAppData%\CleanXWIN`; delete that folder to remove all traces.

The portable build and the installer contain the same self-contained binaries.

## Upgrade

Upgrading from 1.0.0 works in place:

* Run the newer installer; it detects the existing installation (same `AppId`) and replaces the
  program files. There is no second copy in *Installed apps*.
* `%LocalAppData%\CleanXWIN` is **not** touched: settings, scan and cleanup history, quarantine
  records and the SQLite database survive the upgrade. The schema migrates forward automatically and
  the migration runs before the version is reported.
* Downgrading is not supported. If you must go back, keep a copy of `%LocalAppData%\CleanXWIN`
  before upgrading.

## Verifying a release

A 1.0.1 release publishes five files: `CleanXWIN-Setup-x64.exe`, `CleanXWIN-Portable-x64.zip`,
`RELEASE-NOTES.md`, `BUILD-INFO.txt` and `SHA256SUMS.txt`. `BUILD-INFO.txt` records the exact source
commit, the workflow run and the signing status, so a binary can always be traced to the commit that
produced it.

## Requirements

* Windows 10 22H2 (build 19045) or Windows 11, x64.
* ~250 MB disk space for the self-contained build.
* No .NET runtime installation.
* Administrator rights are optional. Only `sfc`, `DISM`, `chkdsk` and `powercfg` ask for elevation,
  each through a normal Windows UAC prompt at the moment you run them.

## First run

1. The Dashboard loads measured system data; a first-run health score is lower because no scan has
   been recorded yet. That is intentional, not a nag.
2. Run **Smart Scan** and review the categories. Nothing is removed.
3. Open **Smart Cleaner**, inspect the file list, then clean the selection. Files move to
   quarantine.
4. Open **Backup & Recovery** to confirm the items are restorable.
5. Adjust retention in **Settings** if you want a longer undo window.

## Upgrading

* Installer: run the newer installer over the existing installation. Settings, history and
  quarantine are kept because they live under `%LocalAppData%\CleanXWIN`, not in the program
  folder.
* Portable: replace the extracted files. Keep `%LocalAppData%\CleanXWIN` intact to retain history.

Database migrations are forward-only. A newer database opened by an older build is not supported;
keep the previous version's binaries until you are satisfied with the upgrade.

## Uninstalling

* Installer build: normal Windows uninstall. Program files and shortcuts are removed.
* Then, if you want the data gone, delete `%LocalAppData%\CleanXWIN`.
* Quarantined files are **not** restored automatically on uninstall. Restore anything you need
  before removing the application.

## Verifying what you run

| Check | How |
| --- | --- |
| File hashes | `Get-FileHash <file> -Algorithm SHA256` vs `SHA256SUMS.txt` |
| Signature | None. `Get-AuthenticodeSignature` returns `NotSigned` — expected |
| Network use | Windows Firewall / Resource Monitor show no outbound connections from `CleanXWIN.exe` |
| Manifest | The application runs `asInvoker`; Task Manager shows no elevation unless you launched an elevated tool |
| Source | Every release is built by the public workflow from the tagged commit |
