# Ember 1.x development roadmap

The current local release line is **1.11.2 x86 / .NET Framework 4.8**. The [development changelog](FERNANDO-DEVELOPMENT-CHANGELOG.md) records evidence and checkpoint details. Items below describe proposed follow-up work.

## Completed

- Restored a reproducible build and reduced legacy build warnings. Checkpointed compatibility fixes, provider failure containment, MediaInfo process isolation, MediaFileManager move safety, and rating handling.
- Restored interactive artwork-only editing and image cache reuse. Added TMDb verification safeguards, corrected scrape progress and cancellation, and hardened the image picker lifecycle. Removed legacy donation links while preserving original credits.
- Preserved TV season identities across saves, repaired legacy IDs, corrected transaction cleanup, and deferred reentrant season grid updates. Production validated repeated saves, Mark/Lock-related refreshes, and cancellation.
- Guarded both IMDb legacy plot lookups. Removed the movie editor’s full-library collection load. Production opening time was 285 ms median and 444 ms maximum across 15 openings. The collection dropdown passed visual review.
- Checkpointed IMDb Stages B, B.1 and B.2 in `fernando-1.11.2-x86-imdb-stability`. Production movie acceptance covered the visible terminal failure notification, provider continuation and explicit cancellation. IMDb TV show and episode paths were validated with fixtures.
- Checkpointed TVDB archive recovery in `fernando-1.11.2-x86-tvdb-stability`. Production accepted the show, episode, and artwork runs with zero deserialization failures. Isolated fixtures and a production-cache replay verified recovery from XML without declarations.

## Open issues

- IMDb can return an empty HTTP 202 AWS WAF challenge. Ember reports terminal retrieval failures and continues when another provider is enabled. Successful live IMDb extraction and production IMDb TV workflows remain unverified, including the earlier KISStory and Get Smart S01E08/S01E09 cases.
- Artwork download errors, including TVDB actor-image HTTP 403, remain open. NAS permissions were corrected in production. Handling failed filesystem writes remains a separate reliability task.
- Review the remaining build warnings and dormant Kodi listener concerns in focused changes. Keep x86 as the validated deployment until native dependencies and modules are verified for any alternative architecture.

## Planned enhancements

1. **Prototype parallel metadata retrieval.** Measure baseline timings and separate interactive identification from requests that can run once the item has a confirmed identity. Limit concurrency by provider, respect request budgets and cancellation, and collect results without sharing writable media objects or issuing background database/UI writes.
2. **Merge provider results deterministically.** Keep provenance and provider priority per field. Define rules for empty values, existing and locked fields, IDs, ratings, localized text, and list deduplication. Ensure completion order cannot change the result. Apply the merge through the existing save path after testing mixed provider order, conflicts, partial failures, cancellation, and DB/NFO preservation.

## Deferred

- Further IMDb modernization, including additional JSON fields, search and episode mapping, and alternate retrieval. Revisit licensed access if IMDb plot or outline becomes a requirement. [IMDb transport investigation](IMDB-SCRAPER-EVOLUTION.md#december-8-transport-follow-up)
