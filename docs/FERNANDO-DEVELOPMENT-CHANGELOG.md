# Fernando Development Technical Change Record

This document is a technical handover for the `fernando-development` branch. It records the reason for each maintenance change, the evidence used, and the remaining risks. It is intentionally more detailed than a release changelog.

The committed history covered here begins at `75ee9986d86c08b32e116a79c54b6d829c8abd3a`.

## Fanart.tv catalog model dependency removal

- The pre-release audit found no verified redistribution license for FanartTv 2.0.5. Its remaining application usage was limited to movie and TV catalog deserialization types. Replaced them with independent local data contracts containing only fields read by Ember's existing artwork projection, using the documented [Fanart.tv v3 API](https://api.fanart.tv/) JSON names. No package implementation code was copied. The existing HTTP client, credentials, deadlines, cancellation, caching and artwork selection remain in use.
- Removed the obsolete NuGet package and assembly references and the historical fixture's direct library usage. Movie-set retrieval uses the same request-local catalog client as movies and TV. The checkpoint 54 and corrected x86 fixtures each passed the same 36 complete projection assertions for movie, collection, show and season artwork, including SD/HD preferences, dimensions, language, likes, disc metadata, season order and neutral artwork. The corrected full fixture passed 69 assertions, including module dispatch, cache behavior, deadlines, cancellation and absence of a compiled FanartTv assembly reference. Live catalogs returned 21 movie posters, 40 TV posters and 100 season posters.
- Removed the stale library from the standard Release x86 folder before building. Build succeeded with zero warnings or errors. All 1,841 remaining release files passed SHA-256 verification against `.tmp/fanart-local-models/release-x86.sha256`. The only changed application file is `scraper.Image.FanartTV.dll`; `FanartTv.dll` is absent.
- Production acceptance is based on the user's confirmation of successful movie and TV artwork retrieval and movie artwork replacement. Movie-set and season artwork remain regression-tested, including the isolated live season catalog results above. All 1,841 production, standard and preserved Release x86 files matched, and the obsolete `FanartTv.dll` is absent from all three locations. Recovery checkpoint 55 is `fernando-1.11.2-x86-fanart-local-models`. Remaining pre-release dependency licensing review is pending.

## Clean-profile settings initialization

- The checkpoint 53 portable pre-release smoke test reproduced a first-launch `FileNotFoundException` in `Settings.Load` when the new profile lacked `Settings.xml`. The isolated seeded-default startup succeeded, identifying the settings initialization defect before database creation.
- Settings loading now initializes defaults only when reading the file reports `FileNotFoundException`. Other access failures propagate without replacing current settings. Existing XML still uses normal deserialization, legacy repair and the corruption backup path. Repair reads the complete original XML, and version migration saves after filename defaults have been initialized.
- The focused x86 fixture passed 28 assertions covering missing settings, persisted defaults, unchanged valid current-version XML, custom settings, legacy language and enum migration, signed list column labels, malformed and empty-file backups, sharing violations and inaccessible paths. Two isolated application launches with the same initially empty profile reached responsive main windows and exited normally. The first launch generated settings and an empty database, and a changed parallel setting persisted through restart. The combined startup log contained 72 entries, zero warnings or errors and two normal exits. SQLite integrity passed.
- Standard Release x86 built with zero errors and seven warnings. All 1,842 application files passed SHA-256 verification against `.tmp/settings-clean-profile/release-x86.sha256`.
- Production acceptance is based on the user's confirmation of successful startup and existing-profile compatibility. Missing-file initialization, legacy repair, corrupt-file backup, sharing violations and settings persistence on restart remain verified by isolated application and fixture tests. All 1,842 production, standard and preserved Release x86 files matched. Recovery checkpoint 54 is `fernando-1.11.2-x86-settings-clean-profile`. Public candidate repackaging and dependency licensing review remain pending.

## Standalone movie artwork write protection

- Reproduced a persistence defect in **Change Movie Artwork**. The legacy image writer swallowed a sharing violation, and the movie save returned the attempted filename. When an older file already occupied that destination, the artwork-only database save treated its existence as a successful write and redirected the artwork reference to stale content.
- The standalone movie artwork command now stages each primary artwork file in the destination directory and replaces an existing file only after completing the write. Failed destinations do not become the saved reference. If no destination succeeds, the existing reference remains intact. With multiple configured filenames, the last successfully written file is referenced. Existing resize, filename and backdrop settings remain supported.
- The isolated x86 fixture reproduced the baseline failure with six assertions and passed 15 corrected assertions covering new files, replacement, locked and read-only files, an unwritable destination, multiple filenames, retry, preservation of existing bytes, temporary-file cleanup and persisted references. SQLite integrity passed. Full movie scrapes, extra artwork, TV artwork and other persistence paths remain separate assignments.
- Standard Release x86 built with zero errors and seven warnings. All 1,842 release files passed SHA-256 verification against `.tmp/movie-artwork-persistence/release-x86.sha256`.
- Production acceptance on December 18 is based on the user's confirmation of successful artwork replacement through **Change Movie Artwork**. The production log contains 159 entries, including four image picker diagnostics, zero warnings or errors and normal application exit. Failed writes, retry and preserved database references remain fixture-tested. All 1,842 production, standard and preserved Release x86 files matched. Recovery checkpoint 53 is `fernando-1.11.2-x86-movie-artwork-write-protection`.

## TV episode scraper completion selection

- Corrected `Scraper_RunWorkerCompleted_TVEpisode` to refresh the current episode selection using the episode grid's own row index. The previous show-grid lookup could display another episode, clear the details or throw when no show was selected. The movie, movie set, TV show and season completion handlers already use their respective grids.
- The focused x86 WinForms fixture invoked the real completion handler with disposable media and isolated database copies. Checkpoint 51 reproduced the defect in 12 assertions. The corrected executable passed 13 assertions covering empty, changed, single and multiple episode selections, an empty show selection and a show index beyond the episode grid. The selected rows were preserved.
- Standard Release x86 built successfully. All 1,842 files match the new SHA-256 manifest at `.tmp/tv-episode-selection/release-x86.sha256`. Only `Ember Media Manager.exe` differs from checkpoint 51.
- Production acceptance is based on the user's confirmation that *Game of Thrones* S03E09 completed successfully and remained correctly selected after saving. The empty, changed and multiple selection cases remain fixture-tested. All 1,842 production, standard and preserved Release x86 files matched. Recovery checkpoint 52 is `fernando-1.11.2-x86-tv-episode-selection`.

## Clean Database person-reference protection and recovery

- Verified all ten person-link relationships in the current database schema. The pruning predicate now includes episode guest stars and show creators, and removes their dangling owner links alongside the other orphan-link cleanup statements. The existing indexed and set-based TV orphan cleanup remains intact.
- The saved pre-clean backup and current production database identify 389 incorrectly removed people, with 28 other deletions confirmed legitimate. The recovery tool `EmberAPI_Test/Fixtures/CleanDatabase/RecoverPeople.py` uses a validated plan in `.tmp/clean-db-people-recovery/recovery-plan.json`. It verifies both database hashes, restores only missing referenced people by their original IDs and any deleted person artwork, and checks integrity inside a transaction. Existing rows are protected from overwrite. The 9,554 previously missing referenced person IDs were already missing in the backup and are outside this recovery.
- The isolated copy restored all 389 exact person records, retained the 28 legitimate deletions and matched production across the other 46 tables. The corrected x86 cleanup passed 20 focused assertions, covering every person-reference relationship, genuine orphans, associated artwork, all 389 recovered people and unchanged missing-reference counts. SQLite integrity passed. The production database and pre-clean backup hashes remained unchanged. All 1,842 standard Release x86 files passed SHA-256 verification.
- Production sequence: manually deploy the standard release with Ember closed, verify all production release hashes, run the recovery tool first without `--apply` and confirm 389 people, then authorize the planned application. Keep Ember closed until database verification. After recovery, manually run **Tools → Clean Database** with all sources available and confirm that the recovered people survive. Checkpoint 51 remains pending production recovery and validation.
- The user manually deployed the corrected build. All 1,842 production hashes matched. Authorized production recovery committed exactly 389 original person records, retained the 28 legitimate deletions and preserved every existing person and all 46 unrelated logical tables. SQLite integrity passed and the resulting database SHA-256 matched the validated isolated recovery. All 20 configured media source roots were available. The original pre-clean backup is retained; final manual cleanup validation and checkpoint 51 remain pending.
- Production acceptance on December 17: the corrected cleanup and VACUUM completed in 95.67 seconds with zero cleanup errors and normal exit. SQLite integrity passed, all 389 recovered people retained their exact original records, all 28 legitimate deletions remained absent, and no new missing person IDs appeared. All 1,842 production, standard and preserved Release x86 files matched. Controlled 21.9-to-5.66-second comparative measurements remain fixture evidence. Recovery checkpoint 51 is `fernando-1.11.2-x86-clean-database-people`. The 9,554 historical missing IDs remain a separate deferred assessment.

## Clean Database TV orphan cleanup

- Timed the existing Clean Database operation on a production-sized isolated copy with disposable movie and TV files. Repeated correlated scans in the episode and file orphan cleanup accounted for 15,542 ms of the 21,900 ms baseline. The two SQL statements now use the file primary key and a set of referenced file IDs, retaining the missing-episode sentinel and empty-file-table behavior. Existing filesystem checks, source selection, deletion hooks, transaction and VACUUM remain in place.
- The controlled full cleanup took 5,658 ms after the change. The two orphan statements took 15 ms. All 47 logical tables matched the checkpoint build after cleanup, including missing-file and shared-episode handling. The SQL predicates also matched across 1,248 small edge cases. An injected orphan-delete failure rolled back every table to its starting contents. SQLite integrity passed for every isolated copy. All 1,842 Release x86 hashes were verified. Production NAS cleanup timing remains pending.
- On December 17 the tested release was deployed with Ember closed. All 1,842 production release hashes matched, and all 19 profile files remained byte-identical. The complete profile backup, active database integrity and 24 changed-file rollback copy were verified in `.tmp/production-clean-validation-20261217-194652`. All 20 configured media source roots were accessible in the host environment. Production cleanup has not yet been executed. Checkpoint 51 remains pending.
- Production completed cleanup and VACUUM in 80.00 seconds (movies 21.10 seconds, TV 58.03 seconds) with zero cleanup errors. The unrelated artwork HTTP 404 occurred after cleanup. All 1,842 deployed files matched, SQLite integrity passed, and all movie, set, episode and file rows were identical to the pre-clean copy. Eleven shows with zero episodes and their eleven seasons were removed, along with associated metadata and 417 person records under the existing cleanup rules.
- Logical reference validation found a legacy actor-pruning defect. The unchanged actor deletion predicate omits guest-star and creator links. Consequently, 630 surviving guest-star links across 117 episodes reference 388 removed people, and one creator link also references a removed person. The pre-clean backup contains the affected records. The orphan-query optimization is production-executed and remains fixture-equivalent, but full cleanup acceptance and checkpoint 51 are pending resolution of this defect.

## December 17 library scan path lookup

- The single-movie-folder scan repeatedly re-filtered directory files and normalized stacking markers for every existing movie path. The scanner now materializes each ordered candidate list once and uses source-scoped hash sets for existing movie and episode path membership. New movie keys update both the index and the existing public list. Path normalization, directory traversal, filtering, stacking and missing-file behavior retain their existing rules.
- Using an isolated database copy with 4,129 movies and 11,450 episode file paths, six already-known two-file movie folders took 31,219 ms before and 12 ms after. TV discovery across 603 local fixture files took 83 ms before and 6 ms after. Both builds passed the focused discovery and persistence assertions, produced identical movie, show and episode identities and metadata, retained missing entries and passed SQLite integrity checks. These are controlled local measurements. End-to-end NAS production timing remains pending. All 1,842 standard Release x86 files passed SHA-256 verification.
- Deployment verification confirmed that all 1,842 production, standard and preserved Release x86 files match. Recovery checkpoint 50 is `fernando-1.11.2-x86-library-scan-index`. The supplied December 8 log predates this build and contains no NAS library update evidence, so production scan acceptance remains pending.
- The superseding December 17 production log and user confirmation establish functional NAS scan acceptance. The 2,098 entries include 254 scanner directory validations, 11 successful episode matches, seven East Of Eden file-backed episode writes, 15 known IMDb HTTP 202 warnings, zero errors and normal exit. All 1,842 deployed files matched checkpoint 50 before the subsequent cleanup deployment. The observed scan routes use the optimized scanner; comparative timings, duplicate and missing-file behavior and database equivalence remain controlled-test evidence.

## December 17 artwork picker selection defaults

- The normal interactive artwork picker initialized its result from automatic preferred-artwork settings. When a keep-existing setting was disabled, opening the picker could therefore select a replacement before the user acted. Opening the picker now retains the current artwork and existing extra-image lists. Empty full-size artwork slots still receive the ranked defaults. The distinct preferred suggestions remain available through **Restore Preferred**, and explicit selection, removal and extra-image reordering continue to work. Automatic scraper preferences are unchanged.
- Extra-thumbnail order stays in the dialog's result list until OK, so cancellation cannot change the original indices. The focused x86 selection and persistence fixture passed 48 assertions across movies, movie sets, shows, standalone and whole-show TV children, extra artwork, selection, cancellation and actual isolated SQLite/disk persistence. The isolated database passed its integrity check. All 1,842 standard Release x86 files passed SHA-256 verification. Production acceptance is pending.
- Production acceptance on December 17 is based on the user's visual confirmation of the corrected selection behavior and the 13:52–13:53 picker log confirming normal default initialization and navigation. The log does not contain individual selected artwork identities. Explicit selection, removal, cancellation and persistence remain fixture-tested. All 1,842 production, standard and preserved Release x86 files matched. Recovery checkpoint 49 is `fernando-1.11.2-x86-artwork-picker-defaults`.

## December 17 unavailable Amazon actor artwork

- The ten December 15 HTTP 404 errors were traced to Henry Cavill's saved Amazon actor thumbnail in an isolated production database copy. The actor is linked to *The Witcher* show and 24 episodes, plus 16 movies. On December 17 two GETs to the exact stored URL returned HTTP 404 without redirects, while another Amazon artwork URL returned HTTP 200 with a JPEG response.
- Image downloads now remember exact Amazon `/images/M/` HTTP 404 responses for one hour in a bounded, process-local cache of 256 URLs. Both legacy and picker downloads reuse that result. The first failure is logged, later skips are traced. Local artwork, positive image caches, saved URL references and other hosts or temporary failures continue through the existing paths. Expiry permits a subsequent retry.
- The focused x86 loopback fixture passed 34 assertions covering repeated 404 suppression in both image loading paths, preservation of saved references and existing artwork, successful images, transient errors, exact URL scope, expiry and cache capacity. All 1,842 standard Release x86 files passed SHA-256 verification. Production UI acceptance of the correction is pending.
- Production acceptance on December 17 at 13:38 confirms one initial HTTP 404 for the saved actor URL followed by three traced skips within 14 seconds. All 1,842 production, standard and preserved Release x86 files matched. Preservation, expiry, capacity and temporary-failure handling remain fixture-tested. Recovery checkpoint 48 is `fernando-1.11.2-x86-amazon-artwork-404`.

## December 17 whole-show episode catalog parallel scheduling

- The existing TV parallel opt-in now overlaps adjacent confirmed-ID TVDB and TMDb whole-show episode catalogs in their safe configured order. TVDB retrieves its archive while TMDb uses a single request slot. TMDb can reuse the released slot for its existing two-request episode batches only after TVDB completes. Recovery uses the current identities after the provider batch drains. Alternate ordering, unconfirmed IDs, reverse dependency order and identification retain serial scheduling. Season metadata already returned in the catalogs, missing episodes, locks, intelligent text merging and serial persistence continue through the existing merge path.
- The isolated database fixture passed 50 targeted equivalence, ordering, cancellation and SQLite/NFO persistence assertions. Controlled whole-show retrieval took 529 ms serial and 356 ms parallel. The real TMDb and TVDB adapters passed 22 loopback assertions, including equivalent catalogs, language fallback, request counts, cancellation, slot reuse and deferred ID recovery. TMDb catalog retrieval used 14 requests in both modes (787 ms legacy and 785 ms with slot reuse). Database integrity and all 1,842 standard Release x86 hashes were verified. Production whole-show acceptance is pending.
- Production acceptance on December 17 at 13:18 for *Game of Thrones* confirms concurrent TVDB/TMDb whole-show catalogs, successful metadata retrieval in 22.0 seconds and 73 evaluated episodes with zero skips or replacements. All 146 text decisions retained the legacy values. Serial equivalence, positive replacements, cancellation and comparative timing remain fixture-tested. All 1,842 production, standard and preserved Release x86 files matched. Recovery checkpoint 47 is `fernando-1.11.2-x86-tv-whole-catalog-parallel`.

## December 17 standalone TV child parallel scheduling

- The existing automatic TV parallel opt-in now schedules adjacent, independently confirmed standalone episode providers in pairs, sharing the two-operation limit with show retrieval. TMDb and TVDB support direct aired-number episode requests with request-local settings and active cancellation. TMDb also supports prepared season retrieval. Currently it is the sole season metadata provider, so season requests remain serial until a compatible second provider is available. Alternate ordering, missing identities and identification recovery use the existing serial path. Provider reduction, locks, intelligent text decisions and persistence remain ordered. Whole-show episode scheduling is deferred.
- The isolated production database fixture passed 20 checks for equivalent metadata, reversed completion, locks, cancellation, identity and fallback. Controlled episode retrieval took 369 ms serial and 214 ms parallel. Two simulated season providers took 309 ms serial and 188 ms parallel. The real provider adapters passed 18 additional loopback checks for direct retrieval, request counts, eligibility and active cancellation. All 47 isolated database tables were unchanged and integrity checks passed. All 1,842 standard Release x86 files passed SHA-256 verification. Production UI acceptance remains pending.
- Production acceptance on December 17 at 12:34 for *The Witcher* S03E01 confirms concurrent TVDB/TMDb retrieval, both matching episode identities, successful metadata retrieval in 1.27 seconds and a verified merge evaluation with three candidates and zero replacements. IMDb was unavailable. Season scheduling, serial equivalence, cancellation and positive text replacements remain fixture-tested. All 1,842 production, standard and preserved Release x86 files matched. Recovery checkpoint 46 is `fernando-1.11.2-x86-tv-child-parallel`.

## December 16 verified episode text merging in whole-show scrapes

- **Apply verified season and episode text merges** also applies to episode text in whole-show metadata scrapes. The existing evaluator requires confirmed parent and episode identities, respects locks and provider priority, and keeps legacy text when language or completeness evidence is uncertain. Missing episodes follow the legacy path. Proposals are applied in memory after the serial merge and before the existing database and NFO save flow. No new requests or settings were added.
- The isolated x86 fixture passed 29 targeted checks covering actual text replacement, lock preservation, missing episodes, identity and language conflicts, cancellation and normal serialized SQLite and episode NFO persistence. All 1,842 files matched by SHA-256 across production, standard Release x86 and the preserved profile-free copy. Production accepted the standalone and whole-show evaluation paths on December 16. At 11:49, Shaerrawedd evaluated three candidates despite one unavailable provider and retained both legacy text fields. The Game of Thrones whole-show scrape evaluated 73 episodes and kept all 146 legacy text decisions, with no skips, proposals or replacements. Positive replacements and persistence remain fixture-tested. Recovery checkpoint 45 is `fernando-1.11.2-x86-tv-whole-episode-merge`.

## December 16 isolated episode provider failures

- IMDb returned an HTTP 202 WAF challenge for *A Grain of Truth*. The deployed episode evaluator skipped three returned candidates because of the global failure flag, although TVDB and TMDb matched the episode.
- Standalone verified episode evaluation now continues if a failed provider returns no metadata and allows the chain to continue. The log counts unavailable providers. A failed partial result or stop-chain request still blocks verified text application. Existing identity, lock, language and cancellation checks continue to govern replacements.

- The isolated x86 fixture passed 26 targeted assertions covering confirmed replacements, identity conflicts, locks, request-only language, partial results, chain termination and cancellation. All 1,842 Release x86 files passed SHA-256 verification. All 1,842 files matched production, standard Release x86 and the profile-free checkpoint. The standalone fix is accepted on targeted regression tests and verified deployment. The December 16 production log has no standalone rerun of the fix. The Game of Thrones whole-show diagnostic evaluated 73 episodes and reported zero proposals or replacements. This accepts whole-show diagnostic execution in production. Recovery checkpoint 44 is `fernando-1.11.2-x86-tv-episode-provider-failure`.

## December 16 child merge evaluation diagnostics

- Standalone interactive season and episode scrapes log one evaluation outcome with the candidate count, skip or decision reasons and the replacement count, including zero. Production verified the standalone diagnostics on December 16. Season 3 of The Witcher reported one candidate and zero replacements. A Grain of Truth reported three candidates and zero replacements after IMDb returned an HTTP 202 WAF challenge. The TVDB and TMDb episode identities matched. The whole-show aggregate remains fixture-tested. All 1,842 files matched the production, standard and profile-free copies. Recovery checkpoint 43 is `fernando-1.11.2-x86-tv-child-merge-diagnostics`.
- With **Log show metadata merge preview** enabled, a whole-show scrape with episode text fields compares confirmed, file-backed episode matches against the legacy result and emits one aggregate line. It uses the provider catalogs already returned and leaves metadata unchanged. Missing rows are excluded.
- The isolated x86 fixture passed 21 targeted checks covering evaluation skips, zero replacements, scoped identity, field locks and unchanged legacy output. Standard Release x86 passed SHA-256 verification for all 1,842 files.

## December 16 verified season and standalone episode text merges

- **Apply verified season and episode text merges** is a separate opt-in that defaults off in **Edit → Settings → TV Shows → Scrapers - Data → Scraper Fields - Global**. Normal standalone scrapes can replace a title or plot with verified language evidence, or complete a demonstrably truncated plot. Both paths require matching provider-scoped identities and respect field locks. Provider priority and legacy text win when evidence is uncertain. Preview commands remain read-only, and whole-show episode processing follows its existing path.
- Targeted Release x86 replay passed 31 checks on an isolated production database copy. It verified the off-by-default setting, confirmed and conflicting identities, both plot locks, uncertain request language, completeness, legacy preview behavior and normal SQLite and episode NFO persistence. SQLite integrity, IDs, coordinates, aired dates, ratings, artwork references and sibling rows were verified independently. Production data hashes were unchanged.
- All 1,842 files matched by SHA-256 across production, the standard Release x86 and the profile-free checkpoint copy. The saved production opt-in was enabled. Recovery checkpoint 42 is `fernando-1.11.2-x86-tv-child-merge-stage2`.

- Isolated live acceptance on The Witcher used TMDb for Season 3 and TVDB plus TMDb for the aired Season 1, Episode 2. With request-only language evidence, opt-in results matched the legacy merge. Title and plot locks preserved the seeded values. Unlocked text persisted in SQLite and the episode NFO, and database integrity, identities, ratings and artwork references were verified. Positive verified-text replacement remains fixture-tested. Production UI validation is pending.
- The interactive **(Re)Scrape Season** and **(Re)Scrape Episode** commands save after **OK** in their editors. **Cancel** discards the pending metadata.

## December 15 standalone episode merge preview and completion feedback

