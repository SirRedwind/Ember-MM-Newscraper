# Ember Media Manager 1.19.1 (SirRedwind)

Windows x64 and x86 portable builds, .NET Framework 4.8. This independent fork continues the Ember Media Manager 1.x application.

## Fixed: scraping one season closed Ember

Versions 1.14.7 to 1.14.9 stopped with "Column 'SeasonText' does not belong to table" when you scraped a season. Nothing was scraped or saved when it happened, so your library is not affected. If you use 1.14.9, please update.

## New tools

- **Update Movie Collections** (*Tools*) compares your movie sets with the collections of TMDB: movies missing from their collection, and collections that have another name now. You see a list with boxes to tick, and nothing changes before you confirm. Locked movies stay locked.
- **Update IMDb Ratings** (*Tools*) takes ratings and votes from the data file that IMDb offers for personal and non-commercial use. It shows first what would change, and can write the new ratings to your NFO files.
- **Add Movie IDs from List** (*Tools*) gives TMDB or IMDb IDs to movies that have none, from a text file.

Ember makes a copy of the database before each of them. You find the copies in *Restore Database*.

## Kodi Interface

- **Kodi was switched off?** Ember remembers the changes and sends them when that Kodi is running again, also after a restart of Ember.
- A library scan that is running in Kodi is no longer stopped by an update from Ember.
- *Get Watched State* now also refreshes the watched mark of the show and its seasons in the list, not only of the episodes.
- Movies with a comma in the file name are found. If Kodi has joined files like *Part 1* and *Part 2* to one movie, Ember explains it.
- Every update that fails is listed with its reason. Ember no longer waits endlessly for a Kodi that does not report the end of its scan.

## Library

- After a library update, Ember lists entries whose file is gone and offers to remove them. Your files are not touched, and drives or folders that cannot be read are left alone.
- Changing a source no longer loads the whole library again without asking.
- New option for a movie source: *Keep original titles*.
- New option of the TMDB scraper for movies: a second language if there is no plot in the first one.
- Paths of more than 260 characters work if Windows allows them. Otherwise Ember lists the files it cannot read.
- The IDs of actors in existing NFO files are kept.

## Fewer messages

- Many messages of the same kind are shown as one.
- New movies without an NFO file, and images that a website no longer has, are no longer reported as errors.

## Install or update

**New installation:** Windows needs .NET Framework 4.8. Download the x64 ZIP for 64-bit Windows, or the x86 ZIP for 32-bit Windows. Extract it into a folder you can write to and start `Ember Media Manager.exe`.

**Update:**

1. Close Ember and make a copy of its whole folder.
2. Extract the ZIP into a new, separate folder.
3. Copy the contents of its `Ember Media Manager` folder over your existing one. Do not delete your existing folder, it holds your `Profiles` with the settings and the database.

If you use the *Kodi Interface* and come from 1.13.7 or older, please read the [notes of 1.14.5](https://github.com/SirRedwind/Ember-MM-Newscraper/releases/tag/v1.14.5-sirredwind.1) first. If you come from 1.12.1 or older, please also read the [notes of 1.13.6](https://github.com/SirRedwind/Ember-MM-Newscraper/releases/tag/v1.13.6-sirredwind.1). If you change from x86 to x64, Ember may read the media information of your files again.

Each ZIP has a SHA-256 checksum beside it. The ZIP also contains a checksum list of the application files, the licenses and the third-party source materials.

## Known limitations

- The Kodi Interface was tested with Kodi 22 RC2. Older Kodi versions have not been tested.
- IMDb often blocks automatic requests. Ember notes it in the log, waits, and continues with the other providers. For IMDb ratings, use *Tools > Update IMDb Ratings*.
- Some YouTube trailers and artwork links of providers may not be available.
- The x64 build is used daily with a real library. The x86 build has passed the same automatic tests, but has not been used daily.

## Thanks

To **movieview**, who reported the season crash with its log, to **bobrap**, whose comment led to the watched mark fix, and to everyone who writes in the Kodi forum.

Ember Media Manager was created by Jason "nul7" Schnitzler and continued by Nuno "Zordor" Novais, DanCooper, m.savazzi, Cocotus and many other contributors and translators. SirRedwind maintains this independent fork under the GNU GPL.

- [Source code of this version](https://github.com/SirRedwind/Ember-MM-Newscraper/tree/v1.19.1-sirredwind.1)
- [License](https://github.com/SirRedwind/Ember-MM-Newscraper/blob/v1.19.1-sirredwind.1/EmberMediaManager/License.txt) and [third-party notices](https://github.com/SirRedwind/Ember-MM-Newscraper/blob/v1.19.1-sirredwind.1/docs/THIRD-PARTY-NOTICES.md)
- [Sources of the included components](https://github.com/SirRedwind/Ember-MM-Newscraper/tree/v1.19.1-sirredwind.1/docs/third-party-sources)
- [Questions and feedback](https://github.com/SirRedwind/Ember-MM-Newscraper/discussions)
