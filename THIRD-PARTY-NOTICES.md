# Third-party notices

Ricochet MP3TAG is MIT licensed and builds on the following open-source work, each under its own
licence. Add a row whenever you add a package, vendor a library, or bundle a font, icon or image;
remove it when the component goes. Mark components used only in tests or builds.

| Component | Use | Licence |
| --- | --- | --- |
| [TagLibSharp](https://github.com/mono/taglib-sharp) 2.3.0 | Reading and writing tags. Used unmodified as a separate DLL (`TagLibSharp.dll`), so it can be replaced. | LGPL-2.1 |
| [Windows App SDK](https://github.com/microsoft/WindowsAppSDK) | WinUI 3 | MIT |
| [Velopack](https://github.com/velopack/velopack) | Installer and in-place upgrades | MIT |
| [System.IO.Hashing](https://github.com/dotnet/runtime) | CRC32 checksums | MIT |
| [System.Security.Cryptography.ProtectedData](https://github.com/dotnet/runtime) | DPAPI for the Discogs token | MIT |
| [xUnit](https://github.com/xunit/xunit) | Tests only, not shipped | Apache-2.0 |
| [Archivo](https://github.com/Omnibus-Type/Archivo) | Font | SIL Open Font License 1.1 (see `src/Ricochet.Mp3Tag/Assets/Fonts/Archivo-LICENSE.txt`) |
| [Geist and Geist Mono](https://github.com/vercel/geist-font) | Fonts | SIL Open Font License 1.1 (see `src/Ricochet.Mp3Tag/Assets/Fonts/Geist-LICENSE.txt`, `GeistMono-LICENSE.txt`) |

Icons in the interface are from Segoe Fluent Icons, which ships with Windows and is not
redistributed here.

Online lookups use the [MusicBrainz](https://musicbrainz.org) and
[Cover Art Archive](https://coverartarchive.org) web services, the
[Discogs API](https://www.discogs.com/developers) and [GnuDB](https://gnudb.org). No code from
them is included, and they are only contacted when the user starts a lookup.

Ricochet MP3TAG is not affiliated with Mp3tag. It reads Mp3tag's action (`.mta`), export (`.mte`)
and web source (`.src`) file formats so users can bring their own files; none of Mp3tag's code,
text or artwork is included.

<!--
Rules for this file:
- Every package in a .csproj that ships with the app has a row.
- Vendored code (copied into the repo) keeps its own LICENSE file beside it, and the row says where.
- Fonts and images keep their licence files beside them.
- A new licence must be compatible with MIT. MIT, BSD, Apache-2.0 and OFL are fine; anything GPL,
  LGPL, "non-commercial" or with no licence needs the owner's decision first.
-->
