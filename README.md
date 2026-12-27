# mb_Spotify Plugin
[![CI](https://github.com/giingerr01/mb_spotify/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/giingerr01/mb_spotify/actions/workflows/ci.yml) [![Release](https://github.com/giingerr01/mb_spotify/actions/workflows/release.yml/badge.svg)](https://github.com/giingerr01/mb_spotify/actions/workflows/release.yml) [![Latest Release](https://img.shields.io/github/v/release/giingerr01/mb_spotify)](https://github.com/giingerr01/mb_spotify/releases/latest)


A Spotify integration plugin for [MusicBee](https://www.getmusicbee.com/). It adds Spotify track search, library status and playlist management to MusicBee.

![MusicBee showcase](showcase/v4.gif)

## Installation

### Requirements and compatibility

- MusicBee running on Windows.
- The plugin targets **.NET Framework 4.8**. The matching .NET Framework runtime must be available to MusicBee.
- The plugin requests MusicBee **API revision 48 or later**. The API version mapping in the source identifies revisions above 47 as MusicBee 3.0, so MusicBee 3.0 or later is expected. The project does not declare support for a particular Windows release; use a Windows version supported by MusicBee and .NET Framework 4.6.2.
- The plugin builds as **Any CPU** and contains no architecture-specific native dependency. Install it into the Plugins directory used by your MusicBee installation.
- A Spotify account and your own Spotify Developer app are needed for authentication. The plugin uses a Client ID and PKCE; it does not need your Spotify Client Secret.

The latest published GitHub release is **v4.1.1**. Its compiled release asset is `mb_Spotify-Plugin-4.1.1.zip`:

1. Open the [latest GitHub release](https://github.com/giingerr01/mb_spotify/releases/latest).
2. Download the versioned **`mb_Spotify-Plugin-<version>.zip`** asset and its `.sha256` checksum from the release's **Assets** list.
3. Do not select **Source code (zip)** or **Source code (tar.gz)**; those are repository snapshots, not the ready-to-install package.
4. Verify the downloaded ZIP's SHA-256 digest against the checksum file before installing. The release page also links to build provenance that can be verified with GitHub CLI; details are in [Release transparency](#release-transparency).

The ZIP contains the plugin DLL and its README, license, and changelog. No separate, individual DLL download is listed.

### Install the precompiled plugin (recommended)

1. Close MusicBee.
2. Extract `mb_Spotify-Plugin-<version>.zip` with Windows File Explorer or another ZIP utility.
3. Copy **`mb_Spotify-Plugin.dll`** into MusicBee's `Plugins` folder. A standard per-user MusicBee installation commonly uses `%APPDATA%\MusicBee\Plugins` (for example, `C:\Users\<you>\AppData\Roaming\MusicBee\Plugins`). A portable installation uses `<MusicBee folder>\Plugins`. Use the Plugins folder for your actual installation; the plugin itself does not choose or create this folder.
4. Start MusicBee. In **Edit > Preferences > Plugins**, confirm that `mb_Spotify_Plugin` is listed and enabled. Restart MusicBee if it was already running while you copied the DLL.
5. Open/select the plugin panel. On first use, select **Set Up Spotify App...** from the plugin menu, or click the panel's setup prompt.
6. Create an app in the [Spotify Developer Dashboard](https://developer.spotify.com/dashboard/). Add this exact redirect URI to the app settings:

   `http://127.0.0.1:5000/callback`

7. Copy the app's **Client ID** (not its Client Secret) into the plugin setup dialog and save it. The plugin opens a browser to complete Spotify authorization. The local callback uses port `5000`, which must be available.
8. Confirm the panel loads Spotify track/library information or playlists after authorization.

The plugin stores the Client ID and encrypted OAuth token in MusicBee's plugin persistent-storage location. The Spotify playlist cache is stored at `%APPDATA%\MusicBee\Spotify\playlists_cache.json`.

### Build from source (developers)

The plugin is C# and implements MusicBee's plugin API: `MusicBeePlugin.Plugin.Initialise` in [`PanelInterface.cs`](spot_mb/PanelInterface.cs) supplies the `PanelView` plugin entry point, using the API interface declared in [`MusicBeeInterface.cs`](spot_mb/MusicBeeInterface.cs). The plugin targets .NET Framework 4.8. The solution also builds two SDK-style Spotify API projects targeting .NET 5 and .NET Standard; the plugin consumes their .NET Standard 2.0 assemblies. Costura.Fody embeds the required managed dependencies into `mb_Spotify-Plugin.dll`, so the installed plugin is a single DLL.

Install these development tools:

- Visual Studio 2022 with **.NET desktop development**, or the corresponding MSBuild Build Tools.
- The **.NET Framework 4.6.2 Developer Pack/Targeting Pack**.
- A .NET SDK for the SDK-style API projects (this source was verified with .NET SDK 10.0.403).
- The NuGet CLI (`nuget.exe`) for restoring the legacy `packages.config` dependencies.

Run the following in a Visual Studio Developer PowerShell (or a shell where `nuget.exe` and `msbuild.exe` are on `PATH`), from the repository root:

```powershell
nuget restore .\spot_mb\mb_Spotify-Plugin.sln
msbuild .\spot_mb\mb_Spotify-Plugin.sln /m /p:Configuration=Release /p:Platform="Any CPU" /p:CopyPluginToMusicBee=false
```

The command builds the solution's Spotify API projects before the plugin. The output is:

```text
spot_mb\bin\Release\mb_Spotify-Plugin.dll
```

The Release configuration is optimized. The project is Any CPU; no x86/x64-specific build switch is required. The DLL is self-contained with respect to the plugin's third-party managed libraries. Do not install the `.pdb`, `.xml`, `.config`, `bin`, or `obj` build files into MusicBee.

To produce the user-facing ZIP package (DLL plus this README, `LICENCE`, and `CHANGELOG.md`), run:

```powershell
.\spot_mb\package-release.ps1 -Version 4.1.1
```

The script restores NuGet packages, builds Release, and writes `artifacts\mb_Spotify-Plugin-4.1.1.zip`. The current source version is 4.1.1, prepared after the published v4.1.0; this does **not** create or publish a GitHub release. Attach the ZIP to a GitHub release only after reviewing the release notes and verifying the package.

To have MSBuild copy the built DLL directly to a known MusicBee Plugins folder, opt in and provide its actual path:

```powershell
msbuild .\spot_mb\mb_Spotify-Plugin.sln /m /p:Configuration=Release /p:Platform="Any CPU" /p:CopyPluginToMusicBee=true /p:MusicBeePluginDirectory="C:\path\to\MusicBee\Plugins"
```

Copying to a machine-specific directory is disabled by default.

### Configure Spotify

The plugin asks for a Spotify Client ID on first use. Create a Spotify Developer app, register the redirect URI `http://127.0.0.1:5000/callback`, then enter its Client ID in **Set Up Spotify App...**. The authorization flow uses PKCE and a browser; no Client Secret should be entered or shared. The Client ID is saved for later MusicBee sessions. Use **Re-authenticate** from the plugin menu to clear the saved token and authorize again.

### Uninstall

1. Exit MusicBee.
2. Remove `mb_Spotify-Plugin.dll` from the MusicBee `Plugins` folder.
3. Restart MusicBee.

Removing the DLL does not remove the plugin's saved Client ID, token, or playlist cache. These are stored separately from the DLL; the plugin does not implement automatic data cleanup on uninstall.

### Troubleshooting

- **Plugin is not listed:** Verify the DLL is in the `Plugins` folder used by this MusicBee installation, that it is enabled in **Edit > Preferences > Plugins**, and that MusicBee has been restarted. Check that the host provides API revision 48 or later.
- **Plugin fails to initialize or a dependency error appears:** Confirm .NET Framework 4.6.2 or later is available to MusicBee. The release build embeds its third-party managed libraries; a normal installation needs only `mb_Spotify-Plugin.dll`, not separate SpotifyAPI, EmbedIO, Newtonsoft.Json, or Swan DLLs. Re-extract the release asset if the DLL is missing or damaged.
- **Spotify setup/authentication fails:** Check that the Client ID is correct, the redirect URI matches exactly, and local port 5000 is available. Follow any account-eligibility guidance shown by Spotify or the plugin.
- **The panel is blank or reports unavailable:** Check MusicBee's connection to Spotify, authorize again if necessary, and try a track with readable title and artist tags.
- **Logs:** The plugin sends diagnostics through MusicBee's `MB_Trace` API and some debug output through `Debug.WriteLine`. This project does not define a separate log file or a stable log-file location; use MusicBee's available diagnostics when reporting a problem.
- **Still stuck:** Include your MusicBee version/API compatibility, Windows version, plugin version, and the exact error text in an issue. Do not post Spotify tokens, passwords, or Client Secrets.

## Features

- Spotify track search, artwork, and track/album/artist library status.
- Playlist browsing, track counts, and add/remove actions.
- OAuth 2.0 authorization using PKCE with encrypted token persistence.
- Cached Spotify playlist data and diagnostic tracing.

## Development and releases

- The solution and plugin sources are in [`spot_mb`](spot_mb).
- The latest published release is v4.1.1. See [`CHANGELOG.md`](CHANGELOG.md) for release history and maintenance notes.
- Release packages contain the compiled plugin DLL and user-facing documentation. Source code remains available in the repository and GitHub's generated source archives.

### Release transparency

- Releases are built by the tag-triggered GitHub Actions workflow from this public repository. Each ZIP is accompanied by a SHA-256 checksum and a GitHub build-provenance attestation. Verify an attestation with GitHub CLI: `gh attestation verify mb_Spotify-Plugin-<version>.zip --repo giingerr01/mb_spotify`.
- The attestation links the artifact digest to the GitHub Actions workflow and source revision; it does **not** certify that the source is safe or independently audited. The DLL is not Authenticode-signed, so Windows may not identify a verified publisher.
- The release ZIP embeds the plugin's managed runtime dependencies, including SpotifyAPI.Web, SpotifyAPI.Web.Auth, EmbedIO, Newtonsoft.Json, and Swan.Lite. Fody and Costura.Fody are build-time packaging tools. Their versions and other package references are recorded in the project files and `spot_mb/packages.config`; this inventory is not a generated, complete SBOM.
- The plugin uses Spotify OAuth and Spotify Web API for authentication and requested music/library/playlist functions, and fetches track artwork from Spotify-provided image URLs. OAuth returns to a loopback callback on the user's own computer. The repository does not configure a separate analytics or telemetry service. The Client ID, encrypted token, and playlist cache are stored locally as described above.
- Release notes describe changes and known limitations. If AI materially assists code changes in a release, that assistance should be disclosed in the release notes; disclosure is not a substitute for human review and testing.

### GitHub Actions and publishing a release

The **CI** workflow runs on pushes to `main` and pull requests targeting `main`. It restores packages, builds Release on `windows-latest`, runs test projects if present, validates the self-contained DLL and release ZIP, and uploads the ZIP as a short-lived workflow artifact. This repository currently has no test projects.

The **Release** workflow runs only when a `vMAJOR.MINOR.PATCH` tag is pushed. It checks that the tag matches `AssemblyFileVersion` in `spot_mb/Properties/AssemblyInfo.cs`, builds and validates the package, creates a checksum and build-provenance attestation, then creates a GitHub Release with generated notes and attaches the ZIP and checksum. A push of a matching version tag publishes a release automatically; ordinary commits and pull requests do not.

See [`RELEASING.md`](RELEASING.md) for the complete release checklist and commands. Do not push a version tag until publication is approved.

## License and history

This project is licensed under the [MIT License](LICENCE).

- Original author: Zachary Cohen (`zkhcohen`)
- Current maintainer: Aditya Sharma
