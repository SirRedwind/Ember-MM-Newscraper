# Ember Media Manager 1.14.9 (SirRedwind)

Windows x64 and x86 portable builds, .NET Framework 4.8. This independent fork continues the Ember Media Manager 1.x application.

## Fixed: "Module could not be loaded" after downloading

Windows marks files that come from a downloaded ZIP, and Ember then refused to load nearly all of its modules ("An attempt was made to load an assembly from a network location"). 1.14.9 loads them. If you saw this with an earlier version, just update. Your module settings are kept.

## You always see what happens

- **Nothing to scrape:** Ember now says why, for example because the selected movies are locked, and how to unlock them. Before, nothing happened at all.
- **While scraping**, a box shows the title, the position ("3 of 7"), a progress bar and *Cancel Scraper*. It uses the colors of your theme.
- **After scraping several items**, a window lists what was skipped or failed, with the reason. It only appears if there is something to tell.
- **Errors in the background** are counted in red at the top right. Click the number to see them. The old error window, which could send your log to a public website, is gone.
- NFO and image files that could not be saved are reported. Before, this was only written to the log.
- *Change Movie Artwork* offers to scrape a movie that was not identified yet.
- A Kodi that is switched off is named in a short notice.

## Cancel works

- **Cancel** stops a scrape within a moment. It used to wait for the running request and all images of the item.
- An item is saved completely or not at all. What was finished before you cancelled is kept.
- One item without an ID no longer ends the whole scrape of sets, TV shows, seasons or episodes.

## Faster

Measured with a library of 4,133 movies:

- **Starting Ember:** 4 seconds instead of 8.
- **Saving movies to the database:** 0.6 seconds instead of 1.6 for 200 movies.
- **Images** of an item are downloaded four at a time instead of one after another.
- Preparing a library scan takes a moment instead of a second.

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
- Changes that are saved while a Kodi is switched off are not sent later. Refresh the movie or TV show in that Kodi.
- IMDb often blocks automatic requests. Ember notes it in the log, waits, and continues with the other providers.
- Some YouTube trailers and artwork links of providers may not be available.
- The x64 build is used daily with a real library. The x86 build has passed the same automatic tests, but has not been used daily.

## Thanks

To **movieview**, who reported the modules that were not loaded, and to everyone who writes in the Kodi forum.

Ember Media Manager was created by Jason "nul7" Schnitzler and continued by Nuno "Zordor" Novais, DanCooper, m.savazzi, Cocotus and many other contributors and translators. SirRedwind maintains this independent fork under the GNU GPL.

- [Source code of this version](https://github.com/SirRedwind/Ember-MM-Newscraper/tree/v1.14.9-sirredwind.1)
- [License](https://github.com/SirRedwind/Ember-MM-Newscraper/blob/v1.14.9-sirredwind.1/EmberMediaManager/License.txt) and [third-party notices](https://github.com/SirRedwind/Ember-MM-Newscraper/blob/v1.14.9-sirredwind.1/docs/THIRD-PARTY-NOTICES.md)
- [Sources of the included components](https://github.com/SirRedwind/Ember-MM-Newscraper/tree/v1.14.9-sirredwind.1/docs/third-party-sources)
- [Questions and feedback](https://github.com/SirRedwind/Ember-MM-Newscraper/discussions)
