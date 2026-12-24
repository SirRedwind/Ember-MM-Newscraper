# Ember Media Manager 1.13.6 (SirRedwind)

Windows x64 and x86 portable builds, .NET Framework 4.8. This independent fork continues the Ember Media Manager 1.x application.

## Please update if you use 1.12.1 or older

*Tools > Rewrite Content > All Items* and other saves could delete images, trailers and themes that were beside your media but not in Ember's database. In 1.13.6 these files are kept and added to the database. Until you have updated, please do not use *Rewrite Content > All Items*.

## Your files and library are better protected

- A failed download or write no longer removes the existing image, theme or trailer. Ember lists the images that could not be saved.
- *Clean Database* keeps your library when a drive or NAS is offline. Before, it removed every movie and episode it could not find.
- Ember backs up its database on the first start of each day and before each cleaning. *Tools > Restore Database* brings a copy back.
- An NFO file that Ember cannot read is left unchanged when it is scanned. Before, it was renamed to `.info`.
- Renaming a movie such as *Rocky* no longer also renames *Rocky 2* in the same folder.
- The recycle bins and snapshots of a NAS are no longer scanned.

## Kodi

- **Extrafanarts for current Kodi versions.** Ember can save them as `fanart1.jpg`, `fanart2.jpg` and so on, instead of in the folder `extrafanart`. The option is off by default. It is on the Kodi tab where you choose the image file names, separately for movies and TV shows.
- **Movie set artwork in one central folder**, with a subfolder for each set. Ember now explains when no folder is set, and set names such as *Mission: Impossible Collection* work. A `set.nfo` with title and plot is written too.
- **Kodi 22:** each episode of a video with several episodes gets its own NFO, because Kodi 22 needs it. *Tools > Rewrite TV Show Content > Missing NFOs of Files with Several Episodes (Kodi 22)* creates the missing ones for your existing library and changes nothing else. This was checked with Kodi 22 RC2.
- Tags in an NFO that Ember does not use are kept, and `originallanguage` is written for titles scraped from TMDb.

## Other corrections

- TVDB finds shows by name again. TheTVDB's old search no longer returns results, so Ember searches TMDb and then takes the details from TheTVDB. No new key is needed.
- The language flag and the language in the NFO appear again.
- *Change Episode* works again, and so does replacing an image with a double right-click in the main window.
- Saving movies and movie sets is much faster. A set with 27 movies took 0.8 instead of 11.9 seconds in our test.
- Tag Manager removes movies and TV shows from a tag properly.
- Ember tells you when a module cannot be loaded, and which TV files were not added because their names have no season and episode number.
- The command line options `-updatemovies` and `-updatetvshows` scan all sources again.

## Install or update

**New installation:** Windows needs .NET Framework 4.8. Download the x64 ZIP for 64-bit Windows, or the x86 ZIP for 32-bit Windows. Extract it into a folder you can write to and start `Ember Media Manager.exe`.

**Update:**

1. Close Ember and make a copy of its whole folder.
2. Extract the ZIP into a new, separate folder.
3. Copy the contents of its `Ember Media Manager` folder over your existing one. Do not delete your existing folder, it holds your `Profiles` with the settings and the database.

If you change from x86 to x64, Ember may read the media information of your files again.

Each ZIP has a SHA-256 checksum beside it. The ZIP also contains a checksum list of the application files, the licenses and the third-party source materials.

## Known limitations

- IMDb sometimes blocks automatic requests. Ember reports it, waits, and continues with the other providers.
- Some YouTube trailers and artwork links of providers may not be available.
- Kodi may need a *Refresh* of a movie or TV show before it shows new extrafanarts.
- The x64 build is used daily with a real library. The x86 build has passed the same automatic tests, but has not been used daily.

## Thanks

To bobrap and FumbDuck, who reported problems in the Kodi forum, and to the developers of the nagten, dyster and Heyman1Niceshot forks, whose work was a useful reference.

Ember Media Manager was created by Jason "nul7" Schnitzler and continued by Nuno "Zordor" Novais, DanCooper, m.savazzi, Cocotus and many other contributors and translators. SirRedwind maintains this independent fork under the GNU GPL.

- [Source code of this version](https://github.com/SirRedwind/Ember-MM-Newscraper/tree/v1.13.6-sirredwind.1)
- [License](https://github.com/SirRedwind/Ember-MM-Newscraper/blob/v1.13.6-sirredwind.1/EmberMediaManager/License.txt) and [third-party notices](https://github.com/SirRedwind/Ember-MM-Newscraper/blob/v1.13.6-sirredwind.1/docs/THIRD-PARTY-NOTICES.md)
- [Sources of the included components](https://github.com/SirRedwind/Ember-MM-Newscraper/tree/v1.13.6-sirredwind.1/docs/third-party-sources)
- [Questions and feedback](https://github.com/SirRedwind/Ember-MM-Newscraper/discussions)
