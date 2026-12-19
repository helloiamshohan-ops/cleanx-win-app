# Contributing to CLEANX WIN

Thanks for taking the time to help. This project has an unusually strict safety posture, so the
rules below are not style preferences — they are what keeps a cleaner from becoming destructive
software.

## Ground rules

1. **No destructive shortcut.** Files are only touched through a `CleanupRule`, only after the
   central safety engine approved the individual path, and only into quarantine. There is no
   `File.Delete` on a user path anywhere in the codebase, and pull requests that add one are
   rejected.
2. **No elevation.** The application manifest stays `asInvoker`. Administrator rights may only be
   requested by a specific tool invocation (`sfc`, `DISM`, `chkdsk`, `powercfg`), never at start-up.
3. **No network access.** There is no telemetry, no update check, no analytics and no remote
   validation. The policy job fails the build if `HttpClient`, `WebClient`, `System.Net.Sockets` or
   an analytics identifier appears in `src/`.
4. **No security-product interaction.** Windows Defender, SmartScreen and antivirus configuration
   are out of scope. The policy job rejects `MpPreference`, `DisableAntiSpyware` and
   `ExclusionPath` in `src/`.
5. **Honesty in the UI.** A feature that is not implemented is shown as unavailable with an
   explanation. No sample data, no fake progress, no invented storage numbers.

## Getting started

```powershell
dotnet restore CleanXWIN.slnx
dotnet build   CleanXWIN.slnx -c Release
dotnet test    CleanXWIN.slnx -c Release
dotnet run     --project src/CleanXWIN.App
```

Requirements: .NET 10 SDK on Windows (the test and UI projects target `net10.0-windows`).

## Before you open a pull request

* `dotnet build CleanXWIN.slnx -c Release` is clean.
* `dotnet test CleanXWIN.slnx -c Release` passes, including `CleanXWIN.UITests`.
* New behaviour has a test that fails without your change.
* If you touch XAML, `dotnet test tests/CleanXWIN.UITests` still passes: the binding validator
  rejects a two-way binding to a read-only property, and every `ProgressBar.Value` binding must say
  `Mode=OneWay`.
* Documentation under `docs/` is updated when behaviour changes.
* Source files stay UTF-8 without BOM, LF line endings, four-space indentation, no tabs and no
  trailing whitespace (the policy job enforces this).

## Commit messages

`type(scope): summary` — for example `fix(ui): make progress bindings one-way`. Types: `feat`, `fix`,
`perf`, `refactor`, `test`, `docs`, `build`, `ci`, `chore`.

## Reporting bugs

Open an issue with the version (`About` page), the exact steps, the expected and actual result, and
the relevant log file from `%LocalAppData%\CleanXWIN\logs` when diagnostics logging is enabled.
Security issues: see [SECURITY.md](SECURITY.md), please do not open a public issue first.
