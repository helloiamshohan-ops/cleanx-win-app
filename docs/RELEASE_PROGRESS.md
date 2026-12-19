# Release progress — v1.0.1

Persistent progress log so this mission can be resumed in another session. Update it as work moves;
it is the source of truth for what is done versus merely planned.

Last updated: 2026-12-19 — **released as v1.0.1** from `856317d` (base `8e50d4b`).

## Gates

| Gate | Requirement | State |
| --- | --- | --- |
| A — Source | Main inspected, release branch complete, no unrelated changes | Complete — merged as `856317d` |
| B — Build | Release build succeeds, self-contained publish succeeds | Verified by CI `build-and-test` and `installer-smoke` |
| C — Testing | Unit, security, integration, UI, XAML binding, start-up | Verified by CI |
| D — Security | No unresolved critical/high finding; safety and privilege model reviewed | Reviewed — `docs/FINAL_SECURITY_REPORT.md` |
| E — Runtime | Start-up verified, dashboard loads, all pages construct | Start-up + navigation sweep verified; interactive UI **NOT VERIFIED** |
| F — Packaging | Installer builds, portable ZIP builds, install/launch/uninstall verified, checksums | Verified on a CI runner; in-place *upgrade from 1.0.0* **NOT VERIFIED** |
| G — Documentation | Release notes, known limitations, unsigned disclosure, download instructions | Complete |

## Work items

- [x] Forensic audit of the repository, tags, releases, workflows and dependencies
- [x] Module-by-module audit of all 16 pages (`docs/FINAL_AUDIT_REPORT.md`)
- [x] Version identity moved to 1.0.1 (`Directory.Build.props`, `installer/CleanXWIN.iss`)
- [x] Navigation sweep test (`tests/CleanXWIN.UITests/NavigationSweepTests.cs`)
- [x] Installer and portable-package smoke job (`ci.yml` → `installer-smoke`)
- [x] Start-up dwell check and formatting gate
- [x] Release assets: `RELEASE-NOTES.md`, `BUILD-INFO.txt`, checksums over every file
- [x] Documentation: `CHANGELOG.md`, `CONTRIBUTING.md`, `SECURITY.md`, audit/security/release reports
- [x] README, TESTING, INSTALLATION, WINDOWS_COMPATIBILITY, RELEASE_PROCESS updated
- [x] Release pull request #6 merged as `856317d` after all 8 checks passed
- [x] Tag `v1.0.1` on the tested merge commit `856317d`
- [x] `Release` workflow run 50533251592 published the five assets
- [x] Publication evidence appended to `docs/FINAL_RELEASE_REPORT.md` §24

## Known constraints of this environment

* No .NET SDK and no Windows shell in the authoring sandbox: every build and test runs in GitHub
  Actions, never locally. Claims therefore cite CI runs, not local runs.
* Release asset downloads are blocked from the authoring sandbox (the asset host returns EOF);
  checksum cross-checking uses GitHub's server-side `sha256` asset digest instead.
* Display scaling, desktop Windows 10/11 runtime and interactive UI automation cannot be executed —
  see `docs/WINDOWS_COMPATIBILITY.md` §Validation status.
