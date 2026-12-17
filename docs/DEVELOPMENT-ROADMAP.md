# Ember 1.x development roadmap

The current local release line is **1.11.2 x86 / .NET Framework 4.8**. The [development changelog](FERNANDO-DEVELOPMENT-CHANGELOG.md) records evidence and checkpoint details. Items below describe proposed follow-up work.

## Completed

- Restored a reproducible build and reduced legacy build warnings. Checkpointed compatibility fixes, provider failure containment, MediaInfo process isolation, MediaFileManager move safety, and rating handling.
- Restored interactive artwork-only editing and image cache reuse. Added TMDb verification safeguards, corrected scrape progress and cancellation, and hardened the image picker lifecycle. Removed legacy donation links while preserving original credits.
- Preserved TV season identities across saves, repaired legacy IDs, corrected transaction cleanup, and deferred reentrant season grid updates. Production validated repeated saves, Mark/Lock-related refreshes, and cancellation.
- Guarded both IMDb legacy plot lookups. Removed the movie editor’s full-library collection load. Production opening time was 285 ms median and 444 ms maximum across 15 openings. The collection dropdown passed visual review.
- Checkpointed IMDb Stages B, B.1 and B.2 in `fernando-1.11.2-x86-imdb-stability`. Production movie acceptance covered the visible terminal failure notification, provider continuation and explicit cancellation. IMDb TV show and episode paths were validated with fixtures.
- Checkpointed TVDB archive recovery in `fernando-1.11.2-x86-tvdb-stability`. Production accepted the show, episode, and artwork runs with zero deserialization failures. Isolated fixtures and a production-cache replay verified recovery from XML without declarations.
- Production validated TMDb metadata initialization. Three scraper clients reported ready and three movie metadata requests completed without the configuration exception.
- Checkpointed the accepted TMDb and OFDb fixes. Production accepted four OFDb metadata retrievals in 357–862 ms with zero OFDb errors.
- Checkpointed production-accepted MoviepilotDE stability and TMDb movie and TV metadata request improvements.
- Production accepted progressive TV artwork browsing and automatic top Poster, Fanart, and Banner previews. The tenth checkpoint, `fernando-1.11.2-x86-artwork-performance`, preserves the verified portable Release x86 build.
- Production accepted the TMDb TVDb-ID lookup fix for Megacities. The lookup completed in 42 ms without the earlier deserialization exception.
- Production accepted progressive movie artwork browsing. The eleventh checkpoint, `fernando-1.11.2-x86-movie-artwork`, preserves the verified portable Release x86 build with the Megacities fix.
- Production accepted concurrent TMDb episode retrieval for NCIS in 9.44 seconds. The twelfth checkpoint, `fernando-1.11.2-x86-tmdb-episodes`, preserves that Release x86 build.
- Production accepted OMDb ratings for movies and TV shows. The thirteenth checkpoint, `fernando-1.11.2-x86-omdb-stability`, preserves the verified Release x86 build with bounded requests, skip diagnostics and masked key fields.
- Production accepted TMDb obsolete TV ID recovery for *Forky Asks a Question*. The library saved replacement ID `323849` after resolving `95268` and reused it on the next rescrape. The fourteenth checkpoint, `fernando-1.11.2-x86-tmdb-tv-id-recovery`, preserves the verified Release x86 build.
- Production accepted FanartTV movie and TV artwork, with six catalog requests completing in 52–258 ms. The fifteenth checkpoint, `fernando-1.11.2-x86-fanarttv-stability`, preserves the verified portable Release x86 build with HTTPS requests, deadlines, cancellation and catalog caching.
- Production accepted TMDb artwork reliability for movies, a TV show, standalone episodes and a standalone season. The sixteenth checkpoint, `fernando-1.11.2-x86-tmdb-artwork-reliability`, preserves the verified Release x86 build with shared initialization, request deadlines, cancellation and a season traversal budget.
- Production accepted the TMDb artwork request optimization. Two standalone season scrapes each used two requests, and two standalone episode scrapes each used one. The seventeenth checkpoint, `fernando-1.11.2-x86-tmdb-artwork-optimization`, preserves the verified Release x86 build.
- Production accepted TMDb artwork catalog caching. Repeated *Batwoman* scrapes reused five catalogs with zero artwork catalog requests. The eighteenth checkpoint, `fernando-1.11.2-x86-tmdb-artwork-cache`, preserves the verified Release x86 build.
- Production accepted standalone season retrieval for *Desperate Housewives* Season 3 after confirming the parent TMDb ID. The nineteenth checkpoint, `fernando-1.11.2-x86-tmdb-season-parent-id`, preserves the verified Release x86 build. Locked-parent save behavior was verified in fixtures.
- Production accepted TVDB show and episode metadata and show, season and episode artwork for *The Witcher*. The twentieth checkpoint, `fernando-1.11.2-x86-tvdb-artwork-reliability`, preserves the verified Release x86 build. DVD and absolute ordering, independent artwork settings and active download cancellation were verified in fixtures.
- Production accepted TVDB archive reuse for English show and episode artwork and metadata, with 12 cache hits across two series and zero TVDB warnings or errors. The twenty-first checkpoint, `fernando-1.11.2-x86-tvdb-archive-cache`, preserves the verified Release x86 build. Localized and neutral artwork, TTL expiry, isolation, eviction, and retries for incomplete archives were verified in fixtures.
- Production accepted Trakt public movie, show, and episode ratings, including 73 episode ratings in a whole-show scrape. The twenty-second checkpoint, `fernando-1.11.2-x86-trakt-public-ratings`, preserves the verified Release x86 build. Personal ratings are unused and OAuth remains fixture-validated.
- Production accepted Trakt season batching, warm cache reuse, and file-backed episode filtering. Expiry was verified in fixtures. Production also accepted TV show save optimizations, with the Game of Thrones save dropping from 38.47 to 8.25 seconds. The twenty-third checkpoint, `fernando-1.11.2-x86-trakt-batching-tv-save`, preserves the accepted Release x86 build.
- Production accepted MediaInfo reuse on Game of Thrones NAS files, with 73 cold scans and 73 results reused on the repeat. Forced refresh, invalidation, cancellation and failure recovery were fixture-tested. The twenty-fourth checkpoint, `fernando-1.11.2-x86-mediainfo-reuse`, preserves the accepted Release x86 build.
- Production accepted the Info panel icons and TMDb trailer catalog optimization. The twenty-fifth checkpoint, `fernando-1.11.2-x86-tmdb-trailer-catalog`, preserves the accepted build. Metadata reuse, fallback, cancellation, and alternate DPI sizes were verified in fixtures.
- Production accepted YouTube trailer discovery through TMDb. The twenty-sixth checkpoint, `fernando-1.11.2-x86-youtube-discovery`, preserves the accepted build.
- Checkpoint 34 preserves the accepted opt-in movie text merge. Production verified five stable scrapes and corrected title-language attribution. Actual replacements, locks, saved database and NFO integrity, and deterministic results were verified with controlled provider results on isolated production database copies.

