# Releasing v4.1.1

This guide walks through the prepared **v4.1.1** release. Pushing its matching tag automatically builds and publishes a GitHub Release. **Do not push the tag until the release is approved.** Ordinary pushes and pull requests do not publish releases.

## 1. Confirm the release version and notes

The source is already set to version 4.1.1. Confirm these values before proceeding:

```powershell
Select-String .\spot_mb\Properties\AssemblyInfo.cs -Pattern 'AssemblyVersion|AssemblyFileVersion'
Select-String .\spot_mb\PanelInterface.cs -Pattern 'VersionMajor|VersionMinor|Revision'
```

Expected values are `AssemblyVersion("4.1.1")`, `AssemblyFileVersion("4.1.1")`, and plugin fields `VersionMajor = 4`, `VersionMinor = 1`, `Revision = 1`. The changelog has a v4.1.1 entry marked **Prepared; not yet published**. Review its notes and make any needed corrections before release.

The Release workflow rejects a tag unless its version exactly matches `AssemblyFileVersion`.

## 2. Build and check the package locally

With the .NET SDK installed, run the package script from the repository root. It restores `packages.config` dependencies, builds Release, and packages the validated binary; a separate `nuget.exe` or `msbuild.exe` on PATH is not required:

```powershell
.\spot_mb\package-release.ps1 -Version 4.1.1
```

To package a Release build that you have already built, pass `-SkipBuild`:

```powershell
.\spot_mb\package-release.ps1 -Version 4.1.1 -SkipBuild
```

The expected plugin binary is `spot_mb\bin\Release\mb_Spotify-Plugin.dll`.

The script checks the compiled version, embedded runtime libraries, and ZIP contents. It creates:

```text
artifacts\mb_Spotify-Plugin-4.1.1.zip
```

The ZIP should contain only `mb_Spotify-Plugin.dll`, `README.md`, `LICENCE`, and `CHANGELOG.md`. It does not contain source archives, PDB/debug files, or temporary build output.

## 3. Commit, push, and wait for CI

Make sure the workflow files and prepared v4.1.1 changes are merged into `main`. If you are working on a feature branch, push that branch and merge it through a pull request first. If you are preparing the release directly on `main`, use:

```powershell
git switch main
git pull --ff-only
git add CHANGELOG.md RELEASING.md
git commit -m "docs: prepare v4.1.1 release"
git push origin main
```

Do not switch branches with uncommitted edits. If the changelog and guide are already committed and pushed, do not repeat the commit commands; ensure the commit containing v4.1.1 and the workflows is on `main`. Open the repository's **Actions** tab and confirm the **CI** run for the latest `main` commit succeeds. CI restores packages, builds Release on `windows-latest`, runs any test projects present, packages and validates the ZIP, and uploads a temporary CI artifact.

Do not continue to tagging if CI fails. Open the failed job's logs, fix the problem, and push the corrected commit.

## 4. Push the v4.1.1 tag to publish

After confirming the intended commit is on GitHub and CI passes, create and push the matching annotated tag:

```powershell
git tag -a v4.1.1 -m "Release v4.1.1"
git push origin v4.1.1
```

The tag must match `AssemblyFileVersion`. **Pushing it triggers the Release workflow, which publishes a public GitHub Release automatically.** Do not run these commands until you intend to publish v4.1.1.

The Release workflow builds and validates the package again, generates release notes from the repository history, and attaches `mb_Spotify-Plugin-4.1.1.zip`. It does not publish on ordinary commits or pull requests.

## 5. Verify the published release

1. In **Actions**, open the run for the `v4.1.1` tag.
2. Confirm **Build and validate release package** succeeded.
3. Confirm **Publish GitHub Release** succeeded.
4. Open the repository's **Releases** page and verify the release has the expected tag, generated notes, and `mb_Spotify-Plugin-4.1.1.zip` asset.
5. Download the ZIP and check that it contains the expected four files before announcing the release.

If the run fails before publication, inspect its logs and rerun the workflow after correcting the cause. Do not force-move or reuse a tag that already points to a different commit. For later releases, update the assembly/plugin version, changelog, package version, and tag consistently.
