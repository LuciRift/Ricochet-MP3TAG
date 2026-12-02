<p align="center">
  <img src="branding/png/logo-128.png" width="96" height="96" alt="Ricochet MP3TAG logo">
</p>

<h1 align="center">Ricochet MP3TAG</h1>

<p align="center">
  An open-source tag editor for audio files on Windows, built with WinUI 3.<br>
  Edit tags in batches, rename files from tags and tags from file names, look up albums online, and export lists.
</p>

---

## Features

- **Many formats.** MP3 (ID3v1, ID3v2.3, ID3v2.4, APEv2), FLAC, Ogg Vorbis, Opus, Speex, M4A/MP4, WMA, WAV, AIFF, APE, WavPack, Musepack, TAK, TTA, OptimFROG, DSF and Matroska. Tags are read and written with TagLibSharp. TAK, TTA and OptimFROG get their APEv2 and ID3v1 tags handled by the app itself.
- **File list and Tag Panel.** Open a folder (with subfolders) or drop files on the window. Edit one file or many at once: fields that differ show `< keep >`, and `< blank >` clears a field on every selected file. Edit a cell in place with F2. Columns are format strings you can add, hide, resize and sort by.
- **Cover art.** Add, extract, remove, copy and paste covers in the Tag Panel, set the picture type, or drag an image onto it. The Adjust Cover action resizes and converts covers.
- **Extended Tags** (Alt+T) shows every field in the tag, including ones the Tag Panel does not show, and every picture.
- **Converters**, each with a live preview:
  - Tag - Filename: `%artist% - %title%`. A backslash creates folders.
  - Filename - Tag: `%track% %title%`. `%dummy%` skips a part.
  - Filename - Filename, Text file - Tag and Tag - Tag.
  - The auto-numbering wizard (Ctrl+K).
- **Scripting.** Format strings support `%field%`, `[optional parts]`, `'literal text'` and 77 `$functions` (string, number, date, conditional and metadata). Ctrl+Space in any format box inserts a field or function.
- **Actions.** Named groups of steps that run in order:
  - Replace, with or without regular expressions.
  - Case conversion.
  - Format value and Guess values.
  - Split, merge and remove fields.
  - Import a text file.
  - Import, export and adjust covers.
  - Export and create playlists.
  - Mp3tag `.mta` action files can be imported. Quick Action (Alt+7) runs a single step without saving a group.
- **Filter** (F3) with `HAS`, `IS`, `MATCHES`, `GREATER`, `LESS`, `PRESENT`, `MISSING`, `AND`, `OR`, `NOT` and parentheses, or just type words.
- **Find** (Ctrl+F), select similar, Undo and Redo (Ctrl+Z and Ctrl+Y) for tag edits and renames.
- **Export** (Ctrl+E) through `.mte` templates. HTML, CSV, RTF and TXT templates are included, and Mp3tag export templates work too. **Playlists** (Ctrl+Shift+P) are written as M3U or M3U8.
- **Tag sources.** These go online only when you start a lookup:
  - MusicBrainz, with covers from the Cover Art Archive.
  - Discogs, with your own personal access token, which is sealed with Windows DPAPI.
  - GnuDB (freedb), from the track lengths, or a local freedb folder (Ctrl+L).
  - Mp3tag `.src` web source scripts.
- **Tools.** Up to ten external programs on Ctrl+1 to Ctrl+0. There is also an optional "Ricochet MP3TAG" entry in the Explorer folder menu.
- **Options** (Ctrl+O): General, Directories, Files, Tags (ID3 version, which tags to write and remove), Tag Panel, Columns, Field Values, Tag Sources, Playlist, Tools and Networking.
- **No account, no telemetry.** Nothing leaves your PC except the lookups you start.

Help → Keyboard shortcuts lists every shortcut.

## Install

Download `RicochetMP3TAG-win-Setup.exe` (or `RicochetMP3TAG-win-arm64-Setup.exe` for ARM PCs) from the [latest release](https://github.com/LuciRift/Ricochet-MP3TAG/releases/latest) and run it. It installs per user, with no administrator prompt and no prerequisites. Running a newer `Setup.exe` upgrades the install in place.

Settings, actions, export templates and web sources live in `%LOCALAPPDATA%\Ricochet\MP3TAG`. Set `RICOCHET_MP3TAG_DATA` to another folder to try the app with separate data.

You can also start it on a folder or files from a command line:

```powershell
Ricochet.Mp3Tag.exe /fp:"D:\Music\Album"
```

## Build from source

You need Windows 10 version 2004 (build 19041) or later and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
dotnet build Ricochet.Mp3Tag.slnx -c Debug -p:Platform=x64
dotnet test tests/Ricochet.Mp3Tag.Tests
dotnet run --project src/Ricochet.Mp3Tag -p:Platform=x64
```

To build the installer, see [docs/RELEASING.md](docs/RELEASING.md).

## Not there yet

- A tag-read cache for very large libraries.
- Reordering columns by dragging the header. Reorder them in Options → Columns instead.
- An update check. A new version arrives by running a newer `Setup.exe`.
- A Linux build.

## Licence

MIT. Ricochet MP3TAG is not affiliated with Mp3tag. Third-party components and their licences are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
