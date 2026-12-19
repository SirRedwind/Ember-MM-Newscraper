# Ember Media Manager 1.11.2 — SirRedwind pre-release 2

Windows x86, portable ZIP. This independent development fork continues the Ember Media Manager 1.x application and retains the application version 1.11.2. This is the first published SirRedwind pre-release under the `v1.11.2-sirredwind.2` tag.

## Highlights

- More reliable metadata, artwork, trailer and theme retrieval, with bounded requests, cancellation, caching and provider fallback where supported.
- Optional bounded parallel movie and TV metadata retrieval, and opt-in intelligent text merging that preserves locks, confirmed identities and provider priority.
- Improved artwork selection and standalone movie artwork replacement, corrected TV episode selection, and restored clean-profile startup.
- Improved NAS library scanning, MediaInfo process isolation and reuse, database cleanup and person-reference retention.
- Removed the obsolete FanartTv dependency and dormant archive helper, retired unnecessary framework facade copies, and updated FFmpeg to an 8.1.4 source build with accompanying source and notices.

## Installation

1. Ensure Windows has .NET Framework 4.8 installed.
2. Download the Windows x86 portable ZIP and its SHA-256 checksum. Verify the archive and extract it into a writable directory. Keep the application files and subfolders together.
3. Start `Ember Media Manager.exe` in the `Ember Media Manager` directory. A new default profile initializes its own settings and database on first launch.

For an existing installation, close Ember and back up the application and all profile data. Extract into a separate staging folder and synchronize the application files into the installation, preserving existing profiles, database, settings, caches and private data. Remove only obsolete application-owned files identified by the previous and new manifests. Keep the old release available for rollback.

The ZIP contains 1,825 verified application files, companion licenses and corresponding third-party source materials. It excludes private profile data and seven optional development debugging-symbol files.

## Known limitations

- IMDb may return an empty HTTP 202 access challenge. Other enabled providers can continue after a retrieval failure.
- YouTube direct streaming and downloads remain restricted by provider behavior, and some artwork-provider URLs may be unavailable.
- Windows x86 is the validated application platform. The FFmpeg builds omit optional external multimedia libraries. Physical-disc extraction and every legacy codec were outside the focused compatibility tests.
- Failed-write protection covers primary artwork saved through Change Movie Artwork. Other artwork persistence paths and historical missing person references remain separate maintenance items.

## Credits and licensing

Ember Media Manager retains the original developers' credit, including DanCooper, m.savazzi, Cocotus, translators and community contributors. SirRedwind maintains this independent fork under the upstream GNU GPL terms.

- [Corresponding Ember application source](https://github.com/SirRedwind/Ember-MM-Newscraper/tree/v1.11.2-sirredwind.2)
- [Ember GPLv3 license](https://github.com/SirRedwind/Ember-MM-Newscraper/blob/v1.11.2-sirredwind.2/EmberMediaManager/License.txt)
- [Third-party notices](https://github.com/SirRedwind/Ember-MM-Newscraper/blob/v1.11.2-sirredwind.2/docs/THIRD-PARTY-NOTICES.md)
- [Dependency source and build information](https://github.com/SirRedwind/Ember-MM-Newscraper/tree/v1.11.2-sirredwind.2/docs/third-party-sources)

The ZIP also includes the licenses and dependency source archives in its `License-and-source` directory. Historical inherited binary provenance remains documented in the third-party notices.