- Show, season and episode preview commands report completion, cancellation and failure in the main status bar and through Ember notifications when enabled. Failure messages distinguish an offline source, no provider result and unconfirmed identity. The existing show review dialog remains available after successful retrieval.
- **Preview Episode Metadata** uses the legacy merge on a disposable copy and compares title, plot and air date. The preview requires confirmed provider-scoped show and episode IDs and compatible ordering evidence. It distinguishes aired numbering, exact DVD coordinates, fractional DVD identity verified by ID, absolute numbering and a unique air-date match. Fractional values never supply an integer coordinate. Missing or conflicting evidence keeps the legacy choice. The log records provider priority, language evidence, completeness, locks and differences. TMDb and TVDB attach request or fallback language provenance without new requests. Season and episode replacements remain deferred.
- Use **TV Shows → The Witcher → Season 1 → Episode 2**, then right-click **Preview Episode Metadata**. In **Edit → Settings → TV Shows → Scrapers - Data**, verify a TV provider that returns episode metadata with title and plot enabled. Check the status and `[TV Episode Merge Preview]` in the log. Use **Cancel Scraper** during retrieval to check cancellation. The command does not open the editor or save metadata.
- The isolated x86 fixtures passed 44 episode and feedback assertions and 35 season assertions. Tests exercised the real episode worker, all ordering schemes, conflicting IDs, locked fields, insufficient language evidence and reversed provider order. TMDb and TVDB loopback tests checked provider evidence, date ambiguity, fallback, cancellation and existing preview and artwork paths. The standard Release x86 passed SHA-256 verification for all 1,842 shipped files. Production UI validation for this build is pending.
- The December 15 production log recorded ten `HTTP.DownloadImage` HTTP 404 responses for one `m.media-amazon.com/images/M/` artwork URL. The repeated failures occurred outside the three successful season preview retrievals. Artwork URL provenance and repeated attempts are deferred for investigation.

- On December 16, production accepted the preview build after SHA-256 verification of all 1,842 files. An aired episode preview confirmed TVDB and TMDb identities, and a Season 3 preview confirmed TMDb identity. Both runs logged three matching decisions with zero differences. The reported locale was request evidence. Alternate ordering, locks, completion outcomes and persistence safeguards were verified in fixtures. Recovery checkpoint 41 is `fernando-1.11.2-x86-tv-episode-merge-preview`.

## December 15 season metadata merge preview

- The standalone **Preview Season Metadata** command records the legacy and proposed title, plot and aired-field decisions. Proposals require a stored show ID, stored season ID, matching provider evidence and a compatible season number. Conflicts, unverified identities, field locks and insufficient language or completeness evidence retain the legacy choice. The diagnostic orders candidates by configured priority and compares against the normal season merge on a disposable copy. It runs without identification prompts, an editor or any database, NFO or artwork writes.
- The pinned TMDb season client supplies request and English fallback provenance. These labels leave returned language unverified and reuse the existing requests. Controlled candidates verified language preference and completion of the same truncated plot. The aired field reports its existing merge decision and lock. Intelligent episode merging and applying season proposals remain deferred.
- The x86 fixture passed 35 assertions on an isolated production database copy, including the real Season worker, lock, conflicting IDs, English variants, Spanish and Brazilian Portuguese evidence, ambiguous language, reversed candidates, cancellation and provider fallback. All 46 application database tables remained logically equivalent and the disposable media directory remained empty. TMDb passed 40 season-parent, eight air-date and 57 general regression assertions. Production database and settings hashes were unchanged. Standard Release x86 passed SHA-256 verification for all 1,842 shipped files.
- For production testing, open **Edit → Settings → TV Shows → Scrapers - Data** and verify the **TMDb** TV scraper is enabled with **Season → Title** and **Plot** checked. In **Scraper Fields - Global**, check **Title** and **Plot** in the **Seasons** column. Click **OK** if settings changed. Select *The Witcher* in **TV Shows**, select **Season 3** in the Seasons list, right-click and choose **Preview Season Metadata**. Wait for the progress to finish or click **Cancel Scraper** during retrieval. The command completes without a save prompt. In the current production log, find `[TV Season Merge Preview]` and verify three decisions, confirmed TMDb provenance and no unexpected difference. To test the season plot lock, temporarily check **Seasons → Lock** on the **Plot** row, repeat, verify `field=Plot` reports `lock=True`, then restore temporary settings.

- Production accepted the season preview on The Witcher, Season 3. Three runs logged nine matching decisions with confirmed TMDb provenance and zero differences. The production log shows unlocked plot decisions. The season plot lock and absence of save effects were exercised in the isolated regression. All 1,842 files matched by SHA-256 across the standard Release x86, production and the profile-free portable copy. Recovery checkpoint 40 is `fernando-1.11.2-x86-tv-season-merge-preview`.

## December 15 season and episode merge preparation

- Stage 1 adds trace diagnostics for provider-scoped child IDs, the requested order, aired and DVD coordinates, absolute number and air date. Episode metadata rejects conflicting stored IDs and ambiguous matches. Fractional DVD coordinates retain their precision as evidence and cannot claim an integer episode row through rounding. A standalone result with a shared episode ID can update metadata while retaining existing library numbering.
- Whole-show date fallback requires a unique provider episode and a unique local file for that date. TMDb checks all available season catalogs before confirming a date and abandons the date result when a season cannot be checked. TVDB rejects duplicate exact numbering and same-date candidates. A confirmed date can supply standalone metadata when alternate numbering is unavailable. Artwork retrieval, provider order and serialized saves use their existing paths. Stage 1 introduces no intelligent child text replacements.
- Season plot updates and cleanup use the existing season plot field and lock settings. The show Countries preview applies the configured limit, country mapping, deduplication and sort when comparing results. The diagnostic normalization leaves provider values and saved mappings untouched.
- Three isolated production database copies passed 93 checks using controlled provider values. SQLite integrity, season lock/update/cleanup, episode database and NFO persistence, IDs, coordinates, rating values and artwork references were verified. TMDb and TVDB loopback regressions covered duplicate dates, incomplete catalogs, exact and fractional numbering, artwork, cancellation and provider fallback. Production database, mapping and settings hashes were unchanged. Production UI validation is pending.
- Standard Release x86 built with zero errors and seven existing Kodi warnings. All 1,842 release files passed SHA-256 verification.
- Stage 1 was accepted on the strength of isolated regression testing and verified deployment. All 1,842 shipped files matched by SHA-256 across production, the Stage 1 manifest and the profile-free build preserved in `EmberMM - Release - x86 - 1.11.2-tv-child-identity-stage1`. Recovery checkpoint 39 is `fernando-1.11.2-x86-tv-child-identity-stage1`. Production UI validation remains pending.

## December 15 verified TV show text merges

- **Apply verified show text merges** under **Edit → Settings → TV Shows → Scrapers - Data → Scraper Fields - Global** is a separate opt-in that defaults off. It can replace a title, plot or tagline after the existing show-only merge. A language replacement requires verified evidence of a better language match and a confirmed identity. Completing a plot requires verified language evidence and a continuation of the same truncated text. Stage 2 respects field locks, provider priority and derived titles. Identity conflicts, uncertain evidence, forced identification and provider failures retain the existing result.
- The two production *Game of Thrones* previews proposed replacing TVDB’s complete `record:en` plot with TMDb’s complete `returned:en-US` plot. That difference establishes neither an improvement in language suitability nor a completion. The diagnostic preview and application policy now retain TVDB’s configured priority for this case. Verified generic and regional variants of the same language also tie.
- Nine isolated production database copies passed 180 replay checks with controlled provider results. A verified Brazilian Portuguese title and a completed plot survived SQLite and NFO reloads. Reversed provider completion saved equivalent metadata. Locked fields and ratings, shared-language variants, unrelated plot text, uncertain language, conflicting identities and provider failure followed the expected existing behavior. Independent SQLite integrity and saved-content checks passed, and production database and settings hashes were unchanged.
- The focused x86 suites passed 212 assertions. The settings smoke test verified the independent off-by-default option. Standard Release x86 and the tested binaries passed SHA-256 verification for all 1,842 shipped files.
- Production accepted the opted-in Stage 2 path on December 15. Both merge switches and automatic TV scheduling were enabled. *Game of Thrones*, *La Casa De Papel* and *The Witcher* successfully previewed with OMDb and TVDB overlapping. Across all three previews, 70 of 73 decisions matched exactly, two were legacy rating artifacts and one was a Countries order artifact. All three editors were cancelled and no verified text replacement was logged. Actual replacements and SQLite/NFO persistence were verified through the controlled isolated replay above.
- *The Witcher* Countries preview compared TMDb's raw list order with the mapped, sorted legacy list. An isolated live check against TMDb show 71912 reproduced the warning with `United States, Poland` becoming `Poland, United States`. The production mapping treats `United States` and the existing database spelling `United States of America` as distinct inputs. A controlled replay using the stored spelling also reproduced the warning solely by reversing the input order. Stage 2 produced no country changes in either replay. This is a preview normalization artifact and requires no merge correction.
- Recovery checkpoint 38 is `fernando-1.11.2-x86-tv-show-merge-stage2`. All 1,842 files matched by SHA-256 across the standard Release x86 output, production and the profile-free portable build.

## December 15 TV show metadata merge preview

- **Log show metadata merge preview** under **Edit → Settings → TV Shows → Scrapers - Data → Scraper Fields - Global** defaults off. For show-only metadata requests it compares the existing merge with proposed field decisions and logs provider priority, evidence completeness, locks, ID conflicts, rating sources and effective defaults. The log reports exact matches, normalized matches, legacy rating aliases and differences. The existing merge supplies the metadata shown in the editor.
- TMDb appends show translations to the existing detail and English fallback requests while preview is active. A field receives a verified locale only when its actual text matches an unambiguous translation. Original titles and TVDB record-level language are labeled separately. Shared titles and unsupported language attribution are reported as unknown. Raw titles and plots are absent from the diagnostic lines.
- For production testing, keep the configured TV provider order **OMDb → TVDB → TMDb → IMDb → Trakt**. In **Edit → Settings → TV Shows → Scrapers - Data**, verify **OMDb → Show → IMDb Rating** with a valid key and adjacent **TVDB** enabled. In **Scraper Fields - Global**, enable **Shows → Title, Plot and Ratings** and **Log show metadata merge preview**. Leave **Run eligible TV scrapers in parallel** off for the first run and click **OK**.
- Restart Ember for a cold run. Select only *Game of Thrones* in **TV Shows** and choose **right-click → Preview Show Metadata**. The command retrieves public show metadata and opens **Edit Show**. Click **Cancel**. Enable **Run eligible TV scrapers in parallel**, click **OK**, restart Ember, then repeat the same command and **Cancel**. The parallel run should report `Fetching show metadata concurrently: OMDb_Data, TVDB_Data`. Both runs should report `[TV Show Merge Preview]`. Compare candidate order and decisions for the same returned values. Use **Cancel Scraper** during retrieval if needed, then restore the temporary settings.
- The focused x86 suites passed 302 assertions. Fixtures verified identical diagnostics with reversed completion, Spanish and Brazilian Portuguese evidence, shared-title ambiguity, TVDB fallback evidence, locks, ID conflicts and legacy rating aliases. The real TV worker returned the preview for review and kept the database and NFO untouched. Standard Release x86 passed SHA-256 verification for all 1,842 shipped files.
- Production accepted automatic TV scheduling and the show merge preview on *Game of Thrones*. Both runs succeeded and the user cancelled both editors. Only the opted-in run overlapped OMDb and TVDB. Each run logged 23 matching decisions and one proposed plot replacement. The replacement reflected regional language specificity and required review before any changes to the merge. Recovery checkpoint 37 is `fernando-1.11.2-x86-tv-show-merge-preview`. All 1,842 files matched across the standard Release x86, production and portable build.

## December 15 confirmed-ID TMDb TV show retrieval

- TMDb TV operations capture the locale, English fallback policy and initialized clients per request. Show, season and episode calls pass the locale explicitly. The coordinator can overlap a confirmed-ID TMDb show fetch with an adjacent ratings-only predecessor and publishes IDs in configured order. The two-operation cap still applies.
- A missing show response hands external-ID recovery back to the serial chain after both requests drain. Recovery reuses the miss and skips a second request to the obsolete ID. ID search, season and episode mapping, and database and NFO writes use the existing serial paths.
- The controlled cold show runs took 739 ms serial and 388 ms parallel, with two detail requests each and equivalent metadata. The x86 suites passed 229 assertions, including concurrent Spanish and Brazilian Portuguese requests, English fallback, field locks, active cancellation, and serial obsolete-ID recovery.
- Isolated live acceptance on eight production database copies passed 123 checks. On *Game of Thrones*, OMDb and TMDb took 1,168 ms serial and 992 ms parallel and saved equivalent metadata and ratings. Both modes made one show detail request. Removing the localized overview in the disposable transport triggered one live English request, and its plot survived the database and NFO saves. Field locks preserved the seeded text and ratings. Cancellation reached TMDb and OMDb and left the copied database and media output untouched.
- For *Forky Asks a Question*, one live 404 for `95268` led to serialized IMDb and TVDB ID lookups and one successful request for `323849`. The standard save retained both external IDs. With OMDb → TVDB → TMDb → IMDb → Trakt enabled in production order, *Game of Thrones* took 1,768 ms serial and 1,510 ms with parallel scheduling. OMDb overlapped TVDB, and TMDb ran after TVDB. Both modes saved equivalent database rows, rating sources and NFO metadata. All eight SQLite integrity checks passed, and the production database and settings matched their pretest hashes.
- Recovery checkpoint 36, `fernando-1.11.2-x86-tv-parallel-combined`, records isolated live acceptance of the combined build. All 1,842 shipped files matched by SHA-256 in standard Release x86, production and the portable copy. The tests exercised the compiled coordinator and standard save path outside the production UI. Production UI validation remains pending.

## December 15 confirmed-ID TVDB show retrieval

- **Run eligible TV scrapers in parallel** can overlap confirmed-ID TVDB show metadata with a ratings-only provider immediately ahead of it. TVDB returns its title and external IDs in configured order before the next provider runs. A ratings provider after TVDB still waits for those identity updates. The existing two-operation cap applies.
- TVDB captures show fields, locale, fallback and API configuration per request. Localized and English fallback archives use the existing bounded cache. Cancellation reaches archive downloads and parsing, including fallback, and a ZIP for a different series is discarded before merging. The existing merge applies field locks. The coordinator continues to run identification and season and episode retrieval serially.
- The cold controlled runs took 660 ms serial and 376 ms parallel, with two TVDB archive requests in each run and equivalent merged metadata. A warm repeat made zero archive requests. The x86 fixtures passed 358 assertions, including active cancellation in both locales, identity handoff, request isolation, and ratings locks. Standard Release x86 passed SHA-256 verification for all 1,842 shipped files.
- Isolated live acceptance on *Game of Thrones* recorded 1,552 ms serial and 1,072 ms parallel, with equivalent database rows and NFO metadata. TVDB identity and localized title reached the next provider. Title, plot and rating locks passed. With the localized overview removed in the disposable test transport, both live archive requests returned HTTP 200 and the English plot survived database and NFO reloads. Cancellation reached the active TVDB transport and left SQLite and media output intact. Database integrity checks passed, including preservation of episode and season rows. Production database and settings hashes were unchanged.
- Production matched all 1,842 checkpoint 35 files and differed from the TVDB Release x86 in 24 files. Checkpoint 36 and production UI validation remain pending a matching deployment.
- To exercise this stage on a disposable show, keep OMDb immediately before TVDB, verify both have show ratings enabled, and run **(Re)Scrape Single Data Field → Ratings** with the parallel setting off and on. Restart before each run for cold catalogs. The opted-in run should log `Fetching show metadata concurrently` for OMDb and TVDB. This action saves automatically.

## December 15 automatic TV metadata scraping Stage 1

- **Run eligible TV scrapers in parallel** under **Edit → Settings → TV Shows → Scrapers - Data → Scraper Fields - Global** defaults off. Confirmed-ID public show ratings from adjacent eligible providers can overlap, with at most two parallel operations. OMDb and Trakt capture request inputs before dispatch and use their existing deadlines, cancellation and caches. Results enter the existing merge in configured order.
- Providers that may change identification or stop the chain remain serial boundaries. Searches, personal ratings requests, whole-show requests with seasons or episodes, and standalone season and episode scrapes use the serial path. Field locks and database and NFO saves retain their existing behavior.
- With fresh provider clients and controlled responses, the compiled OMDb and Trakt modules made three requests in both modes. Serial retrieval took 491 ms and parallel retrieval took 345 ms. Provider completion reversed, while merged metadata, rating order and default remained equivalent. The x86 fixtures passed 214 assertions across TV scheduling, Trakt, OMDb and ratings locks. The settings smoke test verified checkbox placement and the XML opt-in passed round-trip checks. SHA-256 verification covered all 1,842 files in standard Release x86.
- Isolated live acceptance on four production database copies used the verified Stage 1 Release x86 and disposable show media. On *Game of Thrones*, the cold serial run took 1,612 ms and the cold parallel run took 1,332 ms. Both made three HTTP 200 requests and saved identical IMDb and Trakt values, votes, scales, source order and default designation. The parallel lock run completed both providers and preserved intentionally outdated ratings. Cancellation reached both active transports and produced neither a saved rating change nor an NFO. The four runs passed 61 checks. SQLite integrity, unchanged episode and season data, and serial and parallel database and NFO equivalence were verified independently.
- The initial deployment check found 27 files still on checkpoint 34. After deployment, all 1,842 listed Stage 1 files matched production, standard Release x86 and the portable `EmberMM - Release - x86 - 1.11.2-tv-parallel-stage1` copy by SHA-256. Recovery checkpoint 35 is `fernando-1.11.2-x86-tv-parallel-stage1`. This accepts the isolated live tests and verified deployment. Production UI validation remains pending.
- To verify in production, use a disposable copy of an existing show and its profile or library entry. *Game of Thrones* has confirmed IMDb `tt0944947` and TVDB `121361` IDs. If using a database copy, confirm the show points to a disposable media folder, then use **Unlock** on the copied show so the single-field command can run.
- Open **Edit → Settings → TV Shows → Scrapers - Data**. Under **OMDb**, verify **Enabled**, a valid API key and **Show → IMDb Rating**. Under **Trakttv**, verify **Enabled** and **Show → Rating**. Use the up arrow on the Trakttv panel until Trakttv is immediately after OMDb. Other providers may stay enabled. In **Scraper Fields - Global**, enable **Ratings** under **Shows**, clear its field lock, and leave the parallel checkbox off. Click **OK**.
- Restart Ember before each run to start with cold in-memory provider caches. In **TV Shows**, select only the copied show and use **(Re)Scrape Single Data Field → Ratings**. This action saves automatically. Repeat with the parallel checkbox on and every other setting and the starting ratings held fixed. Compare `[ScrapeData_TVShow] elapsedMs`, provider request evidence, and the saved rating sources, values, votes, scales, order and default. Only the opted-in run should log `Fetching show ratings concurrently`. For a separate cancellation run, click **Cancel Scraper** during retrieval and verify no ratings changed. Restore temporary settings after testing.

## December 15 verified movie text merges

- The accepted log attributed *Alone in the Dark* (2005) to Austrian German based on a matching translation record. The production library stores that same text as both Title and Original Title. TMDB title attribution now stays unknown when the detail title matches the original title, when the original title is unavailable, or when the same normalized text matches translations in multiple languages. Matching ignores case, whitespace, and canonical Unicode differences.
- **Apply verified movie text merges** under **Edit → Settings → Movies → Scrapers - Data → Scraper Fields - Global** is a separate opt-in and defaults off. It can change an unlocked title, plot, outline, or tagline when a better verified locale wins or when verified text demonstrably continues the same truncated plot or outline. Provider priority breaks ties. Text length by itself does not determine the result.
- Forced identification, identity conflicts, provider failures, unknown attribution, and derived fields stay on the existing path when the evidence cannot establish a safe replacement. Stage 2 leaves IDs and ratings to the current merge. The diagnostic preview compares proposals with the existing result before Stage 2 applies any verified changes.
- Release x86 passed 413 assertions across movie scheduling, the diagnostic preview, TMDB response provenance, and ratings locks. The settings smoke test verified independent opt-ins and the off default for existing preview profiles.
- Production acceptance on December 15 verified the saved **Apply verified movie text merges** setting and five successful scrapes. All 113 decisions were accounted for by 101 exact matches, seven normalized matches, and five legacy rating artifacts, with zero unexpected differences. *Alone in the Dark* correctly reported unknown title language. No verified replacement was applied in this production sample.
- Five isolated copies of the production database passed 150 replay checks using the deployed x86 binaries and controlled provider results. The actual save and reload paths wrote a verified Brazilian Portuguese title and completed a matching truncated plot. Locked text stayed protected, and unknown title language and an unrelated longer plot retained the existing provider result. Reversed provider completion produced equivalent database rows and NFO content after excluding fixture paths and save timestamps. IDs, rating values, votes, scales, source order and defaults were preserved. All five SQLite integrity checks passed, and the production database hash was unchanged.
- Recovery checkpoint 34 is `fernando-1.11.2-x86-movie-merge-stage2`. All 1,842 shipped files matched by SHA-256 in the standard Release x86, production and portable `EmberMM - Release - x86 - 1.11.2-movie-merge-stage2` folders. The portable copy excludes profiles and user data.

## December 15 merge preview normalization and returned-language evidence

- Production accepted the corrected diagnostic preview after five successful movie scrapes. All 113 decisions were accounted for by 101 exact matches, seven normalized matches, and five legacy rating artifacts. The log recorded zero substantive differences. Recovery checkpoint 33 is `fernando-1.11.2-x86-movie-merge-evidence`. Its 1,842 shipped files matched the standard Release x86 and production deployment by SHA-256.

- The five production previews logged 96 matches and 12 raw differences. Four studio differences were consistent with the legacy mapping, deduplication and ordering rules. Two trailer results had no direct raw match with Kodi trailer formatting enabled. A third matched the stored URL. The log omits names and URLs, so those individual differences cannot be resolved retrospectively. All five `rating.default` rows reflected retirement of the unattributed legacy rating after named ratings arrived. The rows did not establish a change in the effective default source.
- The preview now reproduces studio normalization on a copy and compares the configured Kodi trailer transformation. It marks unattributed legacy rating retirement as an artifact and reports the effective rating designation separately from rating payload comparisons. A genuinely different trailer still shows as a content difference. Fixture proposals for verified localized text and complete descriptions warrant further review. The production differences alone do not establish a safe merge improvement.
- TMDB preview compares returned titles, plots, and taglines with locale-tagged translations appended to the same detail response. Missing or cross-language matches remain unknown. Shared text across several regions establishes only a language. Requested locale and the original language of the film are not evidence of the returned text's locale. Other provider fields stay unknown without evidence. [TMDB movie translations](https://developer.themoviedb.org/reference/movie-translations) · [TMDB append-to-response](https://developer.themoviedb.org/docs/append-to-response)
- The x86 preview and TMDB fixtures verified Spanish and Brazilian Portuguese text, English text in a Spanish response, ambiguous translations, competing sources, completeness, conflicting IDs, independent rating sources, and locked fields. Fixtures also distinguished equivalent trailer formatting from a different video and rating payload from default designation. The standard Release x86 package passed SHA-256 verification for all 1,842 files.
- Intelligent merging remains diagnostic. The existing merge and save behavior is authoritative. Review fresh production comparisons with preview enabled before promoting any proposed policy.

## December 15 movie metadata merge diagnostic preview

- Production accepted the diagnostic preview after five successful movie scrapes. The log contains 96 matches and 12 raw differences. Production verified diagnostic execution, and fixtures established unchanged serialized metadata. Recovery checkpoint 32 is `fernando-1.11.2-x86-movie-merge-preview`. The portable `EmberMM - Release - x86 - 1.11.2-movie-merge-preview` matched the accepted deployment and standard Release x86 by SHA-256 across all 1,842 shipped files.

- **Log movie metadata merge preview** under **Edit → Settings → Movies → Scrapers - Data → Scraper Fields - Global** defaults off. It records `[Movie Merge Preview]` trace lines with configured provider priority, field locks, language evidence, candidate completeness, ID conflicts, and per-source rating decisions. TMDb records its requested and fallback languages. German-only OFDb and Moviepilot text is marked German, and fields without language evidence are marked unknown.
- The preview prefers suitable language, complete text over visibly truncated text, and configured provider priority. It retains existing IDs on conflicts and defers conflicting new IDs. Ratings are compared independently by source, including value, scale, votes, and default designation. Comparison lines list all matching providers when several return the same value, and identify derived or normalized values when there is no direct match. Candidate values and IDs are excluded from the diagnostic.
- The current merge remains the source of saved metadata. The preview captures candidates before the merge and compares them with its result. The x86 fixtures passed 346 assertions across field decisions, serialized output, all-six-provider scheduling, TMDb language attribution, and ratings locks. Reversed provider completion produced identical preview decisions. Release x86 built with zero errors and seven existing Kodi warnings. All 1,842 release files passed SHA-256 verification.

