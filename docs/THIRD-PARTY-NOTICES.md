# Third-party notices and redistribution review

Inventory verified against the profile-free Release x86 from [recovery checkpoint 55](https://github.com/SirRedwind/Ember-MM-Newscraper/tree/fernando-1.11.2-x86-fanart-local-models). Ember Media Manager retains its [GNU General Public License v3 text](../EmberMediaManager/License.txt) and original developer credits. Third-party components retain their own copyright and terms.

The notice files linked below preserve the available publisher license texts. The next public package should include this document, its linked notice files, the existing artwork/template and native-library notices, and the required corresponding-source materials. This review records remaining publication blockers.

## TheTVDBApi 1.2.0.0

Christoph van der Fecht (VDsoft), copyright 2015. Both `TVDB.dll` copies in the release match the author's [NuGet 1.2.0 package](https://www.nuget.org/packages/TheTVDBApi/1.2.0), which contains assembly version 1.2.0.0. The DLL SHA-256 is `263cd5cf47994c0812320721197ee63f822163522ea6e1d16ad7901bc5e0d93b`. The downloaded public package matches the local package archive by SHA-256 (`977e30976833cdeb3fd503f91ac3c548c28769a1ce3d8dd0a5f1689904b873d3`).

The author's release tag [NugetPackage1.2.0.0](https://github.com/VDSoft/TheTVDBApi/tree/NugetPackage1.2.0.0) resolves to `f66355676f56a4c23cb69a9de61dcbe2b36f2b27`. Its shared assembly metadata specifies version 1.2.0.0 and its preceding commits match the NuGet release notes for defaults and asynchronous deadlock fixes. The tagged source contains the C# files, build project and [original GPL v3 license](third-party-licenses/TheTVDBApi-1.2.0.0-GPL-3.0.txt). The [exact source archive](https://github.com/VDSoft/TheTVDBApi/archive/f66355676f56a4c23cb69a9de61dcbe2b36f2b27.zip) was retrieved, SHA-256 `3f3e9c3b83364894a2299e46bdffd08c38bb56b559500ef90091763d22ace20b`. The author-designated source release and public package provide version correspondence. A reproducible binary build was outside this review.

For public binary distribution, make this exact source archive available alongside the download and include the original GPL notice. [GNU GPL v3, section 6](https://www.gnu.org/licenses/gpl-3.0.html).

## MediaInfo and curl

Official [MediaArea](https://mediaarea.net/en/MediaInfo/Download) archives were retrieved and compared byte-for-byte with the bundled binaries. All listed binary comparisons matched.

| Binary | Publisher archive | SHA-256 of verified binary |
| --- | --- | --- |
| MediaInfo CLI 26.05 (x86) | [Windows i386 CLI ZIP](https://mediaarea.net/download/binary/mediainfo/26.05/MediaInfo_CLI_26.05_Windows_i386.zip) | `ed8299271301618ba06f20e62d6561efb6355b46f7ae82f89bcebc618b122560` |
| curl 8.11.0-DEV (x86) | Same CLI ZIP | `dcf136c84f3a4fbeae2b317fe36d7f11225b56fba3343af4bba8706b3f46f334` |
| MediaInfo DLL 17.12 (x86) | [Windows i386 DLL archive](https://mediaarea.net/download/binary/libmediainfo0/17.12/MediaInfo_DLL_17.12_Windows_i386_WithoutInstaller.7z) | `e386e96b04a94f21ea36eae53cae0bf2731d826f755dccc3fff53ba566e89525` |
| MediaInfo DLL 0.7.96 (x86, archive helper directory) | [Windows i386 DLL archive](https://mediaarea.net/download/binary/libmediainfo0/0.7.96/MediaInfo_DLL_0.7.96_Windows_i386_WithoutInstaller.7z) | `f2119d290955ff1c7645350ada2b2e823974a43d5ae487546ca424bb853f346b` |

The historical x64 17.12 and 0.7.96 DLLs tracked in the source repository also matched the official [17.12 x64 archive](https://mediaarea.net/download/binary/libmediainfo0/17.12/MediaInfo_DLL_17.12_Windows_x64_WithoutInstaller.7z) and [0.7.96 x64 archive](https://mediaarea.net/download/binary/libmediainfo0/0.7.96/MediaInfo_DLL_0.7.96_Windows_x64_WithoutInstaller.7z), respectively. These x64 binaries are outside the validated x86 application output.

MediaArea publishes BSD-style redistribution terms. The original [26.05 CLI license](third-party-licenses/MediaInfo-26.05-License.html) contains additional third-party attribution and the [17.12 and 0.7.96 DLL license](third-party-licenses/MediaInfo-17.12-and-0.7.96-License.html) is byte-identical across the four official DLL archives. The existing [MediaInfo BSD notice](../EmberAPI/x86/MediaInfo-LICENSE.txt) matches the CLI archive's `LICENSE`, and the existing [curl notice](../EmberAPI/x86/CURL-LICENSE.txt) matches the upstream [curl 8.11.0 copyright and permission notice](https://github.com/curl/curl/blob/curl-8_11_0/COPYING) byte-for-byte. Include these notices in the next public package. The CLI archive SHA-256 `a686129fcf2a0f8d03c93fdb6325c94e6de7b8d5a1e5bdf40bc899a94d7e785a` additionally matches the independently recorded [Chocolatey verification](https://community.chocolatey.org/packages/mediainfo-cli/26.5.0). See MediaArea's [license terms](https://mediaarea.net/en/MediaInfo/License).

MediaInfo CLI handles the normal media scan, and the 17.12 legacy DLL is still used on certain disc-information paths. The 0.7.96 DLL is in the legacy MediaInfo-RAR directory. This review confirms vendor binary identity and preserves supplied notices. The underlying optional-library terms remain applicable as listed in the publisher's license document.

## MediaInfo-RAR and modified UnRAR

Jorgen Lundman's published [MediaInfo-RAR 1.3.2 Windows x86 archive](https://www.lundman.net/ftp/mediainfo-rar/mediainfo-rar.1.3.2-win32.zip) (SHA-256 `c3abe081626ea64c86f7b0f55fbf48e3657e7ce01876170090ec96f2045394c2`) contains byte-identical `mediainfo-rar.exe` and `unrar.exe` files to the release. Their SHA-256 values are `65711aa01cc76f368411c8b6558cf431f9f6b7bb122ff14e15b97b9d86b18d6f` and `fe94d0c2ca9932eeeab28cc413fad8dd0a46ecb411ca90af84d0b73433221f74`, respectively. The historical x64 executables also match Lundman's [1.3.2 x64 archive](https://www.lundman.net/ftp/mediainfo-rar/mediainfo-rar.1.3.2-win64.zip). The MediaInfo DLL files in those archives differ from Ember's DLLs. Ember's accompanying DLLs match the separate official 0.7.96 archives described above.

The publisher documents its modified UnRAR 3.7.8 seek variant in [MediaInfo-RAR](https://lundman.net/wiki/index.php?title=Mediainfo-rar) and [llink](https://lundman.net/wiki/index.php?title=NMT%3Across). Binary metadata corroborates that identity. The published [1.3.0 source](https://www.lundman.net/ftp/mediainfo-rar/mediainfo-rar-1.3.0.tar.gz) and [1.4.0 source](https://www.lundman.net/ftp/mediainfo-rar/mediainfo-rar-1.4.0.tar.gz) contain the modified UnRAR source and identical license texts. The modified UnRAR C++ source files match between those source archives, with differences confined to generated build files. The exact 1.3.2 wrapper source archive was unavailable.

- **UnRAR:** Alexander Roshal's [original bundled UnRAR license](third-party-licenses/UnRAR-3.7.8-seek-LICENSE.txt) permits utility redistribution, including within other packages. The [modified-source notice](third-party-licenses/UnRAR-3.7.8-seek-source-notice.txt) requires the RAR compression restriction to be retained. UnRAR code must not be used to develop a compatible RAR/WinRAR compression algorithm. Preserve both texts and Lundman's attribution. [RARLAB distribution information](https://www.rarlab.com/rar_add.htm).
- **MediaInfo-RAR:** the wrapper has its own [publisher license](third-party-licenses/MediaInfo-RAR-1.3.0-and-1.4.0-LICENSE.txt), identical in the two available source archives. It contains restrictions on commercial use and use of source, without an explicit general binary redistribution grant. This is a separate unresolved permission and source-correspondence issue. Obtain explicit permission or retire the wrapper.

Source inspection found the MediaInfo-RAR launch references commented out. The UnRAR utility is bundled with that legacy wrapper. Review retirement of the unused archive-helper directory, including its separate MediaInfo DLL, in a focused change. The current review retains all binaries. The earlier isolated attempt to run UnRAR returned `Illegal System DLL Relocation`.

## Other managed libraries

Fifty shipped DLL instances were SHA-256 matched to the 24 installed NuGet package identities at checkpoint 55. The removed FanartTv package is absent from the release. The table records package-supplied or exact-version source notices. Package copyright declarations remain applicable where license texts and metadata differ in year.

| Component | License / attribution | Notice |
| --- | --- | --- |
| HtmlAgilityPack 1.11.42 | MIT, ZZZ Projects and contributors | [License](third-party-licenses/HtmlAgilityPack-1.11.42-LICENSE) from [v1.11.42](https://github.com/zzzprojects/html-agility-pack/tree/v1.11.42) |
| NLog 4.7.14 | BSD-style, NLog Project and its contributors | [License](third-party-licenses/NLog-4.7.14-LICENSE.txt) from [v4.7.14](https://github.com/NLog/NLog/tree/v4.7.14) |
| MovieCollection.OpenMovieDatabase 3.0.1 | MIT, Peyman Mohammadi | [License](third-party-licenses/MovieCollection.OpenMovieDatabase-3.0.1-LICENSE) from [package-declared source commit](https://github.com/moviecollection/open-movie-database/tree/1ac97b7fbfdcef5d919b2b95d19826f9ae047d1a) |
| Newtonsoft.Json 13.0.1 | MIT, James Newton-King | [Package license](third-party-licenses/Newtonsoft.Json-13.0.1-LICENSE.txt) |
| NiL.JS 2.5.1552 | BSD-style, NiLProject | [Package license](third-party-licenses/NiL.JS-2.5.1552-LICENSE.txt) |
| VideoLibrary 3.1.9 | BSD-2-Clause, OMANSAK | [Package license](third-party-licenses/VideoLibrary-3.1.9-LICENSE.txt) |
| TMDbLib 1.9.2 | MIT, Michael Bisbjerg | [License](third-party-licenses/TMDbLib-1.9.2-LICENSE.txt) from [package-declared source commit](https://github.com/LordMike/TMDbLib/tree/5b9e93e581c348fb0289929fd0469227df21239f) |
| Trakt.NET 1.1.1 | MIT, Henrik Fröhling and contributors | [License](third-party-licenses/Trakt.NET-1.1.1-LICENSE.md) from [v1.1.1](https://github.com/henrikfroehling/Trakt.NET/tree/v1.1.1) |
| TheTVDBApi 1.2.0.0 | GPLv3, Christoph van der Fecht | [Tagged license](third-party-licenses/TheTVDBApi-1.2.0.0-GPL-3.0.txt), source details above |
| System.Data.SQLite 1.0.115.5 and SQLite.Interop | SQLite Development Team, public-domain core | [SQLite copyright](https://www.sqlite.org/copyright.html), [System.Data.SQLite copyright](https://system.data.sqlite.org/home/doc/trunk/www/copyright.wiki). The separately licensed LINQ and EF6 assemblies are absent. |
| Microsoft .NET Library packages listed below | Microsoft software license terms | [Package license](third-party-licenses/Microsoft.NET-Library-LICENSE.txt) and [third-party notices](third-party-licenses/Microsoft.NET-Library-ThirdPartyNotices.txt) |

The 14 Microsoft packages carrying identical license and notice texts are `Microsoft.Win32.Primitives` 4.3.0, `System.AppContext` 4.3.0, `System.Console` 4.3.1, `System.Globalization.Calendars` 4.3.0, `System.IO.Compression.ZipFile` 4.3.0, `System.IO.FileSystem` 4.3.0, `System.IO.FileSystem.Primitives` 4.3.0, `System.Net.Sockets` 4.3.0, `System.Runtime.InteropServices.RuntimeInformation` 4.3.0, `System.Security.Cryptography.Algorithms` 4.3.1, `System.Security.Cryptography.Encoding` 4.3.0, `System.Security.Cryptography.Primitives` 4.3.0, `System.Security.Cryptography.X509Certificates` 4.3.2 and `System.Xml.ReaderWriter` 4.3.1. Their packaged terms permit distribution of object code subject to conditions including additional primary functionality, protective downstream terms, attribution and indemnification. Review the compatibility of these distribution terms with the intended GPL distribution, or evaluate removing/replacing obsolete framework facades in a separate assignment. Their package-supplied notices are included here without a claim of final redistribution approval.

## Template and image assets

- Country flags retain [GoSquared's existing MIT notice](../EmberMediaManager/Images/Countries/LICENSE.txt). The modernWallCard template retains [manlogit's existing MIT notice](../Addons/generic.EmberCore.MovieExport/Templates/template%20modernWallCard/LICENSE).
- Bootstrap 3.3.5, copyright Twitter, Inc. 2011–2015, includes MIT headers. [Matching release license](third-party-licenses/Bootstrap-3.3.5-LICENSE). Glyphicons Halflings font metadata identifies Jan Kovařík and copyright 2014. Attribute [Glyphicons](https://glyphicons.com/) and confirm the applicable legacy bundled-font distribution terms.
- jQuery 1.2.2, copyright John Resig 2007, is dual MIT/GPL licensed according to the bundled header. [The version-specific MIT license](third-party-licenses/jQuery-1.2.2-MIT-LICENSE.txt) is retained.
- Font Awesome 4.4.0 by Dave Gandy, copyright 2015. The source CSS header and font metadata identify the version. CSS is MIT-licensed and the font is SIL OFL 1.1. The [compiled attribution and full license texts](third-party-licenses/FontAwesome-4.4.0-NOTICE.txt) accompany the [publisher's tagged declaration](third-party-licenses/FontAwesome-4.4.0-license.html) and [published v4 license information](https://fontawesome.com/v4/license/).
- Lato webfont 2.015, copyright 2011–2015 tyPoland Łukasz Dziedzic, reserved font name Lato, SIL OFL 1.1, as recorded in the font metadata. The [Lato 2.015 archive's OFL text](third-party-licenses/Lato-2.015-OFL.txt) was retrieved from the mirrored publisher archive whose SHA-256 matched the [independently recorded release checksum](https://community.chocolatey.org/packages/lato/2.015). The webfont TTFs differ in bytes from the desktop archive's TTFs, although their embedded version, author and license match the font release. Retain the notice and copyright for the webfonts.
- prettyPhoto 2.4.3 identifies Stéphane Caron in its header. Its precise historical distribution permission and accompanying image asset notices remain unverified. Review before publication.

## Deferred FFmpeg and publication status

FFmpeg remains the original inherited 2016 build, `N-78067-g9079e99`, in the x86 release and historical x64 source directory. A pinned maintained Win32 candidate passed focused compatibility fixtures. Its complete corresponding-source and notice bundle for all linked libraries was unavailable, so replacement was deferred. The existing legacy binaries and historical Git objects still require corresponding-source and attribution review. [FFmpeg distribution guidance](https://www.ffmpeg.org/legal.html).

The verified notices above are ready for incorporation into a subsequent release review package. Public distribution remains pending resolution of FFmpeg provenance, MediaInfo-RAR permission and legacy asset terms, and review of the Microsoft package distribution conditions. No application binaries or release packages were changed by this review.
