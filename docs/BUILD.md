# Build

## Toolchain

| Requirement | Version |
| --- | --- |
| .NET SDK | 10.0.100 or newer feature band (`global.json`, `rollForward: latestFeature`) |
| OS | Windows 10 22H2+ / Windows 11 x64 |
| PowerShell | 5.1+ (7+ recommended) |
| Inno Setup | 6.x, only for building the installer |
| Git | any recent version |

The solution file is `CleanXWIN.slnx` (18 projects + 4 test projects). It opens in Visual Studio
2022 17.14+/2026 and builds with the .NET 10 SDK CLI.

## Restore and build

```powershell
dotnet restore CleanXWIN.slnx
dotnet build CleanXWIN.slnx -c Release
```

Central package management is on: versions live in `Directory.Packages.props`, and project files
reference packages without a version. Common properties (`Nullable`, `LangVersion`, `Deterministic`,
`Version`) live in `Directory.Build.props`.

To lock dependencies for reproducible restores:

```powershell
dotnet restore CleanXWIN.slnx --use-lock-file
# later
dotnet restore CleanXWIN.slnx --locked-mode
```

## Tests

```powershell
dotnet test CleanXWIN.slnx -c Release
```

Test projects and what they cover are described in [TESTING.md](TESTING.md). Tests create their own
temporary directories and delete them afterwards; they never touch real Windows cleanup locations.

## Run from source

```powershell
dotnet run --project src/CleanXWIN.App/CleanXWIN.App.csproj
```

Head-less automation run (used by scheduled tasks):

```powershell
dotnet run --project src/CleanXWIN.App -- --automation-run <jobId>
```

Exit codes: `0` success, `1` completed with failures, `2` unknown/paused/invalid job.

## Self-contained publish

```powershell
dotnet publish src/CleanXWIN.App/CleanXWIN.App.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishReadyToRun=false -p:DebugType=embedded `
  -o publish/CleanXWIN
```

The output folder contains `CleanXWIN.exe`, `LICENSE.txt`, `USER_GUIDE.md`, the runtime and the
native SQLite library. No .NET installation is required on the target machine.

`PublishSingleFile` is deliberately off: a transparent folder is easier to inspect and avoids
extraction behaviour that antivirus heuristics tend to dislike.

## Installer

```powershell
& "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe" `
  "/DMyAppVersion=1.0.0" `
  "/DSourceDir=$PWD\publish\CleanXWIN" `
  "/DOutputDir=$PWD\artifacts" `
  installer/CleanXWIN.iss
```

Result: `artifacts/CleanXWIN-Setup-x64.exe`. The script installs per-user
(`PrivilegesRequired=lowest`), so no administrator prompt appears, and it never writes to
`HKLM`.

## Portable ZIP

```powershell
Compress-Archive -Path publish/CleanXWIN/* -DestinationPath artifacts/CleanXWIN-Portable-x64.zip -Force
```

## Checksums

```powershell
Get-ChildItem artifacts -File | ForEach-Object {
  "{0}  {1}" -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name
} | Set-Content artifacts/SHA256SUMS.txt -Encoding ascii
```

## Icons and branding

`src/CleanXWIN.App/Assets/app.ico` (7 embedded sizes) and `assets/branding/logo-1024.png` are
generated procedurally by a dependency-free script:

```powershell
python scripts/generate-icon.py
```

Regenerate only when the artwork changes; the outputs are committed.

## Continuous integration

`.github/workflows/ci.yml` runs on `windows-latest`:

1. restore, build (`Release`);
2. unit, security, integration and UI tests, each with TRX results uploaded as artifacts;
3. a self-contained publish smoke test that asserts `CleanXWIN.exe` exists;
4. a policy job that verifies required docs, `asInvoker`, absence of security-tampering strings and
   absence of telemetry references.

`.github/workflows/security.yml` adds CodeQL (C#, `security-extended`), a vulnerable/deprecated
NuGet audit, and dependency review on pull requests.

## Common build problems

| Symptom | Cause | Fix |
| --- | --- | --- |
| `NETSDK1045` | SDK older than 10 | install the .NET 10 SDK; `dotnet --list-sdks` |
| `NETSDK1100` / targeting pack error | building on non-Windows without targeting packs | build on Windows, or set `EnableWindowsTargeting=true` (already set in App and UI tests) |
| `NU1101` | offline machine | restore once with network access, or use a local package folder |
| XAML `MC3xxx` after editing a view | mismatched namespace or missing `x:Class` | check the `xmlns:views` prefix in `App.xaml` and the class name |
| Installer build fails with `LicenseFile` missing | `LICENSE.txt` not copied to the publish folder | rebuild with the App project, which copies it |
