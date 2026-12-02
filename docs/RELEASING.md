# Releasing

Ricochet MP3TAG ships as a per-user Velopack installer. It needs no administrator rights and
nothing else installed first, because it carries its own .NET runtime and Windows App SDK.
The app does **not** update itself. A new version arrives only when someone runs a newer
`Setup.exe`.

## Cutting a release

1. Make sure `main` is green in CI.
2. Create and push a tag `vX.Y.Z` (semantic version; `vX.Y.Z-beta.1` and similar count as
   prereleases):

   ```powershell
   git tag v1.2.0
   git push origin v1.2.0
   ```

3. On GitHub, draft a release from that tag, write the notes, and **publish** it. Tick
   "Set as a pre-release" for a prerelease.
4. The **Release** workflow (`.github/workflows/release.yml`) starts on publish. It:
   - takes the version from the tag (the leading `v` is stripped),
   - runs the tests,
   - for `win-x64` and then `win-arm64`: downloads the previous release of that channel
     so it can build a delta package, runs `build-installer.ps1`, and uploads the result
     into the same release with `vpk upload github --merge`.
5. When it finishes, the release has these assets:

   | Asset | What it is |
   | --- | --- |
   | `RicochetMP3TAG-win-Setup.exe` | Installer for x64 PCs. Link this one. |
   | `RicochetMP3TAG-win-arm64-Setup.exe` | Installer for ARM64 PCs. |
   | `RicochetMP3TAG-win-Portable.zip`, `RicochetMP3TAG-win-arm64-Portable.zip` | Portable builds. |
   | `*.nupkg`, `releases.*.json`, `assets.*.json`, `RELEASES*` | Velopack feed files. Leave them in place: the next release's delta is built from them. |

You can also run the workflow by hand (Actions → Release → Run workflow) with a version
such as `1.2.0`. It builds the branch you start it from. If release `v1.2.0` doesn't exist,
the upload creates it as a **draft** with the tag on that commit, and you publish it
yourself. Publishing that draft starts the workflow again. That run sees the installers
are already attached and stops without doing anything.

## If the Release workflow fails

Open the failed run and choose **Re-run failed jobs**. It is safe to repeat:

- Tags must be `vX.Y.Z` (three numbers). A tag like `0.1.1.0` is refused before anything is built, so publish a new release with a proper tag instead.
- Each channel (`win` and `win-arm64`) is checked separately. A channel whose `releases.<channel>.json` is already on the release is skipped.
- Before uploading, the workflow removes any of that channel's files left by an earlier attempt, then uploads with up to three tries. This covers GitHub reporting an upload as failed after the file had arrived, which otherwise ends in "already_exists".
- Files of the other channel are never touched.

## Upgrading an existing install

Running a newer `RicochetMP3TAG-win-Setup.exe` on a machine that already has Ricochet MP3TAG
upgrades it in place. Both installers use the same package id (`RicochetMP3TAG`), so Velopack
replaces the app files and keeps the Start menu and desktop shortcuts. User data in
`%LOCALAPPDATA%\Ricochet\MP3TAG` (settings, actions, export templates, web sources) is outside the install
folder, so upgrades leave it alone. Uninstalling also leaves it in place, but removes the
Explorer menu entries the app may have added.

Install the installer that matches the machine's architecture. x64 and ARM64 are separate
Velopack channels, so an upgrade has to use the same one as the original install.

## Building an installer locally

```powershell
pwsh ./build-installer.ps1 -Version 1.2.0                     # x64
pwsh ./build-installer.ps1 -Version 1.2.0 -Runtime win-arm64  # ARM64
```

You need the .NET 10 SDK and the Velopack CLI at the version the workflow uses:

```powershell
dotnet tool install --global vpk --version 1.2.161
```

The output goes to `publish\installer`. The script checks that the publish contains the
`.pri` file, the fonts, the icon, the export templates and the exe, and starts the app for ten seconds to make sure it
doesn't exit straight away. It skips that check when the machine can't run the target
architecture. The installer isn't code signed, so SmartScreen warns on first run.
