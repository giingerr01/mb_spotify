# Creating a release

Pushing a matching version tag automatically builds and publishes a GitHub Release. **Do not push the tag until the release is approved.** Ordinary pushes and pull requests do not publish releases.

## 1. Prepare the version and notes

Start from an up-to-date `main` branch and make sure the working tree is clean:

```powershell
git switch main
git pull --ff-only
git status
```

Choose the next `MAJOR.MINOR.PATCH` version. For example, the next patch after `4.1.1` could be `4.1.2`. Use the same version in all of these places:

1. In `spot_mb\Properties\AssemblyInfo.cs`, update both `AssemblyVersion` and `AssemblyFileVersion`.
2. In `spot_mb\PanelInterface.cs`, update the plugin version fields:
   - `VersionMajor` = major
   - `VersionMinor` = minor
   - `Revision` = patch
3. In `CHANGELOG.md`, move the notes for this version out of the Unreleased section and add a dated heading such as `### December 6, 2026 — v4.1.2`. Start a new Unreleased section for later work.

The Release workflow rejects tags unless the tag version exactly matches `AssemblyFileVersion`.

## 2. Build and check the package locally

In a Visual Studio Developer PowerShell with NuGet and .NET tools available, restore and build the Release configuration:

```powershell
nuget restore .\spot_mb\mb_Spotify-Plugin.sln -NonInteractive
dotnet msbuild .\spot_mb\mb_Spotify-Plugin.sln /m /p:Configuration=Release /p:Platform="Any CPU" /p:CopyPluginToMusicBee=false /v:minimal
```

The expected plugin binary is `spot_mb\bin\Release\mb_Spotify-Plugin.dll`. Generate and validate the user-facing package using the same packaging script as CI:

```powershell
.\spot_mb\package-release.ps1 -Version 4.1.2 -SkipBuild
```

Replace `4.1.2` with the version you chose. The script checks the compiled version, embedded runtime libraries, and ZIP contents. It creates:

```text
artifacts\mb_Spotify-Plugin-4.1.2.zip
```

The ZIP should contain only `mb_Spotify-Plugin.dll`, `README.md`, `LICENCE`, and `CHANGELOG.md`. It does not contain source archives, PDB/debug files, or temporary build output.

## 3. Commit, push, and wait for CI

Commit the version and changelog changes, then push them to `main`:

```powershell
git add spot_mb\Properties\AssemblyInfo.cs spot_mb\PanelInterface.cs CHANGELOG.md
git commit -m "Prepare v4.1.2 release"
git push origin main
```

Open the repository's **Actions** tab and confirm the **CI** run for the commit succeeds. CI restores packages, builds Release on `windows-latest`, runs any test projects present, packages and validates the ZIP, and uploads a temporary CI artifact.

Do not continue to tagging if CI fails. Open the failed job's logs, fix the problem, and push the corrected commit.

## 4. Push the version tag to publish

After confirming the intended commit is on GitHub and CI passes, create and push the matching annotated tag:

```powershell
$version = "4.1.2"
git tag -a "v$version" -m "Release v$version"
git push origin "v$version"
```

The tag must follow `vMAJOR.MINOR.PATCH` and match `AssemblyFileVersion`. **Pushing it triggers the Release workflow, which publishes a public GitHub Release automatically.**

The Release workflow builds and validates the package again, generates release notes from the repository history, and attaches `mb_Spotify-Plugin-4.1.2.zip`. It does not publish on ordinary commits or pull requests.

## 5. Verify the published release

1. In **Actions**, open the run for the `v4.1.2` tag.
2. Confirm **Build and validate release package** succeeded.
3. Confirm **Publish GitHub Release** succeeded.
4. Open the repository's **Releases** page and verify the release has the expected tag, generated notes, and `mb_Spotify-Plugin-4.1.2.zip` asset.
5. Download the ZIP and check that it contains the expected four files before announcing the release.

If the run fails before publication, inspect its logs and rerun the workflow after correcting the cause. Do not force-move or reuse a tag that already points to a different commit; prepare a new patch version instead.