## December 14 unified movie metadata parallel option

- Production accepted automatic scheduling with all six movie data providers enabled. Four December 14 movie rescrapes logged automatic OMDb/TMDb overlap, successful TMDb and OFDb retrieval, and successful metadata outcomes. Metadata retrieval took 656–1,696 ms from coordinator start. These were opted-in production runs. Serial equivalence, failure handling, and timing comparisons were verified in loopback fixtures.
- Recovery checkpoint 31 is `fernando-1.11.2-x86-automatic-movie-parallel`. The portable `EmberMM - Release - x86 - 1.11.2-automatic-movie-parallel` matched the standard release and production by SHA-256 across all 1,842 shipped files.

- **Run eligible movie scrapers in parallel** replaces the two pair checkboxes under **Edit → Settings → Movies → Scrapers - Data → Scraper Fields - Global**. New profiles default to off. Existing profiles inherit a previous pair opt-in unless they already specify the global value. Provider enablement and order are preserved.
- The coordinator groups consecutive providers that can fetch independently from confirmed IDs, with two retrieval slots and cancellable waits. OMDb, OFDb, confirmed-ID TMDb, and public-only Trakt retrieval can participate. IMDb, MoviepilotDE, title search, and Trakt personal ratings use the serial path. A TMDb lookup may run alongside earlier independent providers, then its identity is applied before any later provider is prepared. This avoids speculative fetches against an obsolete ID.
- Results are applied once in configured order. Provider failures allow subsequent work, cancellation discards staged results, and database and NFO saves remain on the existing serialized path. Intelligent field merging is deferred.
- With all six compiled providers enabled against loopback responses, serial retrieval took 2,229 ms and parallel retrieval took 1,448 ms. Both made ten requests and produced the same metadata. Reversing completion order and injecting OMDb and MoviepilotDE failures preserved serial merge behavior. The coordinator, Trakt, and ratings-lock fixtures passed 227, 97, and 41 assertions. The settings smoke test verified the single checkbox and configuration round-trip. Release x86 built with zero errors and seven existing Kodi warnings. All 1,842 release files passed SHA-256 verification.
- For production verification, keep all functional movie data providers enabled and their configured order intact. Compare one known movie with both IDs using **(Re)Scrape Movie** with the global option off and on. Look for `Fetching movie metadata concurrently` in the opted-in run. Compare metadata outcomes and elapsed time, then cancel both previews.

## December 14 opt-in TMDb and OFDb parallel movie retrieval

- Production accepted the opt-in pair on *Interstellar* with all six movie data providers enabled. From TMDb dispatch to the following IMDb dispatch, the serial run took 903 ms and the parallel run took 800 ms. Both runs completed successfully and logged one TMDb and two OFDb requests. The parallel marker appeared only on the second run. Both workers were cancelled after metadata retrieval. Production verified dispatch, success, and timing. Metadata equivalence and lock behavior were verified in fixtures.
- Recovery checkpoint 30 is `fernando-1.11.2-x86-tmdb-ofdb-parallel`. All 1,842 files in `EmberMM - Release - x86 - 1.11.2-tmdb-ofdb-parallel` matched the accepted production deployment and Release x86 by SHA-256.

- Added **Fetch TMDb and OFDb in parallel** under **Edit → Settings → Movies → Scrapers - Data**. It defaults off and requires adjacent enabled providers and an existing IMDb and TMDb ID outside search mode. The existing OMDb/OFDb option remains independent. Provider results still apply in configured order. If an earlier TMDb result corrects the IMDb ID, OFDb fetches again using the corrected ID.
- Confirmed TMDb lookups and their collection requests use a captured language, options, and initialized clients. OFDb captures its proxy and credentials before dispatch. The coordinator limits paired retrieval to two active provider operations with cancellable slot waits. The existing deadlines, field locks, merge rules, and serialized database and NFO save paths still apply.
- The x86 loopback test retrieved the same metadata with four requests in either mode, taking 980 ms serially and 561 ms in parallel. The pilot fixture passed 117 assertions, including provider order, changed IDs, isolated languages and proxy, locked fields, timeout fallback, and cancellation during retrieval and while queued. The ratings-lock, OFDb, TMDb initialization, and TMDb metadata fixtures passed 41, 48, 25, and 52 assertions. A settings smoke test verified the checkbox layout and that older profiles remain opted out. The standard Release x86 package passed SHA-256 verification for all 1,842 files.
- Production validation used a movie with both IDs and TMDb and OFDb adjacent in the enabled order. The pilot was off for the first single **(Re)Scrape Movie** and on for the second.

## December 14 OMDb/OFDb pilot acceptance and ratings locks

- The user accepted the ratings-lock correction based on the isolated production database replay and verified deployment. Recovery checkpoint 29 is `fernando-1.11.2-x86-ratings-lock`. The portable `EmberMM - Release - x86 - 1.11.2-ratings-lock` contains all 1,842 verified release-owned files. The replay verified merge behavior using fixed provider results. Production verification established deployed file identity.

- Production accepted the existing opt-in pilot for *Interstellar*. From 21:14 to 21:20, two serial runs took 1,469 and 987 ms and two parallel runs took 874 and 846 ms, measured from the movie metadata start to success. Each run logged one OMDb ratings request and two OFDb requests. Only the parallel runs logged dispatch overlap. OFDb completed successfully in all four runs. OFDb detail timings varied from 247 to 645 ms, so these measurements include network variation. The log establishes execution and timing. Serial and parallel metadata equivalence was verified in fixtures.
- Movie, TV show, and TV episode metadata merges now preserve populated locked ratings, including values, votes, scale, default designation, and order. This covers standalone episodes and episodes refreshed during a show scrape. Empty locked fields can still be filled, and unlocked aggregation and cleanup retain their existing rules. TV seasons have no ratings merge.
- The x86 ratings fixture passed all 41 assertions after reproducing 12 failures on checkpoint 28. The OMDb/OFDb loopback fixture passed 61 assertions, including equivalent serial and parallel output with existing locked ratings. Release x86 built with zero errors and seven existing Kodi warnings. SHA-256 verification covered all 1,842 files.
- For acceptance, rescrape a movie, a show, and an episode with existing ratings. With the relevant global Ratings lock on, compare the stored source, value, votes, scale, and default to the editor preview, then cancel. Repeat with the lock off using a source with an updated rating. Cancel production comparisons and use disposable copies for save checks.
- In the production follow-up, the user observed identical locked and unlocked *Interstellar* previews for five rating sources. The log confirms successful metadata retrieval but does not contain the preview ratings. The deployed executable and `EmberAPI.dll` matched checkpoint 28 by SHA-256. The two files in the corrected Release x86 build had different hashes.
- An isolated replay loaded *Interstellar*, *Game of Thrones*, and *Winter Is Coming* from each copy of the production database, with five deliberately outdated ratings per item. Using fixed incoming provider results, the deployed x86 assembly failed 20 of 48 assertions. All unlocked cases updated, while every locked case changed values, votes, scale, default designation, and order. The corrected Release x86 assembly passed all 48 assertions across the movie, show, standalone episode, and show-driven episode merge paths. This test covered database loading and the editor-bound merge result. Live provider data and library saves were outside this replay.
- The original release verification established the contents of the standard Release x86 folder. At the first production replay, the two changed binaries on the production disk still matched checkpoint 28. The available records do not establish why the copy had not reached production at that point. A subsequent read-only check verified all 1,842 release-owned files in both the standard Release x86 folder and production against the corrected manifest. The corrected SHA-256 prefixes are `a8b980c27286` for `Ember Media Manager.exe` and `c14935b0b0ad` for `EmberAPI.dll`. The earlier production previews preceded this confirmation.

## 1.11.2 x86 trailer provider retirement checkpoint

- The user accepted the production retirement of Apple, Dave's Trailer Page, and VideobusterDE on December 14. The twenty-eighth recovery checkpoint is `fernando-1.11.2-x86-trailer-provider-retirement`. All 1,842 shipped files in `EmberMM - Release - x86 - 1.11.2-trailer-provider-retirement` match the standard release and the synchronized production deployment by SHA-256. The retired modules are absent in production. Stale DLL rejection, old settings retention, saved trailer references, and remaining-provider behavior were verified in x86 fixtures.
- For production updates, close Ember and back up active databases, profiles, settings, and user-created data outside the application tree. Compare the previous and new Release x86 inventories, preview the synchronization, then copy the new files and remove only obsolete application-owned paths identified by that comparison. Review local or shared directories individually. In `DB`, update only the shipped schema and patch files identified by the release inventory. Keep live databases and sidecars, `Profiles`, settings, logs, caches, custom assets and templates, and media and NFO files outside the deletion set. A full-directory mirror could delete production-only data.
- After synchronization, verify the production files against the new SHA-256 manifest and confirm the obsolete application paths are gone. Launch Ember with the intended profile and check the settings, library, and scraper list. Keep the previous portable release and data backup for rollback. The checkpoint contains shipped application files and database schema assets only.
- Future releases use the user's manual production deployment followed by read-only production hash verification. Reuse existing evidence and run focused validation for the assignment; rebuild or repeat testing only when a change or a verified issue requires it.

## December 14 Apple, Dave's Trailer Page, and VideobusterDE retirement

