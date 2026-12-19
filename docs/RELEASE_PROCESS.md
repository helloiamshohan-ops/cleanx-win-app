# Release process

## Versioning

Semantic versioning, `vMAJOR.MINOR.PATCH`, tags annotated on `main`:

* **MAJOR** — breaking change to stored data (irreversible schema migration), removal of a page, or
  a change to the safety contract.
* **MINOR** — new module, new tool, new report format, new automation trigger.
* **PATCH** — fixes, rule corrections, wording, dependency bumps without behaviour change.

`Directory.Build.props` carries `1.0.0` for local builds; the tag supplies the version used by the
release build (`-p:Version=`).

## Pre-flight checklist

1. `main` is green on `ci.yml` and `security.yml`.
2. No vulnerable or deprecated packages (`dotnet list package --vulnerable --deprecated`).
3. `CHANGELOG`-style release notes drafted (GitHub generates the list; edit the important parts).
4. Manual checklist from [TESTING.md](TESTING.md#manual-verification-checklist-pre-release) done on a
   clean VM.
5. Rule catalogue reviewed: no new rule targets a document folder, no rule has an empty extension
   list, no risky rule is default-selected.
6. Documentation reflects reality — especially anything listed as unimplemented.

## Tagging

```powershell
git checkout main
git pull
git tag -a v1.0.0 -m "CLEANX WIN 1.0.0 - Ultimate Edition"
git push origin v1.0.0
```

The tag push triggers `.github/workflows/release.yml`.

## What the release workflow does

1. Validates the tag against `vX.Y.Z`.
2. Restores and **runs the full test suite**; a failing test aborts the release.
3. Publishes `win-x64`, self-contained, with the tag's version.
4. Zips the publish folder into `CleanXWIN-Portable-x64.zip`.
5. Compiles `installer/CleanXWIN.iss` with the runner's Inno Setup 6 (installs it with Chocolatey if
   absent) into `CleanXWIN-Setup-x64.exe`.
6. Writes `SHA256SUMS.txt` with lowercase SHA-256 hashes for both binaries.
7. Creates the GitHub release with all three assets attached and the signing disclosure in the body.
8. Prints the checksums into the job summary.

Assets per release:

```text
CleanXWIN-Setup-x64.exe
CleanXWIN-Portable-x64.zip
SHA256SUMS.txt
```

Source archives are provided automatically by GitHub.

## Signature and disclosure policy

* No Authenticode signing. No self-signed certificate is published as if it were trusted.
* No SmartScreen reputation workarounds, no "unblock" instructions that weaken security beyond the
  standard *More info → Run anyway* after checksum verification.
* Release notes always contain the signing disclosure paragraph.
* Checksums are mandatory; a release without `SHA256SUMS.txt` is considered broken.

## Post-release verification

```powershell
# Download all assets, then:
Get-FileHash .\CleanXWIN-Setup-x64.exe -Algorithm SHA256
Get-FileHash .\CleanXWIN-Portable-x64.zip -Algorithm SHA256
Get-Content .\SHA256SUMS.txt
```

Then, on a clean VM:

1. Install from the installer; launch; confirm the version on the About page matches the tag.
2. Extract the portable ZIP; launch; confirm the same version.
3. Run a scan and one small cleanup; restore one item.
4. Confirm no outbound network connections.

## Hotfix flow

1. Branch from the release tag (`hotfix/1.0.1`).
2. Fix, add a regression test, run the full suite.
3. Merge to `main`, tag `v1.0.1`, let the workflow publish.
4. Do **not** rewrite history or move an existing tag; a bad release is superseded by a new patch
   version and marked as such in the release notes.

## Rollback

The application stores data under `%LocalAppData%\CleanXWIN`. Migrations are forward-only, so
rollback means: keep the previous installer, uninstall the broken build, reinstall the previous one,
and if the schema was migrated, restore a snapshot created from Settings before the upgrade. Release
notes state explicitly when a migration happened.

## Repository settings assumed by the workflows

* Actions enabled; workflows have `contents: write` only for releases.
* Default branch `main`.
* Tags matching `v[0-9]+.[0-9]+.[0-9]+` trigger releases.
* No secrets are required: the workflows use `GITHUB_TOKEN`.

## Release assets and verification (1.0.1)

Every release publishes exactly five files:

| File | Purpose |
| --- | --- |
| `CleanXWIN-Setup-x64.exe` | Per-user Inno Setup installer |
| `CleanXWIN-Portable-x64.zip` | Portable self-contained build |
| `RELEASE-NOTES.md` | What changed, and the known limitations |
| `BUILD-INFO.txt` | Version, tag, source commit, build date, configuration, signing status |
| `SHA256SUMS.txt` | SHA-256 for each of the files above |

The `Release` workflow builds from the tagged commit, runs the whole test suite before packaging,
compiles the installer, produces the ZIP, writes the notes and build information, then hashes every
file it is about to publish (`SHA256SUMS.txt` itself excluded). The `CI` workflow independently
compiles the installer, installs it silently, checks the installed file version, launches the
installed application, uninstalls it and extracts the portable package on every push and pull
request, so a packaging regression fails before a tag is created.

Asset hashes can be re-checked after publication: GitHub's release API exposes a `sha256` digest for
each uploaded asset, which must equal the hash recorded in `SHA256SUMS.txt`.
