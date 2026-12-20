# Ember Media Manager 1.12.0 — SirRedwind pre-release 1

Windows x86, portable ZIP, .NET Framework 4.8. This independent development fork continues the Ember Media Manager 1.x application. Version 1.12.0 marks the accumulated reliability, usability and performance improvements to the original 1.11.1 codebase.

## Highlights since the previous public pre-release

- TV show saves run asynchronously with progress displayed in Ember's main status bar. Normal close requests wait for the active save to finish. Concurrent library operations are suspended while persistence is active.
- Byte-identical season and episode artwork, episode actor thumbnails, and episode NFOs can remain untouched. Multiple NFO destinations for episodes sharing one file now receive the same complete payload.
- Successful MediaInfo results can be reused across restarts through a bounded, profile-specific cache. File identity, size, timestamps and the parser executable's identity are verified before reuse. Forced refresh remains available.
- Repeated whole-show TMDb scrapes can reuse complete episode details for five minutes when the freshly retrieved season summaries still match. Episode IDs, credits, artwork and missing-episode metadata are retained. Standalone episode retrieval remains fresh.
- IMDb access challenges trigger a short request pause while other enabled providers can continue. HTTP 429 delays are respected, and an unused duplicate movie-search request was removed.

## Production observations

Repeated Game of Thrones scrapes in the development library verified graceful shutdown, reuse of 73 MediaInfo results after restarting Ember, and reuse of 373 TMDb episode details during a repeat scrape in the same session. One production save completed in 7.16 seconds compared with 10.86 seconds on the preceding checkpoint, avoiding 66 unchanged NFO writes. In a separate same-session test, overall metadata retrieval fell from 6.01 to 1.22 seconds after the TMDb detail cache was populated. Actual timing varies with network, storage, title and selected providers.

## Installation

1. Ensure Windows has .NET Framework 4.8 installed.
2. Download the Windows x86 portable ZIP and its SHA-256 checksum. Verify the archive and extract it into a writable directory. Keep all application files and subfolders together.
3. Start `Ember Media Manager.exe` in the `Ember Media Manager` directory. A new default profile initializes its own settings and database on first launch.

For an existing installation, close Ember and back up the application and profile data. Extract into a separate staging folder and synchronize the application files into the installation, preserving profiles, databases, settings, caches and media. Remove only obsolete application-owned files identified by the previous and new manifests. Preserve the previous release for rollback.

The ZIP includes the application, SHA-256 application manifest, release notes, licenses and corresponding third-party source materials. Private profile data and optional development debugging symbols are excluded.

## Known limitations

- IMDb may return an HTTP 202 access challenge. Ember reports the restriction and can continue with other enabled providers.
- YouTube direct streaming and downloads remain restricted by provider behavior, and some artwork-provider URLs may be unavailable.
- Windows x86 is the validated platform. The FFmpeg builds omit optional external multimedia libraries. Physical-disc extraction and every legacy codec are outside the focused compatibility tests.
- Primary artwork failed-write protection covers Change Movie Artwork. Other artwork persistence paths and historical missing person references remain separate maintenance items.

## Credits, source and feedback

Ember Media Manager retains the original developers' credit, including DanCooper, m.savazzi, Cocotus, translators and community contributors. SirRedwind maintains this independent fork under the upstream GNU GPL terms.

- [Corresponding Ember application source](https://github.com/SirRedwind/Ember-MM-Newscraper/tree/v1.12.0-sirredwind.1)
- [Ember GPLv3 license](https://github.com/SirRedwind/Ember-MM-Newscraper/blob/v1.12.0-sirredwind.1/EmberMediaManager/License.txt)
- [Third-party notices](https://github.com/SirRedwind/Ember-MM-Newscraper/blob/v1.12.0-sirredwind.1/docs/THIRD-PARTY-NOTICES.md)
- [Dependency source and build information](https://github.com/SirRedwind/Ember-MM-Newscraper/tree/v1.12.0-sirredwind.1/docs/third-party-sources)
- [SirRedwind fork discussions and feedback](https://github.com/SirRedwind/Ember-MM-Newscraper/discussions)

The ZIP also includes the licenses and source archives in its `License-and-source` directory. Third-party dependencies retain the exact verified versions from the preceding public release.
