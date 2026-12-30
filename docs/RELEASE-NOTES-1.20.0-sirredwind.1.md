# Ember Media Manager 1.20.0 (SirRedwind)

Windows x64 and x86 portable builds, .NET Framework 4.8. This independent fork continues the Ember Media Manager 1.x application.

## HDR

- Ember reads the HDR type of your videos now: Dolby Vision, HDR10+, HDR10 or HLG. It shows a badge after the resolution, lists the type in the meta data, and saves it in the NFO file, where Kodi 20 and newer read it.
- Files that are already in your library need a new scan of their meta data. For movies: select them, right-click, *(Re)Scrape Selected Movies*, then *Meta Data Only*.
- You can change the type by hand in the stream editor.
- This part was tested with small generated videos, not with real HDR movies. If a type is missing or wrong, please write in the Kodi forum or on GitHub, with the MediaInfo text of the file.

## Files with several episodes

- Each episode gets its own thumbnail, for example `Show S02E01-E02-S02E01-thumb.jpg`. Kodi 22 looks for these and ignores the shared one. Ember still saves the shared one for older Kodi versions.
- Episodes that are already in your library get theirs when you scrape their posters again. Select the episodes, right-click, *(Re)Scrape Selected Episodes*, then *Poster Only*.
- After renaming such a file, Ember kept the old NFO and image names for one of the episodes. Both are updated now.

## Supported Kodi versions

- Kodi 18 and newer. The files and the *Kodi Interface* are tested with Kodi 22 RC2, and were compared with the source code of Kodi 18 to 21.

## Install or update

**New installation:** Windows needs .NET Framework 4.8. Download the x64 ZIP for 64-bit Windows, or the x86 ZIP for 32-bit Windows. Extract it into a folder you can write to and start `Ember Media Manager.exe`.

**Update:**

1. Close Ember and make a copy of its whole folder.
2. Extract the ZIP into a new, separate folder.
3. Copy the contents of its `Ember Media Manager` folder over your existing one. Do not delete your existing folder, it holds your `Profiles` with the settings and the database.

This version also contains everything of [1.19.4](https://github.com/SirRedwind/Ember-MM-Newscraper/releases/tag/v1.19.4-sirredwind.1), which added languages with a region.

If you use the *Kodi Interface* and come from 1.13.7 or older, please read the [notes of 1.14.5](https://github.com/SirRedwind/Ember-MM-Newscraper/releases/tag/v1.14.5-sirredwind.1) first. If you come from 1.12.1 or older, please also read the [notes of 1.13.6](https://github.com/SirRedwind/Ember-MM-Newscraper/releases/tag/v1.13.6-sirredwind.1). If you change from x86 to x64, Ember may read the media information of your files again.

Each ZIP has a SHA-256 checksum beside it. The ZIP also contains a checksum list of the application files, the licenses and the third-party source materials.

## Known limitations

- Kodi 18 to 21 were checked in their source code only, not while running.
- IMDb often blocks automatic requests. Ember notes it in the log, waits, and continues with the other providers. For IMDb ratings, use *Tools > Update IMDb Ratings*.
- Some YouTube trailers and artwork links of providers may not be available.
- The x64 build is used daily with a real library. The x86 build has passed the same automatic tests, but has not been used daily.

## Thanks

To **M S G**, who asked for HDR, to **Viper_1st**, who pointed out how Kodi 22 handles files with several episodes, and to everyone who writes in the Kodi forum.

Ember Media Manager was created by Jason "nul7" Schnitzler and continued by Nuno "Zordor" Novais, DanCooper, m.savazzi, Cocotus and many other contributors and translators. SirRedwind maintains this independent fork under the GNU GPL.

- [Source code of this version](https://github.com/SirRedwind/Ember-MM-Newscraper/tree/v1.20.0-sirredwind.1)
- [License](https://github.com/SirRedwind/Ember-MM-Newscraper/blob/v1.20.0-sirredwind.1/EmberMediaManager/License.txt) and [third-party notices](https://github.com/SirRedwind/Ember-MM-Newscraper/blob/v1.20.0-sirredwind.1/docs/THIRD-PARTY-NOTICES.md)
- [Sources of the included components](https://github.com/SirRedwind/Ember-MM-Newscraper/tree/v1.20.0-sirredwind.1/docs/third-party-sources)
- [Questions and feedback](https://github.com/SirRedwind/Ember-MM-Newscraper/discussions)