- Apple's legacy quickfind and movie data routes now return Apple TV HTML after redirects. Four movie queries against Apple's documented storefront search returned zero results, while the music-video control returned a preview. The Apple TV website still presents trailers for viewers. A supported replacement for Ember's legacy trailer retrieval and file-selection flow was unverified. [Apple TV trailers](https://trailers.apple.com/) · [Apple Search API](https://performance-partners.apple.com/search-api)
- Dave's home and three former alphabetical indexes all redirected to the same unrelated gambling page, with zero legacy index links or direct trailer files. Archived search-engine results still show the old indexes. VideobusterDE's live title search remains behind a bot challenge, while known movie pages and published trailer media remain reachable. [Dave's former site](https://www.davestrailerpage.co.uk/) · [Videobuster crawler guidance](https://www.videobuster.de/robots.txt)
- The three projects are out of the standard solution and their modules are omitted from Release packaging. The module loader ignores stale copies by folder, filename, and assembly identity. The scraper selector therefore lists only registered providers. Legacy enable and order records are retained for rollback, and existing NFO links, local files, and add-on settings are preserved. Profiles configured only for retired providers can explicitly enable a remaining scraper. Fresh profiles keep TMDb as their default. The remaining modules retain their HtmlAgilityPack dependencies. Historical projects and source remain in Git.
- The x86 retirement fixture passed 17 assertions covering stale and renamed DLLs, active scraper registration and order, zero provider work in retired-only configurations, settings serialization, and saved trailer references. The packaged build also passed 39 YouTube resolver and picker assertions and 64 TMDb trailer assertions. The Release x86 package omits 13 retired-module files and passed SHA-256 verification for all 1,842 shipped files.

## December 14 VideobusterDE trailer provider assessment

- The shipped Release x86 add-on returned zero candidates for *Interstellar* and *Dune*. Live GETs using the legacy URL and the site's current public search form returned HTTP 404 with a redirect to a bot challenge in the page body. The saved responses contained zero legacy result rows. Videobuster still advertises the form action, and its crawler guidance excludes that path and the title-query patterns. [Videobuster home and search](https://www.videobuster.de/) · [Crawler guidance](https://www.videobuster.de/robots.txt)
- Known film and trailer pages remain public. An HTTP HEAD request to the MP4 explicitly published on the *Interstellar* trailer page returned 200 and `video/mp4`. The public recent-trailer listing also returned 200, with coverage limited to its listed titles. No supported public lookup for arbitrary movie titles was verified. [Interstellar film](https://www.videobuster.de/dvd-bluray-verleih/193473/interstellar) · [Interstellar trailer](https://www.videobuster.de/trailer/31739/interstellar-trailer) · [Recent trailers](https://www.videobuster.de/top_trailer_new.php)
- The assessment recommended retirement because unavailable automated title lookup prevents reliable discovery. The prior package and add-on source are preserved for recovery. The TelevisionTunes x86 fixture passed all 41 checks again during the assessment.

## 1.11.2 x86 TelevisionTunes checkpoint

- Production accepted TelevisionTunes catalog retrieval for *Star Trek: Enterprise* on December 14. The cold run returned eight candidates in 1,035 ms using two requests and the alternate title. Both repeats returned the same candidate count with zero requests and 0 ms logged. The editor was cancelled. MP3 downloads were verified in isolated live tests. Production file saving and playback remain unverified.
- The twenty-seventh recovery checkpoint is `fernando-1.11.2-x86-televisiontunes`. All 1,855 files in the portable copy match both the standard Release x86 build and the accepted production deployment by SHA-256. The copy excludes live profiles, logs, databases, and caches.

## December 14 TelevisionTunes production replay

- The 14:06:39 production run invoked TelevisionTunes for *Star Trek: The Next Generation* and returned in 581 ms. Its DLL matched checkpoint 26 by SHA-256. The production executable, EmberAPI and English translation also matched that checkpoint. An isolated replay through the TV theme coordinator reproduced zero results with the deployed build and returned six with the previous tested Release. The legacy selector matched zero song cards on the live legacy route.
- The live site returned six tracks for the exact colon spelling and one for the hyphenated spelling. Only the hyphenated search returned the main television theme. Ember now preserves the exact query and makes one alternate lookup when a colon title's main track is missing and the catalog has room. It promotes only the track whose song page matches the alternate title. Catalog traces report request count, candidates, elapsed time, examined cards, and outcome. [Live exact-title search](https://televisiontunes.com/search?q=Star%20Trek%3A%20The%20Next%20Generation) · [Main theme](https://televisiontunes.com/Star_Trek_-_The_Next_Generation.html)
- The rebuilt x86 coordinator returned seven candidates and seven audio variants in 748 ms, with the main theme first. All 41 focused checks passed. Live *Star Trek* cache reuse and both MP3 download paths also passed. All 1,855 files in the standard Release x86 package were SHA-256 verified. The matching application, EmberAPI, TelevisionTunes module and English translation should be deployed together for the next production test.

## December 14 TelevisionTunes theme retrieval and downloads

- The old search and song selectors matched zero results in the live *Star Trek* HTML. The scraper now reads the site's song cards and public MP3 links, preserving site order and track versions. It stops at the existing 20-result limit and guards against repeated pagination links. A selected track opens its song page only if its catalog MP3 link is missing or unusable. The song-page fallback supports the published download link and its same-site redirect.
- Complete catalogs and successful song detail URLs are held in memory for five minutes, with limits of 64 catalogs and 128 details. Requests have eight-second deadlines. Catalog retrieval and a selected download each have a 16-second budget. Cancellation closes the active search or MP3 transfer. Failed and incomplete responses remain retryable. Movie lookups still use the original title, and TV lookups use the show title.
- The x86 TelevisionTunes fixture passed 35 assertions and the shared YouTube picker regression passed 39. The fixture verified zero detail requests during discovery, pagination, cache expiry and eviction, partial failure recovery, the picker download path, and an active audio transfer closing in 61 ms on cancellation. The stalled catalog closed in 433 ms against a 420 ms fixture deadline.
- The live *Star Trek* catalog returned 20 candidates in one request at 1,133 ms. The repeat used zero requests and logged 0 ms. The first catalog MP3 loaded in 307 ms. A separate run deliberately omitted the catalog URL and verified the current song-page download and redirect in 713 ms. [Live search](https://televisiontunes.com/search?q=Star%20Trek) · [Live song page](https://televisiontunes.com/Star_Trek_-_Original_Series.html) · [Fixture](../EmberAPI_Test/Fixtures/TelevisionTunes/TelevisionTunes.cs)
- For production acceptance, open **Edit → Settings → TV Shows → Scrapers - Themes → TelevisionTunes**, check **Enabled**, and click **OK**. Use the corresponding **Movies** page for movie themes. To save a file, enable **TvTunes** in the same category under **Files and Sources → File Naming → Kodi Addons**, and choose **Store themes in show directory** or **Store themes in movie directory** as appropriate.
- Right-click *Star Trek* and choose **Edit Show → Other → Theme**. Click the leftmost button in the Theme button row, click **Scrape**, then select a TelevisionTunes result and click **Download**. Confirm the editor with **OK** and check the saved theme or play it with the Theme play button. Repeat the search within five minutes and check the trace for `Catalog requests=0`. For a movie, use **Edit Movie → Other → Theme** and an original title the site indexes.
- All 1,855 standard Release x86 files passed SHA-256 verification. Four package files differ from checkpoint 26. Production acceptance of the TelevisionTunes changes remains pending.

## 1.11.2 x86 YouTube trailer discovery checkpoint

- Production accepted YouTube trailer discovery through TMDb on December 14. The production log records two completed trailer scrapes with 3 and 1 TMDb catalog candidates, in 96 and 42 ms. Both completed in the same log timestamp as their catalog result. The log confirms retrieval and subsequent movie editor saves. Browser playback, direct stream availability, and local downloads remain unverified in production. The standalone YouTube search returned 20 link-only results in an isolated live test.
- The twenty-sixth local recovery checkpoint is `fernando-1.11.2-x86-youtube-discovery`. All 1,855 files in the portable copy match the standard package and the accepted production deployment by SHA-256. The copy excludes live profiles, logs, databases, and caches.

## December 14 YouTube trailer and theme discovery and resolution

- The production log shows that a 64 ms TMDb catalog lookup returned 20 video records, followed 17.3 seconds later by VideoLibrary 3.1.9 reporting **Sign in to confirm you’re not a bot**. The preceding cold and warm TMDb catalog runs both spent about 19 seconds in the old trailer provider overall. The old resolver attempted streams during discovery and returned no candidate when resolution failed. The installed SDK also owns additional transport paths inside its parser, outside the caller's cancellation control.
- TMDb and YouTube search now return ordered candidates with stable watch links and the available titles and metadata. The NFO picker and metadata trailer selection can use those links immediately, including Kodi formatting when configured. The local-file picker fetches variants for the selected item via **Load Streams**. Automatic local saves attempt the selected YouTube candidate and can continue with available direct results from other providers. Trailer quality settings still apply to file selection.
- Search and watch-page requests each have an eight-second deadline. Closing the picker or cancelling the movie or TV worker aborts the active request, including a stalled response body. The resolver uses direct HTTPS CDN URLs offered by the normal watch page when it reports the video playable. A sign-in challenge, missing stream, ciphered entry, or unrecognized result leaves the watch link available. A theme requires a usable audio stream to save locally.
- **Open In Browser** and saved trailer playback use the normal watch page, where YouTube handles sign-in and availability. YouTube's IFrame Player is an official option for future embedded playback. The Data API can replace search discovery when credentials are configured. API access policies restrict downloading and offline use. [IFrame Player API](https://developers.google.com/youtube/iframe_api_reference) · [Data API search](https://developers.google.com/youtube/data/reference/rest/v3/search/list) · [YouTube API Services Developer Policies](https://developers.google.com/youtube/terms/developer-policies)
- The x86 fixtures passed 39 resolver and picker assertions and 64 TMDb trailer assertions. They covered one-request TMDb discovery, stable NFO link selection, restriction handling despite a stream being present in the test response, progressive and adaptive variants, a direct theme provider, and cancellation. A stalled body stopped at 426 ms against a 420 ms fixture deadline. A separate cancelled body closed in 59 ms. Live public search returned 20 link-only candidates. The sampled live watch page supplied no eligible direct video variant, and Ember retained its link. [YouTube fixture](../EmberAPI_Test/Fixtures/YouTubeResolver/YouTubeResolver.cs)
- Production acceptance is pending for the YouTube changes. Verify a TMDb trailer list and YouTube search, **Set To Nfo**, normal browser playback, selected trailer and theme stream lookup, and cancellation. Release x86 built with zero errors and seven existing Kodi warnings. SHA-256 verification covered all 1,855 files in the standard output.

## 1.11.2 x86 Info panel and TMDb trailer catalog checkpoint

- Production acceptance of the Info panel icons was reported on December 14. The 129 isolated WinForms checks cover the three height transitions, disabled states, tooltips, accessibility names, and rendering at sizes equivalent to 100%, 125%, 150%, and 200% Windows scaling. The production log does not record display scaling or accessibility checks.
- The December 14 production log confirms the enabled TMDb trailer add-on returned 23 candidates in 94 ms with one request, then returned the same candidate count in 0 ms with zero requests. A second movie returned 20 candidates in 64 ms with one request. English fallback, metadata reuse, expiry, and active cancellation were covered in fixtures. The subsequent VideoLibrary bot-check failure occurred during YouTube stream resolution after the successful TMDb catalog lookup.
- The twenty-fifth local recovery checkpoint is `fernando-1.11.2-x86-tmdb-trailer-catalog`. All 1,855 files in the portable copy match both the standard output and the accepted production deployment by SHA-256. The portable copy excludes live profiles, logs, databases, and caches.

## December 14 Info panel controls and TMDb production test setup

- The three info panel controls now show window icons with expanded, medium, and collapsed lower panes, in that order. Their tooltips and accessible names describe the height each selects. The controls retain their original placement, click handlers, and disabled state for the current height.
- The isolated x86 WinForms fixture rendered all three disabled states at sizes equivalent to Windows scaling of 100%, 125%, 150%, and 200%. It also checked the click transitions, accessibility names, and tooltips. The session stayed at 100% system scaling. [Info panel fixture](../EmberAPI_Test/Fixtures/InfoPanel/InfoPanel.cs)
- The three reported production trailer attempts stopped with **No scrapers enabled**. The trailer coordinator emits that warning when there are zero enabled movie trailer modules, before calling any provider. Enable **TMDB** under **Edit → Settings → Movies → Scrapers - Trailers → TMDB → Enabled**, then click **OK**. Keep the embedded API key unless a valid custom key is already configured. Select **Fallback to english** only for the fallback test.
- To test trailer retrieval directly, right-click a movie with a known TMDb ID and choose **Edit Movie → Other → Trailer**. Click the leftmost icon in the Trailer button row to open the picker, then click **Scrape**. Confirm the trace includes `[ScrapeTrailer_Movie] [Using] TMDB_Trailer` and a `[TMDB_Trailer] Catalog` entry. Check for TMDb candidates in the picker and repeat within five minutes to verify the warm lookup. The picker can be cancelled without saving a trailer.
- To test reuse during a metadata scrape, also enable **TMDB** and its **Trailer** field under **Movies → Scrapers - Data → TMDB**. In **Movies → Scrapers - Data → Scraper Fields - Global**, enable **Trailer** and **also use Trailer Scrapers**. Click **OK**, then right-click the movie and choose **(Re)Scrape Single Data Field → Trailer**. The metadata request can supply the trailer provider's catalog when movie ID, language, and API key match. The scraper behavior and defaults are unchanged. Production acceptance remains pending.
- Release x86 built with zero errors and seven existing Kodi warnings. All 1,855 files in the standard package passed SHA-256 verification. The package contains the updated application and English translation plus rebuilt binaries for the existing EmberAPI and two TMDb add-ons. The TMDb trailer fixture passed all 60 checks again.

## December 14 TMDb trailer catalog reliability and reuse

- Each TMDb trailer catalog request has an eight-second deadline, including SDK retries. Movie-worker cancellation and closing the trailer picker during a provider search cancel the active TMDb transfer. The trailer add-on uses one client per current credential, skips image configuration, and retrieves the ID and videos together for IMDb-only movies.
- The metadata and trailer modules share complete, ordered video lists for five minutes, up to 128 entries keyed by movie ID, language, and API credential. A valid empty list is reusable. Failed, malformed, and cancelled requests remain retryable. English fallback still requires an empty or unavailable preferred catalog and the existing **Fallback to english** setting. An unspecified language uses US English. A regional language remains eligible for a separate US English lookup. YouTube stream resolution and other provider binaries are unchanged. [TMDb movie details](https://developer.themoviedb.org/reference/movie-details) · [TMDb appended responses](https://developer.themoviedb.org/docs/append-to-response)
- The loopback comparison used the MediaInfo reuse checkpoint and the new x86 build, with an 85 ms delay per response. Times cover TMDb catalog work and exclude stream resolution.

| Loopback scenario | Previous requests / time | Updated requests / time |
| --- | ---: | ---: |
| Trailer initialization plus first localized catalog | 3 / 495 ms | 1 / 263 ms |
| Repeat localized catalog | 1 / 99 ms | 0 / <1 ms |
| Cold localized catalog with English fallback | 2 / 188 ms | 2 / 185 ms |
| Repeat localized catalog with English fallback | 2 / 191 ms | 0 / <1 ms |
| Empty US English catalog with fallback enabled | 2 / 187 ms | 1 / 92 ms |
| Trailer after compatible metadata | 1 / 97 ms | 0 / <1 ms |

- The x86 fixture passed 60 assertions, including ordering, credential and language isolation, expiry, eviction, IMDb-only lookup, reuse of metadata's English fallback, and retry after failure. A stalled response hit the fixture deadline and completed English fallback in 386 ms. Cancellation through the trailer coordinator closed the active socket in 63 ms. The existing TMDb metadata suite failed at the TV episode request-start assertion on both builds. [Trailer fixture](../EmberAPI_Test/Fixtures/TMDbTrailer/TMDbTrailer.cs)
- Live TMDb checks returned identical ordered catalogs for English, French, Icelandic, and default-language requests. The previous cold calls took 33–73 ms, and the updated cold calls took 31–80 ms. Warm reads took under 1 ms and made zero requests. Live Icelandic-to-English fallback for *Interstellar* returned 45 candidates.
- Release x86 built with zero errors. All 1,855 standard output files were SHA-256 verified. The application, EmberAPI, and two TMDb add-on DLLs are the four changed binaries. The remaining files match the accepted MediaInfo reuse checkpoint.
- Production acceptance is pending. With the TMDb movie trailer scraper enabled, exercise the standalone picker and a normal movie scrape, including a repeat within five minutes. Enable the Trailer field in TMDb movie metadata and in the global movie fields, then repeat with **also use Trailer Scrapers** enabled to verify metadata reuse. Test one non-English movie with English fallback on and off, one IMDb-only movie, cancellation during TMDb retrieval, and the normal trailer selection and playback path. Compare catalog request counts and elapsed times in the trace log.

## 1.11.2 x86 MediaInfo reuse checkpoint

- Production accepted MediaInfo reuse on December 14. The first Game of Thrones scrape scanned all 73 NAS episodes successfully. The repeat launched zero parsers and reused all 73 results. Both completed the show save without MediaInfo failures in the log.
- Forced refresh, file-change invalidation, missing files, parser failure and retry, language-lock preservation, and active cancellation were verified in fixtures. The separate read-only NAS comparison verified identical serialized streams between the previous and updated builds.
- The twenty-fourth local checkpoint, `fernando-1.11.2-x86-mediainfo-reuse`, preserves the portable Release x86 build. All 1,855 files match the standard output and the accepted production deployment by SHA-256. The copy excludes live profile data.

## MediaInfo reuse for unchanged files

- Ember reuses successful MediaInfo output for common single-file movie and episode formats for up to 15 minutes in the current process. Reuse requires a matching Windows volume and file ID, size, creation time, last-write time, and change time. A NAS that cannot supply usable file identity and change time uses the regular scan path. Stacks and disc workflows retain their existing scans.
- Only successful, stable scans enter the bounded cache. Ember still applies current language locks, duration settings and metadata defaults. Missing files, scan failures and cancellation preserve existing streams. The MediaInfo Refresh button and metadata-column actions force a scan. Scrape cancellation stops an active MediaInfo child process and stops the whole-show loop before saving the cancelled item.
- The x86 fixture passed 16 assertions, including a same-size write with its original modification time restored, replacement, forced refresh, language locks, missing files, invalid media, retry, and cancellation. A separate blocking parser was cancelled in 334 ms. [Fixture](../EmberAPI_Test/Fixtures/MediaInfoReuse/MediaInfoReuse.cs)
- A read-only comparison used all 73 Game of Thrones NAS files with isolated copies of checkpoint 23 and the new build. The old build launched 73 parsers on each pass (8.33, 3.04 and 2.96 seconds). The new build launched 73 on its first pass (5.03 seconds) and none on either repeat (0.50 and 0.55 seconds). Serialized stream metadata had the same SHA-256 on both builds. File-change invalidation was tested on disposable local files.
- The standard Release x86 output passed SHA-256 verification for all 1,855 files, including the tested MediaInfo executable and EmberAPI DLL.

## 1.11.2 x86 Trakt batching and TV show save checkpoint

- Production accepted Trakt batching and warm cache reuse. The December 13 log confirms that the corrected Game of Thrones scrape returned 73 file-backed episode ratings in 823 ms, even with 303 missing placeholders in the show. Cache expiry and the first retrieval after expiry were verified in fixtures.
- Production accepted the TV show database save improvements. After both dialogs returned OK, save time fell from 38.47 to 8.25 seconds. File-backed writes fell from 22.30 to 6.16 seconds. At 23:41 Ember skipped 195 missing placeholders and wrote 108 in 0.14 seconds. The isolated unchanged-input fixture skipped all 303. In production, NFO processing took 3.75 seconds (1.96 in filesystem checks and 1.33 writing files), artwork 2.14 seconds, and SQL and row preparation 0.25 seconds.
- The twenty-third checkpoint, `fernando-1.11.2-x86-trakt-batching-tv-save`, preserves the portable Release x86 build. All 1,855 files match the accepted production deployment and the standard output by SHA-256. The user reported that progress messages in the bottom-right corner are difficult to notice. Background saving and progress presentation remain deferred.

## December 13 TV show save follow-up

- The production Game of Thrones save took 38.5 seconds. Its 73 file-backed writes took 22.3 seconds, and 216 missing-placeholder rewrites took another 14.0 seconds. All 303 placeholder records, including their linked metadata, matched between the production database snapshots. The 216 rewritten placeholders matched the number with stored cast or guest-star IDs. Stage 1 compared those IDs but omitted them when loading the stored episode. An isolated replay with incoming IDs populated reproduced exactly 216 rewrites and 87 skips.
- The episode loader now retains cast and guest-star IMDb and TMDb IDs. An additive name index accelerates the shared actor lookup while preserving SQLite LIKE matching and the lowest matching actor ID. File-backed saves now log SQL and row preparation, NFO lookup and writing, filesystem checks, artwork, and sync.
- The profiled baseline took 43.93 seconds on an isolated copy with disposable local media and 73 actual episode NFO writes. The 28.33-second file-backed phase spent 27.32 seconds in SQL and row preparation, including 26.70 seconds in actor lookups. NFO took 0.99 seconds, including 0.56 seconds of SQL lookup, 0.09 seconds of file writes and 0.03 seconds of filesystem checks. Artwork took 0.02 seconds in the local fixture. The updated saves took 2.36, 1.40, and 1.58 seconds. All skipped 303 placeholders and preserved 376 episode IDs. The exact production NFO, artwork and filesystem split remains to be measured on live storage. [Fixture](../EmberAPI_Test/Fixtures/TVShowSave/TVShowSave.cs)
- The x86 fixture passed 16 assertions covering both indexed query plans, cast and guest-star ID round-trips, an ID-only change, existing wildcard and case matching, metadata and artwork retention, locks and transaction rollback. The Release x86 solution built with zero errors and seven existing Kodi warnings. All 1,855 files in the standard Release output were SHA-256 verified.

## December 13 TV show save performance, stage 1

- Game of Thrones production saves took 64.8 and 69.4 seconds on the UI thread after the artwork picker and show editor both returned OK. The 36-second stretch after the last file-backed episode sync included fileless specials. The production lookup plan scanned the entire episode table for each missing-row delete.
- The TV show save now logs file-backed writes, missing-row writes and comparisons, pruning, and commit. The artwork picker and TV Show Details dialogs log their explicit results. An additive partial SQLite index serves missing-episode lookups on existing and newly created databases.
- The merge reuses a uniquely identified stored placeholder. The save skips its rewrite when stored metadata, links, artwork, flags, and dates match. Changes and ambiguous rows follow the regular save path. The SQLite transaction and save lock retain their existing scope.
- Three saves per build used fresh copies of the same Game of Thrones database snapshot with 73 file-backed and 303 missing episodes. Disposable local media paths replaced production paths. Baseline times were 44.58, 47.72, and 43.73 seconds. Stage 1 took 26.46, 26.23, and 27.42 seconds, a 41% lower median. Each optimized save skipped all 303 unchanged placeholders and retained all 376 episode IDs. File-backed writes still took about 26 seconds.
- The 11 focused assertions verified the indexed query plan, stable IDs through merge and save, retention of metadata, artwork and lock state, and rollback after a forced SQLite failure. Release x86 built with 0 errors and 7 existing Kodi warnings. All 1,855 files in the standard output were SHA-256 verified. [Fixture](../EmberAPI_Test/Fixtures/TVShowSave/TVShowSave.cs)

## December 13 Trakt whole-show episode scope

- Game of Thrones reported 73, 73, then 374 episode ratings during production testing. The third scrape was cancelled at the picker. The library has 73 file-backed episodes and 303 missing-specials entries with no duplicate season/episode coordinates. All 73 file-backed episodes had a saved Trakt rating, and none of the missing specials did.
- Ember's full show load includes missing episodes saved by the metadata merge. Trakt was treating those entries as eligible, so the traversal result count reflected actual extra ratings. The whole-show Trakt scraper now selects file-backed episodes before ID resolution or episode requests. Other providers still receive the full library episode list.
- The fixture reproduced 73, 73, and 374 with the prior build when missing specials appeared before the third scrape. The corrected build reported 73 on all three passes, renewed season retrieval after cache expiry, retained identical local episode ratings and vote counts, skipped missing specials, and still rated a special with a file. All 97 assertions passed. The standard Release x86 output was hash-verified across 1,855 files. Only the Trakt metadata DLL changed from the prior build.

## December 13 Trakt request batching and caching

- Before implementation, live extended season responses for *The Big Bang Theory* and *The Witcher* matched episode IDs, ratings at Ember's one-decimal precision, and exact vote counts from both individual episode summaries and dedicated rating endpoints for all six sampled episodes. The scraper now uses extended season responses for groups of local episodes, verifies aired coordinates and available external IDs, and falls back to individual requests for missing, ambiguous, or incomplete entries. DVD and absolute mappings retain their parent and episode identity checks.
- Confirmed parent IDs, public ratings, season catalogs and individual episode summaries are reused for two minutes in bounded in-memory caches. Personal snapshots are bounded, require a complete paged read, and are isolated to the current authorization. Existing request deadlines, traversal budget, cancellation, and provider fallback remain in effect.
- The same live six-episode, two-season sample took 8 GETs and 894 ms cold at checkpoint 22 versus 4 GETs and 674 ms on the optimized build. A repeat show went from 8 GETs and 522 ms to 0 GETs and under 1 ms. The following standalone episode went from 2 GETs and 129 ms to 0 GETs and 1 ms. Both runs returned identical ratings and votes. [Trakt extended responses](https://developer.trakt.tv/docs/extended-info)
- The x86 fixture passed 88 assertions, covering account isolation, expiry, eviction, aired, DVD and absolute identity, cancellation, and partial and failed-catalog fallback. Release x86 built with zero warnings and errors. SHA-256 verification covered all 1,855 files. Only the Trakt metadata DLL changed. [Fixture](../EmberAPI_Test/Fixtures/TraktReliability/TraktReliability.cs)

## 1.11.2 x86 Trakt public ratings checkpoint

- Production accepted Trakt public ratings on December 13. Movie, show, and standalone episode scrapes logged ratings and vote counts, and a whole-show scrape returned ratings for 73 episodes. No Trakt HTTP errors were logged in this acceptance window.
- The user does not use personal ratings. Device authorization, token refresh, invalid grants, deadlines, cancellation and alternate episode ordering remain fixture-validated.
- The twenty-second local checkpoint is `fernando-1.11.2-x86-trakt-public-ratings`. All 1,855 files in `EmberMM - Release - x86 - 1.11.2-trakt-public-ratings` matched the standard output and accepted production deployment by SHA-256. The portable copy excludes live profile data.

## December 13 Trakt personal rating authorization recovery

- Production Movie, Show, and Episode metadata scrapes completed with no Trakt HTTP 403 entries. The Movie and Show personal rating paths logged HTTP 400. Both saved Trakt authorizations were issued in August 2024 and expired in November 2024. The deployed build refreshes expired authorizations before reading personal ratings. The log did not retain the response body. Trakt confirms refresh tokens from before its OAuth migration require one-time reauthorization. [Trakt authentication guidance](https://developer.trakt.tv/docs/authentication-oauth)
- Ember now logs OAuth refresh and personal rating retrieval failures separately. A refresh response with `invalid_grant` suppresses further refresh attempts for that authorization in the current session and prompts reauthorization through the existing Trakt settings. Other HTTP 400 responses stay eligible for a later retry. Public ratings remain independent and log successful retrieval with rating and votes.
- To reconnect, first run one Movie and one Show metadata scrape with **User Rating** enabled under the corresponding Trakttv module and global scraper fields. In the same Ember session, go to **Settings → Movies → Scrapers - Data → Trakttv**, toggle **Enabled** off and back on, and complete the device-code prompt. Repeat under **TV Shows → Scrapers - Data → Trakttv**. Verify each with an item already rated on the connected Trakt account.
- The x86 fixture passed 65 Trakt assertions, including expired-grant handling, both types of HTTP 400, preservation of public ratings, and sanitized logging. Live public Movie, Show, and Episode requests returned ratings and vote counts. The standard Release x86 build completed with zero warnings and errors. All 1,855 files were hash-verified, with only the Trakt metadata DLL changed from the prior build. [Fixture](../EmberAPI_Test/Fixtures/TraktReliability/TraktReliability.cs)

## December 13 Trakt HTTP 403 compatibility fix

- Production logged HTTP 403 for public Movie, Show, and Episode rating scrapes. Other providers continued. The deployed Trakt.NET 1.1.1 requests used the correct public host, client IDs and API version but omitted Trakt's required app `User-Agent` and JSON `Content-Type` on GET requests. The Trakt metadata transport now sends both, keeps the existing registrations, and records only sanitized response details on 403.
- The corrected Release retrieved live public movie, show, and episode ratings without user authorization. A same-registration episode comparison returned 403 with the production-matching add-on and succeeded with the corrected build. This confirms both existing app registrations have public access and isolates the failure to the old request path. The comparison changed both headers together.
- OAuth device-code creation, token exchange, and refresh now go to `auth.trakt.tv`. The dialog displays the verification URL and code issued by Trakt. Device authorization and refresh passed fixtures. Live personal ratings and authorization remain pending. The app owner must link a verified GitHub account in My Apps by January 1, 2027. [Required headers](https://developer.trakt.tv/docs/required-headers) · [Authentication](https://developer.trakt.tv/docs/authentication-oauth) · [Developer deadlines](https://github.com/trakt/trakt-api/discussions/1031)
- Release x86 built with zero warnings and errors. The x86 fixture passed 56 assertions, including actual wire headers and cancellation during a stalled response. SHA-256 verified all 1,855 files. Only the Trakt metadata DLL changed from the preceding Release output.

## December 13 Trakt metadata reliability

- Trakt now passes Ember worker cancellation into the SDK and applies an eight-second request deadline and a 30-second show episode traversal budget. Already retrieved ratings survive a traversal timeout. Scrapes skip requests when no supported rating field applies.
- Public community ratings use a separate client without user OAuth. Personal ratings restore the stored creation time and lifetime, read all returned pages, and allow one bounded refresh per scrape. A failed personal lookup leaves public ratings available. Movie and TV authorizations retain their existing settings and PIN flow.
- Episode ratings are merged only after verifying the episode under the resolved Trakt show. DVD and absolute ordering require a known episode TVDB, IMDb, or TMDb ID, and the result carries both aired and local coordinates for Ember's merge. The episode merge now honors the episode rating option independently of the show rating option.
- The x86 fixture passed 43 Trakt assertions, including real SDK request cancellation against a controlled transport, OAuth refresh limits, paged personal ratings, and Ember's episode merge in all three orderings. The rebuilt Release passed 238 TVDB archive and artwork assertions. Live Trakt movie, show, and episode requests returned HTTP 403, so live public retrieval and account authorization remain unverified. Release x86 built with zero errors and seven existing Kodi warnings. SHA-256 verification covered 1,855 files, with the tested binaries matched directly to the fixture. [Trakt fixture](../EmberAPI_Test/Fixtures/TraktReliability/TraktReliability.cs)
- For production testing, enable **Trakttv** under **Settings → Movies / TV Shows → Scrapers - Data**. Enable **Rating** in the Trakt module and the corresponding global scraper fields for Movies, Show, and Episode, then run metadata/NFO scrapes. Test public ratings with **User Rating** off. For personal ratings, enable **User Rating** at both levels, authorize Movie and TV separately using the Trakt device code if prompted, and use items the account has rated. Test a standalone episode and a whole show using DVD or absolute ordering on episodes with an existing episode ID. Clear field locks or use unlocked samples to verify values through the normal save path.

## 1.11.2 x86 TVDB archive cache checkpoint

- Production accepted TVDB archive caching on December 13. Two series completed cold and repeat show metadata and artwork scrapes, followed by four standalone episode metadata and artwork runs. The log records 12 English archive hits, six each for metadata and artwork, and zero TVDB warnings or errors. Warm TVDB artwork retrieval took 0–15 ms, compared with 53–64 ms for the two cold show retrievals.
- The production log records English archives and combined-provider picker counts. Localized and neutral candidate preservation, TTL expiry, cache isolation and eviction, malformed-archive retries, and exact HTTP request reductions were verified in fixtures. Artwork deadline and active download cancellation coverage also comes from fixtures.
- The twenty-first local recovery checkpoint is `fernando-1.11.2-x86-tvdb-archive-cache`. All 1,855 files in `EmberMM - Release - x86 - 1.11.2-tvdb-archive-cache` match the accepted production deployment and standard Release x86 output by SHA-256. The portable copy excludes live profile data.

## December 13 TVDB archive request reuse

- English show and season artwork use one archive. Standalone episode stills and fanart share the English archive. Other languages retain their localized and English lookups, and overlap is removed by URL, language tag and episode coordinates within each artwork category.
- Artwork and metadata each cache ZIPs in memory for five minutes, with 32 archives and 32 MiB per add-on. The request URL scopes each entry to its mirror, API credential, series and language. Every read builds fresh model instances. Missing or malformed requested sections trigger a fresh request and remain retryable. Usable sections survive a partial refresh. The existing eight-second archive deadline and active artwork cancellation remain in effect.
- Loopback measurements against checkpoint 20 and the new build showed requests dropping from 2 to 1 for a cold English show, 3 to 1 for a cold English episode with fanart, 3 to 2 for a cold localized episode with fanart, and 2 to 0 for a warm English show. The x86 fixture passed 41 cache, 27 artwork reliability and 170 archive and metadata assertions. The live HTTPS check for *The Big Bang Theory* returned show and episode metadata, 55 show posters, 205 season posters, 123 fanart candidates and one standalone episode still. [TVDB fixture](../EmberAPI_Test/Fixtures/TVDBActors/TVDBActors.cs)
- The standard Release x86 build finished with zero warnings and errors. SHA-256 verification covered all 1,855 files, with six binaries matched directly to the tested fixture and only the two TVDB add-on DLLs differing from checkpoint 20.

## 1.11.2 x86 TVDB artwork reliability checkpoint

- Production accepted normal TVDB retrieval on December 13 for *The Witcher*. Whole-show, standalone season and standalone episode artwork took 129, 47 and 29 ms, respectively. Show and episode metadata completed, and TVDB logged zero warnings and errors.
- The user cancelled at the artwork picker after retrieval. DVD and absolute artwork ordering, independent poster and fanart settings, archive deadlines and active download cancellation were verified in fixtures.
- The twentieth local recovery checkpoint is `fernando-1.11.2-x86-tvdb-artwork-reliability`. All 1,855 files in `EmberMM - Release - x86 - 1.11.2-tvdb-artwork-reliability` match the standard Release x86 output and accepted production deployment by SHA-256. The portable copy excludes live profiles, databases, logs and caches.

## December 13 TVDB artwork reliability and episode ordering

- TVDB artwork and metadata now use an eight-second deadline per series archive. Artwork worker cancellation closes the active transfer and stops language fallback. A timed-out or failed localized archive still allows English fallback and later artwork providers. Archive parsing continues to recover usable XML sections independently.
- Poster and fanart preferences now load and save independently. Whole-show episode artwork uses aired, DVD or absolute coordinates consistent with Ember's metadata merge. Aired Specials, localized banners, English fallback and neutral artwork remain available. Request deduplication and catalog caching are deferred.
- The x86 loopback fixture passed 27 new artwork checks and all 170 existing TVDB archive and metadata checks. A stalled localized body closed at the 350 ms fixture deadline and English fallback completed in 368 ms total. Active cancellation closed the transfer in 63 ms. A live HTTPS archive check for *The Big Bang Theory* retrieved show and episode metadata, 110 show poster candidates, 410 season poster candidates, 246 fanart candidates and one standalone episode still. [TVDB fixture](../EmberAPI_Test/Fixtures/TVDBActors/TVDBActors.cs)
- Release x86 built with zero warnings and errors.

## 1.11.2 x86 TMDb standalone season parent ID checkpoint

- Production accepted retrieval on December 13. The show picker identified *Desperate Housewives* as TMDb ID `693`. Season 3 metadata took 76 ms. The season and show artwork requests took 136 ms and 50 ms, and the picker reported 22 season posters and 124 fanart candidates. The session logged zero warnings and errors.
- The user cancelled at the artwork picker before a save. Locked-parent protection on save, persistence for unlocked parents, and protection of existing parent IDs were verified in SQLite fixtures.
- The nineteenth local recovery checkpoint is `fernando-1.11.2-x86-tmdb-season-parent-id`. All 1,855 files in `EmberMM - Release - x86 - 1.11.2-tmdb-season-parent-id` match the standard Release x86 output and accepted production deployment by SHA-256. The portable copy excludes live profiles, databases, logs and caches.

## December 12 standalone TV season parent identification

- A read-only copy of the production library confirmed that *Desperate Housewives* had no stored TMDb, TVDb or IMDb ID and that its parent show was locked. The accepted cache checkpoint reproduced the title-only Season 3 metadata abort without an HTTP request. It also reproduced the same behavior when only an IMDb ID was available.
- Standalone season scrapes verify any stored TVDb or IMDb cross-references before using a parent TMDb ID. For a title-only match, an interactive scrape opens the existing TMDb show picker and requires explicit selection. Skipping the picker, ambiguous IDs and mismatched season results leave the next provider available. An unattended scrape never assigns an ID from a title alone.
- A successful scrape passes the confirmed parent ID to the artwork step. If the user saves the season, Ember fills the parent's missing TMDb ID only when the parent is unlocked and the database still has no TMDb ID. A locked parent can use the confirmed ID for the current scrape and keeps its stored metadata.
- The x86 fixture passed five checkpoint reproduction and 40 updated checks, including provider fallback, title-only confirmation, cancellation, SQLite persistence, lock protection and preservation of an existing parent ID. Release x86 built with zero errors and seven existing warnings. [TMDb fixture](../EmberAPI_Test/Fixtures/TMDbMetadata/TMDbMetadata.cs)

## 1.11.2 x86 TMDb artwork cache checkpoint

- Production accepted the artwork cache on December 12. The initial *Batwoman* show and episode scrapes fetched five catalogs in 40–48 ms each. The repeated scrapes reused all five catalogs and issued zero artwork catalog requests. The session logged zero errors.
- The eighteenth local recovery checkpoint is `fernando-1.11.2-x86-tmdb-artwork-cache`. All 1,855 files in `EmberMM - Release - x86 - 1.11.2-tmdb-artwork-cache` match the standard Release and production deployment by SHA-256. The portable copy excludes live profiles, databases, logs and caches.

## December 12 TMDb artwork catalog caching

- TMDb keeps successful artwork catalogs in memory for five minutes, with up to 128 entries per artwork scraper instance. Keys distinguish client credentials, language, media and request shape. Each scrape builds fresh candidates. Empty and failed requests remain retryable, and stale show IDs still use the existing identity checks.
- In the x86 fixture, two movie projections fell from two requests to one. A different episode of the same show reused show fanart and made one request for stills. Repeating the same episode or season made zero requests. The fixture also verified expiration, capacity eviction, retry after HTTP failure or cancellation, distinct language responses and stale-ID recovery with a warm replacement catalog.
- Release x86 built with zero errors and warnings. The standard output retains all 1,855 expected files. The rebuilt TMDb artwork DLL was the only file that changed from checkpoint 17 and matches the tested DLL by SHA-256. [TMDb fixture](../EmberAPI_Test/Fixtures/TMDbMetadata/TMDbMetadata.cs)

## 1.11.2 x86 TMDb artwork request optimization checkpoint

- Production accepted the optimization on December 12. The log recorded 12 completed TMDb artwork operations in 40–58 ms. Each of two successful standalone season scrapes used two requests, and each of two standalone episode scrapes used one. The session also logged a separate HTTP 404 from the image downloader.
- At 22:59:18, the *Desperate Housewives* Season 3 metadata scrape reported `No TV Show TMDB ID available`. The provider chain returned no results and the worker cancelled before artwork retrieval. The reason the parent show's TMDb ID was unavailable remains open. [Season metadata guard](../Addons/scraper.TMDB.Data/TMDB_Data.vb#L982)
- The seventeenth local recovery checkpoint is `fernando-1.11.2-x86-tmdb-artwork-optimization`. All 1,855 files in `EmberMM - Release - x86 - 1.11.2-tmdb-artwork-optimization` match the standard Release x86 output and the accepted production deployment by SHA-256. The copy includes the shipped schema and patches and excludes live profiles, databases, logs and caches.

## December 12 TMDb artwork request optimization

- A standalone season fetches its own artwork and requests show artwork only when needed. Specials use season zero. The All Seasons entry uses the show artwork fallback. Standalone episodes request the full still catalog only when episode posters are enabled and fetch show fanart without traversing seasons.
- With 13 seasons and a 20 ms loopback delay, standalone season posters dropped from 14 requests in 496 ms to one in 49 ms. Standalone episode stills plus show fanart dropped from 15 requests in 473 ms to two in 60 ms. Whole-show episode stills kept the same 14 requests and omitted 14 unused image catalog appends.
- The request fixture passed 17 baseline and 26 updated checks. The existing artwork reliability fixture passed all 37 checks. Release x86 built with zero errors and 177 existing warnings. Measurements came from isolated fixtures. [TMDb fixture](../EmberAPI_Test/Fixtures/TMDbMetadata/TMDbMetadata.cs)

## 1.11.2 x86 TMDb artwork reliability checkpoint

- Production accepted TMDb artwork on December 10. Three artwork clients initialized on each of two launches. Four movie scrapes, one TV show scrape and two standalone episode scrapes logged 20 completed artwork operations in 43–64 ms. A standalone Season 6 scrape for *The Big Bang Theory* logged another 14 completed operations in 49–89 ms.
- The standalone season worker reported cancellation after catalog retrieval. Active network cancellation and timeout handling were verified in isolated fixtures. The production log recorded two image-download HTTP 404 errors and zero TMDb artwork request failures. The single-season scrape fetched artwork for all 13 seasons, so request optimization and catalog caching remain deferred.
- The sixteenth local recovery checkpoint is `fernando-1.11.2-x86-tmdb-artwork-reliability`. All 1,855 files in `EmberMM - Release - x86 - 1.11.2-tmdb-artwork-reliability` match the standard Release x86 output and accepted production deployment by SHA-256. The copy includes the shipped database schema and patches and excludes live profiles, databases, logs and caches.

## December 10 TMDb artwork readiness and cancellation

- Movie and TV artwork scrapes wait for shared TMDb image configuration, with bounded initialization and a retry delay after transient failure. Artwork requests and ID recovery use an eight-second deadline. The movie and TV workers can cancel during initialization, ID resolution, or an active artwork request.
- TV season traversal has a 30-second overall budget. A deadline or missing season preserves available show and season artwork. User cancellation discards the interrupted provider's candidates. Request optimization and catalog caching are deferred.
- The isolated x86 artwork fixture passed 37 checks, including movie IMDb lookup, show and season artwork, and the full standalone episode still catalog. A stalled request returned in 1,262 ms with a 1,200 ms fixture deadline. The 400 ms traversal fixture returned in 417 ms. Active movie and season cancellation returned in 51 ms and 47 ms. The metadata, initialization, TVDb-ID, stale-ID and bulk episode suites also passed. The clean Release x86 build reported 0 errors and 177 existing warnings. The standard output contains all 1,855 expected files and matches the tested binaries by SHA-256. [TMDb fixture](../EmberAPI_Test/Fixtures/TMDbMetadata/TMDbMetadata.cs)

## 1.11.2 x86 FanartTV stability checkpoint

- Production accepted FanartTV movie and TV artwork on December 10. The session logged four movie and two TV catalog requests in 52–258 ms, with all six scraper calls reaching completion. The session logged zero errors. Its five warnings came from IMDb challenges.
- The fifteenth local recovery checkpoint is `fernando-1.11.2-x86-fanarttv-stability`. All 1,855 files in `EmberMM - Release - x86 - 1.11.2-fanarttv-stability` match the standard Release x86 output and accepted production deployment by SHA-256. The portable copy includes the shipped database schema and patches. It excludes live profiles, databases, logs and caches.
- Deadline and active cancellation timings come from isolated fixtures. The open IMDb challenge and artwork download issues remain tracked in the [roadmap](DEVELOPMENT-ROADMAP.md#open-issues).

## December 9 FanartTV movie and TV artwork

- The shipped FanartTv package used synchronous HTTP without an explicit deadline, and the baseline fixture reproduced a failure before dispatch when no default proxy was available. FanartTV now uses the same v3 catalogs over HTTPS with request-local credentials, an eight-second deadline and cancellation from the movie and TV artwork workers. The existing package still supplies the catalog models. [FanartTV API](https://api.fanart.tv/)
- Successful catalogs are cached in memory for five minutes, scoped by media identity and credentials, with at most 128 entries. Repeated artwork selections use fresh candidate containers. Empty, failed and cancelled requests can be retried. Five movie and TV projections on the same loopback fixture fell from five requests in 313 ms to two in 124 ms.
- The x86 fixtures passed 9 baseline and 31 updated checks. A stalled request returned at the 250 ms fixture deadline, and active cancellation returned in 60 ms for movies and 55 ms for TV. Live lookups through the rebuilt add-on returned 21 movie posters and 40 TV posters. The complete standard Release x86 output contains the hash-verified test binaries. [FanartTV fixture](../EmberAPI_Test/Fixtures/FanartArtwork/FanartArtwork.cs)

## 1.11.2 x86 TMDb TV ID recovery checkpoint

- The fourteenth local recovery checkpoint is `fernando-1.11.2-x86-tmdb-tv-id-recovery`. Production accepted the obsolete TV ID recovery for *Forky Asks a Question*. The first rescrape resolved `95268` to `323849` in 179 ms. The next rescrape looked up `323849` directly in 67 ms. Both completed metadata and artwork, including TMDb requests for one season and ten episodes per run. A read-only query on a copy of the production database confirmed that `323849` persisted alongside the original IMDb and TVDb IDs.
- All 1,855 files in `EmberMM - Release - x86 - 1.11.2-tmdb-tv-id-recovery` matched the standard Release x86 output and accepted production deployment by SHA-256. The portable copy includes the shipped database schema and patches. Live profiles, databases, logs and caches remain outside it.

## December 9 TMDb stale TV identity recovery

- The copied production library stored TMDb TV ID `95268` for *Forky Asks a Question*. Live TMDb returned HTTP 404 with status 34 for that ID in both metadata and artwork requests. The stored IMDb ID `tt10167284` and TVDb ID `368115` independently resolved to TMDb TV ID `323849`, whose details confirmed both external IDs.
- TV-show metadata and standalone show artwork now recover from a missing stored TMDb ID when the external lookups agree on one series and the replacement response confirms its identity. They preserve the stored ID on misses, conflicting matches or request failures. A healthy stored ID still takes one request.
- The checkpoint fixture reproduced both failures. The updated fixture passed 18 checks, including the metadata merge and the standalone artwork ID update. The rebuilt add-ons also recovered the live metadata and posters. The existing metadata, TVDb-ID and episode fixtures passed. Release x86 rebuilt with 0 errors and 177 existing warnings, and the tested binaries matched the complete standard output. [TMDb fixture](../EmberAPI_Test/Fixtures/TMDbMetadata/TMDbMetadata.cs)

## 1.11.2 x86 OMDb stability checkpoint

- The thirteenth local recovery checkpoint is `fernando-1.11.2-x86-omdb-stability`. Production accepted OMDb ratings for movies and TV shows. The December 9 acceptance log shows two movie requests at 187 and 59 ms and two TV-show requests at 60 and 58 ms. All four combined metadata scrapes reported success.
- All 1,855 files in `EmberMM - Release - x86 - 1.11.2-omdb-stability` match the standard Release x86 output and accepted deployment by SHA-256. The copy includes the shipped database schema and patches. Live profiles, databases, logs and caches remain outside it.
- At this checkpoint, TMDb TV ID `95268` was still an open issue. The production metadata request completed in 41 ms and Ember reported no show result. The TMDb artwork lookup also returned no result for that ID. The combined metadata scrape still reported success.

## December 9 OMDb provider eligibility

- The production log recorded four movie dispatches and zero TV show dispatches to OMDb. An isolated in-memory reproduction with the production settings sent zero requests. The movie provider and key were configured, but IMDb, Metascore and Tomatometer were all off. The TV provider was disabled, its IMDb source was off, and its key slot was empty. Global movie and TV-show ratings were enabled.
- OMDb now traces why a provider or lookup was skipped, and the movie and TV setup panels mask their API key fields. With the IMDb source enabled in memory, the same key successfully retrieved and merged a live movie rating in 209 ms. Enabling the TV provider and IMDb source and reusing the movie key in memory returned a live TV rating in 63 ms. The profile fixture passed 19 checks, the focused OMDb suite passed 28, and the movie provider pair passed 53. Release x86 rebuilt with 0 errors and 177 existing warnings. [OMDb fixture](../EmberAPI_Test/Fixtures/OMDbMetadata/OMDbMetadata.cs)

## December 9 OMDb metadata reliability

- Movie and TV-show ratings use one HTTPS request per eligible IMDb ID, with a shared HTTP client and an eight-second deadline. Ember skips requests when ratings are disabled, a key is missing or the IMDb ID is invalid. Cancellation reaches active requests, including the opt-in movie provider pair. OMDb misses and titles without usable ratings let later providers proceed. HTTP errors, quota responses, malformed data and mismatched IDs report retrieval failure without logging credentials or request URLs.
- The focused x86 fixture passed 24 checks. A stalled request hit its 250 ms fixture deadline in 254 ms, and active TV cancellation returned in 62 ms. The existing movie pilot passed 53 checks, including failure fallback, configured merge order and cancellation. [OMDb fixture](../EmberAPI_Test/Fixtures/OMDbMetadata/OMDbMetadata.cs)
- Read-only live requests through the rebuilt add-on returned three rating sources for a movie in 1,187 ms and one for a TV show in 66 ms. The TV check reused the configured movie key in memory because the TV key slot was empty. Release x86 rebuilt with 0 errors and 177 existing warnings. The standard output has all 1,855 release paths and the same OMDb DLL tested in the fixture.

## 1.11.2 x86 TMDb episode retrieval checkpoint

- The twelfth local recovery checkpoint is `fernando-1.11.2-x86-tmdb-episodes`. Production accepted the interactive NCIS rescrape. The December 9 log shows 9.44 seconds in the TMDb provider, 650 completed episode requests across multiple worker threads and 25 season requests.
- The 1,855 files in `EmberMM - Release - x86 - 1.11.2-tmdb-episodes` matched the standard Release x86 output and accepted deployment by SHA-256. The copy includes the shipped database schema and patches. Live profiles, databases, logs and caches remain outside it.

## December 9 TMDb TV episode retrieval

- Live NCIS season responses included episode metadata, ratings, crew and guest stars. Four episodes across seasons 1 and 23 matched their individual responses on ID, English title, plot, rating and vote count. The season response omitted episode external IDs and full cast, and the tested nested append paths returned neither. [TMDb season details](https://developer.themoviedb.org/reference/tv-season-details), [episode external IDs](https://developer.themoviedb.org/reference/tv-episode-external-ids), [episode credits](https://developer.themoviedb.org/reference/tv-episode-credits)
- Bulk scrapes overlap up to two episode requests and retain season order. They share the English season response when multiple episodes need fallback text, or when season metadata has already fetched it. Ember verifies the episode identity before using its season text and requests individual English details for any requested title or plot still missing. The primary episode response continues to supply IDs, cast, crew, guest stars, ratings and artwork.
- The isolated Release x86 fixture used 25 seasons, 650 episodes, eight translation gaps per season and 25 ms of server delay per response. The accepted checkpoint took 28.07 seconds and 876 requests. The new build took 12.72 seconds and 726 requests, with English episode calls dropping from 200 to 25 and one English season request per season. All 650 outputs passed the same identity, order, text, rating, credits and artwork checks. Bulk cancellation returned in 48 ms with two episode requests active and no later requests. [TMDb fixture](../EmberAPI_Test/Fixtures/TMDbMetadata/TMDbMetadata.cs)
- Release x86 rebuilt in an isolated output directory with 0 errors and 177 existing warnings. The updated fixture passed 10,413 assertions, and the existing metadata, TVDb-ID lookup and initialization suites passed all 95 assertions. The live NCIS requests verified fields and append behavior. Timing and cancellation measurements came from the loopback fixture.
- The December 9 deployment check found that the installed TMDb metadata DLL still matched the movie-artwork checkpoint (SHA-256 prefix `83124659CB9E`). The optimized build has prefix `34F670989B02`. The 19:28 and 21:50 NCIS runs each logged 650 serial English episode requests, 25 season requests and one show request. The TMDb provider took 37.58 and 27.26 seconds respectively, while the average episode request fell from 55.2 to 39.2 ms.
- The interactive fixture ran the actual `SingleScrape` TV show background worker with a disposable database and copies of the installed app, EmberAPI and TMDbLib. With only the scraper DLL swapped, the 650-episode English run fell from 21.41 to 11.45 seconds at 676 requests in both builds. The fixture observed overlap only with the optimized DLL. Both builds passed all 15 checks, including episode merge, external IDs, ratings and credits. The fixture stops before the edit dialog. [Interactive fixture](../EmberAPI_Test/Fixtures/TMDbMetadata/TMDbMetadata.cs)

## 1.11.2 x86 movie artwork checkpoint

- The eleventh local recovery checkpoint is `fernando-1.11.2-x86-movie-artwork`. Production accepted progressive movie artwork loading and the TMDb TVDb-ID lookup fix for Megacities.
- The movie acceptance session recorded 12 first-visible poster and fanart timings from 32 to 293 ms across lists of up to 169 candidates. The picker logged zero warnings or errors. The Megacities retest completed the TVDb-ID lookup in 42 ms without the earlier deserialization exception.
- All 1,855 files in `EmberMM - Release - x86 - 1.11.2-movie-artwork` matched the verified Release x86 build and production deployment by SHA-256. The copy includes the shipped database schema and patches. Live profiles, databases, logs, and caches remain outside the copy.
- The accepted build completed with 0 errors and 177 existing warnings. The isolated suites passed 28 movie artwork, 24 progressive TV, 12 top-preview, 18 TVDb-ID lookup, 52 TMDb metadata, and 25 initialization assertions. NCIS episode request overhead remains a future optimization.

## December 9 progressive movie artwork browsing

- Movie scrapes and artwork-only Ctrl+I now use the shared viewport thumbnail queue, with one row of prefetch and up to two active requests. Enabled top previews load automatically behind viewport work. Other candidate categories load when opened.
- Ctrl+I still starts from the movie's current artwork, lets the user choose replacements and saves through the existing artwork-only path on OK. Movie cache settings, selection order and the optional duplicate check are preserved. When enabled, duplicate checking still runs before the dialog so it can establish the candidate order.
- In the isolated x86 fixture, a 320-candidate movie picker showed its first usable thumbnail in 331 ms with 27 cards and reached the final thumbnail in 566 ms after scrolling. The 28 movie assertions covered Ctrl+I, preferred artwork in a regular scrape, cache reuse, automatic previews, selection and cancellation. The 24 progressive TV and 12 top-preview assertions also passed. Release x86 rebuilt with 0 errors and 177 existing warnings. [Artwork fixture](../EmberAPI_Test/Fixtures/TVArtwork/TVArtwork.cs)

## December 9 TMDb TVDb-ID lookup

- Production accepted the Megacities retest. The TVDb-ID lookup completed in 42 ms without the serialization exception, the combined metadata outcome was successful, and artwork retrieval completed.
- For Megacities, the production stack trace showed TMDbLib 1.9.2 failing to set `SearchTvEpisode.MediaType` while deserializing the mixed `/find` response. The checkpoint reproduced the same serialization exception and nested `NullReferenceException` when an episode entry used `media_type: "tv_episode"`. The production log did not capture the raw payload or show whether TMDb returned a matching series. TMDb metadata failure left the scrape chain running, and artwork continued through TVDB and Fanart.tv.
- The TMDb metadata and artwork add-ons now read only the ordered TV show IDs from `tv_results` when resolving external IDs. Other response types still use the stock serializer. A response containing episodes alone remains a lookup miss, and provider priority, continuation, and cancellation retain their existing behavior.
- The isolated x86 fixture passed 6 checkpoint reproduction and 18 updated lookup assertions. It verified metadata and poster retrieval after a mixed response, empty-match fallback, and IMDb-only lookup. All 52 metadata and 25 initialization assertions passed. Release x86 rebuilt with 0 errors and 177 existing warnings. [TMDb fixture](../EmberAPI_Test/Fixtures/TMDbMetadata/TMDbMetadata.cs)

## 1.11.2 x86 artwork performance checkpoint

- The tenth local recovery checkpoint is `fernando-1.11.2-x86-artwork-performance`. The user confirmed production acceptance of progressive TV artwork browsing and automatic top Poster, Fanart, and Banner previews on December 9.
- The production acceptance log records first-visible poster thumbnails in 294 ms for 2 candidates, 210 ms for 10 candidates, and 152 ms for 23 candidates. The picker logged zero warnings or errors. Automatic preview acceptance was confirmed by the user.
- All 1,855 files in `EmberMM - Release - x86 - 1.11.2-artwork-performance` matched the Release x86 output and accepted production deployment by SHA-256. The portable copy contains the shipped database schema and patches. Live profiles, databases, logs, and caches remain outside the copy.
- The accepted Release x86 build completed with 0 errors and 177 existing warnings. The isolated fixture passed 24 progressive artwork and 12 top preview assertions. The same production session logged an unresolved TMDb TVDb-ID lookup failure and four IMDb HTTP 202 challenge warnings.

## December 9 TV top previews

- Progressive TV artwork loading passed production acceptance. The reported follow-up was that top Poster, Fanart, and Banner previews could stay blank until their categories were opened. The prior x86 build reproduced the missing previews in isolation.
- The three top previews now load automatically through the existing thumbnail queue, behind visible candidates and viewport prefetch. One automatic preview can run at a time within the two-request limit. The other categories' candidate lists still load on demand.
- Twelve focused assertions verified automatic preview loading, cache reuse, and successful scrolling while the fanart preview was held. The first candidate was usable in 274 ms in that fixture. All 24 progressive artwork assertions also passed. Release x86 rebuilt with 0 errors and 177 existing warnings. [TV artwork fixture](../EmberAPI_Test/Fixtures/TVArtwork/TVArtwork.cs)

## December 9 progressive TV artwork browsing

- The production log shows 555 cached posters spending 286 ms in thumbnail loading and 3,180 ms in card creation. Eight groups making at least 20 requests spent 96–99% of their wall time in summed network work. One 301-item fanart group waited 47.1 seconds for loading and another 1.7 seconds for cards. The previous code ran an entire category serially if it found a repeated candidate or cache path. A loopback test reproduced that effect with one shared path. The production log did not record which condition determined concurrency.
- The TV picker now exposes the full ordered list through a scrollable viewport. It creates cards for visible rows, prefetches one row, and requests the active category's default preview on demand. Scrolling or switching categories drops obsolete requests. Two independent thumbnail loads can overlap, and loads sharing a cache path wait for each other. A completed thumbnail updates its card in place and leaves the selection intact.
- In the isolated x86 comparison, the first usable thumbnail among 400 cold candidates appeared in 266 ms versus 15.9 seconds. The 555-candidate warm run took 374 ms versus 5.62 seconds. The picker initially created 21 cards in both updated runs. Jumping to the last cold thumbnail took 471 ms, and active requests cancelled in 30 ms. Four baseline and 24 updated assertions covered cache collisions, on-demand categories, selection, season fallback, a partial transfer failure, and cancellation. Release x86 rebuilt with 0 errors and 177 existing warnings. [TV artwork fixture](../EmberAPI_Test/Fixtures/TVArtwork/TVArtwork.cs)

## December 9 TV artwork picker

- The production log showed one TV show's artwork candidate enumeration taking 532 ms and two standalone episode enumerations taking 81 ms and 64 ms. It did not break down TV thumbnail loading. The older movie trace recorded 229 combined network-path timings averaging 249 ms, with a maximum of 2,503 ms.
- The picker worker now reads image bytes directly and creates one bitmap for JPEG and PNG. This removes the per-thumbnail thread and 50 ms polling interval. Two independent TV candidate loads can overlap within a category, while candidates that share a cache destination retain serial ordering. Cancellation aborts active HTTP requests. Candidate cards use the worker's results, including placeholders for failed downloads, and are added under suspended layout.
- In the isolated x86 comparison, twelve cold thumbnails took 1,566 ms at the ninth checkpoint and 526 ms after the change. The loopback server recorded 929 and 915 ms of summed network work, with peak overlap increasing from one request to two. On the updated worker, client network time summed to 952.0 ms, cache writes to 13.0 ms, and bitmap preparation to 8.0 ms. A warm run took 34 ms before and 24 ms after, with zero HTTP requests. The updated worker spent 3.1 ms reading cached bytes and 5.3 ms preparing bitmaps. Creating 120 UI cards took 55 ms before and 23 ms after.
- The fixture passed 17 baseline and 33 updated assertions, covering season and fallback ordering, cache reuse and bytes, a partial HTTP failure, UI population without a retry, and cancellation in 31 ms while the server was holding the request. Release x86 rebuilt with 0 errors and 177 baseline warnings. The artwork measurements are from the isolated fixture. [TV artwork fixture](../EmberAPI_Test/Fixtures/TVArtwork/TVArtwork.cs)

## 1.11.2 x86 TMDb metadata checkpoint

- The ninth local recovery checkpoint is `fernando-1.11.2-x86-tmdb-metadata`. Production accepted the TMDb metadata changes on December 9. The acceptance session showed three configured data clients and four movie, two TV show, and two standalone episode provider completions. All 195 timed TMDb metadata requests completed and TMDb logged zero warnings or errors.
- All 1,855 files in `EmberMM - Release - x86 - 1.11.2-tmdb-metadata` matched the accepted deployment by SHA-256. The portable copy includes the shipped schema and patches. Live profiles, databases, logs, and caches remain outside the copy.

## December 9 TMDb metadata requests

- Movie and TV searches stop at the last usable page. Movie year fallback tries the preferred language first and carries the successful language and year through later pages. A successful page stays usable if a later request fails.
- TMDb requests only the appended credits, ratings, releases, and videos needed by the selected fields. TV external IDs still come from detail responses, including episode IDs in season and show scrapes. Empty English fallback is attempted once per resource, and an English primary request skips the duplicate fallback.
- Fixed missing English trailer metadata, stale title and year values in TV search results, and loss of a movie's known collection ID when the collection detail request fails. The TV air-date scan fetches only the season episode list before requesting the matching episode details.
- Configuration, search, and detail calls use cancellable TMDbLib requests with an eight-second deadline per request. The movie and TV workers propagate cancellation to TMDb. Cancelling while startup configuration is pending releases the worker and lets shared initialization finish for the next scrape.
- With a 120 ms loopback delay per request, the eighth checkpoint and rebuilt x86 ran the same cases. One-page movie search went from 259 ms to 130 ms and TV search from 266 ms to 129 ms, each from two requests to one. TV details with a missing English fallback went from 551 ms to 280 ms and four requests to two, retaining the primary external IDs.
- Release x86 rebuilt with 0 errors and 177 baseline warnings. The TMDb metadata fixture passed 8 baseline and 52 updated assertions. A 400 ms fixture deadline ended the stalled movie lookup in 402 ms, and TV cancellation returned in 65 ms. All 25 TMDb initialization and 54 metadata outcome assertions also passed. The measurements use a loopback fixture. [TMDb metadata fixture](../EmberAPI_Test/Fixtures/TMDbMetadata/TMDbMetadata.cs)

## 1.11.2 x86 MoviepilotDE stability checkpoint

- The eighth local recovery checkpoint is `fernando-1.11.2-x86-moviepilot-stability`. It preserves the accepted MoviepilotDE endpoint, film identification, metadata parsing, request cancellation, and skip diagnostics.
- All 1,855 files in `EmberMM - Release - x86 - 1.11.2-moviepilot-stability` matched the accepted production deployment by SHA-256. The portable copy includes the shipped schema and patches. Live profiles, databases, logs, and caches remain outside the copy.

## December 9 MoviepilotDE metadata

- Production logged four immediate skips with no HTTP requests. In an isolated database copy, all four movie records and their sources used `en-US`. The copied settings enabled plot and outline and disabled global certifications, so Moviepilot had no eligible field. The pre-diagnostics build reproduced the exact outcome using those settings and language.
- Moviepilot now logs the reason when it skips HTTP because of language and field settings, no requested metadata, or a missing title. Search misses also explain why the detail request was skipped. German text still follows the movie language, and certifications remain available across languages when enabled.
- The rebuilt x86 fixture passed 51 loopback assertions, including zero requests for the production settings and successful control cases for German text and English-language certification. Release x86 rebuilt with 0 errors and 177 baseline warnings.
- The legacy HTTP search redirects to the HTTPS search page. Its initial HTML no longer contains film search results. The current scraper uses the public JSON search used by that page and downloads one film page for an unambiguous title and year match. Alternate-title search runs only for a distinct title after a no-match. The film page must confirm the selected Moviepilot record and any available IMDb cross-reference.
- The scraper reads the film teaser, story, and explicit German age rating from the page data. It separates the synopsis from editorial background, keeps the existing German-language and field filters, and distinguishes no results, retrieval failures, and user cancellation. Search and detail requests share an eight-second budget.
- The checkpoint scraper returned no outline, plot, or certification for three public film records. The rebuilt x86 scraper verified each IMDb cross-reference and returned all three requested fields for Pulp Fiction, Die Verurteilten, and Léon - Der Profi. Each used one search and one film request. Total time was 1.799 s, 1.312 s, and 1.465 s respectively.
- Release x86 rebuilt with 0 errors and 177 baseline warnings. All 40 loopback and 18 live assertions passed. The loopback fixture stopped a stalled detail response in 407 ms with a 400 ms total budget and returned from serial cancellation in 53 ms. [MoviepilotDE fixture](../EmberAPI_Test/Fixtures/MoviepilotMetadata/MoviepilotMetadata.cs)

## 1.11.2 x86 OFDb stability checkpoint

- The seventh local recovery checkpoint is `fernando-1.11.2-x86-ofdb-stability`. It includes the production-validated TMDb initialization and OFDb metadata fixes and the existing opt-in metadata pilot.
- All 1,852 files in `EmberMM - Release - x86 - 1.11.2-ofdb-stability` matched the accepted production deployment by SHA-256. The executable remains 1.11.2.0. The portable copy includes the shipped schema and patches. Live profile data, databases, logs, and caches remain outside the copy.

## December 8 OFDb lookup and parsing

- Production accepted four OFDb metadata retrievals from 23:50:59 through 23:52:35. All four returned metadata in 357–862 ms with zero OFDb errors. Each used two requests with the production field selection.
- Production OFDb calls took 20.022 s, 2.086 s, and 1.993 s. The first timed out in the legacy HTTP IMDb search. Both the HTTP and HTTPS versions of that route redirected to the homepage during endpoint checks. OFDb's current HTTPS search returned a unique film link for each of three sample IMDb IDs and an empty result for an unknown ID.
- OFDb now checks the IMDb link on the selected film page before using its title, original title, genres, and plot. It fetches the full plot only when requested and linked, preserves available fields if that fetch fails, and accepts certifications only when the film page explicitly supplies one. Shop and edition ratings can differ.
- Search, film details, and optional plot share an eight-second request budget. The regular movie worker can cancel an active OFDb request. Empty and failed lookups have distinct results so the movie chain can continue.
- The rebuilt x86 scraper returned a German title, original title, genres, and full plot from each of three live films. The film from the production timeout took 2.290 s, and Pulp Fiction and Fessle mich! took 0.711 s and 0.570 s. Each used three requests with full plots enabled. The pages did not supply film-level certifications.
- Release x86 rebuilt with 0 errors and 177 baseline warnings. The OFDb fixture passed 48 loopback and 13 live assertions. A stalled body stopped in 355 ms with a 350 ms fixture budget, a stalled plot preserved film metadata in 657 ms with a 650 ms budget, and serial cancellation returned in 60 ms. The existing pilot passed all 54 assertions against the current OFDb routes. [OFDb fixture](../EmberAPI_Test/Fixtures/OFDbMetadata/OFDbMetadata.cs)

## December 8 TMDb configuration readiness

- Production accepted the initialization fix. At 23:10:59 three TMDb metadata clients reported ready. Three subsequent movie requests completed in 156 ms, 44 ms, and 105 ms, and all three provider calls reached completion without the configuration exception.
- The production log recorded four completed TMDb movie-detail requests that then failed in `TMDbClient.Config`, four OMDb skips for a missing API key, and zero parallel starts. The pre-pilot x86 checkpoint reproduced the same exception with a pending configuration request and again after that request failed.
- TMDb waits for usable configuration before using either metadata client. The English fallback reuses the configuration. Failed initialization skips the provider and can retry after one minute or on explicit re-enable. Movie provider exceptions now become retrieval failures so the ordered chain can continue. Explicit cancellation still stops the scrape.
- OFDb completed all four logged calls. OFDb followed by TMDb is the candidate pair for this installation after live metadata validation. A future pilot would require both IDs to be confirmed and TMDb's movie lookup to use isolated request state. The current pair still requires an OMDb key.
- Release x86 rebuilt with 0 errors and the baseline 177 warnings. The TMDb fixture passed 7 assertions against the pre-pilot checkpoint and 25 against the fix, including actor artwork URLs, English fallback, missing keys, and retry behavior. The metadata outcome, IMDb transport, and parallel movie fixtures passed 54, 100, and 54 assertions. [TMDb initialization fixture](../EmberAPI_Test/Fixtures/TMDbInitialization/TMDbInitialization.cs)

## December 8 parallel movie metadata pilot

- Added **Fetch OMDb and OFDb in parallel** under Movie Scraper settings. It defaults to off. The movie worker can overlap the two providers when they are adjacent in the enabled order and a confirmed IMDb ID is available outside search mode. The serial chain handles other cases.
- Each provider receives captured inputs and returns its own result. The coordinator applies the results in configured order using the existing merge and field protection. OMDb transport and response errors allow later providers to continue. On cancellation the worker drains in-flight requests, skips remaining OFDb requests, and discards the results before merge or library save.
- Release x86 rebuilt with 0 errors and the baseline 177 warnings. The compiled providers sent the same three requests to a loopback server. After warm-up, serial took 783 ms with one active request at a time and parallel took 421 ms with a peak of two. The fixture passed 54 assertions covering merge equivalence, reverse order, locked metadata, partial HTTP failures, malformed OMDb JSON, serial fallback, and cancellation. The IMDb transport and metadata outcome fixtures passed 100 and 42 assertions. Production validation followed on December 14. [Pilot fixture](../EmberAPI_Test/Fixtures/MovieMetadataPilot/MovieMetadataPilot.cs)

## 1.11.2 x86 TVDB stability checkpoint

- **Checkpoint:** `fernando-1.11.2-x86-tvdb-stability`, the sixth local recovery checkpoint. The portable copy is `EmberMM - Release - x86 - 1.11.2-tvdb-stability`. All 1,849 shipped files matched the Release x86 build and the accepted production deployment by SHA-256. The executable remains 1.11.2.0. The copy includes the shipped database schema and patches and excludes live profiles, databases, logs, and caches.
- **Production acceptance:** The user accepted TVDB validation on December 8, 2026. From 18:07:00 through 18:08:51, the production log recorded completion of one TVDB show metadata run, three episode metadata runs, and four image runs. Across 26 TVDB trace entries, there were zero actor, series, or banner deserialization failures.
- **Fixture validation:** Release x86 built with 0 errors and 177 baseline warnings. All 170 focused assertions passed. The isolated production-cache replay recovered 6 cast members, 10 episodes, and 21 distinct artwork URLs. Actor-image HTTP 403 errors remain a separate follow-up.

## December 8 TVDB archive recovery

- The user reported 10 contained `DeserializeActors` exceptions followed by 10 `DeserializeSeries` failures in `TVDB_Image`. The supplied CSV was unavailable at its local path. A copy of the ZIP in the production cache contained well-formed actor, series, and banner XML with no XML declarations. REA and CIL inspection of the pinned TVDB 1.2.0.0 DLL showed that all three deserializers expect the root at the second top-level node. In isolated replay, the prior `TVDB_Image` logged two actor/series exception pairs and returned zero artwork URLs. The log entries and cached ZIP could not be matched request by request.
- The data and image scrapers now read each requested ZIP entry independently by its document root and retain the pinned library's record-level mappings. The full-series ZIP uses request-local memory. Invalid or missing cast, series, or banner XML leaves the other sections available. A response with episodes and no show record can still provide standalone episode metadata and artwork.
- Clean Release x86 rebuilt with 0 errors and 177 baseline warnings. The focused x86 fixture passed 170 assertions, including all three XML sections without declarations, comments before roots, and missing or malformed sections. The copied production ZIP returned 6 cast members, 10 episodes, 10 distinct episode artwork URLs, and 11 distinct banner-file artwork URLs through the rebuilt scrapers. Live retrieval and artwork downloads remain unverified. [Regression fixture](../EmberAPI_Test/Fixtures/TVDBActors/TVDBActors.cs)

## December 8 TVDB actor recovery and IMDb transport follow-up

- The TV stability acceptance log recorded two TVDB `DeserializeActors` null references. The pinned TVDB 1.2.0.0 DLL and the previous Release x86 data scraper reproduced the exception with a loopback ZIP containing valid `actors.xml` without an XML declaration. The DLL indexes the second top-level node after caching an empty cast list. A first read through `Series` caches an unpopulated series before the cast exception, so retrying `Series` on that response loses usable metadata. The production payload was unavailable for comparison. [TVDB fixture](../EmberAPI_Test/Fixtures/TVDBActors/TVDBActors.cs)
- The TVDB data and image scrapers now resolve the lazy cast list before reading the series. They log the actor failure with series ID and language, then use the cached cast entries and continue reading the rest of the response. TVDB actor-image HTTP 403 errors remain a separate issue.
- Clean Release x86 rebuilt with 0 errors and 177 baseline warnings. The x86 loopback fixture passed 87 assertions across the reproduced failure, normal and empty cast, actor-disabled scrapes, season and episode data, guest stars, banners, and episode posters. The existing IMDb transport and metadata outcome harnesses passed 100 and 42 assertions. Live TVDB recovery remains unverified.
- Documented the IMDb website challenge, official dataset comparison, Nagten x86 load failure, and licensed plot options. Further IMDb modernization is deferred. [IMDb transport investigation](IMDB-SCRAPER-EVOLUTION.md#december-8-transport-follow-up)

## 1.11.2 x86 IMDb stability checkpoint

- **Checkpoint:** `fernando-1.11.2-x86-imdb-stability`, the fifth local recovery checkpoint. The portable copy is `EmberMM - Release - x86 - 1.11.2-imdb-stability`. All 1,849 files matched the Release x86 build and the accepted production deployment by SHA-256. The executable remains 1.11.2.0. The copy contains the shipped database schema and patches. Live profiles, databases, logs and caches stay outside the checkpoint.
- **Production movie acceptance:** The user accepted IMDb Stages B, B.1 and B.2 on December 8, 2026. The terminal failure notification was visually verified. Successful provider continuation and explicit cancellation were confirmed in the production log.
- **Fixture validation:** Release x86 built with 0 errors and 177 baseline warnings. The Stage B harness passed 100 parser and transport assertions, including TV show and episode paths. The metadata outcome harness passed 42 assertions covering the movie provider chain and shared completion and notification handling. IMDb TV workflows were fixture-validated and still need separate production acceptance.
- **Remaining limitation:** IMDb can return an empty HTTP 202 AWS WAF challenge, as observed for `tt1780594`. Ember classifies the failure and can continue to another enabled provider. IMDb-only retrieval remains unavailable when challenged, and successful live IMDb payload extraction remains unverified.

## IMDb Stage B.2 terminal scrape feedback

- Production testing confirmed Stage B.1 transport classification and provider continuation. An IMDb-only retrieval failure still appeared as worker cancellation and gave no visible feedback.
- Movie, TV show and episode metadata workers now distinguish retrieval failure, no result and explicit cancellation. An interactive terminal failure sends one warning through the existing notification system. Provider success suppresses the warning, explicit cancellation stays quiet, and batch scrapes retain their existing per-item behavior.
- Release x86 rebuilt with 0 errors and 177 baseline warnings. All 42 [metadata outcome assertions](../EmberAPI_Test/Fixtures/IMDbStageB/MetadataOutcomes.cs) and 100 Stage B transport and parser assertions passed. The outcome fixture exercises the provider chain and notification event with no production profile.

## IMDb Stage B.1 transport failure handling

- The December 8 live check for `tt1780594` followed HTTP 301 to HTTPS and received HTTP 202 with `x-amzn-waf-action: challenge` and a zero-byte body. HtmlAgilityPack returned an empty DOM with no legacy selectors or `__NEXT_DATA__`. That response entered the old parsers and produced individual field misses.
- IMDb page requests now start on HTTPS. The shared retrieval check distinguishes WAF challenges, other non-200 responses, empty HTTP 200 documents, and request errors from valid pages with no matching metadata. Failed primary pages yield no IMDb result and leave the next provider eligible. Failed optional pages preserve metadata from successful pages. Search dialogs distinguish retrieval failure from no matches and retain their existing manual, Skip Provider and cancel behavior.
- Release x86 rebuilt with 0 errors and the baseline 177 warnings. The [x86 loopback harness](../EmberAPI_Test/Fixtures/IMDbStageB/StageB.cs) passed 100 assertions, including empty HTTP 200, HTTP 202 with and without a WAF header, 403/404/429/503, connection closure, and preservation of successful reference metadata when the summary request fails. Provider continuation was checked against the existing module chain.

## IMDb Stage B plot and outline

- On December 8, 2026, added optional `__NEXT_DATA__` extraction from the existing IMDb reference response. Movie plot and outline, TV show plot, and episode plot use valid JSON text first and fall back through their existing HTML paths. Empty text, placeholder text, and invalid or missing JSON leave the fallback available. Movie outlines use the first usable entry and preserve text, entities, and line breaks.
- Adapted the field paths from [Nagten’s 1.11.1.8 scraper](https://github.com/nagten/Ember-MM-Newscraper/blob/7930a93de72bf7d617124a2d29be5570aca16778/Addons/scraper.IMDB.Data/Scraper/clsScrapeIMDB.vb) under GPL v3 or later. The module uses the host’s existing Json.NET 13.0.1. Existing field and language filters, metadata protection, provider selection, and request routing continue to apply.
- Clean Release x86 rebuild completed with 0 errors and the baseline 177 warnings. The compiled x86 scraper passed 44 loopback fixture assertions covering movie, show, and episode entry points, partial and malformed JSON, Unicode and HTML, placeholder rejection, legacy summary and episode prefix fallbacks, missing fields, and request counts. Live IMDb and production deployment were outside this validation.

## 1.11.2 x86 performance checkpoint

- **Checkpoint:** `fernando-1.11.2-x86-performance`. Production accepted the IMDb legacy plot fix and movie editor performance fix. The portable deployment retains version 1.11.2.0. All 1,849 Release files matched the active installation and portable copy by SHA-256. Build baseline remains 0 errors and 177 warnings.

### IMDb legacy plot fallback

- Guarded both XPath node collections in `ParsePlotFromSummaryPage`. Missing nodes now reach the existing empty-summary fallback, so the caller can keep the rest of the metadata and any reference-page outline or episode excerpt. First-match selection, placeholder filtering, and HTML decoding are preserved.
- The compiled TV stability checkpoint reproduced `ArgumentNullException(source)` in both branches. With the rebuilt scraper and HtmlAgilityPack 1.11.42, isolated fixtures passed for missing and unexpected markup, unmatched prefixes, valid and escaped text, and placeholders. The actual movie, episode and TV metadata methods and both asynchronous search previews passed using loopback HTML responses. Clean Release x86 built with 0 errors and 177 warnings. Version remains 1.11.2.0.
- Production acceptance reported no recurrence of the plot exception, no loss of existing metadata, and previously blank fields remaining blank. Individual IMDb-only episode scrapes returned no results for KISStory and Get Smart S01E08/S01E09. The operation ended without visible no-result feedback. Investigate provider results and user feedback in a later IMDb stage.

### Movie editor opening time

- The collection picker synchronously loaded every complete collection and every member movie before displaying the editor. This inherited path includes member metadata queries, media existence checks, and extra-art directory enumeration. The TV show editor has no equivalent collection lookup. The code appears in `19c784d7` and in earlier local checkpoints.
- Load collection ID, title, plot, and TMDb ID with a single metadata query. Reuse that result for the primary and optional YAMJ lists. Full collection loads remain available in workflows that need their members.
- In a copied library with 451 collections and 1,083 membership rows redirected to local fixture media, the collection lookup went from 30,954 traced SQLite statements to one. The three-open median for movie editor construction through Shown fell from 1,324 ms to 162 ms. All 451 collection records matched the previous output, and the selected primary collection stayed the same. Both collection modes opened successfully. These times exclude production NAS and enabled addon traffic.
- Added TRACE timings from double-click through Shown and the first posted UI callback. Stages include the selected record load and path checks, dialog construction, pre-edit hooks, stored file-info controls, collection and TV-link choices, metadata binding, and artwork loading. Opening the movie editor displays stored file info without launching MediaInfo.
- Production acceptance recorded a median of **285 ms** and a maximum of **444 ms** across **15** editor openings. The movie-set dropdown was visually verified. The latest production log contained zero warning or error entries at checkpoint verification.

## 1.11.2 x86 TV stability checkpoint

- **Checkpoint:** `fernando-1.11.2-x86-tv-stable`. The December 7, 2026 production stress test was accepted. The user reported successful cancellation and no recurrence of the invalid ShowID, duplicate season, open-transaction `VACUUM`, or WinForms binding crashes. Get Smart retained all six season IDs across repeated saves and UI refreshes.
- The user corrected the NAS permissions independently. The reported 20:47–21:48 window had zero access-denied errors, down from 352 previously recorded errors. Filesystem write-failure handling remains separate follow-up work.
- Outstanding scraper errors in the reported acceptance window were one IMDb `ParsePlotFromSummaryPage` exception and two TVDB `DeserializeActors` exceptions.
- The accepted Release x86 build remains 1.11.2.0, with 0 errors and 177 warnings. All 1,849 Release files matched the active installation and the portable checkpoint by SHA-256.

### TV season ShowID crash

- The December 7, 2026 production log shows the same `Load_TVSeason` → `Load_TVShow(ShowID=-1)` exception during TaskManager season refresh for VisionQuest at 13:57:08.3152, Rock'N'Roll Inventions at 15:00:38.6375, and Biography: KISStory at 15:23:10.5719. The old build reproduced the exception with a nonexistent season ID in an isolated database. The log lacks the requested season IDs and parent rows, so it cannot identify which write removed or replaced a row in production.
- Season loads now reject missing rows and invalid parent associations before loading show details. Season refreshes validate the current row and its parent/season identity on the UI thread. A selection that changes while pending UI events are processed is discarded. Diagnostics record season IDs, parent ShowIDs, stale rows, and saved identities.
- TV show and season saves update existing rows in place. The stored `(ShowID, season number)` identity takes precedence over an incoming season ID. New seasons still insert and existing pruning rules still apply. The persisted All Seasons row remains valid with season number `-1` and its own positive database ID. No schema migration is required.
- TaskManager serializes queued work and posts season row updates for Mark/Lock only after commit. Season commands check the queued show and season number as well as the row ID, so a reused ID cannot apply the command to a different season. Compiled fixtures verified valid and missing loads, orphaned/negative parents, stale refresh events, new season insertion, show saves with recursive delete triggers enabled, episode preservation, All Seasons, back-to-back Mark/Lock and Unmark/Unlock tasks, and rejection of a queued command for a reused ID. Clean Release x86 built with 0 errors and 177 warnings. Live keyboard timing and TV provider scrape/cancellation still need interactive validation.
- Separate production log findings remain open. IMDb `ParsePlotFromSummaryPage` raised `ArgumentNullException` for `source`. TVDB lazy `DeserializeActors` raised `NullReferenceException`. Artwork downloads failed repeatedly, including HTTP 403 for TVDB actor images. None appeared on the fatal season-refresh stack.

### KISStory season-save regression

- The 19:02:01 production rescrape inserted season 1 for ShowID 1530, then hit the `(idShow, Season)` unique constraint. A byte-matched snapshot contained an existing All Seasons row with both `idSeason=-1` and `Season=-1`. The save found the row but used its negative ID as a missing-row sentinel and attempted to insert a duplicate. The same compiled save reproduced the constraint error and the subsequent `VACUUM` failure against an isolated copy.
- Season saving now distinguishes row presence from identity. A legacy negative primary key is repaired in place with a new positive ID and its season artwork and unique-ID references move with it. Normal positive IDs and the All Seasons number stay stable. Repeated inputs resolve by show and season number, and unidentified incoming objects retain existing Mark/Lock and missing references. Constraints and schema are unchanged.
- Standalone TV season and show saves dispose their transactions on all exit paths. Both share a save lock with TaskManager Mark/Lock transactions. Caller-owned batch transactions remain the caller's responsibility. The interactive editor logs SQLite save failures and restores the UI. NFO and artwork writes that occurred before a database error are outside the SQLite transaction and can remain on disk.
- On the snapshot, confirming the actual TV editor and saving duplicate season objects created season 1 as 1771 and repaired All Seasons to 1772. A repeat save retained both IDs, the original episode IDs and flags, and the fixture's season poster and unique-ID references. Simultaneous saves of the same new season converged on a single ID. Injected failures in both standalone save methods allowed rollback, `VACUUM`, and closure. `PRAGMA integrity_check` returned `ok`. Clean Release x86 built with 0 errors and 177 warnings.

### TV season grid reentrancy

- Production testing confirmed KISStory retained season IDs 1771 and 1772 after repeated rescrapes and restart. Rock'N'Roll Inventions then hit a WinForms `currencyManager_ListChanged` exception after successful refresh lookups for season IDs 1773 and 1774. A compiled WinForms fixture reproduced the stack by dispatching a queued rebind during a filtered row's synchronous selection notification. The production log does not identify the exact action that rebound the grid.
- TV selection handlers schedule detail loading on the existing UI timers instead of loading inline during binding notifications. Season refreshes skip unchanged rows, defer nested refresh and rebind requests until binding notifications unwind, and restore the selection handler even if rebinding fails. The database fixes remain in place.
- A displayed and bound WinForms fixture on an isolated production copy exercised the nested rebind, three actual TV editor confirmations and saves, and 24 queued Mark/Lock operations with alternating season selections. The season IDs and final flags were correct, and SQLite integrity checks passed.

## 1.11.2 x86 stable checkpoint

### Production-validated scrape progress, cancellation, and menu cleanup

- **Checkpoint:** `fernando-1.11.2-x86-stable`. The user accepted the progress indicator behavior, cancellation propagation, and Donate menu removal after production testing. The executable remains 1.11.2.0. The clean Release x86 build reported 0 errors and 177 warnings, and all 1,849 compiled deployment files matched their active installation counterparts by SHA-256.

- Removed the legacy Donate menu, PayPal and Patreon handlers and URLs, donation-only images and translation entries, and the matching README donation links. About, developer credits, copyright, and licensing text remain intact.

- Search, verification, image selection and editing dialogs pause the parent scrape indicator during modal interaction. Dialog-local indicators cover their own lookups and downloads. Closing a dialog restores the parent indicator while its worker remains active, and confirmed editor saves show progress. TaskManager progress remains separately tracked.
- Dismissing an interactive artwork picker cancels the single-item scrape before subsequent theme/trailer work or the editor. Identification cancellation takes the native worker cancellation path for an interactive scrape and avoids reloading the cancelled record into the database. Existing batch item and batch cancellation behavior remains in place. Completed cache downloads may remain.

## 1.11.2 x86 working checkpoint

- **Checkpoint:** `fernando-1.11.2-x86-checkpoint`. The working Release and active installation matched across 118 corresponding EXE, DLL, and config files before archiving. The checkpoint preserves portable build output without a live profile, database, log, or cache.
- **Build and tests:** Clean Release x86 built with 0 errors and 177 warnings. Validation covered the image hover guard, isolated thumbnail and original-image cache reuse, artwork-only persistence against a fixture, manual verification worker/dialog failure handling, and live TMDb movie lookups. ID 128310 reproduced the 1.9.1 exception and returned no movie with 1.9.2. Live tests exercised the TMDb client directly.
- **IMDb provenance:** The current source retains commit `8d897f91`, including the operation-local TV identity gate and Skip Provider handling. Deployed and compiled IMDb DLLs match and identify as 1.11.1.0. The reported 1.11.1.8 binary's provenance and any additional binary-only changes have not been established.

### Image selection, artwork-only scraping, and TMDb verification

- **Manual TMDb verification:** TMDbLib 1.9.1 could throw in `RestResponse.Dispose` while verifying movie ID 128310. The first patch release with null-safe disposal, 1.9.2, is used consistently by data, image, and trailer scrapers. Movie, TV, and collection verification reject malformed input, clear prior selection, handle failed lookup and poster results, and only enable acceptance after a valid lookup. Request timings continue to observe task completion without logging authenticated URLs.

- **Date:** 2026-12-07
- **Observed:** Image-picker thumbnail hover during a movie scan threw `IndexOutOfRangeException`. The unchecked lookup is also present in tag `1.11.1`.
- **Fix:** Validate event tags, array bounds, control lifetime and current panel ownership before updating the selection icon. Log the first rejected event per dialog. Remove the explicit message pump from candidate-list population.
- **Uncertainty:** A stale event during a category change or background refresh is consistent with the code. The production stack does not establish the precise event sequence.
- **Deployment follow-up:** December 7 scrape logs came from the separate 1.11.1 x64 installation. The RC logged 1.11.2 x86. Both profiles had movie image cache writes disabled. Ctrl+I performs a full interactive scrape, including metadata. Added movie-only TRACE timings for candidate provider invocations, image load source and candidate-list population. Cache policy and refresh behavior are unchanged.
- **Artwork-only follow-up:** Movie Ctrl+I now opens **Change Movie Artwork** with the existing images as the starting selection. Ctrl+Shift+I keeps the full movie scrape. The artwork command uses existing IDs and enabled artwork providers, requests a fresh candidate list, and writes only changed artwork and its database references after OK. Missing IDs direct the user to the full scrape. Cancel does not save library changes.
- **Diagnostics and deployment:** TMDB movie request timings distinguish primary details, searches, English fallback and collection calls. The movie byte cache remains opt-in because it has no age or size eviction. The x86 release retains the complete validated native toolset, including the isolated MediaInfo CLI.

## Restore reproducible baseline build

- **Date:** 2026-09-28
- **Commit:** `75ee9986d86c08b32e116a79c54b6d829c8abd3a`
- **Commit message:** `Restore reproducible baseline build`
- **Problem / observed behavior:** The current solution was internally inconsistent and could not be built from a clean checkout. It referenced an external `..\TheTVDBApi\src\TVDB\TVDB.csproj`, retained an obsolete Tag Manager addon in the solution, used stale `CacheXMLs` calls after that method had become `CacheAllXml`, and contained cleanup regressions in common API types. The Trakt interface still called the removed `Save_Tag_Movie` API.
- **Verified root cause:**
  - Cleanup commit `2242d24064d55e843e4670ca1e4d8476445397ca` removed `System.Windows.Forms` and `Enums.ScraperEventType` although `clsAPICommon.vb` still consumed their types.
  - Cleanup commit `c72350613fe466c563dc6d06a40874a77aaa91c3` changed the video-source mapping list to the incompatible `TableItem` type.
  - Commit `d08f4dae745770d7eb0dec5905114ed45c16c7f6` introduced the built-in Tag Manager and removed old database tag methods, but left the obsolete addon project and the Trakt caller behind.
  - Both TVDB scraper projects referenced a sibling source checkout that was not part of this repository. Package/history evidence identified `TheTVDBApi` 1.2.0.0 as the intended dependency.
- **Files/components changed:**
  - `Ember Media Manager.sln`
  - `EmberAPI/clsAPICommon.vb`
  - `EmberAPI/clsAPIXML.vb`
  - `EmberMediaManager/ApplicationEvents.vb`
  - `EmberAPI_Test/Test_clsAPIStringUtils.vb`
  - `Addons/scraper.Data.TVDB/{packages.config,scraper.Data.TVDB.vbproj}`
  - `Addons/scraper.Image.TVDB/{packages.config,scraper.Image.TVDB.vbproj}`
  - `Addons/generic.Interface.Trakttv/dlgTrakttvManager.vb`
  - `KodiAPI/KodiAPI.csproj`
- **Solution implemented:** Restored the missing import and enum, restored the correct advanced-settings table type, updated stale XML-cache callers, removed the obsolete Tag Manager and external TVDB projects from the solution, restored TVDB through NuGet, converted Trakt tag synchronization to the current per-movie tag/save model, and retained the Visual Studio retargeting of KodiAPI to .NET Framework 4.8.
- **Why this approach was chosen:** Tag `1.11.0` (`e5a653e3da1de687fa2eadf3ead486752a11a4ee`), current architecture, and intervening history supported repairing the incomplete migration rather than restoring large deleted database APIs or requiring a developer-specific sibling checkout.
- **Validation/testing performed:** A completely fresh local clone at this commit restored all packages normally, including `TheTVDBApi` 1.2.0.0, and built the full solution as Debug|x86.
- **Result:** Clean-clone build succeeded with 0 errors and 208 warnings. No manual/local dependency or inherited package cache was required.
- **Known limitations / deferred follow-up:** Existing warnings, old rulesets, package metadata, and dependency age were deliberately not modernized in this baseline commit.

## Align Trakt projects on Newtonsoft.Json 13.0.1

- **Date:** 2026-09-28
- **Commit:** `c5cf23fa7b4402e44c283e31c9bd051856eed66e`
- **Commit message:** `Align Trakt projects on Newtonsoft.Json 13.0.1`
- **Problem / observed behavior:** The two Trakt addon projects brought Newtonsoft.Json 12.0.3 into a solution that already used 13.0.1, producing assembly-version conflicts. NuGet also reported the known high-severity `NU1903` advisory for 12.0.3.
- **Verified root cause:** Both `generic.Interface.Trakttv` and `scraper.Trakttv.Data` explicitly pinned package 12.0.3, referenced its `net45` DLL, and redirected to assembly version 12.0.0.0. No dependent package required that exact Newtonsoft.Json version.
- **Files/components changed:** Both Trakt projects' `packages.config`, project reference/HintPath, and `app.config` binding redirect.
- **Solution implemented:** Aligned only those two projects to the repository's existing Newtonsoft.Json 13.0.1 package and assembly version 13.0.0.0.
- **Why this approach was chosen:** It was the smallest dependency-only alignment, reused a version already exercised by the repository, and avoided a broad package upgrade.
- **Validation/testing performed:** Clean restore and Debug|x86 solution rebuild; output was checked for a single Newtonsoft.Json DLL and the prior 12.x/13.x conflict and 12.0.3 advisory.
- **Result:** Build remained successful; the Newtonsoft.Json 12.0.3 `NU1903` and assembly conflict were removed.
- **Known limitations / deferred follow-up:** No other packages or target-framework metadata were changed.

## Restore Settings.xml compatibility

- **Date:** 2026-09-28
- **Commit:** `c4c0dc8b50bbe3afae2e9173bcb1d0313b3eda4b`
- **Commit message:** `Restore Settings.xml compatibility`
- **Problem / observed behavior:** A valid production 1.11.1 `Settings.xml` containing `<LabelID>-1</LabelID>` failed with `ParseUInt32`/`FormatException` after loading the development build.
- **Verified root cause:** Released 1.11.1 represented `Settings.ListSorting.LabelID` as `Integer`; current source had regressed it to `UInteger`. Restoring the signed property exposed five settings-dialog calls to a localization API that accepted only `UInteger`.
- **Files/components changed:** `EmberAPI/clsAPISettings.vb` and `EmberAPI/XML Serialization/clsXmlTranslations.vb`.
- **Solution implemented:** Restored `LabelID As Integer`. Added a narrow `GetString(Integer, defaultValue)` overload that returns the supplied label text for negative IDs and delegates nonnegative values to the existing `UInteger` overload.
- **Why this approach was chosen:** It preserves the released serialization contract and the intentional `-1` sentinel without casting a negative value to an unsigned integer or changing translation storage.
- **Validation/testing performed:** Debug|x86 build and runtime loading of the production settings file.
- **Result:** Settings loaded without the repair/default-settings error; existing `dlgSettings` call sites continued to use their label-text fallback.
- **Known limitations / deferred follow-up:** No broader settings schema migration was introduced.

## Fix scraper result handling

- **Date:** 2026-09-28
- **Commit:** `48c785021765267a1123e1b460aa4575b694704f`
- **Commit message:** `Fix scraper result handling`
- **Problem / observed behavior:** Successful movie metadata scrapes were immediately logged as cancelled, and successful image-provider calls skipped the image-selection block. Equivalent paths affected movie sets and TV items.
- **Verified root cause:** `ModulesManager.ScrapeData_*` returns `True` for cancellation, while `ScrapeImage_*` returns `False` for successful completion. Eight data-call conditions and five image-call conditions in `frmMain.vb` tested those contracts backwards. Runtime traces showed provider completion followed by caller-side cancellation; tag 1.11.1 showed the correct image condition.
- **Files/components changed:** `EmberMediaManager/frmMain.vb`.
- **Solution implemented:** Corrected only the inverted conditions for movie, movie set, TV episode, TV season, and TV show scraper paths. Return-value contracts and scraper implementations were not changed.
- **Why this approach was chosen:** Direct source inspection established the contracts, so correcting callers was safer than changing shared return semantics.
- **Validation/testing performed:** Debug|x86 build plus runtime movie scraping through metadata, image providers, image selection, and persistence.
- **Result:** Movie scraping worked end-to-end again; actual cancellations still stop their operations.
- **Known limitations / deferred follow-up:** No concurrency, progress, caching, or completion-handler changes were included here.

## Speed up TMDB movie trailer metadata scraping

- **Date:** 2026-09-28
- **Commit:** `a57ffd35a56e51069860cc1381684c83ad3bb48c`
- **Commit message:** `Speed up TMDB movie trailer metadata scraping`
- **Problem / observed behavior:** `TMDB_Data.Scraper_Movie` spent almost nine seconds before the image dialog while validating eight TMDb video candidates through sequential YouTube detail requests.
- **Verified root cause:** Performance instrumentation measured TMDb movie/details work at 84 ms and eight `YouTube.Scraper.GetVideoDetails` calls at roughly 0.86–1.87 seconds each. Seven failed and the eighth succeeded. Total network time was 8,965 ms of a total 8,977 ms. Disabling trailer metadata eliminated all YouTube calls and reduced the same path to 183 ms.
- **Files/components changed:** `Addons/scraper.TMDB.Data/Scraper/clsScrapeTMDB.vb`.
- **Solution implemented:** When `bMainTrailer` is enabled, select a non-null TMDb video whose site is YouTube, preferring type `Trailer`, then falling back to the first valid YouTube entry. Construct the existing NFO URL form directly from the TMDb key. Dedicated trailer scraper modules were untouched.
- **Why this approach was chosen:** TMDb's bundled `Videos` response already contained the provider, type, and stable key needed for metadata. Full stream/detail resolution belongs in the later trailer-scraper stage.
- **Validation/testing performed:** Runtime A/B measurement on *13 Going on 30*.
- **Result:** `TMDB_Data` fell from 8,977 ms to 108 ms; trailer selection took 0 ms, issued no YouTube detail requests, and persisted the trailer URL to the movie NFO.
- **Known limitations / deferred follow-up:** The selection does not perform remote YouTube availability validation. Dedicated trailer scraping behavior was intentionally unchanged.

## Harden BackgroundWorker completion handling

- **Date:** 2026-09-29
- **Commit:** `8d576aecc7e94475dfee47d33ecbc487985e0124`
- **Commit message:** `Harden background worker completion handling`
- **Problem / observed behavior:** Completion handlers could access `e.Result` while `e.Error` was present, causing a second exception and leaving loading indicators, cancellation controls, filters, or general controls stuck after worker failure.
- **Verified root cause:** The five scraper handlers cast `e.Result` before checking native BackgroundWorker error/cancellation state. Scanner completion also accessed the result and only raised `ScannerEnded` on a non-cancelled path. Clean Database had no distinct error/cancel path or guaranteed cleanup.
- **Files/components changed:** `EmberMediaManager/frmMain.vb` and `EmberAPI/clsAPIScanner.vb`.
- **Solution implemented:** Each handler checks `e.Error`, then `e.Cancelled`, and accesses `e.Result` only on success. Local `Try...Finally` cleanup restores controls and progress UI. Scanner always emits `ScannerEnded` but skips successful addon hooks after error/cancellation. Clean Database refreshes only on success and always restores its UI state.
- **Why this approach was chosen:** Localized handler changes made failure cleanup deterministic without introducing a new busy-state architecture or changing worker bodies.
- **Validation/testing performed:** Debug|x86 build. Subsequent TV scan failures demonstrated that the original exception was logged and Ember recovered instead of remaining busy.
- **Result:** Worker exceptions no longer trigger unsafe `e.Result` access, and terminal success, cancellation, and error paths recover the UI.
- **Known limitations / deferred follow-up:** Global operation coordination and remaining worker-body error containment were explicitly deferred. The TV episode completion handler's wrong-grid selection remains a separate known bug.

## Harden TV scraper provider failure handling

- **Date:** 2026-09-29
- **Commit:** `cea256fe3a8758eeb57cbed08bba8bae42c49e5c`
- **Commit message:** `Harden TV scraper provider failure handling`
- **Problem / observed behavior:** TV source scans produced repeated provider `NullReferenceException`s. TMDbLib 1.9.1 could itself throw from `RestResponse.Dispose` during season or episode requests, allowing a provider/transport failure to terminate the scan worker.
- **Verified root cause:**
  - TVDB's `Results.Series` is lazily deserialized; evaluating it can throw in `DeserializeSeries`, `DeserializeBanners`, or `DeserializeActors`.
  - TVDB image code assumed initialized API/mirror objects, non-null results/series/episodes/banners, and non-null banner paths.
  - TMDB image code assumed tasks, results, image collections, entries, season results, and image configuration were all present.
  - TMDB data methods read `Task.Result` before safely resolving fault/cancellation state. Runtime stacks identified `GetTvSeasonAsync` and later `GetTvEpisodeAsync` failing in TMDbLib's `RestResponse.Dispose`.
- **Files/components changed:**
  - `Addons/scraper.Image.TVDB/Scraper/clsScrapeTVDB.vb`
  - `Addons/scraper.TMDB.Poster/Scraper/clsScrapeTMDB.vb`
  - `Addons/scraper.TMDB.Data/Scraper/clsScrapeTMDB.vb`
- **Solution implemented:** Added narrow response-boundary validation for TVDB/TMDB image calls; evaluated lazy `Results.Series` once behind a narrow exception boundary; skipped null entries and invalid paths; and introduced `ResolveTVRequest` for the verified TV metadata/fallback requests. Cancellation continues to propagate, while non-cancellation provider failures are logged with IDs/language/season/episode context and return the existing empty/`Nothing` result.
- **Why this approach was chosen:** The changes contain verified external provider and library failure boundaries without hiding unrelated programming/database errors or changing scraper Boolean contracts.
- **Validation/testing performed:** Debug|x86 build; runtime scanning passed the formerly terminal *La Casa De Papel* season request and the later *Marvel Studios: Assembled* episode failure after the corresponding request boundaries were covered. A subsequent full TV scan was reported complete without the former terminal provider crash.
- **Result:** Incomplete/malformed provider data and the observed TMDbLib request defect no longer abort the whole scan; processing can continue with empty/partial provider results.
- **Known limitations / deferred follow-up:** Provider-side malformed data can still omit images. Any new TMDB image failure requires its exact runtime stack before widening containment. TMDbLib was not upgraded.

## Completed — MediaInfo native crash isolation

**Status: COMPLETED / VALIDATED.**

- **Date:** 2026-09-30
- **Commit:** `Isolate and modernize MediaInfo processing`
- **Problem / observed behavior:** Scraping the TV show *Pixar Popcorn* deterministically terminated both production and development Ember immediately after image scraping. Windows Event Log identified native exception `0xC0000005` in MediaInfo 17.12 at `MediaInfo_Open`, reached through `ScanMI`, `GetMIFromPath`, `UpdateTVMediaInfo`, and `Scraper_DoWork_TVShow`.
- **Verified reproduction evidence:**
  - Failing recovered file: `C:\Examples\CrashSamples\MediaInfoCrash.mkv`.
  - Both MediaInfo 17.12 and official MediaInfo CLI 26.05 crash on the original file.
  - `ffprobe` successfully parses the same container.
  - The original contains an embedded attachment named `kodi-metadata` with MIME type `application/xml`.
  - A remux with the attachment removed parses successfully.
  - A managed `Try...Catch` cannot reliably contain an unmanaged access violation that terminates the process.
- **Files/components currently changed:**
  - New `EmberAPI/clsAPIMediaInfoProcess.vb`
  - `EmberAPI/clsAPIMediaInfo.vb`
  - `EmberAPI/EmberAPI.vbproj`
  - Existing temporary diagnostic in `EmberMediaManager/frmMain.vb`
  - Official x86 CLI runtime files under `EmberAPI/x86`
  - MediaInfo BSD-2-Clause and curl license texts under `EmberAPI/x86`
- **Solution being implemented:** Ordinary physical-file MediaInfo parsing runs in a child `MediaInfo.exe` process using `--Output=JSON --ParseSpeed=0`. The runner captures output, error, elapsed time, path, and exit code and classifies success, no metadata, missing file, start failure, timeout, parser failure, native crash, or malformed output. It maps only Ember's existing video/audio/subtitle fields into `MediaContainers.Fileinfo`. Existing public update flow, stacked-file aggregation, normalization, runtime selection, and database/NFO/UI consumers remain in place. Existing in-process MediaInfo DLL behavior remains for DVD/IFO/ISO paths.
- **Timeout:** 120 seconds, chosen conservatively for NAS-hosted media. On timeout the child is killed and processing continues without retry.
- **Crash-dialog suppression:** Around `Process.Start`, the runner temporarily adds `SEM_NOGPFAULTERRORBOX` to Ember's process error mode so the child inherits it. The previous mode is restored immediately in `Finally`; a private lock serializes this process-wide inheritance window. No registry or system-wide WER configuration is changed.
- **Deployment:** The runner resolves only `<Ember application directory>\Bin\MediaInfo.exe`; it does not search `PATH`. The official MediaInfo CLI 26.05 Intel x86 `MediaInfo.exe` and packaged `LIBCURL.DLL` are staged under `EmberAPI/x86`, following the existing platform-binary convention. `EmberAPI`'s established post-build copy deploys them to the output `Bin` directory. The legacy `MediaInfo.dll` remains present for existing disc-image paths.
- **Validation/testing performed so far:**
  - Bad file through the actual runner: `NativeCrash`, signed exit `-1073741819` / `0xC0000005`, exact path retained, no stdout, parent remained alive, control returned normally, and no Application Error dialog appeared.
  - Known-good `Pixar Popcorn S01E02.mkv`: `Success`, exit 0, valid JSON with General/Video/Audio/Text tracks.
  - Remuxed `Pixar Popcorn S01E03.mkv`: exit 0 with valid General/Video/Audio/Text/Menu JSON.
  - After repository integration, the CLI copied by the Debug|x86 build identified itself as MediaInfoLib 26.05. The runner was launched with the build output as its application base, proving it used `EmberMM - Debug - x86\Bin\MediaInfo.exe`: S01E02 returned `Success` with 30,440 bytes of JSON; the recovered bad file returned `NativeCrash` / `0xC0000005` with no popup, and the parent continued normally.
  - A real development-build TV-show scrape encountered the original bad `Pixar Popcorn S01E03.mkv` in the library. The child exited with `0xC0000005`; Ember logged the exact filename and that metadata was skipped while processing continued, remained alive, displayed no Windows crash popup, and immediately continued with S01E04 and later episodes. The repaired/remuxed S01E03 was restored to the TV source afterward; the deterministic bad sample remains outside the scanned library at `C:\Examples\CrashSamples\MediaInfoCrash.mkv`.
  - An operation-context harness parsed the good S01E02 with one video, one audio, and five subtitle streams and zero warnings. Processing the bad regression sample twice in the same context returned normally and produced cumulative warning counts of one and then two.
  - Clean Debug|x86 solution build after bundled deployment: 0 errors and 206 warnings.
  - Performance investigation measured child-process startup at approximately 12 ms, establishing that process creation is not the bottleneck. Cold NAS parsing is the dominant cost: `--Full`/default parsing can read the complete media file, while `--ParseSpeed=0` reduced tested MKV reads to a small fraction of the file.
  - A 15-file representative comparison covered MKV, MP4, and AVI; H.264/AVC, HEVC/H.265, and MPEG-4 Visual/Xvid; AAC, AC-3, E-AC-3, DTS, and MP3; multiple audio streams; embedded and forced subtitles; and files ranging from small TV episodes through an 8.75 GB movie. `--ParseSpeed=0` caused no meaningful loss of Ember metadata. Two AVI files omitted the optional MP3 codec hint, but retained `CodecID=55`, `Format=MPEG Audio`, and `Format_Profile=Layer 3`, so Ember's existing fallback still produces `mp3`.
  - The 8.75 GB movie completed in 80 ms with `--ParseSpeed=0` versus 515 ms with `--Full` in the measured warm-cache run; logical reads were approximately 97 KB versus 24.1 MB on a repeat run, with all meaningful Ember metadata retained.
  - `--ParseSpeed=0` commonly emits numeric fractional-second durations instead of formatted duration strings. Numeric duration conversion now truncates fractional seconds before formatting, preserving the effective whole-second behavior of the established formatted-duration path instead of introducing one-second rounding changes.
  - No multiview/3D sample exists in the isolated DevTest database; that edge case remains untested and no speculative handling was added.
  - Final real-application validation used MediaInfo 26.05 out of process with `--Output=JSON --ParseSpeed=0`. A development-build scrape of the repaired *Pixar Popcorn* show completed normally with no MediaInfo errors, no warning notification, normal-looking episode media metadata, and no obvious recurrence of the previous 4–9 second per-episode pauses.
- **Recoverable-failure UX decision:** Detailed per-file classification, full path, exit/crash/timeout information, and continuation behavior remain in the permanent log. No per-file modal or toast is shown. Scanner and scraper workers accumulate failures in an operation-owned context, send brief immediate status text through their existing UI-thread progress channel, and emit at most one existing non-blocking warning notification at operation completion: `Completed with N media metadata warning(s). See log for details.` Zero failures produce no added notification.
- **Why this approach was chosen:** Process isolation is the smallest reliable boundary for a native parser crash. JSON uses the repository's existing Newtonsoft.Json dependency and preserves the established managed metadata pipeline.
- **Known limitations / deferred follow-up:** The new warning notification respects Ember's existing warning-notification preference. The legacy 17.12 DLL and P/Invoke wrapper remain for disc paths and require a later, separate migration. Deterministic-failure caching is not included. Multiview/3D behavior remains untested.

## Preserve successful TV identity across data providers

**Status: COMPLETED / VALIDATED.**

- **Date:** 2026-09-30
- **Problem / observed behavior:** In the *Billion Pound Cruise* reproduction, TMDB successfully identified the TV show, but TMDB legitimately supplied no external IMDb ID. The subsequently enabled IMDb TV scraper opened a redundant fuzzy-search dialog, found no matches, and converted the user's only practical exit through Cancel into `Cancelled=True`, aborting the complete provider chain. A second reproduction with *Inside IKEA* showed the same dead end when the interactive TVDB provider returned no matches.
- **Verified root cause:** The TVDB, TMDB, and IMDb TV search dialogs represented zero matches only as visible text while leaving the dialog open. With no result to accept, Cancel was the only practical exit, and each provider translated every non-OK result into whole-operation cancellation. Separately, later providers had no reliable operation-local indication that an earlier enabled provider had already established identity.
- **Files/components changed:** `EmberAPI/clsAPICommon.vb`, `EmberAPI/clsAPIModules.vb`, and the TVDB, TMDB, and IMDb TV data-provider/search-dialog files.
- **Rejected first approach:** A simple guard based on `IMDbIdSpecified`, `TMDbIdSpecified`, and `TVDbIdSpecified` was rejected before finalization. Persisted IDs can come from the database, an NFO, an import, or an earlier scrape and do not prove that their provider is enabled or succeeded during the current operation. Such dormant IDs could incorrectly suppress an enabled IMDb provider.
- **Solution:** `ScrapeData_TVShow` resets an operation-local identity signal at entry, sets it only after an earlier enabled provider returns a non-`Nothing` result containing usable unique IDs, and clears it on every exit. All three interactive identity providers consult that signal before opening a redundant fuzzy search. Their dialogs now provide an explicit **Skip Provider** action, distinct from Cancel: Skip returns `DialogResult.Ignore` and maps to `Result=Nothing, Cancelled=False`, while Cancel remains `Cancelled=True`. Search retry and manual provider-ID entry remain available. An OK result without a usable provider ID is also treated as a nonfatal no-result. No database, external API, provider-order, or scraper result-interface redesign is included.
- **Known limitations / deferred follow-up:** Safe provider/API failures still require containment at their narrow request boundaries. If every enabled provider returns no result, `ScrapeData_TVShow` still uses its existing outer `True` return, which conflates terminal no-result with cancellation; that broader ambiguity is intentionally deferred.

## Prevent overlapping scrapes and image-dialog worker disposal

**Status: COMPLETED / VALIDATED.**

- **Date:** 2026-09-30
- **Problem / observed behavior:** Repeated Ctrl+I or another overlapping scrape command could reach one of Ember's shared scrape `BackgroundWorker` instances while it was already active, producing "This BackgroundWorker is currently busy and cannot run multiple tasks concurrently." A related reproduced failure occurred when `dlgImgSelect` was disposed while its default-image worker was still completing; `bwImgDefaults_RunWorkerCompleted` then failed inside `ToolStripProgressBar.Style` while accessing the disposed status-strip control.
- **Affected operations:** Movie, movie set, TV show, TV season, and TV episode scraping share the same unguarded operation-start pattern and common image-selection dialog.
- **Solution:** The five shared scrape-list boundaries now use one localized admission check covering all five primary scrape workers plus a short-lived pre-start latch. This rejects same-type and cross-type overlap before list construction or UI changes, while a second check immediately before each `RunWorkerAsync` protects the existing `Application.DoEvents` transition. `dlgImgSelect` now defers every cancellation/close path until its two image workers have stopped, centralizes cancellation, and prevents completion/progress callbacks from starting more work or touching dialog UI after closing begins. Worker errors are logged and contained inside the dialog.
- **Runtime validation:** Repeated Ctrl+I during active TV-show and movie scrapes no longer started a duplicate worker or raised an exception, and repeated/cross-operation attempts did not destabilize Ember. Closing `dlgImgSelect` with either X or Alt+F4 during default-image loading completed without an exception, and Ember remained open and usable afterward.
- **Behavior intentionally unchanged:** Scrape ordering, provider behavior, image selection and download behavior, database handling, and the existing placement of the image dialog remain unchanged.
- **Deferred follow-up:** `dlgImgSelect.ShowDialog` still runs from scraper worker threads. Moving it to the main UI thread with an explicit owner and replacing the broader `Application.DoEvents` architecture are intentionally deferred.

## Correct MediaFileManager directory attribute detection

**Status: COMPLETED / VALIDATED.**

- **Date:** 2026-09-30
- **Source / inspiration:** Dyster commit `305f9362` (`Fix filesystem attribute bug where directory not detected when having more than one attribute`).
- **Problem:** MediaFileManager compared a filesystem item's complete attribute value with `FileAttributes.Directory`. A directory carrying any additional attribute was therefore not detected as a directory.
- **Fix:** Use `item.Attributes.HasFlag(FileAttributes.Directory)` so the directory bit is recognized when combined with other filesystem attributes.
- **Scope:** MediaFileManager path handling only; no other filesystem, provider, database, or scraper behavior is changed.

## Harden DataGridView information-column checks

**Status: COMPLETED / VALIDATED.**

- **Date:** 2026-09-30
- **Source / inspiration:** Dyster commit `0542705` (`remove redundant checks and simplify column value checks to avoid null reference exceptions`).
- **Problem:** A selection event could retain a stale or out-of-range row index while a content grid was being refreshed, and an existing information column could contain a `Nothing` cell value. The former could index beyond `Rows.Count`; the latter was dereferenced with `Value.ToString`, causing a `NullReferenceException`.
- **Fix:** Validate the grid and row bounds before obtaining one `DataGridViewRow`, then verify the requested column, cell, and cell value before converting the value to text. The now-redundant `DataGridView_ColumnExists` helper was removed.
- **Affected grids:** Movies, movie sets, TV episodes, TV seasons, and TV shows.
- **Runtime validation:** Selection and information-panel behavior was exercised across movies, movie sets, TV shows, seasons, and episodes with no exceptions or UI regressions observed.
- **Scope:** Defensive selection/info-panel checks in `frmMain` only; no grid population, database, scraper, or provider behavior is changed.

## Preserve database entries when MediaFileManager moves fail

**Status: COMPLETED / VALIDATED.**

- **Date:** 2026-09-30
- **Verified failure mode:** MediaFileManager waited for its copy/move `BackgroundWorker` to stop but never inspected `RunWorkerCompletedEventArgs`. A missing source, worker exception, cancellation, or partial recursive move therefore returned to the caller as if it had succeeded, allowing the movie or TV-show database entry to be deleted.
- **Repeated movie deletion:** Ordinary movies move their media and associated files one item at a time. The old loop called `Delete_Movie(movieID, False)` after every item instead of once after the complete movie operation.
- **Fix:** `CopyOrMove` now returns an explicit outcome, captures worker errors and cancellation before reading the result, records a move-cancellation request independently of worker completion timing, validates that a move created the destination and removed the source, and rejects a second start while the shared worker is busy. Closing the move-progress dialog with Cancel, X, or Alt+F4 records the same cancellation request. Movie deletion occurs exactly once and only after every required item still exists and moves successfully; TV-show deletion occurs only after its directory move succeeds. Copy and TeraCopy database behavior is unchanged.
- **Verified directory-move bug:** The former `FileUtils.Common.DirectoryMove` path selected direct `Directory.Move` whenever `Path.GetPathRoot` matched. That classification is invalid when a visible path traverses a reparse point: `C:\Examples\MediaLink` is a symbolic link to `\\example.invalid\Media`, while `C:\LocalMedia` is local storage. Equal visible drive letters therefore do not establish common backing storage, and the direct move failed even though Windows Explorer could complete the operation as a cross-filesystem move.
- **Explorer-style directory moves:** MediaFileManager directory moves now use an addon-local Windows `IFileOperation` implementation on a dedicated STA thread. Operations are silent and use no confirmation, Shell progress, or error UI; rename-on-collision is not enabled, and early failure is requested. The implementation checks the queued `MoveItem` HRESULT, `PerformOperations` HRESULT, and `GetAnyOperationsAborted`, then retains the existing source-removed/destination-present postcondition before the database can be changed. File moves, copy operations, TeraCopy, and the global `FileUtils.Common.DirectoryMove` helper are unchanged.
- **Collision policy:** Silent `IFileOperation` can merge an existing destination directory even without rename-on-collision. MediaFileManager therefore performs an explicit destination-exists preflight and treats a collision as failure before invoking the Shell operation.
- **Pre-integration validation:** An external x86/.NET Framework 4.8 harness successfully moved disposable trees local-to-local, from the Synology TV symlink to local `G:`, and from local `G:` back through the Synology symlink. Files, nested content, and empty nested directories were preserved; successful operations removed the source; and the explicit collision preflight preserved both existing trees.
- **User-visible failures:** Non-TeraCopy operations now aggregate success, failure, and cancellation across the complete selected batch and emit at most one non-modal Ember notification when the batch fails, partially completes, or is cancelled. Successful batches remain quiet. Notifications use concise user-facing text, retain technical exception details in the log, state when unsuccessful move entries were preserved, and do not imply rollback. TeraCopy remains excluded because Ember cannot determine its final outcome.
- **Runtime validation:** A normal movie move completed successfully. A movie destination collision failed while preserving its database row. TV-show moves succeeded both from a Synology-backed symlink to local `G:` and between Synology-backed symlink shares. Holding a TV directory in use caused a clean failure that preserved the database row and produced exactly one non-modal **Move failed** notification; retrying after releasing the directory succeeded quietly. The shared worker remained reusable after failures, and `IFileOperation` displayed no Shell UI.
- **Limitations:** Directory moves and multi-file movie moves are not transactional. A failure or cancellation request can leave some files at the destination and others at the source; no rollback is attempted. Cancellation does not interrupt an individual Shell/filesystem operation already in progress. After that operation returns, the recorded request makes the move report failure and preserves the database entry. Trees containing nested reparse points have not been specifically runtime-tested. TeraCopy remains externally asynchronous, so Ember does not verify or notify its final outcome. The orphaned `InvokeLoadMedia` bridge is addressed separately below.

## Remove broken automatic library update after MediaFileManager moves

**Status: COMPLETED / VALIDATED.**

- **Date:** 2026-10-01
- **Source / inspiration:** Dyster commit `30b144d7b6cf3076a00dee3484723cd09526d596` (`Remove automatic library update after move`).
- **Verified root cause:** The historical `DelegateLoadMedia(AddressOf LoadMedia)` wiring was removed by commit `d262bc083ed2a9d7a088ff26d271076f9208f0d6`, but the movie and TV-show MediaFileManager consumers and the delegate API remained. Both surviving calls therefore invoked an unwired `_LoadMedia` delegate and raised a `NullReferenceException`.
- **Affected outcomes:** The calls were gated only by non-TeraCopy move mode and ran after the complete selection loop, so they were reached after successful, failed, cancelled, and partially completed move batches.
- **Historical behavior:** When wired, the callback performed a full scan of all non-excluded sources after deleting the old database object. A moved item was rediscovered only when its destination was inside an Ember source.
- **Fix:** Remove only the two MediaFileManager `InvokeLoadMedia` calls. Automatic post-move full-source scanning is intentionally removed; no replacement scanner invocation or success notification is introduced.
- **Why no scanner replacement was added:** Current `Scanner_LoadMedia` accepts a list of source IDs and participates in the current scanner/UI lifecycle, so it is not a compatible or mechanically safe one-to-one replacement for the abandoned single-source delegate. MediaFileManager destinations can also be arbitrary folders outside configured Ember sources.
- **Resulting behavior:** A successfully moved item inside a configured source remains absent from the database until the user later runs **Update Library**. An item moved outside configured sources remains outside the library. Existing move failure/cancellation preservation and batch notifications are unchanged.
- **Runtime validation:** Moving an item between configured library locations completed successfully, removed the old database entry, and no orphaned `InvokeLoadMedia` / `NullReferenceException` followed. A later manual **Update Library** scan rediscovered the moved item correctly, while the existing move-safety behavior remained intact.
- **Compatibility scope:** The now-unused `_LoadMedia`, `DelegateLoadMedia`, and `InvokeLoadMedia` API members remain temporarily in EmberAPI for addon/API compatibility. `OpenImageViewer`, scanner behavior, TeraCopy, copy behavior, source membership, and the MediaFileManager move-safety logic are unchanged.

## Make duplicate-image loop capture explicit

**Status: COMPLETED / VALIDATED.**

- **Date:** 2026-10-01
- **Warning:** `BC42324` reported that the reverse-loop variable in `Images.FindDuplicateImages` was captured by a LINQ lambda.
- **Assessment:** The existing code was behaviorally safe because `Enumerable.Any` executes its predicate synchronously before the loop advances. The shared captured loop variable therefore still held the current index whenever the predicate ran.
- **Maintenance change:** Copy the loop value to an explicit `Integer` local and use that stable index consistently in the predicate, logging, and duplicate marker assignment. This removes compiler ambiguity and protects the code if predicate execution is made deferred in the future without changing duplicate detection, tolerance, ordering, or removal behavior.
- **Supporting prior art:** Nagten commit `6f4d3deb16ef7c286fae6aaea29d353e9ff57914` made the equivalent warning cleanup.

## Remove redundant .NET Framework facade references

**Status: COMPLETED / VALIDATED.**

- **Date:** 2026-10-01
- **Problem:** The Debug|x86 build emitted 12 `MSB3277` warnings for `System.Runtime`, `System.IO`, `System.Runtime.Extensions`, and `System.Text.RegularExpressions`. All shared the same cause: stale, explicit NuGet-supplied facade references were selected as primary references while `libvideo` resolved against the newer .NET Framework 4.8 facade identities.
- **Fix:** Remove only those explicit facade `<Reference>` entries from EmberAPI, EmberMediaManager, and the three TMDB scraper projects, allowing the projects to use the .NET Framework 4.8 facade/reference assemblies.
- **Build validation:** A clean Debug|x86 build succeeded with 0 errors and 193 warnings, down from 205. All 12 `MSB3277` warnings disappeared and no new warning family appeared.
- **Runtime validation:** After the initial smoke test passed, the seven residual package-facade DLLs were moved out of the already-built active runtime tree without rebuilding. Ember still started, and TMDB data, image, and trailer scraping plus YouTube behavior passed smoke testing. The resulting Ember log contained no assembly-load or binding errors involving `System.Runtime`, `System.IO`, `System.Runtime.Extensions`, or `System.Text.RegularExpressions`, confirming that the loose package facades were not required at runtime.
- **Deferred package cleanup:** `packages.config` metadata remains unchanged for a separate follow-up. No NuGet dependency version, binding redirect, source code, or target framework was changed in this work.

## Remove redundant facade package metadata

**Status: COMPLETED.**

- **Date:** 2026-10-01
- **Context:** The explicit project references and runtime copies of the older `System.Runtime`, `System.IO`, `System.Runtime.Extensions`, and `System.Text.RegularExpressions` facades have already been removed and validated through clean builds and runtime smoke testing.
- **Package-metadata hygiene:** Remove only the matching, now-unused entries from the five affected `packages.config` files. Shared package folders and unrelated `System.*` packages remain untouched.
- **Scope:** No package version, project reference, binding redirect, source code, target framework, VideoLibrary, TMDbLib, Newtonsoft.Json, NiL.JS, or other dependency is changed.

## Remove obsolete rating/votes checks from NFO serialization

**Status: COMPLETED.**

- **Date:** 2026-10-01
- **Warning cleanup:** Replace the three obsolete media-container `VotesSpecified` reads in movie, TV-episode, and TV-show NFO serialization with explicit checks of the selected/default `RatingDetails`, its rating value and votes, and the applicable legacy `RatingVotesWriteNode` setting.
- **Compatibility:** The obsolete `RatingSpecified` / `VotesSpecified` properties remain intact because `XmlSerializer` uses them to control the legacy `<rating>` and `<votes>` nodes.
- **Behavior:** The expanded predicate preserves the existing legacy-node and digit-grouping conditions. Modern `<ratings>` serialization, normalization, and deserialization are unchanged.

## Correct BulkRename rating selection

**Status: COMPLETED / VALIDATED.**

- **Date:** 2026-10-01
- **Warning cleanup and behavior correction:** Replace the three obsolete media-container `RatingSpecified` checks in movie, TV-episode, and TV-show rename data with the selected/default `RatingDetails` value.
- **Correct semantics:** The `$P` token means rating and no longer depends on a vote count or the unrelated legacy NFO `RatingVotesWriteNode` setting. BulkRename has no votes token.
- **Locale safety:** Store the normalized rating in `FileRename.Rating` using invariant culture so a comma-decimal value such as `7,3` cannot later be parsed as `73` by BulkRename's invariant parser.
- **Preserved behavior:** Multi-episode files continue to clear the rating explicitly, and `$P` expansion and final one-decimal formatting are unchanged.
- **Controlled validation:** Rating-plus-votes produced `7.3` with legacy NFO nodes both enabled and disabled, rating-without-votes also produced `7.3`, no rating remained empty, and multi-episode rating remained intentionally empty. Under `de-DE`, invariant storage and parsing preserved numeric `7.3` and eliminated the former `7,3`-to-`73` corruption. The existing final `$P` formatting remains culture-sensitive and therefore displays `7,3` under `de-DE`; changing that filename-format behavior is intentionally deferred.

## Correct MovieExporter rating and votes selection

**Status: COMPLETED / VALIDATED.**

- **Date:** 2026-10-01
- **Warning cleanup and behavior correction:** Replace six obsolete media-container `RatingSpecified` / `VotesSpecified` checks across movie, TV-episode, and TV-show export patterns with the selected/default `RatingDetails`.
- **Independent fields:** `<$RATING>` now depends only on a specified rating value, while `<$VOTES>` independently depends on specified votes. Neither exporter field is coupled to the legacy NFO `RatingVotesWriteNode` setting or requires both values to exist.
- **Locale safety:** Format the numeric `ValueNormalized` and `Votes` values directly, removing the locale-sensitive legacy string round trip that could convert a comma-decimal rating such as `7,3` into `73` during invariant parsing.
- **Preserved presentation:** Existing `CurrentCulture` `N1` rating and `N0` vote formatting, HTML encoding, template syntax, and empty-value substitution remain unchanged.
- **Controlled validation:** Rating `7.3` with 1,234 votes produced identical independent exporter values with legacy NFO nodes enabled or disabled; rating without votes populated only `<$RATING>`; no default rating left both fields empty; and an artificial votes-only `RatingDetails` populated only `<$VOTES>`. Under `de-DE`, the corrected path produced rating `7,3` and votes `1.234` without the former `7,3`-to-`73` corruption. `CurrentCulture` presentation remains intentional, and HTML encoding and empty substitution were unchanged.

## Remove unresolved legacy code-analysis ruleset references

**Status: COMPLETED / VALIDATED.**

- **Date:** 2026-10-01
- **Warning cleanup:** Remove the unresolved `MinimumRecommendedRules.ruleset` property from every configuration of EmberAPI, BulkRename, MediaFileManager, and MovieExporter, eliminating four current MSB3884 warnings.
- **Legacy origin:** These projects inherited Visual Studio 2010-era code-analysis configuration that disables built-in ruleset lookup and points to a developer-specific VS2010 ruleset directory.
- **Behavior:** The ruleset was already unresolved and inactive, and legacy FxCop/code analysis is not executed by the current build. Removing only the unresolved property therefore preserves the effective compiler output and runtime behavior.
- **Deferred metadata:** The now-inert `CodeAnalysisRuleSetDirectories`, `CodeAnalysisIgnoreBuiltInRuleSets`, and other legacy code-analysis properties are intentionally retained for a separate cleanup decision.

# Known / Deferred Issues

## Verified issues

### TVDB lazy deserialization and provider image failures

TVDB responses have thrown while lazily materializing `Results.Series` and its banners/actors. Current containment logs the failure and returns empty/partial results, so the application survives, but the requested artwork may be absent. Residual failures should be diagnosed from an exact new stack rather than hidden behind a broad catch.

### TMDB TV episode image failure stack still pending

TMDB image response boundaries now validate known null results and collections, but no additional task-resolution catch should be added until a runtime stack identifies the exact remaining `GetTvEpisodeImagesAsync` or related failure boundary.

### Source-scan progress and notification volume

Long TV scans expose little meaningful current/total progress and can emit large numbers of per-item notifications/log entries. Work totals exist at several enumeration boundaries, but no progress redesign has been implemented.

### Season artwork rewrites during TV scans

The scanner can revisit existing shows and write season artwork—including reuse/copy behavior—even when NFO timestamps do not change. This contributes filesystem and NAS work during scans. The persistence rules have not yet been changed.

### Missing global major-operation coordinator

Background workers and local flags do not provide one authoritative busy state. Incompatible commands can remain available during scan, clean, or scrape operations, creating reentrancy and shared-state risk. Completion cleanup is hardened, but operation admission is not coordinated.

### Update Library and Clean Database behavior/performance

Update Library is oriented toward discovering media and does not perform the same missing-file removal as Clean Database. Clean Database performs broader validation and UI refresh work, is slower, and can freeze the UI more severely. Neither has meaningful end-to-end progress instrumentation yet.

### TV episode wrong-grid selection (corrected)

This defect was explicitly excluded from the earlier completion-hardening commit. The subsequent correction and focused regression evidence are recorded under TV episode scraper completion selection above.

### Build-warning and dependency debt

The solution still emits approximately 206 baseline warnings, including missing `MinimumRecommendedRules.ruleset`, framework/reference conflicts, retargeted-package metadata, obsolete APIs, generated KodiAPI warnings, and async/lambda warnings. Broad package or ruleset modernization remains deferred.

### Legacy MediaInfo DLL cleanup

Ordinary files are moving to the isolated 26.05 CLI, but the 17.12 native DLL and P/Invoke wrapper remain for DVD/IFO/ISO behavior. Upgrading or removing that path requires separate disc-image regression testing.

## Hypotheses / needs reproduction

### Mark/Lock persistence loss

TV Mark (`Ctrl+M`) and Lock (`Ctrl+L`) status has reportedly disappeared after some TV operations. Audited replacement/reload flows provide plausible overwrite paths, but an exact deterministic operation and before/after database evidence are still required before assigning a root cause.

### TV show Mark/Lock ShowID exception history

Earlier production runs reported a `ShowID` exception during TV season refresh after TV-show Mark/Lock. The TV stability checkpoint records the fixes and production acceptance. Its relationship to the separate status-persistence report remains unverified.

### Popup-loop interaction with scan failures

The repeated “path is no longer available” Retry/Cancel dialog and provider image errors occurred during the same scan, but available evidence did not establish that they share a cause. The popup loop should be reproduced and fixed independently from provider containment.
