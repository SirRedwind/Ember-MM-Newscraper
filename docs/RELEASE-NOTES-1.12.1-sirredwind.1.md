# Ember Media Manager 1.12.1 — SirRedwind pre-release 1

Windows x64 and x86 portable builds, .NET Framework 4.8. This independent development fork continues the Ember Media Manager 1.x application. The x64 package is available publicly for the first time in this fork.

## Highlights since 1.12.0

- **Windows x64 support.** The application, API, all 24 Ember modules, SQLite and the native MediaInfo and FFmpeg components run in x64. Existing x86 databases and settings were exercised with isolated copies, and the x64 build was tested side by side with an existing installation.
- **Faster episode database lookups.** New additive indexes accelerate episode retrieval by show and file. On an isolated x64 database containing 12,044 episodes, 3,000 file lookups took 0.24 seconds instead of 15.96 seconds. Show-count and season lookups also improved substantially, with identical ordered results and unchanged table contents. These figures measure local database queries; complete scrape and save timings also depend on storage and provider performance.
- **TV artwork integrity.** Primary artwork replacements for TV shows, regular seasons, All Seasons and episodes use staged writes. A failed destination cannot replace a previously confirmed database reference. Partial success records the last successful destination, and byte-identical artwork remains untouched.
- **Reduced filesystem work.** Artwork comparisons and episode NFO processing avoid redundant filesystem checks. The artwork loader reads the complete stream and avoids a duplicate full-size buffer. Repeat TV show saves continue to skip byte-identical NFOs.
- **Database cleanup protection.** Clean Database retains countries still referenced by TV shows and removes orphaned TV country links.
- **Season air dates.** Season metadata and its diagnostics respect the season Aired scraper preference. The season editor consistently displays and saves ISO dates, with protection against stale blank dates and malformed legacy values.
- **Fork identity and feedback.** The version and About links point to the SirRedwind repository. The About dialog and documentation retain the original developers' credits and identify the active fork. GitHub Discussions is available for feedback.

## Installation and architecture selection

1. Ensure Windows has .NET Framework 4.8 installed. Download the x64 portable ZIP for 64-bit Windows, or the x86 ZIP if you need the existing 32-bit build.
2. Verify the archive using its matching SHA-256 checksum, then extract it into a writable directory. Keep all its application files and subfolders together.
3. Start `Ember Media Manager.exe` in the `Ember Media Manager` directory. A new profile initializes its own settings and database on first launch.

For an existing installation, close Ember and back up the application and profile data. Extract the chosen architecture into a separate staging folder, then synchronize its application files while preserving profiles, databases, settings, caches and media. Keep the previous release for rollback. The new database indexes are created automatically on startup. Moving from x86 to x64 can trigger a fresh MediaInfo scan as the parser executable's identity changes.

Both packages include an application SHA-256 manifest, release notes, licenses and corresponding third-party source materials. Private profiles and optional development debugging symbols are excluded.

## Compatibility and known limitations

- The x64 build has been exercised in an existing side-by-side library installation. Both architectures passed focused isolated regressions for settings, database persistence, artwork, media helpers and background TV saves. The latest x86 build's acceptance is fixture-based.
- IMDb can return HTTP 202 access challenges. Ember reports the restriction, observes a request pause and allows other enabled providers to continue. Certain provider artwork URLs and YouTube streams or direct downloads may be unavailable.
- Primary movie artwork protection covers Change Movie Artwork. Ordinary movie artwork, auxiliary images and provider retrieval failures are separate maintenance areas.
- The bundled FFmpeg builds omit optional external multimedia libraries. Physical-disc workflows and every optional legacy codec remain outside the focused compatibility tests.

## Credits, source and feedback

Ember Media Manager retains the original creator Jason "nul7" Schnitzler, Nuno "Zordor" Novais, the Ember 1.x maintainer DanCooper, m.savazzi, Cocotus and the many original contributors and translators. SirRedwind maintains this independent fork under the upstream GNU GPL terms.

- [Corresponding Ember application source](https://github.com/SirRedwind/Ember-MM-Newscraper/tree/v1.12.1-sirredwind.1)
- [Ember GPLv3 license](https://github.com/SirRedwind/Ember-MM-Newscraper/blob/v1.12.1-sirredwind.1/EmberMediaManager/License.txt)
- [Third-party notices](https://github.com/SirRedwind/Ember-MM-Newscraper/blob/v1.12.1-sirredwind.1/docs/THIRD-PARTY-NOTICES.md)
- [Dependency source and build information](https://github.com/SirRedwind/Ember-MM-Newscraper/tree/v1.12.1-sirredwind.1/docs/third-party-sources)
- [SirRedwind fork discussions and feedback](https://github.com/SirRedwind/Ember-MM-Newscraper/discussions)
