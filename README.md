# Ember Media Manager — SirRedwind Development Fork

**SirRedwind's independent development fork of Ember Media Manager (EMM)**, the Windows media library manager for Kodi and other compatible media centers, is based on [DanCooper's Ember 1.x codebase](https://github.com/DanCooper/Ember-MM-Newscraper).

## Download Ember Media Manager

**[Download the Windows x64 or x86 portable pre-release](https://github.com/SirRedwind/Ember-MM-Newscraper/releases/tag/v1.19.4-sirredwind.1)** — version 1.19.4, requiring .NET Framework 4.8. The release page includes a separate application ZIP and SHA-256 checksum for each architecture, release notes and corresponding source information. See [all releases](https://github.com/SirRedwind/Ember-MM-Newscraper/releases) for the release history and [GitHub Discussions](https://github.com/SirRedwind/Ember-MM-Newscraper/discussions) for development updates and user feedback.

## Supported Kodi versions

**Kodi 18 (Leia) and newer.** The NFO files, the artwork and the Kodi Interface are tested with Kodi 22 and were compared with the source code of Kodi 18 to 21. Some things need a newer version (HDR and the thumbnail for each episode come with Ember 1.20.0): Kodi shows the HDR type from version 20 on, and uses its own NFO and thumbnail for each episode of a file with several episodes from version 22 on. Older versions use the shared files, which Ember still writes.

## About this project

Ember Media Manager has served movie and television collectors for many years. This fork aims to keep the classic 1.x application useful, reliable and compatible with today's media libraries and online metadata providers.

Rather than starting over, we are building on the considerable work of the original Ember developers and the community. We are reviewing the original source, related repositories, historical development branches and newer community fixes to identify improvements that can be selectively incorporated into a well-tested 1.x codebase.

Our goal is to eliminate known bugs wherever possible, improve everyday usability and performance, and preserve the functionality that makes Ember valuable. Stability and data integrity come before new features or major architectural changes.

This is an independent maintenance effort, not an official release from the original Ember development team.

## Development priorities

- Correct longstanding crashes, database consistency issues and other reproducible defects.
- Maintain reliable metadata and artwork scraping as IMDb, TMDB, TVDB and other providers evolve.
- Improve artwork selection, image caching, progress reporting and cancellation.
- Preserve existing movie and TV libraries, NFO files, user settings and established workflows.
- Modernize dependencies carefully, with compatibility checks and regression testing.
- Maintain supported Windows x64 and x86 builds with targeted compatibility testing.
- Review improvements from related projects, preserving attribution and applicable licensing.

## Current development status

The current development line is **1.19.4**, built for Windows x64 and x86 using .NET Framework 4.8. Work is maintained on the `fernando-development` branch of this fork. The new x64 build has been tested side by side with the earlier x86 installation, including real library use.

Recent local improvements include:

- Defensive handling of stale image controls to prevent image-picker crashes.
- A dedicated movie artwork-only workflow (`Ctrl+I`), avoiding unnecessary metadata retrieval.
- A separate full interactive movie scrape (`Ctrl+Shift+I`).
- Verified thumbnail and original-image cache reuse.
- TMDB request timing diagnostics.
- TMDbLib 1.9.2 and safer manual ID verification for movies, TV shows and collections.
- Improved progress indicators and cancellation behavior throughout interactive scraping.
- Removal of legacy donation controls and links, with original developer credits retained.

The development history includes recovery checkpoints for scraper reliability, automatic parallel metadata retrieval, intelligent text merging, artwork handling, library scanning and database cleanup. Checkpoint 56 (`fernando-1.11.2-x86-release-dependencies`) preserves the production-accepted public pre-release, with updated FFmpeg, retired obsolete dependencies and verified third-party notices.

The latest development checkpoint, `fernando-1.19.4-x64-language-regions`, reads audio and subtitle languages with a region, ignores modules of old versions and keeps changes that only concern Ember away from Kodi. Since 1.14.9 Ember can also compare movie sets with TMDB, take ratings from the data file of IMDb and send missed changes to a Kodi that was switched off. It was accepted on x64 and fixture-tested on both architectures. The published 1.19.4 portable builds contain it.

See the [development changelog](docs/FERNANDO-DEVELOPMENT-CHANGELOG.md) for changes and validation evidence, and the [development roadmap](docs/DEVELOPMENT-ROADMAP.md) for planned work and known limitations.

## Related repositories and development references

We acknowledge the following projects as important parts of Ember's history or useful sources for comparative research:

| Repository | Relevance |
| --- | --- |
| [DanCooper/Ember-MM-Newscraper](https://github.com/DanCooper/Ember-MM-Newscraper) | Our upstream project and the principal reference for the established Ember 1.x codebase. |
| [nagten/Ember-MM-Newscraper](https://github.com/nagten/Ember-MM-Newscraper) | Continued community development, including IMDb scraper fixes and newer dependency work. |
| [vbnet-benchmark/Ember-MM-Newscraper](https://github.com/vbnet-benchmark/Ember-MM-Newscraper) | An additional repository snapshot for comparison. |
| [justme75ac/Ember-MM-Newscraper_old](https://github.com/justme75ac/Ember-MM-Newscraper_old) | Historical development snapshot and reference for changes beyond the original default branch. |
| [DanCooper/Ember-MM-New](https://github.com/DanCooper/Ember-MM-New) | Archived earlier development of Ember Media Manager. |
| [Heyman1Niceshot/Ember-MM-Newscraper](https://github.com/Heyman1Niceshot/Ember-MM-Newscraper) | Active development with Kodi 22, TVmaze, TVDB v4 and yt-dlp work. |
| [adultmm/Ember-MM-Newscraper](https://github.com/adultmm/Ember-MM-Newscraper/tree/1.9.x-DEV) | Active development on its `1.9.x-DEV` branch. |
| [dyster/Ember-MM-Newscraper](https://github.com/dyster/Ember-MM-Newscraper) | Crash fixes from 2025 and an unfinished .NET 8 conversion. |

These links are research references, not a claim that all their changes have been merged into this project. Proposed changes are reviewed individually and tested before integration.

## Ember 2.0 — future research

DanCooper's unfinished [2.0.0_WIP branch](https://github.com/DanCooper/Ember-MM-Newscraper/tree/2.0.0_WIP) contains substantial work on the database, add-on architecture, editing dialogs and other core components.

We intend to explore this branch separately to understand what was implemented, whether it can be built and run today, and which ideas may benefit our 1.x maintenance work.

Experimental 2.0 development will remain isolated from the working 1.x codebase and production libraries. It is not currently a replacement for the 1.x application.

## Contributing and reporting issues

Bug reports, reproducible test cases, technical suggestions and focused contributions are welcome through [GitHub Issues](https://github.com/SirRedwind/Ember-MM-Newscraper/issues) and pull requests, where enabled.

When reporting a bug, please include the application version and architecture, steps to reproduce, expected and actual behavior, and relevant log or exception details. Remove API keys, credentials and other private information before sharing logs.

Our development principles are simple: favor focused fixes, avoid unnecessary complexity, preserve existing functionality, and validate changes with reproducible tests. Protect user data and maintain backward compatibility wherever practical.

## Credits and licensing

Ember Media Manager was originally created by Jason "nul7" Schnitzler, with Nuno "Zordor" Novais and the original project contributors. DanCooper maintained the Ember 1.x codebase alongside m.savazzi, Cocotus, and the many contributors, translators and community members who have maintained and improved Ember over the years. SirRedwind maintains this independent development fork.

We also recognize the independent maintainers and contributors to the related repositories listed above. Their work is a valuable part of Ember's continued history.

This fork does not claim authorship of the original application. Original copyright notices, acknowledgments, developer credits and applicable license terms are retained.

Ember Media Manager is distributed under the GNU General Public License; see the included [GPL license text](EmberMediaManager/License.txt). Third-party components remain subject to their respective licenses.

---

**Our objective: keep classic Ember alive — more stable, more responsive, and easier to use, without losing what made it worth preserving.**
