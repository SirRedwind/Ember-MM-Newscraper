# Ember Media Manager 1.14.5 (SirRedwind)

Windows x64 and x86 portable builds, .NET Framework 4.8. This independent fork continues the Ember Media Manager 1.x application.

## Please update if you use the Kodi Interface

In 1.13.7 and older, every update that the *Kodi Interface* module sent to Kodi reset the watched mark, the last played date and your own rating, and removed numbered fanart and online images. Please keep the module disabled until you have updated. If it was never enabled, nothing happened to your Kodi library.

## Kodi Interface

The module was repaired and tested with Kodi 22 RC2.

- **Your Kodi data is kept.** Ember only sends what it knows. It never removes a watched mark, and it leaves images alone that it does not manage.
- **Several Kodis** can be updated after each save, for example this computer and a media PC, each with its own folders. A Kodi that is switched off is skipped.
- **Read Sources from Kodi** finds the matching Kodi folder for each Ember source by its contents, also if the paths are completely different, such as `G:\Movies` and `smb://nas/Movies`. It lists the folders it did not find.
- **The Kodi home screen** shows changes at once, not only after the next library scan.
- **One message after a save** instead of one for each season and episode. Items that could not be updated are listed in a window with *Try Again*.
- **Saving a TV show** sends each season and episode once instead of twice. A show with 101 episodes took 16 seconds instead of a minute in our test.
- Removing an item from Ember no longer removes it from Kodi, unless you enable the new option *Also remove from Kodi*.

If you already have a Kodi in the settings, open it with *Edit*, click *Read Sources from Kodi* and check the folders.

## Library

- **Two episodes in one video:** removing one of them no longer removes the other one with the next *Clean Database*. Ember repairs its database when it starts. If an episode was lost earlier, a scan brings it back.
- **Folders after a disc folder** (`VIDEO_TS` or `BDMV`) are scanned completely again. Before, further movies in such folders could be missing.
- **Scanning a single TV show** also finds videos in folders inside its season folders.
- **Correcting a wrong match** keeps the date added, the watched count and the last played date.

## Searching and images

- Selecting another search result before the poster of the previous one had arrived could end in the error "Parameter is not valid". This is fixed for TVDB and IMDb, and a result no longer shows the poster of another one.
- TVDB searches no longer leave out shows for which TMDb has no TVDB ID.
- The image selection of movie sets shows its first images at once. For a large set it took 28 seconds before.
- The notice about a new version only appears when there is really a newer download.

## Install or update

**New installation:** Windows needs .NET Framework 4.8. Download the x64 ZIP for 64-bit Windows, or the x86 ZIP for 32-bit Windows. Extract it into a folder you can write to and start `Ember Media Manager.exe`.

**Update:**

1. Close Ember and make a copy of its whole folder.
2. Extract the ZIP into a new, separate folder.
3. Copy the contents of its `Ember Media Manager` folder over your existing one. Do not delete your existing folder, it holds your `Profiles` with the settings and the database.

If you come from 1.12.1 or older, please also read the [notes of 1.13.6](https://github.com/SirRedwind/Ember-MM-Newscraper/releases/tag/v1.13.6-sirredwind.1). If you change from x86 to x64, Ember may read the media information of your files again.

Each ZIP has a SHA-256 checksum beside it. The ZIP also contains a checksum list of the application files, the licenses and the third-party source materials.

## Known limitations

- The Kodi Interface was tested with Kodi 22 RC2. Older Kodi versions have not been tested.
- Changes that are saved while a Kodi is switched off are not sent later. Refresh the movie or TV show in that Kodi.
- IMDb sometimes blocks automatic requests. Ember reports it, waits, and continues with the other providers.
- Some YouTube trailers and artwork links of providers may not be available.
- The x64 build is used daily with a real library. The x86 build has passed the same automatic tests, but has not been used daily.

## Thanks

To **Viper_1st**, who found the three library faults (shared videos, disc folders and season folders) and shared the source of *Ember 2027*, and to everyone who reported problems in the Kodi forum.

Ember Media Manager was created by Jason "nul7" Schnitzler and continued by Nuno "Zordor" Novais, DanCooper, m.savazzi, Cocotus and many other contributors and translators. SirRedwind maintains this independent fork under the GNU GPL.

- [Source code of this version](https://github.com/SirRedwind/Ember-MM-Newscraper/tree/v1.14.5-sirredwind.1)
- [License](https://github.com/SirRedwind/Ember-MM-Newscraper/blob/v1.14.5-sirredwind.1/EmberMediaManager/License.txt) and [third-party notices](https://github.com/SirRedwind/Ember-MM-Newscraper/blob/v1.14.5-sirredwind.1/docs/THIRD-PARTY-NOTICES.md)
- [Sources of the included components](https://github.com/SirRedwind/Ember-MM-Newscraper/tree/v1.14.5-sirredwind.1/docs/third-party-sources)
- [Questions and feedback](https://github.com/SirRedwind/Ember-MM-Newscraper/discussions)
