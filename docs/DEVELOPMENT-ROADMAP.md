# Ember 1.x development roadmap

The current local release line is **1.11.2 x86 / .NET Framework 4.8**. The [development changelog](FERNANDO-DEVELOPMENT-CHANGELOG.md) records evidence and checkpoint details. Items below describe proposed follow-up work.

## Completed

- Restored a reproducible build and reduced legacy build warnings. Checkpointed compatibility fixes, provider failure containment, MediaInfo process isolation, MediaFileManager move safety, and rating handling.
- Restored interactive artwork-only editing and image cache reuse. Added TMDb verification safeguards, corrected scrape progress and cancellation, and hardened the image picker lifecycle. Removed legacy donation links while preserving original credits.
- Preserved TV season identities across saves, repaired legacy IDs, corrected transaction cleanup, and deferred reentrant season grid updates. Production validated repeated saves, Mark/Lock-related refreshes, and cancellation.
- Guarded both IMDb legacy plot lookups. Removed the movie editor’s full-library collection load. Production opening time was 285 ms median and 444 ms maximum across 15 openings. The collection dropdown passed visual review.

## Open issues

- IMDb-only episode scrapes returned no result for KISStory and Get Smart S01E08/S01E09. The operation ended without visible feedback. Capture the provider response and distinguish no match, request failure, and explicit cancellation.
- Investigate TVDB actor deserialization failures and artwork provider errors separately. NAS permissions were corrected in production. Handling failed filesystem writes remains a separate reliability task.
- Review the remaining build warnings and dormant Kodi listener concerns in focused changes. Keep x86 as the validated deployment until native dependencies and modules are verified for any alternative architecture.

## Planned enhancements

1. **Modernize IMDb incrementally.** Start with captured movie and TV episode fixtures. Evaluate JSON extraction and search/episode mapping independently, preserving existing identity provenance, Skip Provider, cancellation, and partial metadata. Review transport and dependency choices separately. [IMDb comparison](IMDB-SCRAPER-EVOLUTION.md)
2. **Make provider outcomes visible.** Start with one useful outcome per operation for no result or failure. Preserve explicit cancellation and keep batch feedback concise.
3. **Prototype parallel metadata retrieval.** Measure baseline timings and separate interactive identification from requests that can run once the item has a confirmed identity. Limit concurrency by provider, respect request budgets and cancellation, and collect results without sharing writable media objects or issuing background database/UI writes.
4. **Merge provider results deterministically.** Keep provenance and provider priority per field. Define rules for empty values, existing and locked fields, IDs, ratings, localized text, and list deduplication. Ensure completion order cannot change the result. Apply the merge through the existing save path after testing mixed provider order, conflicts, partial failures, cancellation, and DB/NFO preservation.