## Open issues

- IMDb can return an empty HTTP 202 AWS WAF challenge. Ember reports terminal retrieval failures and continues when another provider is enabled. Successful live IMDb extraction and production IMDb TV workflows remain unverified, including the earlier KISStory and Get Smart S01E08/S01E09 cases.
- Artwork download errors, including TVDB actor-image HTTP 403, remain open. NAS permissions were corrected in production. Handling failed filesystem writes remains a separate reliability task.
- Review the remaining build warnings and dormant Kodi listener concerns in focused changes. Keep x86 as the validated deployment until native dependencies and modules are verified for any alternative architecture.
- YouTube browser playback and direct downloads remain unverified in production. The isolated live test verified link-only search results, and fixtures covered NFO link selection, selected-stream handling, and cancellation.
- Production accepted the retirement of Apple, Dave's Trailer Page, and VideobusterDE. The twenty-eighth checkpoint, `fernando-1.11.2-x86-trailer-provider-retirement`, preserves the verified release. Stale module rejection and configuration retention passed x86 fixtures.
- Production accepted TelevisionTunes TV theme discovery, alternate-title matching, and cache reuse. The twenty-seventh checkpoint, `fernando-1.11.2-x86-televisiontunes`, preserves that build. Both MP3 paths passed isolated live tests. Production file saving, playback, and movie-theme retrieval remain unverified.

