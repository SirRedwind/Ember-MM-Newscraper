# Ember Media Manager 1.19.4 (SirRedwind)

Windows x64 and x86 portable builds, .NET Framework 4.8. This independent fork continues the Ember Media Manager 1.x application.

## Languages of audio and subtitles

- Newer MKV files can have a language with a region, like *English (US)* or *Portuguese (BR)*. Ember did not understand them: the audio had no flag, and such subtitles were missing. Both work now.
- Files that are already in your library have to be read again. For movies: select them, right-click, *(Re)Scrape Selected Movies*, then *Meta Data Only*.
- Impossible channel counts of a few AAC files, like 17 or 22, are ignored.

## Kodi Interface

- Locking, unlocking or changing the scraper language of a TV show only concerns Ember, so nothing is sent to Kodi any more. This also makes it much faster.
- Episodes with an empty director or writer no longer fail in Kodi with error -32602.
- *Get Watched State* for the whole library gives each part of a double episode its own mark.
- If Kodi does not answer while Ember asks about a running scan, Ember asks again and does not continue in the middle of the scan.

## Library

- *Clean Database* and the question about missing files keep movies in folders that are there but cannot be read, for example because of access rights. The message names such folders.
- If a folder with movies cannot be read during an update, Ember tells you, and new movies in it are found the next time.

## Updating from an old version

- Modules left over from older versions, like the old *Tag Manager*, are ignored and no longer show an error. The Tag Manager is a part of Ember now.

## Install or update

**New installation:** Windows needs .NET Framework 4.8. Download the x64 ZIP for 64-bit Windows, or the x86 ZIP for 32-bit Windows. Extract it into a folder you can write to and start `Ember Media Manager.exe`.

**Update:**

1. Close Ember and make a copy of its whole folder.
2. Extract the ZIP into a new, separate folder.
3. Copy the contents of its `Ember Media Manager` folder over your existing one. Do not delete your existing folder, it holds your `Profiles` with the settings and the database.

This version also contains everything of [1.19.1](https://github.com/SirRedwind/Ember-MM-Newscraper/releases/tag/v1.19.1-sirredwind.1), which fixed a crash when you scrape one season.

If you use the *Kodi Interface* and come from 1.13.7 or older, please read the [notes of 1.14.5](https://github.com/SirRedwind/Ember-MM-Newscraper/releases/tag/v1.14.5-sirredwind.1) first. If you come from 1.12.1 or older, please also read the [notes of 1.13.6](https://github.com/SirRedwind/Ember-MM-Newscraper/releases/tag/v1.13.6-sirredwind.1). If you change from x86 to x64, Ember may read the media information of your files again.

Each ZIP has a SHA-256 checksum beside it. The ZIP also contains a checksum list of the application files, the licenses and the third-party source materials.

## Known limitations

- The Kodi Interface was tested with Kodi 22 RC2. Older Kodi versions have not been tested.
- IMDb often blocks automatic requests. Ember notes it in the log, waits, and continues with the other providers. For IMDb ratings, use *Tools > Update IMDb Ratings*.
- Some YouTube trailers and artwork links of providers may not be available.
- The x64 build is used daily with a real library. The x86 build has passed the same automatic tests, but has not been used daily.

## Thanks

To **M S G**, who reported the missing languages and the old module, to **bobrap**, whose comment led to the watched mark fix, to **Viper_1st**, whose own version pointed to the unreadable folders and the silent Kodi, and to everyone who writes in the Kodi forum.

Ember Media Manager was created by Jason "nul7" Schnitzler and continued by Nuno "Zordor" Novais, DanCooper, m.savazzi, Cocotus and many other contributors and translators. SirRedwind maintains this independent fork under the GNU GPL.

- [Source code of this version](https://github.com/SirRedwind/Ember-MM-Newscraper/tree/v1.19.4-sirredwind.1)
- [License](https://github.com/SirRedwind/Ember-MM-Newscraper/blob/v1.19.4-sirredwind.1/EmberMediaManager/License.txt) and [third-party notices](https://github.com/SirRedwind/Ember-MM-Newscraper/blob/v1.19.4-sirredwind.1/docs/THIRD-PARTY-NOTICES.md)
- [Sources of the included components](https://github.com/SirRedwind/Ember-MM-Newscraper/tree/v1.19.4-sirredwind.1/docs/third-party-sources)
- [Questions and feedback](https://github.com/SirRedwind/Ember-MM-Newscraper/discussions)
