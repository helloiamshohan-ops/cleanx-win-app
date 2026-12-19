# Dependencies and licences

Every runtime dependency is pinned in `Directory.Packages.props` (central package management) and
listed here with its licence. The `security.yml` workflow fails when a package version appears in
`Directory.Packages.props` without an entry in this file.

## Runtime / UI

| Package | Version | Licence | Used for |
| --- | --- | --- | --- |
| Microsoft.Extensions.DependencyInjection | 10.0.0 | MIT | composition root in the shell |
| CommunityToolkit.Mvvm | 8.4.0 | MIT | observable objects, commands, source generators |
| Microsoft.Data.Sqlite | 10.0.0 | MIT | local persistence (SQLite itself is public domain) |
| Serilog | 4.2.0 | Apache-2.0 | local diagnostic logging |
| Serilog.Sinks.File | 6.0.0 | Apache-2.0 | rolling log file |
| SQLitePCLRaw.lib.e_sqlite3 | 3.50.3 | Public domain | native SQLite 3.50.3 binary, pinned above CVE-2025-6965 |

## Tests only (not shipped)

| Package | Version | Licence | Used for |
| --- | --- | --- | --- |
| Microsoft.NET.Test.Sdk | 17.12.0 | MIT | test host |
| xunit | 2.9.2 | Apache-2.0 | test framework |
| xunit.runner.visualstudio | 2.8.2 | Apache-2.0 | test discovery in `dotnet test` |
| coverlet.collector | 6.0.2 | MIT | coverage collection hook (unused by default, kept for local runs) |

## Platform and build-time

| Component | Licence | Notes |
| --- | --- | --- |
| .NET 10 runtime | MIT | redistributed inside the self-contained publish output |
| SQLite native library (`e_sqlite3`) | Public domain | shipped by Microsoft.Data.Sqlite |
| Inno Setup 6 | Inno Setup licence (free to use, including commercially) | build-time only; not redistributed inside the app |
| PowerShell (`powershell.exe`) | MIT | invoked from Windows, not redistributed |

## Transitive packages

`Microsoft.Extensions.DependencyInjection` pulls in `Microsoft.Extensions.DependencyInjection.Abstractions`
(MIT). `Microsoft.Data.Sqlite` pulls in `SQLitePCLRaw.*` (Apache-2.0). `Serilog.Sinks.File` pulls in
`Serilog` (already listed). No package performs network access and none is a commercial SDK.

## Verification

* `security.yml` → *Dependency and licensing audit* runs `dotnet package list --vulnerable --deprecated`
  for every project and fails on any finding.
* The same job verifies that each `PackageVersion` in `Directory.Packages.props` has a row in this
  file.
* Licences are reviewed manually against the upstream licence of each package; the allow-list is
  MIT, Apache-2.0, BSD, ISC and public domain.

GitHub's *Dependency review* action is not used because it requires the repository dependency graph,
which is not enabled for this repository. The two checks above cover the same ground without that
feature.