## Planned enhancements

1. **Improve each metadata provider independently.** Prioritize unresolved provider failures. Verify live endpoints and field coverage, measure request counts and elapsed time, and exercise timeouts, cancellation, and fallback before accepting performance changes.
2. **Verify metadata protection and provider priority.** Compare each provider's isolated results and merged results for confirmed IDs, missing fields, localized text, and existing or locked values. Use the existing save path for production acceptance.
3. **Validate the automatic TV scheduling UI in production.** Checkpoint 35 preserves the verified Stage 1 deployment and isolated live acceptance of OMDb and Trakt overlap, saved rating equivalence, locks and cancellation. Production UI validation remains pending.
4. **Validate the shared season and standalone episode text opt-in.** Checkpoint 41 records verified preview deployment and matching aired episode and season decisions. Checkpoint 42 records verified deployment and isolated live acceptance of legacy fallback, locks and persistence. Positive text replacement remains fixture-tested. Checkpoint 43 records production acceptance of the standalone evaluation summaries. Checkpoint 44 records the whole-show diagnostic in production and the standalone fix through deployment verification and targeted fixtures. Checkpoint 45 records verified deployment and production acceptance of standalone and whole-show no-op evaluation. Positive episode text replacements and serial SQLite/NFO persistence remain fixture-tested.
5. **Validate standalone child parallel scheduling.** Checkpoint 46 records production acceptance of confirmed aired-number TMDb/TVDB episode retrieval with adjacent provider priority and a shared two-operation limit. Season scheduling is prepared for additional eligible providers. Alternate ordering and identity recovery remain serial. Equivalence, cancellation and comparative timing remain fixture-tested.

## Deferred

- Parallel scheduling during whole-show season and episode processing.

- Move TV show saving to a serialized background writer with progress and cancellation boundaries. Address the user's feedback that bottom-right progress messages are difficult to notice.
- Further IMDb modernization, including additional JSON fields, search and episode mapping, and alternate retrieval. Revisit licensed access if IMDb plot or outline becomes a requirement. [IMDb transport investigation](IMDB-SCRAPER-EVOLUTION.md#december-8-transport-follow-up)
- Production accepted the opt-in OMDb/OFDb pilot's execution and timing on *Interstellar*. Serial and parallel metadata equivalence remains fixture-verified. The user accepted the Movie, TV show, and TV episode ratings-lock correction based on an isolated production database replay and verified deployment. Recovery checkpoint 29 preserves the accepted release.
- Production accepted the opt-in TMDb/OFDb pair's execution and timing with all six movie data providers enabled. Recovery checkpoint 30 preserves the verified deployment. Equivalence and cancellation during retrieval were verified in x86 fixtures. Intelligent merging remains deferred.
- Production accepted automatic movie metadata scheduling with all six data providers enabled. Recovery checkpoint 31 preserves the verified deployment. Serial metadata equivalence and failure handling were verified in fixtures.
- Checkpoint 33 preserves the production-accepted diagnostic preview, including normalization and rating designation. Extend verified movie text merging to other fields only after establishing field-specific evidence and save behavior.
- Parallel child retrieval remains deferred. Keep numbering and writes serialized.
- Investigate repeated Amazon-hosted artwork HTTP 404 responses. Establish which source supplied the failing URL and why it was retried before changing artwork behavior.
- Evaluate the remaining trailer providers separately. Embedded YouTube playback remains a possible follow-up using the official IFrame Player.
