# Building a Lantern release

[日本語](release.ja.md)

Pushing a version tag in the form `vMAJOR.MINOR.PATCH` starts the Release
workflow. To rebuild an existing tag, run the workflow manually from a branch
with the current release workflow and enter the existing tag. Both paths qualify
and build the commit referenced by the tag. The archive names, packaged
`VERSION` file, and GitHub draft use the version from that tag.

The Windows build, format check, unit and component tests, and Linux Meilisearch
suite must pass before packaging starts. Complete the other checks listed in
[Release qualification](release-qualification.md) before tagging.

## Package names and local builds

| Target | Archive | Workflow artifact |
|---|---|---|
| Windows x64 | `Lantern-<version>-win-x64.zip` | `release-win-x64` |
| Linux x64 | `Lantern-<version>-linux-x64.tar.gz` | `release-linux-x64` |

Each artifact contains the archive and its `.sha256` sidecar. Build from a
checkout of the intended source. The scripts publish `Lantern.Web` in Release
mode with a self-contained .NET 10 runtime for the target and stage the
application, Meilisearch, configuration template, launch scripts, and installation
guide. The CI packages omit the optional GGUF model.

On Windows x64 with .NET 10, PowerShell and Python 3.11 or newer, after qualification.
Run the following from the repository root.

```powershell
.\scripts\Build-Release.ps1 -Version 0.1.0 -SkipModel -SkipTests
python scripts/validate_release.py --version 0.1.0 --runtime win-x64
```

Use .NET 10, Bash, Python 3.11 or newer, `curl`, `jq`, `patchelf`, and Debian's
`dpkg-deb` to build on Linux x64. Run the following from the repository root.

```bash
bash scripts/Build-Release.sh 0.1.0
python3 scripts/validate_release.py --version 0.1.0 --runtime linux-x64
```

Both commands stage the archives and checksum files under `artifacts/release/`.
Use Python 3.11 or newer for validation. When both targets have been copied to
that directory, omit `--runtime` to validate the complete set.

The Linux package targets glibc-based x64 systems. The bundled .NET runtime
still uses distribution libraries such as ICU and OpenSSL. See Microsoft's
[Linux dependency list](https://learn.microsoft.com/en-us/dotnet/core/install/linux-scripted-manual#dependencies).

## GitHub artifacts and draft releases

Each packaging job checks the final archive and exercises the extracted package
with production startup and an isolated backup/restore before uploading it. The release job
downloads both artifacts, validates them again, attaches all four files to the
draft for the exact tag, and checks their names and sizes using the GitHub API.
The workflow uses the built-in token with `contents: read` for build jobs and
`contents: write` for the draft release job. Publishing the verified draft is a
separate maintainer action.

If a download is missing, start with the failed or skipped jobs in the
[Release workflow runs](https://github.com/taqu/Lantern/actions/workflows/release.yml).
Check qualification and integration first, then the platform package validation
and artifact upload. If both workflow artifacts exist, check the release job's
artifact download, draft destination, attachment, and final asset verification
steps. Inspect the draft for the exact tag in GitHub Releases with maintainer
access.
