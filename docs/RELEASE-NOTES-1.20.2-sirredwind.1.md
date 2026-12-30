# Ember Media Manager 1.20.2 (SirRedwind)

Windows x64 and x86 portable builds, .NET Framework 4.8. This independent fork continues the Ember Media Manager 1.x application.

This version fixes files with several episodes, like `Show S01E01E02` or `Show S01E01-E02`.

## Kodi Interface

- *Get Watched State* for one show, season or episode skipped both parts of such a file. It works now.
- Changes to such episodes did not reach Kodi if it had both parts ("NOT found in host database" in the log). Each part is updated now.
- If Kodi only had one part of the file, Ember could write the details of another part over it. Ember now lets Kodi scan the folder first, and each part gets its own details.

Episodes that Kodi missed because of this are updated the next time you scrape them.

## Library

- If the NFO file only described one part, Ember showed the same episode twice. Each part has its own number now.
- *Reload* could lose one of the parts when a file got another episode, for example after renaming `S02E18 E19` to `S02E18-E19`. Both are kept now.

If an episode is listed twice in your library: select both, right-click, *Reload*. Then select them again and scrape them.

## Install or update

**New installation:** Windows needs .NET Framework 4.8. Download the x64 ZIP for 64-bit Windows, or the x86 ZIP for 32-bit Windows. Extract it into a folder you can write to and start `Ember Media Manager.exe`.

**Update:**

1. Close Ember and make a copy of its whole folder.
2. Extract the ZIP into a new, separate folder.
3. Copy the contents of its `Ember Media Manager` folder over your existing one. Do not delete your existing folder, it holds your `Profiles` with the settings and the database.

This version also contains everything of [1.20.0](https://github.com/SirRedwind/Ember-MM-Newscraper/releases/tag/v1.20.0-sirredwind.1), which added HDR and a thumbnail for each episode of a file.

If you use the *Kodi Interface* and come from 1.13.7 or older, please read the [notes of 1.14.5](https://github.com/SirRedwind/Ember-MM-Newscraper/releases/tag/v1.14.5-sirredwind.1) first. If you come from 1.12.1 or older, please also read the [notes of 1.13.6](https://github.com/SirRedwind/Ember-MM-Newscraper/releases/tag/v1.13.6-sirredwind.1). If you change from x86 to x64, Ember may read the media information of your files again.

Each ZIP has a SHA-256 checksum beside it. The ZIP also contains a checksum list of the application files, the licenses and the third-party source materials.

## Known limitations

- Kodi 18 and newer are supported. Only Kodi 22 was tested while running, Kodi 18 to 21 were checked in their source code.
- HDR has only been tested with small generated videos, not with real HDR movies.
- IMDb often blocks automatic requests. Ember notes it in the log, waits, and continues with the other providers. For IMDb ratings, use *Tools > Update IMDb Ratings*.
- Some YouTube trailers and artwork links of providers may not be available.
- The x64 build is used daily with a real library. The x86 build has passed the same automatic tests, but has not been used daily.

## Thanks

To **bobrap**, who reported the missing watched marks and sent the file names that led to the cause, and to everyone who writes in the Kodi forum.

Ember Media Manager was created by Jason "nul7" Schnitzler and continued by Nuno "Zordor" Novais, DanCooper, m.savazzi, Cocotus and many other contributors and translators. SirRedwind maintains this independent fork under the GNU GPL.

- [Source code of this version](https://github.com/SirRedwind/Ember-MM-Newscraper/tree/v1.20.2-sirredwind.1)
- [License](https://github.com/SirRedwind/Ember-MM-Newscraper/blob/v1.20.2-sirredwind.1/EmberMediaManager/License.txt) and [third-party notices](https://github.com/SirRedwind/Ember-MM-Newscraper/blob/v1.20.2-sirredwind.1/docs/THIRD-PARTY-NOTICES.md)
- [Sources of the included components](https://github.com/SirRedwind/Ember-MM-Newscraper/tree/v1.20.2-sirredwind.1/docs/third-party-sources)
- [Questions and feedback](https://github.com/SirRedwind/Ember-MM-Newscraper/discussions)
