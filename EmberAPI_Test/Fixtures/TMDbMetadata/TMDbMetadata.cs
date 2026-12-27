using System;
using System.Collections;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EmberAPI;
using Newtonsoft.Json;
using ScraperModule;
using TMDbLib.Client;
using TMDbLib.Objects.Find;
using TMDbLib.Utilities.Serializer;

// Use --baseline with the eighth checkpoint and no arguments with the rebuilt x86 assemblies.
static class TMDbMetadata
{
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    const string Config = "{\"images\":{\"base_url\":\"https://images.example/\",\"secure_base_url\":\"https://images.example/\"},\"change_keys\":[]}";
    const string Movie = "{\"id\":42,\"title\":\"Localized\",\"imdb_id\":\"tt1234567\",\"overview\":\"Plot\",\"belongs_to_collection\":{\"id\":90,\"name\":\"Series\"}}";
    const string Show = "{\"id\":42,\"external_ids\":{\"imdb_id\":\"tt7654321\",\"tvdb_id\":912},\"seasons\":[{\"season_number\":1}]}";
    const string Episode = "{\"id\":43,\"season_number\":1,\"episode_number\":2,\"name\":\"Episode\",\"overview\":\"Story\",\"external_ids\":{\"imdb_id\":\"tt1000001\",\"tvdb_id\":914}}";
    static int assertions;

    [STAThread]
    static void Main(string[] args)
    {
        WebRequest.DefaultWebProxy = null;
        ThreadPool.SetMinThreads(12, 12);
        Check("x86", Environment.Is64BitProcess, false);
#if SEASON_PARENT_BASELINE
        VerifyMissingSeasonParentBaseline();
        Console.WriteLine("Passed {0} TMDb parent season baseline assertions.", assertions);
        return;
#else
#if !BASELINE
        if (args.Contains("--episode-detail-cache") || args.Contains("--episode-detail-cache-baseline"))
        {
            VerifyEpisodeDetailCache(args.Contains("--episode-detail-cache-baseline"));
            Console.WriteLine("Passed {0} TMDb episode detail cache assertions.", assertions);
            return;
        }
        if (args.Contains("--whole-catalog-parallel"))
        {
            VerifyPreparedEpisodeCatalog();
            Console.WriteLine("Passed {0} TMDb whole catalog assertions.", assertions);
            return;
        }
        if (args.Contains("--child-parallel"))
        {
            VerifyPreparedChildren();
            Console.WriteLine("Passed {0} TMDb prepared child assertions.", assertions);
            return;
        }
        if (args.Contains("--season-parent"))
        {
            VerifySeasonParent();
            Console.WriteLine("Passed {0} TMDb parent season assertions.", assertions);
            return;
        }
        if (args.Contains("--artwork-cache"))
        {
            VerifyArtworkCache();
            Console.WriteLine("Passed {0} TMDb artwork cache assertions.", assertions);
            return;
        }
        if (args.Contains("--artwork-requests") || args.Contains("--artwork-requests-baseline"))
        {
            VerifyArtworkRequests(args.Contains("--artwork-requests-baseline"));
            Console.WriteLine("Passed {0} TMDb artwork request assertions.", assertions);
            return;
        }
        if (args.Contains("--artwork"))
        {
            VerifyArtwork();
            Console.WriteLine("Passed {0} TMDb artwork assertions.", assertions);
            return;
        }
#endif
        if (args.Contains("--tv-stale-id") || args.Contains("--tv-stale-id-baseline") || args.Contains("--tv-stale-live"))
        {
            if (args.Contains("--tv-stale-live")) VerifyStaleTvIdLive();
            else VerifyStaleTvId(args.Contains("--tv-stale-id-baseline"));
            Console.WriteLine("Passed {0} TMDb stale TV ID assertions.", assertions);
            return;
        }
        if (args.Contains("--interactive-tv") || args.Contains("--interactive-tv-baseline") || args.Contains("--show-preview-worker"))
        {
            VerifyInteractiveTVWorker(args.Contains("--interactive-tv-baseline"), args.Contains("--show-preview-worker"));
            Console.WriteLine("Passed {0} TMDb interactive TV worker assertions.", assertions);
            return;
        }
        if (args.Contains("--tv-episodes") || args.Contains("--tv-episodes-baseline"))
        {
            bool episodeBaseline = args.Contains("--tv-episodes-baseline");
            VerifySeasonEpisodes(episodeBaseline);
            if (!episodeBaseline) VerifySeasonEpisodeCancellation();
            Console.WriteLine("Passed {0} TMDb season episode assertions.", assertions);
            return;
        }
#if !BASELINE
        if (args.Contains("--tv-air-date"))
        {
            VerifyAirDateIdentity();
            Console.WriteLine("Passed {0} TMDb air-date identity assertions.", assertions);
            return;
        }
#endif
        if (args.Contains("--tvdb-lookup") || args.Contains("--tvdb-lookup-baseline"))
        {
            VerifyTvDbLookup(args.Contains("--tvdb-lookup-baseline"));
            Console.WriteLine("Passed {0} TMDb TVDb-ID lookup assertions.", assertions);
            return;
        }
        bool baseline = args.Contains("--baseline");
        Benchmarks(baseline);
#if !BASELINE
        if (!baseline)
        {
            VerifyDetails();
            VerifyYearFallback();
            VerifyDeadlineAndCancellation();
        }
#endif
        Console.WriteLine("Passed {0} {1} TMDb assertions.", assertions, baseline ? "baseline" : "focused");
#endif
    }

    static Database.DBElement MissingSeasonParent()
    {
        return new Database.DBElement(Enums.ContentType.TVSeason)
        {
            IsOnline = true,
            Language = "en-US",
            TVShow = new EmberAPI.MediaContainers.TVShow { Title = "Desperate Housewives" },
            TVSeason = new EmberAPI.MediaContainers.SeasonDetails { Season = 3 }
        };
    }

#if SEASON_PARENT_BASELINE
    static void VerifyMissingSeasonParentBaseline()
    {
        using (var server = new Server())
        {
            var module = new TMDB_Data();
            SetSettings(module, "_SpecialSettings_TV");
            typeof(TMDB_Data).GetField("_TMDBAPI_TV", Private).SetValue(module, Configured(server));
            server.Clear();
            var season = MissingSeasonParent();
            Check("checkpoint aborts the title-only season", module.Scraper_TVSeason(ref season, new Structures.ScrapeOptions()).Result, null);
            season.TVShow.UniqueIDs.IMDbId = "tt7654321";
            Check("checkpoint also skips an available IMDb ID", module.Scraper_TVSeason(ref season, new Structures.ScrapeOptions()).Result, null);
            Check("checkpoint sends no lookup or season request", server.Targets.Count, 0);
        }
    }
#endif

#if !BASELINE && !SEASON_PARENT_BASELINE
    sealed class TestCatalogLease : IDisposable
    {
        readonly Action release;
        public TestCatalogLease(Action release) { this.release = release; }
        public void Dispose() { release(); }
    }

    static void VerifyPreparedEpisodeCatalog()
    {
        using (var server = new Server())
        {
            server.TvEpisodeBody = target => LargeShowBody(target, 1, 10);
            var module = new TMDB_Data();
            SetSettings(module, "_SpecialSettings_TV");
            typeof(TMDB_Data).GetField("_TMDBAPI_TV", Private).SetValue(module, Configured(server));
            var fields = EpisodeOptions();
            TMDB_Data.ConfigScrapeOptions_TV = fields;
            var modifiers = new Structures.ScrapeModifiers { MainNFO = true, EpisodeNFO = true, withEpisodes = true, withSeasons = true };
            var item = new Database.DBElement(Enums.ContentType.TVShow) {
                IsOnline = true, Language = "de-DE", TVShow = new EmberAPI.MediaContainers.TVShow() };
            item.TVShow.UniqueIDs.TMDbId = 4614;
            item.TVShow.UniqueIDs.TVDbId = 912;
            var catalog = (Interfaces.TVShowEpisodeCatalogByConfirmedId)module;
            Check("TMDb cannot safely lead TVDB", catalog.CanLeadEpisodeCatalogBatch, false);
            server.Delay = 65;
            server.Clear();
            var timer = Stopwatch.StartNew();
            var type = Enums.ScrapeType.SingleScrape;
            var serial = ((Interfaces.CancellableTVMetadataProvider)module).ScrapeTVShow(ref item, ref modifiers, ref type, ref fields, () => false).Result;
            long serialTime = timer.ElapsedMilliseconds;
            var serialTargets = server.Targets.OrderBy(t => t).ToArray();
            Check("legacy inner batching runs", server.EpisodesOverlapped, true);

            string Signature(EmberAPI.MediaContainers.TVShow show) => string.Join("\n", show.KnownEpisodes.Select(e => string.Join("|",
                e.Season, e.Episode, e.UniqueIDs.TMDbId, e.UniqueIDs.TVDbId, e.UniqueIDs.IMDbId, e.Title, e.Plot, e.Aired,
                e.Ratings.Items.Single().Value, e.Ratings.Items.Single().Votes, e.Actors.Single().Role,
                e.Credits.Single(), e.Directors.Single(), e.ThumbPoster.URLThumb)));

            server.Clear();
            server.EpisodesOverlapped = false;
            int outstandingLeases = 0, reserveCount = 0;
            var fetch = catalog.PrepareConfirmedEpisodeCatalogFetch(item.TVShow.UniqueIDs, item.Language, modifiers, fields,
                () => false, () =>
                {
                    if (server.Targets.Count(t => t.Contains("/episode/")) < 2) return null;
                    if (Interlocked.Increment(ref outstandingLeases) != 1) throw new Exception("multiple leases");
                    Interlocked.Increment(ref reserveCount);
                    return new TestCatalogLease(() => Interlocked.Decrement(ref outstandingLeases));
                });
            Check("preparation sends no requests", server.Targets.Count, 0);
            timer.Restart();
            var parallel = fetch().Result;
            Check("catalog metadata equivalent", Signature(parallel), Signature(serial));
            Check("all ten episodes and season retained", parallel.KnownEpisodes.Count == 10 && parallel.KnownSeasons.Count == 1, true);
            Check("same request set", server.Targets.OrderBy(t => t).SequenceEqual(serialTargets), true);
            Check("spare slot reused after partner finishes", server.EpisodesOverlapped && reserveCount > 0 && outstandingLeases == 0, true);
            Console.WriteLine("TMDb catalog only: legacy {0} ms, staged slot reuse {1} ms; {2} requests each.", serialTime, timer.ElapsedMilliseconds, serialTargets.Length);

            server.Clear();
            server.EpisodesOverlapped = false;
            var bounded = catalog.PrepareConfirmedEpisodeCatalogFetch(item.TVShow.UniqueIDs, item.Language, modifiers, fields, () => false, () => null)().Result;
            Check("no nested episode concurrency while archive owns other slot", server.EpisodesOverlapped, false);
            Check("bounded catalog equivalent", Signature(bounded), Signature(serial));

            server.Delay = 0;
            server.Clear();
            server.FindBody = "{\"tv_results\":[{\"id\":42}]}";
            var oldIds = new EmberAPI.MediaContainers.UniqueidContainer(Enums.ContentType.TVShow) { TMDbId = 333, TVDbId = 912, IMDbId = "tt1234567" };
            var missing = catalog.PrepareConfirmedEpisodeCatalogFetch(oldIds, "en-US", modifiers, fields, () => false, () => null)();
            Check("obsolete ID waits for serial recovery", missing.CompleteCatalogSerial != null && server.Targets.Count == 1, true);
            oldIds.IMDbId = "tt7654321";
            var recovered = missing.CompleteCatalogSerial(oldIds).Result;
            Check("recovery uses updated upstream identity", recovered.UniqueIDs.TMDbId == 42 && server.Targets.Any(t => t.Contains("/find/tt7654321")), true);
            Check("recovery retains episodes", recovered.KnownEpisodes.Single().UniqueIDs.TMDbId, 43);

            server.Clear();
            server.ResponseDelay = t => t.Contains("/episode/") ? 3000 : 0;
            var cancelled = catalog.PrepareConfirmedEpisodeCatalogFetch(item.TVShow.UniqueIDs, item.Language, modifiers, fields,
                () => server.Targets.Any(t => t.Contains("/episode/")), () => null)();
            Check("active catalog request cancels", cancelled.Cancelled, true);
        }
    }

    static void VerifyPreparedChildren()
    {
        using (var server = new Server())
        {
            server.ArtworkBody = path => path.Contains("/tv/42/season/1?") ?
                "{\"id\":50,\"season_number\":1,\"name\":\"Season one\"}" : null;
            var module = new TMDB_Data();
            SetSettings(module, "_SpecialSettings_TV");
            typeof(TMDB_Data).GetField("_TMDBAPI_TV", Private).SetValue(module, Configured(server));
            var options = new Structures.ScrapeOptions { bEpisodeTitle = true, bSeasonTitle = true };
            TMDB_Data.ConfigScrapeOptions_TV = options;
            var episode = new Database.DBElement(Enums.ContentType.TVEpisode) {
                Language = "en-US", Ordering = Enums.EpisodeOrdering.Standard,
                TVShow = new EmberAPI.MediaContainers.TVShow(),
                TVEpisode = new EmberAPI.MediaContainers.EpisodeDetails { Season = 1, Episode = 2 } };
            episode.TVShow.UniqueIDs.TMDbId = 42;
            episode.TVEpisode.UniqueIDs.TMDbId = 43;
            var ep = (Interfaces.TVEpisodeMetadataByConfirmedId)module;
            var se = (Interfaces.TVSeasonMetadataByConfirmedId)module;
            var season = MissingSeasonParent();
            season.TVShow.UniqueIDs.TMDbId = 42;
            season.TVSeason.Season = 1;
            season.TVSeason.UniqueIDs.TMDbId = 50;
            server.Clear();
            var fetchEpisode = ep.PrepareConfirmedEpisodeFetch(episode, options, () => false);
            var fetchSeason = se.PrepareConfirmedSeasonFetch(season, options, () => false);
            Check("preparation sends no requests", server.Targets.Count, 0);
            Check("direct episode identity", fetchEpisode().Result.UniqueIDs.TMDbId, 43);
            Check("direct season identity", fetchSeason().Result.UniqueIDs.TMDbId, 50);
            Check("one request per child", server.Targets.Count, 2);
            server.Clear();
            server.Delay = 3000;
            var watch = Stopwatch.StartNew();
            var cancelled = ep.PrepareConfirmedEpisodeFetch(episode, options, () => server.Started.IsSet)();
            Check("active episode request cancels", cancelled.Cancelled, true);
            Check("cancellation returns before delayed response", watch.ElapsedMilliseconds < 2500, true);
            episode.Ordering = Enums.EpisodeOrdering.DVD;
            Check("DVD stays serial", ep.PrepareConfirmedEpisodeFetch(episode, options, () => false), null);
            season.TVSeason.UniqueIDs.TMDbId = -1;
            Check("unconfirmed season stays serial", se.PrepareConfirmedSeasonFetch(season, options, () => false), null);
        }
    }

    sealed class SeasonProvider : TMDB_Data, Interfaces.InteractiveTVSeasonMetadataProvider
    {
        public Func<Database.DBElement, int> SelectParent;
        public Interfaces.ModuleResult_Data_TVSeason ScrapeTVSeasonWithIdentification(ref Database.DBElement season, Structures.ScrapeOptions options, Func<bool> cancelled)
        {
            var args = new object[] { season, options, cancelled, SelectParent };
            var method = typeof(TMDB_Data).GetMethod("ScrapeTVSeason", Private, null, new[]
                { typeof(Database.DBElement).MakeByRefType(), typeof(Structures.ScrapeOptions), typeof(Func<bool>), typeof(Func<Database.DBElement, int>) }, null);
            var result = (Interfaces.ModuleResult_Data_TVSeason)method.Invoke(this, args);
            season = (Database.DBElement)args[0];
            return result;
        }
    }

    sealed class SeasonFallback : TMDB_Data, Interfaces.ScraperModule_Data_TV, Interfaces.InteractiveTVSeasonMetadataProvider
    {
        public int Calls;
        public int SeenParentId;
        public new Interfaces.ModuleResult_Data_TVSeason Scraper_TVSeason(ref Database.DBElement season, Structures.ScrapeOptions options)
        {
            Calls++;
            SeenParentId = season.TVShow.UniqueIDs.TMDbId;
            return new Interfaces.ModuleResult_Data_TVSeason { Result = new EmberAPI.MediaContainers.SeasonDetails { Season = 3 } };
        }

        public Interfaces.ModuleResult_Data_TVSeason ScrapeTVSeasonWithIdentification(ref Database.DBElement season, Structures.ScrapeOptions options, Func<bool> cancelled)
        {
            return Scraper_TVSeason(ref season, options);
        }
    }

    static void VerifySeasonParent()
    {
        using (var server = new Server())
        {
            const string seasonBody = "{\"id\":503,\"season_number\":3,\"name\":\"Fixture Season Three\",\"external_ids\":{\"tvdb_id\":913}}";
            server.FindBody = "{\"tv_results\":[{\"id\":42}],\"tv_episode_results\":[{\"id\":11,\"media_type\":\"tv_episode\"}]}";
            server.ArtworkBody = path => path.Contains("/tv/42/season/3?") ? seasonBody : null;
            var module = new SeasonProvider();
            SetSettings(module, "_SpecialSettings_TV");
            typeof(TMDB_Data).GetField("_TMDBAPI_TV", Private).SetValue(module, Configured(server));
            module.ScraperEnabled_TV = true;
            var fallback = new SeasonFallback();
            // Register the fallback through its legacy entry point without starting its real TMDb client.
            var enabledField = typeof(TMDB_Data).GetField("_ScraperEnabled_TV", Private);
            enabledField.SetValue(fallback, true);
            var manager = new ModulesManager();
            manager.externalScrapersModules_Data_TV.Add(new ModulesManager._externalScraperModuleClass_Data_TV { ProcessorModule = module, ModuleOrder = 1 });
            manager.externalScrapersModules_Data_TV.Add(new ModulesManager._externalScraperModuleClass_Data_TV { ProcessorModule = fallback, ModuleOrder = 2 });
            var options = new Structures.ScrapeOptions { bSeasonTitle = true };
            TMDB_Data.ConfigScrapeOptions_TV = options;
            Master.eSettings.TVScraperSeasonTitle = true;

            var season = MissingSeasonParent();
            server.Clear();
            Check("unattended title-only scrape continues to fallback", manager.ScrapeData_TVSeason(ref season, options, false), false);
            Check("unattended scrape does not guess a title", server.Targets.Count, 0);
            Check("unattended scrape leaves parent unidentified", season.TVShow.UniqueIDs.TMDbId, -1);
            Check("fallback provider was called", fallback.Calls, 1);

            season = MissingSeasonParent();
            season.TVShow.UniqueIDs.IMDbId = "tt7654321";
            server.Clear();
            Check("IMDb-only parent resolves through the normal coordinator", manager.ScrapeData_TVSeason(ref season, options, false), false);
            Check("IMDb lookup uses the supplied external ID", server.Targets.First().Contains("/find/tt7654321"), true);
            Check("resolved show identity reaches the following provider", fallback.SeenParentId, 42);
            Check("confirmed parent reaches the original season for artwork", season.TVShow.UniqueIDs.TMDbId, 42);
            Check("season metadata belongs to the resolved show", season.TVSeason.UniqueIDs.TMDbId, 503);
            Check("parent resolution makes lookup, verification and season requests", server.Targets.Count, 3);
            server.Clear();
            Check("known parent still uses direct season retrieval", manager.ScrapeData_TVSeason(ref season, options, false), false);
            Check("known parent adds no verification requests", server.Targets.Count, 1);

            season = MissingSeasonParent();
            season.TVShow.UniqueIDs.TVDbId = 912;
            server.Clear();
            Check("TVDb-only parent can still resolve", manager.ScrapeData_TVSeason(ref season, options, false), false);
            Check("TVDb identity reaches season", season.TVShow.UniqueIDs.TMDbId, 42);

            season = MissingSeasonParent();
            season.TVShow.UniqueIDs.IMDbId = "tt7654321";
            server.FindBody = "{\"tv_results\":[{\"id\":42},{\"id\":44}]}";
            server.Clear();
            Check("ambiguous lookup continues to the fallback provider", manager.ScrapeData_TVSeason(ref season, options, false), false);
            Check("ambiguous matches are never picked", season.TVShow.UniqueIDs.TMDbId, -1);
            Check("ambiguity sends no show or season request", server.Targets.Count, 1);

            season = MissingSeasonParent();
            season.TVShow.UniqueIDs.IMDbId = "tt1111111";
            server.FindBody = "{\"tv_results\":[{\"id\":42}]}";
            server.Clear();
            Check("contradictory external ID keeps fallback available", manager.ScrapeData_TVSeason(ref season, options, false), false);
            Check("contradictory verification sends no season request", server.Targets.Count, 2);
            Check("contradictory verification preserves the missing ID", season.TVShow.UniqueIDs.TMDbId, -1);

            season = MissingSeasonParent();
            module.SelectParent = item => item.TVShow.Title == "Desperate Housewives" ? 42 : -1;
            server.Clear();
            Check("interactive title-only season continues after explicit selection", manager.ScrapeData_TVSeason(ref season, options, false, null, true), false);
            Check("explicit choice fetches the requested season directly", server.Targets.Count, 1);
            Check("confirmed choice reaches subsequent artwork", season.TVShow.UniqueIDs.TMDbId, 42);
            Check("season metadata was merged", season.TVSeason.Title, "Fixture Season Three");

            VerifySeasonParentSave(ref season);

            season = MissingSeasonParent();
            module.SelectParent = _ => -1;
            server.Clear();
            int previousCalls = fallback.Calls;
            Check("skipping the identification dialog preserves fallback", manager.ScrapeData_TVSeason(ref season, options, false, null, true), false);
            Check("skip continued to the next provider", fallback.Calls, previousCalls + 1);
            Check("skip sends no season request", server.Targets.Count, 0);

            season = MissingSeasonParent();
            module.SelectParent = _ => 42;
            server.ArtworkBody = path => path.Contains("/tv/42/season/3?") ? seasonBody.Replace("\"season_number\":3", "\"season_number\":2") : null;
            Check("mismatched season response leaves fallback available", manager.ScrapeData_TVSeason(ref season, options, false, null, true), false);
            Check("mismatched season never publishes a parent ID", season.TVShow.UniqueIDs.TMDbId, -1);

            module.SelectParent = _ => throw new OperationCanceledException();
            previousCalls = fallback.Calls;
            Check("cancel stops the scrape", manager.ScrapeData_TVSeason(ref season, options, false, null, true), true);
            Check("cancel does not dispatch fallback", fallback.Calls, previousCalls);
        }
    }

    static void VerifySeasonParentSave(ref Database.DBElement season)
    {
        Master.SettingsPath = Directory.CreateDirectory(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "SeasonParentFixture",
            Guid.NewGuid().ToString("N"))).FullName;
        Master.DB.Connect_MyVideos();
        try
        {
            var show = new Database.DBElement(Enums.ContentType.TVShow)
            {
                Language = "en-US", ShowPath = Master.SettingsPath,
                TVShow = new EmberAPI.MediaContainers.TVShow { Title = "Desperate Housewives" }
            };
            show.TVShow.UniqueIDs.IMDbId = "tt7654321";
            Master.DB.Save_TVShow(ref show, false, false, false, false);
            season.ShowID = show.ID;
            Check("parent ID is absent before saving the accepted season", Master.DB.Load_TVShow(show.ID, false, false).TVShow.UniqueIDs.TMDbId, -1);
            using (var sqlite = new System.Data.SQLite.SQLiteConnection("Data Source=" + Path.Combine(Master.SettingsPath, "MyVideos48.emm")))
            {
                sqlite.Open();
                using (var cmd = sqlite.CreateCommand())
                {
                    cmd.CommandText = "UPDATE tvshow SET [Lock]=1 WHERE idShow=" + show.ID;
                    cmd.ExecuteNonQuery();
                    Master.DB.Save_TVSeason(ref season, false, false, false);
                    Check("a season save does not change a locked parent", Master.DB.Load_TVShow(show.ID, false, false).TVShow.UniqueIDs.TMDbId, -1);
                    cmd.CommandText = "UPDATE tvshow SET [Lock]=0 WHERE idShow=" + show.ID;
                    cmd.ExecuteNonQuery();
                }
            }
            Master.DB.Save_TVSeason(ref season, false, false, false);
            var saved = Master.DB.Load_TVSeason(season.ID, true, false);
            Check("accepted season save persists the resolved parent", saved.TVShow.UniqueIDs.TMDbId, 42);
            Check("season save preserves other parent identifiers", saved.TVShow.UniqueIDs.IMDbId, "tt7654321");
            Check("season ID remains separate from the parent ID", saved.TVSeason.UniqueIDs.TMDbId, 503);
            Master.DB.Save_TVSeason(ref season, false, false, false);
            Check("repeated save writes no duplicate parent ID", Master.DB.Load_TVShow(show.ID, false, false).TVShow.UniqueIDs.Items.Count(x => x.Type == "tmdb"), 1);
            show = Master.DB.Load_TVShow(show.ID, false, false);
            show.TVShow.UniqueIDs.TMDbId = 99;
            Master.DB.Save_TVShow(ref show, false, false, false, false);
            Master.DB.Save_TVSeason(ref season, false, false, false);
            Check("a stale season save cannot replace the stored parent ID", Master.DB.Load_TVShow(show.ID, false, false).TVShow.UniqueIDs.TMDbId, 99);
        }
        finally { Master.DB.Close_MyVideos(); }
    }
#endif

    static void VerifyTvDbLookup(bool baseline)
    {
        using (var server = new Server())
        {
            server.FindBody = "{\"tv_results\":[{\"id\":42},{\"id\":44}],\"tv_episode_results\":[{\"id\":914,\"media_type\":\"tv_episode\"}]}";
            var raw = new TMDbClient("fixture", false, server.Host);
            raw.GetConfigAsync().GetAwaiter().GetResult();
            try
            {
                raw.FindAsync(FindExternalSource.TvDb, "912").GetAwaiter().GetResult();
                throw new Exception("Stock TMDbLib unexpectedly accepted the episode media type");
            }
            catch (JsonSerializationException ex)
            {
                Check("stock response fails while setting episode MediaType",
                    ex.Message.Contains("MediaType") && ex.Message.Contains("SearchTvEpisode"), true);
                Check("stock exception reproduces production inner exception", ex.GetBaseException() is NullReferenceException, true);
            }

            var scraper = Configured(server);
            var artwork = ConfiguredArtwork(server, baseline);
            Check("metadata lookup ID with mixed response", scraper.GetTMDBbyTVDB(912), baseline ? -1 : 42);
            Check("artwork lookup ID with mixed response", artwork.GetTMDBbyTVDB(912), baseline ? -1 : 42);
            if (baseline) return;

            var metadata = new TMDB_Data();
            SetSettings(metadata, "_SpecialSettings_TV");
            typeof(TMDB_Data).GetField("_TMDBAPI_TV", Private).SetValue(metadata, scraper);
            var options = new Structures.ScrapeOptions { bMainTitle = true };
            TMDB_Data.ConfigScrapeOptions_TV = options;
            var modifiers = new Structures.ScrapeModifiers { MainNFO = true };
            var kind = Enums.ScrapeType.AllAuto;
            var item = LookupShow();
            server.Clear();
            var result = metadata.Scraper_TV(ref item, ref modifiers, ref kind, ref options);
            Check("metadata module follows lookup with TV details", result.Result.UniqueIDs.TMDbId, 42);
            Check("TVDb keeps precedence over IMDb", server.Targets.First().Contains("external_source=tvdb_id"), true);
            Check("detail retrieval keeps the normal serializer", result.Result.UniqueIDs.TVDbId, 912);

            var imageModule = new TMDB_Image();
            SetArtworkSettings(imageModule, "TV", artwork);
            TMDB_Image.ConfigModifier_TV = new Structures.ScrapeModifiers { MainPoster = true };
            item = LookupShow();
            var images = new EmberAPI.MediaContainers.SearchResultsContainer();
            server.Clear();
            imageModule.Scraper_TV(ref item, ref images, TMDB_Image.ConfigModifier_TV);
            Check("artwork module uses the recovered show ID", item.TVShow.UniqueIDs.TMDbId, 42);
            Check("artwork module follows lookup with poster retrieval", images.MainPosters.Single().URLThumb,
                "https://images.example/w185/fixture.jpg");

            server.FindBody = "{\"tv_results\":[],\"tv_episode_results\":[{\"id\":42,\"media_type\":\"tv_episode\"}]}";
            item = LookupShow();
            server.Clear();
            result = metadata.Scraper_TV(ref item, ref modifiers, ref kind, ref options);
            Check("episode-only match produces an ordinary metadata miss", result.Result == null && !result.RetrievalFailed && !result.Cancelled, true);
            Check("miss preserves the existing provider fallback sequence", server.Targets.Count, 1);
            Check("artwork module does not mistake episode ID for show ID", artwork.GetTMDBbyTVDB(912), -1);

            item = LookupShow();
            images = new EmberAPI.MediaContainers.SearchResultsContainer();
            var imageMiss = imageModule.Scraper_TV(ref item, ref images, modifiers);
            Check("artwork miss leaves the provider chain running", !imageMiss.breakChain && !item.TVShow.UniqueIDs.TMDbIdSpecified, true);

            server.FindBody = "{\"tv_results\":[{\"id\":42}]}";
            item = LookupShow();
            item.TVShow.UniqueIDs.TVDbId = -1;
            server.Clear();
            result = metadata.Scraper_TV(ref item, ref modifiers, ref kind, ref options);
            Check("IMDb-only lookup still resolves the TV show", result.Result.UniqueIDs.TMDbId, 42);
            Check("IMDb path retains its external source", server.Targets.First().Contains("external_source=imdb_id"), true);
            server.FindBody = null;
            Check("HTTP absence still returns the lookup sentinel", scraper.GetTMDBbyTVDB(912), -1);
        }
    }

    static Database.DBElement LookupShow()
    {
        var item = new Database.DBElement(Enums.ContentType.TVShow)
        {
            Language = "en-US", TVShow = new EmberAPI.MediaContainers.TVShow { Title = "Fixture" }
        };
        item.TVShow.UniqueIDs.TVDbId = 912;
        item.TVShow.UniqueIDs.IMDbId = "tt7654321";
        return item;
    }

    static Database.DBElement Forky()
    {
        var item = LookupShow();
        item.TVShow.Title = "Forky Asks a Question";
        item.TVShow.UniqueIDs.TMDbId = 95268;
        item.TVShow.UniqueIDs.IMDbId = "tt10167284";
        item.TVShow.UniqueIDs.TVDbId = 368115;
        return item;
    }

    static void VerifyStaleTvId(bool baseline)
    {
        using (var server = new Server())
        {
            const string find = "{\"tv_results\":[{\"id\":323849}],\"tv_episode_results\":[{\"id\":123,\"media_type\":\"tv_episode\"}]}";
            const string show = "{\"id\":323849,\"name\":\"Forky Asks a Question\",\"external_ids\":{\"imdb_id\":\"tt10167284\",\"tvdb_id\":368115},\"images\":{\"posters\":[{\"file_path\":\"/forky.jpg\",\"width\":600,\"height\":900}]}}";
            string imdbFind = find, tvdbFind = find, replacement = show;
            server.ForkyBody = path => path.Contains("/find/")
                ? (path.Contains("external_source=imdb_id") ? imdbFind : tvdbFind)
                : (path.Contains("/tv/323849?") ? replacement : null);
            var scraper = Configured(server);
            var metadata = new TMDB_Data();
            SetSettings(metadata, "_SpecialSettings_TV");
            typeof(TMDB_Data).GetField("_TMDBAPI_TV", Private).SetValue(metadata, scraper);
            metadata.ScraperEnabled_TV = true;
            var artwork = ConfiguredArtwork(server, baseline, catalogMs: 300000);
            var imageModule = new TMDB_Image();
            SetArtworkSettings(imageModule, "TV", artwork);
            var options = new Structures.ScrapeOptions { bMainTitle = true };
            TMDB_Data.ConfigScrapeOptions_TV = options;
            var mods = new Structures.ScrapeModifiers { MainNFO = true, MainPoster = true };
            TMDB_Image.ConfigModifier_TV = mods;
            var mode = Enums.ScrapeType.SingleScrape;
            var item = Forky();
            server.Clear();
            var result = metadata.Scraper_TV(ref item, ref mods, ref mode, ref options);
            Check("metadata result ID", result.Result?.UniqueIDs.TMDbId, baseline ? (int?)null : 323849);
            Check("metadata recovery request count", server.Targets.Count, baseline ? 1 : 4);
            item = Forky();
            var images = new EmberAPI.MediaContainers.SearchResultsContainer();
            server.Clear();
            imageModule.Scraper_TV(ref item, ref images, mods);
            Check("artwork ID after the missing show", item.TVShow.UniqueIDs.TMDbId, baseline ? 95268 : 323849);
            Check("artwork request count", server.Targets.Count, baseline ? 1 : 4);
            Check("artwork poster from the replacement", images.MainPosters.FirstOrDefault()?.URLThumb, baseline ? null : "https://images.example/w185/forky.jpg");
            if (baseline) return;

            server.Clear();
            imageModule.Scraper_TV(ref item, ref images, mods);
            Check("verified replacement ID can be scraped directly", server.Targets.Count, 1);
            server.Clear();
            imageModule.Scraper_TV(ref item, ref images, mods);
            Check("healthy replacement ID uses its own cached catalog", server.Targets.Count, 0);
            item = Forky();
            imageModule.Scraper_TV(ref item, ref images, mods);
            Check("old ID still runs identity recovery with the replacement catalog cached", server.Targets.Count, 4);
            Check("repeated recovery still assigns the verified replacement", item.TVShow.UniqueIDs.TMDbId, 323849);

            var manager = new ModulesManager();
            manager.externalScrapersModules_Data_TV.Add(new ModulesManager._externalScraperModuleClass_Data_TV { ProcessorModule = metadata });
            item = Forky();
            item.IsOnline = true;
            Check("metadata coordinator succeeds with the replacement", manager.ScrapeData_TVShowWithOutcome(ref item, ref mods, mode, options, false),
                ModulesManager.MetadataScrapeOutcome.Success);
            Check("metadata merge replaces the stale TMDb ID", item.TVShow.UniqueIDs.TMDbId, 323849);
            server.Clear();
            metadata.Scraper_TV(ref item, ref mods, ref mode, ref options);
            Check("healthy stored ID needs only one request", server.Targets.Count, 1);

            item = Forky();
            imdbFind = find.Replace("323849", "444");
            server.Clear();
            result = metadata.Scraper_TV(ref item, ref mods, ref mode, ref options);
            Check("conflicting cross-references are an ordinary miss", result.Result == null && !result.RetrievalFailed, true);
            Check("conflicting cross-references are not fetched", server.Targets.Count, 3);
            imdbFind = find;
            replacement = show.Replace("tt10167284", "tt1000001");
            server.Clear();
            imageModule.Scraper_TV(ref item, ref images, mods);
            Check("artwork rejects contradictory external IDs", images.MainPosters.Count, 0);
            Check("rejected replacement preserves the stored ID", item.TVShow.UniqueIDs.TMDbId, 95268);

            replacement = show;
            imdbFind = "{\"tv_results\":[],\"tv_episode_results\":[{\"id\":323849,\"media_type\":\"tv_episode\"}]}";
            tvdbFind = imdbFind;
            result = metadata.Scraper_TV(ref item, ref mods, ref mode, ref options);
            Check("episode-only matches cannot replace the series", result.Result == null && !result.RetrievalFailed, true);

            server.ResponseStatus = path => path.Contains("/tv/95268?") ? "503 Service Unavailable" : null;
            server.Clear();
            result = metadata.Scraper_TV(ref item, ref mods, ref mode, ref options);
            Check("service failure remains a retrieval failure", result.RetrievalFailed, true);
            Check("service failure does not trigger identity lookups", server.Targets.Any(path => path.Contains("/find/")), false);
            server.Clear();
            imageModule.Scraper_TV(ref item, ref images, mods);
            Check("artwork service failure also skips identity lookups", server.Targets.Any(path => path.Contains("/find/")), false);
        }
    }

    static void VerifyStaleTvIdLive()
    {
        // Mirror the desktop startup's TLS 1.2 support in this standalone executable.
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var key = Environment.GetEnvironmentVariable("TMDB_95268_TEST_KEY");
        Check("TMDb key supplied in memory", !string.IsNullOrWhiteSpace(key), true);
        var metadata = new TMDB_Data();
        typeof(TMDB_Data).GetField("_SpecialSettings_TV", Private).SetValue(metadata, new TMDB_Data.SpecialSettings { APIKey = key });
        var options = new Structures.ScrapeOptions { bMainTitle = true };
        TMDB_Data.ConfigScrapeOptions_TV = options;
        var mods = new Structures.ScrapeModifiers { MainNFO = true, MainPoster = true };
        var mode = Enums.ScrapeType.SingleScrape;
        var item = Forky();
        var result = metadata.Scraper_TV(ref item, ref mods, ref mode, ref options);
        Check("live metadata recovered the replacement TV ID", result.Result?.UniqueIDs.TMDbId, 323849);
        Check("live metadata retained the IMDb link", result.Result.UniqueIDs.IMDbId, "tt10167284");
        Check("live metadata retained the TVDb link", result.Result.UniqueIDs.TVDbId, 368115);

        var artwork = new clsAPITMDB();
        Task.Run(() => artwork.CreateAPI(new TMDB_Image.AddonSettings { APIKey = key })).GetAwaiter().GetResult();
        var imageModule = new TMDB_Image();
        SetArtworkSettings(imageModule, "TV", artwork, key);
        TMDB_Image.ConfigModifier_TV = mods;
        item = Forky();
        var images = new EmberAPI.MediaContainers.SearchResultsContainer();
        imageModule.Scraper_TV(ref item, ref images, mods);
        Check("live standalone artwork recovered the replacement TV ID", item.TVShow.UniqueIDs.TMDbId, 323849);
        Check("live artwork has a poster", images.MainPosters.Count > 0, true);
        Console.WriteLine("Live metadata and artwork recovered 95268 as 323849. Posters: {0}.", images.MainPosters.Count);
    }

    static TMDbClient LookupClient(Type scraperType, string key, Server server)
    {
        var serializer = scraperType.Assembly.GetType("ScraperModule.TvFindSerializer");
        return new TMDbClient(key, false, server.Host,
            serializer == null ? null : (ITMDbSerializer)Activator.CreateInstance(serializer, true));
    }

    static void Benchmarks(bool baseline)
    {
        using (var server = new Server())
        {
            var scraper = Configured(server);
            scraper.DefaultLanguage = "de-DE";
            Search(scraper, "SearchMovie", "warm-up", 1994);
            server.Clear();
            server.Delay = 120;
            Measure(server, "one-page movie search", baseline ? 2 : 1, () =>
                Check("same movie candidate", Search(scraper, "SearchMovie", "Fixture", 1994).Length, 1));
            Measure(server, "one-page TV search", baseline ? 2 : 1, () =>
                Check("same TV candidates", Search(scraper, "SearchTVShow", "Fixture").Length, 2));
            server.MissingEnglishShow = true;
            Measure(server, "TV details after a missing English fallback", baseline ? 4 : 2, () =>
            {
                var modifiers = new Structures.ScrapeModifiers();
                var options = new Structures.ScrapeOptions { bMainPlot = true, bMainTitle = true, bMainTagline = true };
                var show = scraper.GetInfo_TVShow(42, ref modifiers, ref options, false);
                Check("primary metadata survives fallback miss", show.UniqueIDs.TVDbId, 912);
            });
        }
    }

    static void Measure(Server server, string label, int count, Action task)
    {
        server.Clear();
        var timer = Stopwatch.StartNew();
        task();
        var elapsed = timer.ElapsedMilliseconds;
        Check(label + " request count", server.Targets.Count, count);
        Console.WriteLine("{0}: {1} ms, {2} request(s)", label, elapsed, count);
    }

    static Structures.ScrapeOptions EpisodeOptions()
    {
        return new Structures.ScrapeOptions
        {
            bSeasonTitle = true, bEpisodeTitle = true, bEpisodePlot = true, bEpisodeAired = true, bEpisodeRating = true,
            bEpisodeActors = true, bEpisodeGuestStars = true, bEpisodeCredits = true, bEpisodeDirectors = true
        };
    }

    static void VerifyInteractiveTVWorker(bool baseline, bool previewOnly)
    {
        // Run beside the x86 app, shipped DB schema, translations and SQLite libraries.
        string app = AppDomain.CurrentDomain.BaseDirectory;
        Master.SettingsPath = Directory.CreateDirectory(Path.Combine(app, "InteractiveFixture", Guid.NewGuid().ToString("N"))).FullName;
        Master.eSettings.TVImagesDisplayImageSelect = previewOnly;
        Master.eSettings.TVShowScraperMergePreview = previewOnly;
        Functions.CreateDefaultOptions();
        Master.DB.Connect_MyVideos();
        try
        {
            var show = new Database.DBElement(Enums.ContentType.TVShow)
            {
                Language = "en-US", Ordering = Enums.EpisodeOrdering.Standard, TVShow = new EmberAPI.MediaContainers.TVShow { Title = "NCIS fixture" },
                ShowPath = Directory.CreateDirectory(Path.Combine(Master.SettingsPath, "NCIS")).FullName
            };
            show.TVShow.UniqueIDs.TMDbId = 4614;
            Master.DB.Save_TVShow(ref show, false, false, false, false);
            using (var server = new Server())
            {
                server.TvEpisodeBody = target => previewOnly ? "{\"id\":4614,\"name\":\"New show title\"}" : LargeShowBody(target, 25, 26);
                var module = new TMDB_Data();
                SetSettings(module, "_SpecialSettings_TV");
                typeof(TMDB_Data).GetField("_TMDBAPI_TV", Private).SetValue(module, Configured(server));
                module.ScraperEnabled_TV = true;
                var fields = previewOnly ? new Structures.ScrapeOptions { bMainTitle = true } : EpisodeOptions();
                TMDB_Data.ConfigScrapeOptions_TV = fields;
                ModulesManager.Instance.externalScrapersModules_Data_TV.Add(
                    new ModulesManager._externalScraperModuleClass_Data_TV { ProcessorModule = module });

                var formType = Assembly.LoadFrom(Path.Combine(app, "Ember Media Manager.exe")).GetType("Ember_Media_Manager.frmMain", true);
                var all = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                using (var form = (System.Windows.Forms.Form)Activator.CreateInstance(formType))
                using (var completed = new ManualResetEventSlim())
                {
                    var worker = (BackgroundWorker)formType.GetProperty("bwTVScraper", all).GetValue(form);
                    worker.WorkerReportsProgress = true;
                    worker.WorkerSupportsCancellation = true;
                    // Keep the real DoWork handler and capture its result before the edit dialog opens.
                    worker.RunWorkerCompleted -= (RunWorkerCompletedEventHandler)Delegate.CreateDelegate(
                        typeof(RunWorkerCompletedEventHandler), form, formType.GetMethod("Scraper_RunWorkerCompleted_TVShow", Private));
                    worker.ProgressChanged -= (ProgressChangedEventHandler)Delegate.CreateDelegate(
                        typeof(ProgressChangedEventHandler), form, formType.GetMethod("Scraper_ProgressChanged_TVShow", Private));

                    var rowTable = new DataTable();
                    rowTable.Columns.Add("ListTitle", typeof(string));
                    rowTable.Columns.Add("idShow", typeof(long));
                    var itemType = formType.GetNestedType("ScrapeItem", BindingFlags.Public | BindingFlags.NonPublic);
                    var item = Activator.CreateInstance(itemType);
                    itemType.GetField("DataRow", all).SetValue(item, rowTable.Rows.Add(show.TVShow.Title, show.ID));
                    itemType.GetField("ScrapeModifiers", all).SetValue(item, previewOnly ?
                        new Structures.ScrapeModifiers { MainNFO = true, TVShowMetadataPreview = true } : new Structures.ScrapeModifiers
                    {
                        MainNFO = true, EpisodeNFO = true, SeasonNFO = true, withEpisodes = true, withSeasons = true
                    });
                    var list = (IList)Activator.CreateInstance(typeof(System.Collections.Generic.List<>).MakeGenericType(itemType));
                    list.Add(item);
                    var argsType = formType.GetNestedType("Arguments", BindingFlags.NonPublic);
                    var args = Activator.CreateInstance(argsType);
                    argsType.GetField("ScrapeList", all).SetValue(args, list);
                    argsType.GetField("ScrapeType", all).SetValue(args, Enums.ScrapeType.SingleScrape);
                    argsType.GetField("ScrapeOptions", all).SetValue(args, previewOnly ? fields : Master.DefaultOptions_TV);

                    RunWorkerCompletedEventArgs result = null;
                    worker.RunWorkerCompleted += (sender, e) => { result = e; completed.Set(); };
                    server.Delay = 25;
                    Measure(server, previewOnly ? "Show metadata preview" : "Interactive NCIS worker / 650 English episodes", previewOnly ? 1 : 676, () =>
                    {
                        worker.RunWorkerAsync(args);
                        var timeout = Stopwatch.StartNew();
                        while (!completed.Wait(10) && timeout.Elapsed < TimeSpan.FromSeconds(75))
                            System.Windows.Forms.Application.DoEvents();
                        Check("interactive worker completed", completed.IsSet, true);
                        if (result.Error != null) throw result.Error;
                    });
                    var scraped = (Database.DBElement)result.Result.GetType().GetField("DBElement", all).GetValue(result.Result);
                    if (previewOnly)
                    {
                        Check("show preview reaches the review dialog with freshly retrieved metadata", scraped.TVShow.Title, "New show title");
                        Check("show preview worker never saves the merged title", Master.DB.Load_TVShow(show.ID, false, false).TVShow.Title, "NCIS fixture");
                        Check("show preview worker writes no NFO", Directory.GetFiles(show.ShowPath, "*.nfo").Length, 0);
                        return;
                    }
                    Check("interactive scrape merges every episode", scraped.Episodes.Count, 650);
                    var firstEpisode = scraped.Episodes.First().TVEpisode;
                    Check("interactive merge preserves title", firstEpisode.Title, "English 101");
                    Check("interactive merge preserves plot", firstEpisode.Plot, "English plot 101");
                    Check("interactive merge preserves IMDb ID", firstEpisode.UniqueIDs.IMDbId, "tt0000101");
                    Check("interactive merge preserves TVDb ID", firstEpisode.UniqueIDs.TVDbId, 10101);
                    Check("interactive merge preserves rating", firstEpisode.Ratings.Items.Single().Value, 8.2);
                    Check("interactive merge preserves vote count", firstEpisode.Ratings.Items.Single().Votes, 40);
                    Check("interactive merge preserves credited actor", firstEpisode.Actors.Single().Role, "Lead");
                    Check("interactive merge preserves writer", firstEpisode.Credits.Single(), "Writer");
                    Check("interactive merge preserves director", firstEpisode.Directors.Single(), "Director");
                    Check("interactive episode requests overlap", server.EpisodesOverlapped, !baseline);
                }
            }
        }
        finally { Master.DB.Close_MyVideos(); }
    }

    static Scraper ConfiguredEpisodeCache(Server server, TimeSpan lifetime)
    {
        Func<string, TMDbClient> create = key => LookupClient(typeof(Scraper), key, server);
        var scraper = (Scraper)Activator.CreateInstance(typeof(Scraper), Private, null,
            new object[] { create, TimeSpan.FromSeconds(8), lifetime }, null);
        scraper.CreateAPI(Settings()).GetAwaiter().GetResult();
        Check("TMDb configured for episode detail cache", scraper.IsClientCreated, true);
        return scraper;
    }

    static string EpisodeSnapshot(EmberAPI.MediaContainers.TVShow show)
    {
        return JsonConvert.SerializeObject(show.KnownEpisodes.Select(e => new
        {
            e.Season, e.Episode, e.UniqueIDs.TMDbId, e.UniqueIDs.TVDbId, e.UniqueIDs.IMDbId,
            e.Title, e.Plot, e.Aired, e.ThumbPoster.URLOriginal, e.ThumbPoster.URLThumb,
            Ratings = e.Ratings.Items.Select(r => new { r.Type, r.Value, r.Votes }),
            Cast = e.Actors.Select(p => new { p.Name, p.Role, p.TMDbId, p.URLOriginal }),
            Guests = e.GuestStars.Select(p => new { p.Name, p.Role, p.TMDbId, p.URLOriginal }), e.Credits, e.Directors
        }));
    }

    static void VerifyEpisodeDetailCache(bool baseline)
    {
        using (var server = new Server())
        {
            bool changed = false;
            server.TvEpisodeBody = target =>
            {
                var body = Newtonsoft.Json.Linq.JObject.Parse(LargeShowBody(target, 2, 10));
                if (changed && target.Contains("/season/1"))
                {
                    if (!target.Contains("/episode/"))
                    {
                        var episode = (Newtonsoft.Json.Linq.JObject)body["episodes"][1];
                        episode["name"] = "Updated title";
                        episode["vote_count"] = 41;
                    }
                    else if (target.Contains("/episode/2?"))
                    {
                        body["name"] = "Updated title";
                        body["vote_count"] = 41;
                        body["external_ids"]["imdb_id"] = "tt9999999";
                    }
                }
                return body.ToString();
            };
            var scraper = baseline ? Configured(server) : ConfiguredEpisodeCache(server, TimeSpan.FromMinutes(5));
            scraper.DefaultLanguage = "en-US";
            var mods = new Structures.ScrapeModifiers { withEpisodes = true, withSeasons = true };
            var fields = EpisodeOptions();
            EmberAPI.MediaContainers.TVShow show = null;
            Measure(server, "cold episode details", 23, () => show = scraper.GetInfo_TVShow(4614, ref mods, ref fields, false));
            Check("cold catalog contains every episode", show.KnownEpisodes.Count, 20);
            string original = EpisodeSnapshot(show);
            Measure(server, "repeat episode details", baseline ? 23 : 3, () => show = scraper.GetInfo_TVShow(4614, ref mods, ref fields, false));
            Check("repeated catalog retains exact episode metadata and order", EpisodeSnapshot(show), original);
            if (baseline) return;

            changed = true;
            Measure(server, "changed season summary refreshes one episode", 4, () => show = scraper.GetInfo_TVShow(4614, ref mods, ref fields, false));
            var replacement = show.KnownEpisodes.Single(e => e.Season == 1 && e.Episode == 2);
            Check("changed episode title", replacement.Title, "Updated title");
            Check("changed episode external ID refreshed", replacement.UniqueIDs.IMDbId, "tt9999999");
            Check("changed episode votes", replacement.Ratings.Items.Single().Votes, 41);
            Check("unchanged episodes retained", show.KnownEpisodes.Count, 20);

            server.Clear();
            scraper.GetInfo_TVEpisode(4614, 1, 2, ref fields);
            Check("standalone episode always requests fresh details", server.Targets.Count, 1);
            Measure(server, "standalone refresh invalidates corresponding bulk detail", 4, () => show = scraper.GetInfo_TVShow(4614, ref mods, ref fields, false));

            mods.DoSearch = true;
            Measure(server, "explicit identity search bypasses detail cache", 23, () => show = scraper.GetInfo_TVShow(4614, ref mods, ref fields, false));
            mods.DoSearch = false;
            Measure(server, "explicit request repopulates the cache", 3, () => show = scraper.GetInfo_TVShow(4614, ref mods, ref fields, false));

            var noCredits = fields;
            noCredits.bEpisodeActors = noCredits.bEpisodeCredits = noCredits.bEpisodeDirectors = false;
            Measure(server, "different appended fields use independent details", 23, () => show = scraper.GetInfo_TVShow(4614, ref mods, ref noCredits, false));
            Check("credits-free requests still contain external IDs", show.KnownEpisodes.All(e => e.UniqueIDs.IMDbIdSpecified), true);
            Check("disabled cast remains disabled", show.KnownEpisodes.All(e => !e.ActorsSpecified), true);

            scraper.DefaultLanguage = "de-DE";
            server.Clear();
            show = scraper.GetInfo_TVShow(4614, ref mods, ref fields, false);
            Check("new language fetches its own primary episode details", server.Targets.Count(t => t.Contains("/episode/") && t.Contains("language=de-DE")), 20);
            Check("new language preserves requested translations", show.KnownEpisodes.Single(e => e.Season == 1 && e.Episode == 9).Title, "Local 109");
        }
        using (var server = new Server())
        {
            bool incomplete = true;
            server.TvEpisodeBody = target =>
            {
                var body = Newtonsoft.Json.Linq.JObject.Parse(LargeShowBody(target, 1, 4));
                if (incomplete && target.Contains("/episode/2?")) body.Remove("external_ids");
                if (incomplete && target.Contains("/episode/3?")) body["id"] = 9999;
                if (incomplete && target.Contains("/episode/4?")) body.Remove("credits");
                return body.ToString();
            };
            var scraper = ConfiguredEpisodeCache(server, TimeSpan.FromMinutes(5));
            scraper.DefaultLanguage = "en-US";
            var mods = new Structures.ScrapeModifiers { withEpisodes = true };
            var fields = EpisodeOptions();
            var show = scraper.GetInfo_TVShow(4614, ref mods, ref fields, false);
            incomplete = false;
            Measure(server, "incomplete or mismatched details remain retryable", 5, () => show = scraper.GetInfo_TVShow(4614, ref mods, ref fields, false));
            Check("retried episode ID corrected", show.KnownEpisodes[2].UniqueIDs.TMDbId, 103);
            Check("retried episode external IDs populated", show.KnownEpisodes[1].UniqueIDs.TVDbId, 10102);
            Check("retried episode cast populated", show.KnownEpisodes[3].Actors.Count, 1);
            Measure(server, "successfully retried detail payloads are reusable", 2, () => show = scraper.GetInfo_TVShow(4614, ref mods, ref fields, false));
        }
        using (var server = new Server())
        {
            server.TvEpisodeBody = target => LargeShowBody(target, 1, 2);
            var scraper = ConfiguredEpisodeCache(server, TimeSpan.FromMilliseconds(500));
            scraper.DefaultLanguage = "en-US";
            var mods = new Structures.ScrapeModifiers { withEpisodes = true };
            var fields = EpisodeOptions();
            scraper.GetInfo_TVShow(4614, ref mods, ref fields, false);
            Thread.Sleep(700);
            Measure(server, "expired detail payloads refresh", 4, () => scraper.GetInfo_TVShow(4614, ref mods, ref fields, false));
        }
        using (var server = new Server())
        {
            server.TvEpisodeBody = target => LargeShowBody(target, 1, 373);
            server.Delay = 10;
            var scraper = ConfiguredEpisodeCache(server, TimeSpan.FromMinutes(5));
            scraper.DefaultLanguage = "en-US";
            var mods = new Structures.ScrapeModifiers { withEpisodes = true, withSeasons = true };
            var fields = EpisodeOptions();
            EmberAPI.MediaContainers.TVShow show = null;
            Measure(server, "373-episode cold catalog", 375, () => show = scraper.GetInfo_TVShow(4614, ref mods, ref fields, false));
            Check("373 episodes returned", show.KnownEpisodes.Count, 373);
            string original = EpisodeSnapshot(show);
            Measure(server, "373-episode repeated catalog", 2, () => show = scraper.GetInfo_TVShow(4614, ref mods, ref fields, false));
            Check("all 373 episode outputs match", EpisodeSnapshot(show), original);
        }
        VerifySeasonEpisodeCancellation(true);
    }

    static void VerifySeasonEpisodes(bool baseline)
    {
        const int seasons = 25;
        const int episodesPerSeason = 26;
        using (var server = new Server())
        {
            server.TvEpisodeBody = target => LargeShowBody(target, seasons, episodesPerSeason);
            var scraper = Configured(server);
            scraper.DefaultLanguage = "de-DE";
            var modifiers = new Structures.ScrapeModifiers { withEpisodes = true, withSeasons = true };
            var options = EpisodeOptions();
            scraper.GetInfo_TVEpisode(4614, 1, 9, ref options);
            server.Delay = 25;
            EmberAPI.MediaContainers.TVShow show = null;
            Measure(server, "25 seasons / 650 episodes at 25 ms per response", baseline ? 876 : 726, () =>
                show = scraper.GetInfo_TVShow(4614, ref modifiers, ref options, false));

            Check("all seasons", show.KnownSeasons.Count, seasons);
            Check("all episodes", show.KnownEpisodes.Count, seasons * episodesPerSeason);
            for (int i = 0; i < show.KnownEpisodes.Count; i++)
            {
                int season = i / episodesPerSeason + 1;
                int number = i % episodesPerSeason + 1;
                int id = season * 100 + number;
                var episode = show.KnownEpisodes[i];
                Check("episode order and identity", episode.UniqueIDs.TMDbId, id);
                Check("episode season", episode.Season, season);
                Check("episode number", episode.Episode, number);
                Check("episode IMDb ID", episode.UniqueIDs.IMDbId, "tt" + id.ToString("D7"));
                Check("episode TVDb ID", episode.UniqueIDs.TVDbId, 10000 + id);
                Check("episode title", episode.Title, (number <= 8 ? "English " : "Local ") + id);
                Check("episode plot", episode.Plot, (number <= 8 ? "English plot " : "Local plot ") + id);
                Check("episode air date", episode.Aired, "2020-02-03");
                Check("episode rating", episode.Ratings.Items.Single().Value, 8.2);
                Check("episode votes", episode.Ratings.Items.Single().Votes, 40);
                Check("episode cast", episode.Actors.Single().Role, "Lead");
                Check("episode cast image", episode.Actors.Single().URLOriginal, "https://images.example/original/lead.jpg");
                Check("episode guest star", episode.GuestStars.Single().Name, "Guest");
                Check("episode writer", episode.Credits.Single(), "Writer");
                Check("episode director", episode.Directors.Single(), "Director");
                Check("episode thumb", episode.ThumbPoster.URLThumb, "https://images.example/w185/still.jpg");
            }
            var targets = server.Targets.ToArray();
            var primaryEpisodes = targets.Where(t => t.Contains("/episode/") && t.Contains("language=de-DE")).ToArray();
            Check("each primary episode still requests IDs and credits",
                primaryEpisodes.Length == 650 && primaryEpisodes.All(t => t.Contains("external_ids") && t.Contains("credits")), true);
            Check("English season fallback count", targets.Count(t => !t.Contains("/episode/") && t.Contains("language=en-US")), baseline ? 0 : seasons);
            Check("English episode fallback count", targets.Count(t => t.Contains("/episode/") && t.Contains("language=en-US")), baseline ? 200 : 25);
        }
    }

    static void VerifySeasonEpisodeCancellation(bool cacheEnabled = false)
    {
        using (var server = new Server())
        using (var cancel = new CancellationTokenSource())
        {
            server.TvEpisodeBody = target => LargeShowBody(target, 2, 4);
            server.ResponseDelay = target => target.Contains("/episode/") ? 1500 : 0;
            var scraper = cacheEnabled ? ConfiguredEpisodeCache(server, TimeSpan.FromMinutes(5)) : Configured(server);
            scraper.DefaultLanguage = "en-US";
            server.Clear();
            var task = Task.Run(() =>
            {
                var modifiers = new Structures.ScrapeModifiers { withEpisodes = true };
                var options = EpisodeOptions();
                var method = typeof(Scraper).GetMethod("BeginRequests", Private);
                using ((IDisposable)method.Invoke(scraper, new object[] { (Func<bool>)(() => cancel.IsCancellationRequested), "en-US" }))
                {
                    try
                    {
                        scraper.GetInfo_TVShow(4614, ref modifiers, ref options, false);
                        return false;
                    }
                    catch (OperationCanceledException) { return true; }
                }
            });
            Check("two episode requests overlap", SpinWait.SpinUntil(() => server.Targets.Count(t => t.Contains("/episode/")) >= 2, 3000), true);
            var timer = Stopwatch.StartNew();
            cancel.Cancel();
            Check("bulk episode scrape cancels", task.GetAwaiter().GetResult(), true);
            Check("cancellation interrupts both requests", timer.ElapsedMilliseconds < 1000, true);
            Check("cancellation starts no further episode or season requests", server.Targets.Count, 4);
            Console.WriteLine("Bulk episode cancellation: {0} ms.", timer.ElapsedMilliseconds);
        }
    }

    static string LargeShowBody(string target, int seasons, int episodeCount)
    {
        var parts = target.Split('?')[0].Split('/');
        if (parts.Length < 6)
            return JsonConvert.SerializeObject(new { id = 4614, seasons = Enumerable.Range(1, seasons).Select(n => new { season_number = n }) });

        int season = int.Parse(parts[5]);
        bool english = target.Contains("language=en-US");
        if (parts.Length < 8)
            return JsonConvert.SerializeObject(new
            {
                id = season, season_number = season, name = "Season " + season,
                episodes = Enumerable.Range(1, episodeCount).Select(n => LargeShowEpisode(season, n, english, true))
            });

        return JsonConvert.SerializeObject(LargeShowEpisode(season, int.Parse(parts[7]), english, false));
    }

    static object LargeShowEpisode(int season, int number, bool english, bool fromSeason)
    {
        int id = season * 100 + number;
        bool hasText = english || number > 8;
        var episode = new Newtonsoft.Json.Linq.JObject
        {
            ["id"] = id, ["season_number"] = season, ["episode_number"] = number, ["air_date"] = "2020-02-03",
            ["name"] = hasText ? (english ? "English " : "Local ") + id : "",
            ["overview"] = hasText && !(english && fromSeason && number == 8) ? (english ? "English plot " : "Local plot ") + id : "",
            ["vote_average"] = 8.24, ["vote_count"] = 40, ["still_path"] = "/still.jpg",
            ["guest_stars"] = Newtonsoft.Json.Linq.JArray.FromObject(new[] { new { name = "Guest", id = 22 } })
        };
        if (!fromSeason)
        {
            episode["external_ids"] = Newtonsoft.Json.Linq.JObject.FromObject(new { imdb_id = "tt" + id.ToString("D7"), tvdb_id = 10000 + id });
            episode["credits"] = Newtonsoft.Json.Linq.JObject.FromObject(new
            {
                cast = new[] { new { name = "Actor", character = "Lead", profile_path = "/lead.jpg", id = 21 } },
                crew = new[]
                {
                    new { name = "Writer", job = "Writer", department = "Writing" },
                    new { name = "Director", job = "Director", department = "Directing" }
                }
            });
        }
        return episode;
    }

#if !BASELINE
    static void VerifyAirDateIdentity()
    {
        using (var server = new Server())
        {
            var scraper = Configured(server);
            scraper.DefaultLanguage = "en-US";
            var fields = new Structures.ScrapeOptions { bEpisodeTitle = true };
            const string seasonTwo = "{\"id\":51,\"season_number\":2,\"episodes\":[{\"season_number\":2,\"episode_number\":1,\"air_date\":\"2020-02-03\"}]}";
            server.ArtworkBody = path =>
                path.Contains("/tv/42?") ? Show.Replace("[{\"season_number\":1}]", "[{\"season_number\":1},{\"season_number\":2}]") :
                path.Contains("/tv/42/season/2?") ? seasonTwo : null;
            server.Clear();
            Check("same date in different seasons is ambiguous", scraper.GetInfo_TVEpisode(42, "2020-02-03", ref fields), null);
            Check("ambiguous date fetches both seasons and skips episode details", server.Targets.Count, 3);

            server.ResponseStatus = path => path.Contains("/tv/42/season/2?") ? "404 Not Found" : null;
            Check("missing later season prevents confirming uniqueness", scraper.GetInfo_TVEpisode(42, "2020-02-03", ref fields), null);
            server.ResponseStatus = null;
            server.ArtworkBody = path =>
                path.Contains("/tv/42?") ? Show.Replace("[{\"season_number\":1}]", "[{\"season_number\":1},{\"season_number\":2}]") :
                path.Contains("/tv/42/season/2?") ? seasonTwo.Replace("2020-02-03", "2020-02-04") : null;
            server.Clear();
            var result = scraper.GetInfo_TVEpisode(42, "2020-02-03", ref fields);
            Check("unique date still returns the correct episode ID", result.UniqueIDs.TMDbId, 43);
            Check("date evidence is captured when the metadata date field is disabled", result.ConfirmedAirDateLookup && result.Aired == "2020-02-03", true);
            Check("standalone result identifies the scoped show", result.ScrapedParentIds.TMDbId, 42);
            Check("request locale is kept separate from verified returned language", result.ScrapedFieldLanguages["Title"], "requested:en-US");
            Check("details are retrieved after all seasons have been checked", server.Targets.Last().Contains("/episode/2?"), true);
        }
    }

    static void VerifyDetails()
    {
        using (var server = new Server())
        {
            var scraper = Configured(server);
            scraper.DefaultLanguage = "de-DE";
            server.Clear();
            var onlyTitle = new Structures.ScrapeOptions { bMainTitle = true };
            var movie = scraper.GetInfo_Movie("42", onlyTitle, false);
            Check("localized title", movie.Title, "Localized");
            Check("movie IMDb identity retained", movie.UniqueIDs.IMDbId, "tt1234567");
            Check("title-only details omit unused appended payloads", server.Targets.Single().Contains("append_to_response"), false);

            server.Clear();
            var extras = new Structures.ScrapeOptions { bMainTitle = true, bMainActors = true, bMainTrailer = true, bMainCertifications = true };
            movie = scraper.GetInfo_Movie("42", extras, false);
            Check("English trailer recovered", movie.Trailer, "http://www.youtube.com/watch?v=fixture-trailer");
            Check("movie append retains requested sections", server.Targets.First().Contains("credits") &&
                server.Targets.First().Contains("releases") && server.Targets.First().Contains("videos"), true);
            Check("English fallback fetches only the videos append", server.Targets.Last().Contains("videos") &&
                !server.Targets.Last().Contains("credits") && !server.Targets.Last().Contains("releases"), true);

            server.Clear();
            var collection = new Structures.ScrapeOptions { bMainTitle = true, bMainCollectionID = true };
            movie = scraper.GetInfo_Movie("42", collection, false);
            Check("movie remains usable without collection details", movie.Title, "Localized");
            Check("base movie retains collection ID", movie.UniqueIDs.TMDbCollectionId, 90);

            // a movie without a plot in its own language
            string translations = null;
            server.ArtworkBody = path => !path.Contains("/movie/43?") ? null : "{\"id\":43,\"title\":\"No plot\"" + (path.Contains("translations") ? ",\"translations\":{\"translations\":[" + translations + "]}" : "") + "}";
            Func<string, string, string, string> text = (language, country, value) => "{\"iso_639_1\":\"" + language + "\",\"iso_3166_1\":\"" + country + "\",\"data\":{\"overview\":\"" + value + "\"}}";
            Func<string, string, EmberAPI.MediaContainers.Movie> plot = (language, second) =>
            {
                scraper.CreateAPI(new TMDB_Data.SpecialSettings { APIKey = "fixture", SecondLanguage = second }).GetAwaiter().GetResult();
                scraper.DefaultLanguage = language; server.Clear();
                return scraper.GetInfo_Movie("43", new Structures.ScrapeOptions { bMainPlot = true }, false);
            };
            translations = text("es", "MX", "Mexico") + "," + text("es", "ES", "Espana") + "," + text("en", "US", "") + "," + text("fr", "FR", "France");
            Check("no second language, no extra request", plot("en-US", "").PlotInSecondLanguage + server.Targets.Count, "1");
            var noPlot = plot("en-US", "es-ES");
            Check("plot in the second language", noPlot.PlotInSecondLanguage, "Espana");
            Check("it is kept apart from the plot in the first language", noPlot.Plot, "");
            Check("one more request", server.Targets.Count, 2);
            Check("another country of the second language", plot("en-US", "es-AR").PlotInSecondLanguage, "Mexico");
            Check("a language without a plot", plot("en-US", "pt-BR").PlotInSecondLanguage, "");
            translations += "," + text("pt", "PT", "Portugal");
            Check("the same language of another country goes first", plot("pt-BR", "es-ES").PlotInSecondLanguage, "Portugal");
            server.ArtworkBody = null;
            scraper.CreateAPI(Settings()).GetAwaiter().GetResult();

            scraper.DefaultLanguage = "en-US";
            server.Clear();
            var tvOptions = new Structures.ScrapeOptions { bEpisodePlot = true, bEpisodeTitle = true, bSeasonTitle = true };
            var episode = scraper.GetInfo_TVEpisode(42, "2020-02-03", ref tvOptions);
            Check("air-date lookup finds episode with complete metadata", episode.Plot, "Story");
            Check("episode IMDb ID retained", episode.UniqueIDs.IMDbId, "tt1000001");
            Check("episode TVDb ID retained", episode.UniqueIDs.TVDbId, 914);
            var targets = server.Targets.ToArray();
            Check("air-date lookup uses three requests", targets.Length, 3);
            Check("air-date season scan omits append", targets[1].Contains("append_to_response"), false);
            Check("episode appends IDs without unrequested credits", targets[2].Contains("external_ids") && !targets[2].Contains("credits"), true);
            server.Clear();
            var season = scraper.GetInfo_TVSeason(42, 1, ref tvOptions);
            Check("season metadata retained", season.Title, "Season one");
            Check("season TVDb identity retained", season.UniqueIDs.TVDbId, 913);
            Check("season reports the scoped parent used by its endpoint", season.ScrapedParentIds.TMDbId, 42);
            Check("requested locale is recorded without a returned-language claim", season.ScrapedFieldLanguages["Title"], "requested:en-US");
            Check("season omits unused credits", server.Targets.Single().Contains("credits"), false);

            scraper.DefaultLanguage = "pt-BR";
            server.ArtworkBody = path => !path.Contains("/tv/42/season/1?") ? null :
                path.Contains("language=pt-BR") ? "{\"id\":50,\"season_number\":1}" :
                "{\"id\":50,\"season_number\":1,\"name\":\"English fallback\"}";
            server.Clear();
            season = scraper.GetInfo_TVSeason(42, 1, ref tvOptions);
            Check("English season fallback remains available", season.Title, "English fallback");
            Check("English season fallback remains unverified language evidence", season.ScrapedFieldLanguages["Title"], "english-fallback-request");
            Check("season provenance adds no requests", server.Targets.Count, 2);
            server.ArtworkBody = null;
            scraper.DefaultLanguage = "en-US";

            server.Clear();
            var mod = new Structures.ScrapeModifiers();
            var tv = new Structures.ScrapeOptions { bMainPlot = true, bMainTitle = true };
            Check("English primary still provides show ID", scraper.GetInfo_TVShow(42, ref mod, ref tv, false).UniqueIDs.TMDbId, 42);
            Check("English primary never requests same fallback", server.Targets.Count, 1);
        }
    }

    static void VerifyYearFallback()
    {
        using (var server = new Server { DeviantSearch = true })
        {
            var scraper = Configured(server);
            scraper.DefaultLanguage = "de-DE";
            server.Clear();
            Check("adjacent-year pagination returned both film candidates", Search(scraper, "SearchMovie", "Fixture", 1994).Length, 2);
            var targets = server.Targets.ToArray();
            Check("successful adjacent year reused for later page", targets.Last().Contains("year=1993") && targets.Last().Contains("page=2"), true);
            Check("preferred locale tried first for adjacent year", targets.Last().Contains("language=de-DE"), true);
            Check("no extra page after adjacent-year results", targets.Length, 4);

            var shows = Search(scraper, "SearchTVShow", "Fixture");
            var blank = (EmberAPI.MediaContainers.TVShow)shows[1];
            Check("missing title never inherits prior result", blank.TitleSpecified, false);
            Check("missing date never inherits prior result", blank.PremieredSpecified, false);
        }
    }

    static void VerifyDeadlineAndCancellation()
    {
        using (var server = new Server { Delay = 1800 })
        {
            Func<string, TMDbClient> create = key => new TMDbClient(key, false, server.Host);
            var scraper = (Scraper)Activator.CreateInstance(typeof(Scraper), Private, null,
                new object[] { create, TimeSpan.FromMilliseconds(400) }, null);
            var timer = Stopwatch.StartNew();
            scraper.CreateAPI(Settings()).GetAwaiter().GetResult();
            Check("config deadline leaves the client unavailable", scraper.IsClientCreated, false);
            Check("startup config finishes within budget", timer.ElapsedMilliseconds < 1100, true);
            Check("startup timeout made no follow-up request", server.Targets.Count, 1);
        }
        using (var server = new Server())
        {
            var module = new TMDB_Data();
            SetSettings(module, "_SpecialSettings_Movie");
            typeof(TMDB_Data).GetField("_TMDBAPI_Movie", Private).SetValue(module, Configured(server, 400));
            TMDB_Data.ConfigScrapeOptions_Movie = new Structures.ScrapeOptions { bMainTitle = true };
            server.Delay = 1800;
            var movie = new Database.DBElement(Enums.ContentType.Movie) { Language = "en-US", Movie = new EmberAPI.MediaContainers.Movie() };
            movie.Movie.UniqueIDs.TMDbId = 42;
            var mod = new Structures.ScrapeModifiers { MainNFO = true };
            var type = Enums.ScrapeType.AllAuto;
            var options = TMDB_Data.ConfigScrapeOptions_Movie;
            var timer = Stopwatch.StartNew();
            var result = module.Scraper_Movie(ref movie, ref mod, ref type, ref options);
            var elapsed = timer.ElapsedMilliseconds;
            Check("deadline reported as retrieval failure", result.RetrievalFailed && !result.Cancelled, true);
            Check("slow request stopped", elapsed < 1100, true);
            Console.WriteLine("Movie detail deadline: {0} ms (400 ms fixture budget).", elapsed);
        }
        using (var server = new Server())
        using (var cancellation = new CancellationTokenSource())
        {
            var module = new TMDB_Data();
            SetSettings(module, "_SpecialSettings_Movie");
            Func<string, TMDbClient> create = key => new TMDbClient(key, false, server.Host);
            var scraper = (Scraper)Activator.CreateInstance(typeof(Scraper), Private, null, new object[] { create }, null);
            typeof(TMDB_Data).GetField("_TMDBAPI_Movie", Private).SetValue(module, scraper);
            server.Delay = 1200;
            module.ScraperEnabled_Movie = true;
            var movie = new Database.DBElement(Enums.ContentType.Movie)
            {
                Language = "de-DE", Movie = new EmberAPI.MediaContainers.Movie { Title = "Existing" }
            };
            movie.Movie.UniqueIDs.TMDbId = 42;
            var mod = new Structures.ScrapeModifiers { MainNFO = true };
            var type = Enums.ScrapeType.AllAuto;
            var options = new Structures.ScrapeOptions { bMainTitle = true };
            var provider = (Interfaces.CancellableMovieMetadataProvider)module;
            var task = Task.Run(() => provider.ScrapeMovie(ref movie, ref mod, ref type, ref options,
                () => cancellation.IsCancellationRequested));
            Check("movie initialization request started", server.Started.Wait(2000), true);
            var timer = Stopwatch.StartNew();
            cancellation.Cancel();
            Check("movie worker cancels configuration wait", task.GetAwaiter().GetResult().Cancelled, true);
            Check("movie cancels without waiting for shared configuration", timer.ElapsedMilliseconds < 900, true);
            scraper.CreateAPI(Settings()).GetAwaiter().GetResult();
            Check("shared initialization can finish for the next movie", scraper.IsClientCreated, true);
            Check("cancelled movie never requests details", server.Targets.Count, 1);
        }
        using (var server = new Server())
        using (var cancellation = new CancellationTokenSource())
        {
            var module = new TMDB_Data();
            SetSettings(module, "_SpecialSettings_TV");
            typeof(TMDB_Data).GetField("_TMDBAPI_TV", Private).SetValue(module, Configured(server));
            module.ScraperEnabled_TV = true;
            var manager = new ModulesManager();
            manager.externalScrapersModules_Data_TV.Add(new ModulesManager._externalScraperModuleClass_Data_TV { ProcessorModule = module });
            var episode = new Database.DBElement(Enums.ContentType.TVEpisode)
            {
                IsOnline = true, Language = "de-DE", TVShow = new EmberAPI.MediaContainers.TVShow(),
                TVEpisode = new EmberAPI.MediaContainers.EpisodeDetails { Season = 1, Episode = 2, Plot = "Existing" }
            };
            episode.TVShow.UniqueIDs.TMDbId = 42;
            server.Clear();
            server.Delay = 1800;
            var task = Task.Run(() => manager.ScrapeData_TVEpisodeWithOutcome(ref episode, new Structures.ScrapeOptions(), false,
                () => cancellation.IsCancellationRequested));
            Check("episode request started", server.Started.Wait(2000), true);
            var timer = Stopwatch.StartNew();
            cancellation.Cancel();
            Check("TV coordinator observes explicit cancellation", task.GetAwaiter().GetResult(), ModulesManager.MetadataScrapeOutcome.Cancelled);
            Check("cancellation stops active request", timer.ElapsedMilliseconds < 1100, true);
            Check("cancelled TV episode keeps existing metadata", episode.TVEpisode.Plot, "Existing");
            Check("no later request after cancellation", server.Targets.Count, 1);
            Console.WriteLine("TV cancellation: {0} ms.", timer.ElapsedMilliseconds);
        }
    }
#endif

    static void SetSettings(TMDB_Data module, string field)
    {
        typeof(TMDB_Data).GetField(field, Private).SetValue(module, Settings());
    }

    static clsAPITMDB ConfiguredArtwork(Server server, bool baseline, int? catalogMs = null)
    {
        if (baseline)
        {
            var artwork = new clsAPITMDB();
            var client = LookupClient(typeof(clsAPITMDB), "fixture", server);
            client.GetConfigAsync().GetAwaiter().GetResult();
            typeof(clsAPITMDB).GetField("_client", Private).SetValue(artwork, client);
            return artwork;
        }

        var configured = NewArtwork(server, 2000, 5000, catalogMs);
        configured.CreateAPI(new TMDB_Image.AddonSettings { APIKey = "fixture" }).GetAwaiter().GetResult();
        return configured;
    }

    static clsAPITMDB NewArtwork(Server server, int requestMs, int traversalMs, int? catalogMs = null)
    {
        Func<string, TMDbClient> create = key => LookupClient(typeof(clsAPITMDB), key, server);
        var args = new object[] { create, TimeSpan.FromMilliseconds(requestMs), TimeSpan.FromMilliseconds(traversalMs) };
        if (catalogMs.HasValue) args = args.Concat(new object[] { TimeSpan.FromMilliseconds(catalogMs.Value) }).ToArray();
        return (clsAPITMDB)Activator.CreateInstance(typeof(clsAPITMDB), Private, null, args, null);
    }

    static void SetArtworkSettings(TMDB_Image module, string mediaType, clsAPITMDB artwork, string key = "fixture")
    {
        typeof(TMDB_Image).GetField("_TMDBAPI_" + mediaType, Private).SetValue(module, artwork);
        typeof(TMDB_Image).GetField("_SpecialSettings_" + mediaType, Private)
            .SetValue(module, new TMDB_Image.AddonSettings { APIKey = key });
    }

#if !BASELINE
    static void VerifyArtworkCache()
    {
        const string catalog = "{\"id\":42,\"posters\":[{\"file_path\":\"/en.jpg\",\"iso_639_1\":\"en\"},{\"file_path\":\"/neutral.jpg\"}],\"backdrops\":[{\"file_path\":\"/fanart.jpg\"}]}";
        const string stills = "{\"id\":43,\"stills\":[{\"file_path\":\"/still1.jpg\"},{\"file_path\":\"/still2.jpg\"}]}";
        var poster = new Structures.ScrapeModifiers { MainPoster = true };
        var backdrop = new Structures.ScrapeModifiers { MainFanart = true };
        var episodeMods = new Structures.ScrapeModifiers { MainFanart = true, EpisodePoster = true };
        using (var server = new Server())
        {
            bool empty = false;
            server.ArtworkBody = path =>
            {
                if (path.Contains("/episode/")) return stills;
                if (path.Contains("/season/"))
                    return "{\"episodes\":[{\"season_number\":1,\"episode_number\":2,\"still_path\":\"/still1.jpg\"}]" +
                        (path.Contains("append_to_response=images") ? ",\"images\":" + catalog : "") + "}";
                if (path.Contains("/tv/42?"))
                    return "{\"id\":42,\"seasons\":[{\"season_number\":1},{\"season_number\":2}]" +
                        (path.Contains("append_to_response=images") ? ",\"images\":" +
                            (path.Contains("language=de-DE") ? catalog.Replace("/fanart.jpg", "/de.jpg") : catalog) : "") + "}";
                if (path.Contains("/images?")) return empty ? "{\"posters\":[],\"backdrops\":[]}" : catalog;
                return null;
            };

            var settings = new TMDB_Image.AddonSettings { APIKey = "fixture" };
            var cold = NewArtwork(server, 1200, 5000);
            cold.CreateAPI(settings).GetAwaiter().GetResult();
            server.Clear();
            cold.GetImages_Movie_MovieSet(42, poster, Enums.ContentType.Movie);
            cold.GetImages_Movie_MovieSet(42, backdrop, Enums.ContentType.Movie);
            Check("two cold movie projections send two requests", server.Targets.Count, 2);

            var cached = NewArtwork(server, 1200, 5000, 300000);
            cached.CreateAPI(settings).GetAwaiter().GetResult();
            server.Clear();
            var first = cached.GetImages_Movie_MovieSet(42, poster, Enums.ContentType.Movie);
            Check("movie catalog retains localized and neutral posters", first.MainPosters.Select(x => x.ShortLang).SequenceEqual(new[] { "en", "" }), true);
            first.MainPosters[0].URLThumb = "changed";
            first.MainPosters.Clear();
            Check("cached movie projects fresh candidates", cached.GetImages_Movie_MovieSet(42, poster, Enums.ContentType.Movie).MainPosters.First().URLThumb,
                "https://images.example/w185/en.jpg");
            Check("cached movie has backdrop candidates after a poster-only lookup", cached.GetImages_Movie_MovieSet(42, backdrop, Enums.ContentType.Movie).MainFanarts.Count, 1);
            Check("repeated movie projections send one request", server.Targets.Count, 1);
            cached.GetImages_Movie_MovieSet(42, poster, Enums.ContentType.MovieSet);
            Check("a collection with the same numeric ID uses its own catalog", server.Targets.Count(path => path.Contains("/collection/42/images?")), 1);
            cached.GetImages_Movie_MovieSet(42, poster, Enums.ContentType.MovieSet);
            Check("collection catalog is reused", server.Targets.Count, 2);

            var module = new TMDB_Image();
            SetArtworkSettings(module, "TV", cached);
            TMDB_Image.ConfigModifier_TV = new Structures.ScrapeModifiers { MainFanart = true, EpisodePoster = true, SeasonPoster = true };
            var show = LookupShow();
            show.TVShow.UniqueIDs.TMDbId = 42;
            var episode = new Database.DBElement(Enums.ContentType.TVEpisode)
                { TVShow = show.TVShow, TVEpisode = new EmberAPI.MediaContainers.EpisodeDetails { Season = 1, Episode = 2 } };
            var firstEpisode = MeasureArtwork(module, server, episode, episodeMods, "Cold episode and show catalogs", 2);
            Check("full episode still catalog is retained", firstEpisode.EpisodePosters.Count, 2);
            episode.TVEpisode.Episode = 3;
            MeasureArtwork(module, server, episode, episodeMods, "Another episode using cached show fanart", 1);
            episode.TVEpisode.Season = 2;
            Check("same episode number in another season uses its own still catalog",
                MeasureArtwork(module, server, episode, episodeMods, "Episode in another season", 1).EpisodePosters.All(x => x.Season == 2), true);
            var warmEpisode = MeasureArtwork(module, server, episode, episodeMods, "Repeated episode and show catalogs", 0);
            Check("repeated episode keeps both stills and fanart", warmEpisode.EpisodePosters.Count + warmEpisode.MainFanarts.Count, 3);

            var client = (TMDbClient)typeof(clsAPITMDB).GetField("_client", Private).GetValue(cached);
            client.DefaultLanguage = "de-DE";
            var localized = MeasureArtwork(module, server, episode, backdrop, "Show catalog in another language", 1);
            Check("new language reaches the upstream query", server.Targets.Single().Contains("language=de-DE"), true);
            Check("new language uses its own response", localized.MainFanarts.Single().URLThumb, "https://images.example/w300/de.jpg");
            MeasureArtwork(module, server, episode, backdrop, "Repeated show catalog in the same language", 0);

            var season = new Database.DBElement(Enums.ContentType.TVSeason)
                { TVShow = show.TVShow, TVSeason = new EmberAPI.MediaContainers.SeasonDetails { Season = 1 } };
            var seasonPoster = new Structures.ScrapeModifiers { SeasonPoster = true };
            MeasureArtwork(module, server, season, seasonPoster, "Cold season catalog", 1);
            Check("season catalog is reused", MeasureArtwork(module, server, season, seasonPoster, "Repeated season catalog", 0).SeasonPosters.Count, 2);
            MeasureArtwork(module, server, season, new Structures.ScrapeModifiers { EpisodePoster = true }, "Season details without the images append", 1);
            MeasureArtwork(module, server, season, seasonPoster, "Season images remain separately cached", 0);

            cached.CreateAPI(new TMDB_Image.AddonSettings { APIKey = "fixture-new" }).GetAwaiter().GetResult();
            server.Clear();
            cached.GetImages_Movie_MovieSet(42, poster, Enums.ContentType.Movie);
            Check("a credential change fetches a fresh catalog", server.Targets.Single().Contains("api_key=fixture-new"), true);
            empty = true;
            Check("empty catalog has no artwork", cached.GetImages_Movie_MovieSet(70, poster, Enums.ContentType.Movie).MainPosters.Count, 0);
            empty = false;
            Check("empty catalog can be retried", cached.GetImages_Movie_MovieSet(70, poster, Enums.ContentType.Movie).MainPosters.Count, 2);
            server.ResponseStatus = path => path.Contains("/movie/72/images?") ? "503 Service Unavailable" : null;
            Check("catalog HTTP failure has no artwork", cached.GetImages_Movie_MovieSet(72, poster, Enums.ContentType.Movie).MainPosters.Count, 0);
            server.ResponseStatus = null;
            Check("failed catalog can be retried", cached.GetImages_Movie_MovieSet(72, poster, Enums.ContentType.Movie).MainPosters.Count, 2);

            server.Clear();
            server.ResponseDelay = path => path.Contains("/movie/71/images?") ? 1500 : 0;
            using (var cancel = new CancellationTokenSource())
            {
                var pending = Task.Run(() => cached.GetImages_Movie_MovieSet(71, poster, Enums.ContentType.Movie, () => cancel.IsCancellationRequested));
                Check("cold request is active", server.Started.Wait(1500), true);
                cancel.Cancel();
                try { pending.GetAwaiter().GetResult(); throw new Exception("Cancellation did not propagate."); }
                catch (OperationCanceledException) { Check("active catalog request cancels", true, true); }
                server.ResponseDelay = null;
                Check("cancelled catalog is retried", cached.GetImages_Movie_MovieSet(71, poster, Enums.ContentType.Movie).MainPosters.Count, 2);
                Check("cancel and retry each issued one request", server.Targets.Count, 2);
                try
                {
                    cached.GetImages_Movie_MovieSet(71, poster, Enums.ContentType.Movie, () => true);
                    throw new Exception("Warm cache ignored cancellation.");
                }
                catch (OperationCanceledException) { Check("warm cache respects cancellation", server.Targets.Count, 2); }
            }

            var shortLived = NewArtwork(server, 1200, 5000, 300);
            shortLived.CreateAPI(settings).GetAwaiter().GetResult();
            server.Clear();
            shortLived.GetImages_Movie_MovieSet(42, poster, Enums.ContentType.Movie);
            shortLived.GetImages_Movie_MovieSet(42, poster, Enums.ContentType.Movie);
            Check("entry is reused within its lifetime", server.Targets.Count, 1);
            Thread.Sleep(400);
            shortLived.GetImages_Movie_MovieSet(42, poster, Enums.ContentType.Movie);
            Check("entry is fetched again after expiration", server.Targets.Count, 2);

            server.Clear();
            for (int id = 1000; id <= 1128; id++) cached.GetImages_Movie_MovieSet(id, poster, Enums.ContentType.Movie);
            cached.GetImages_Movie_MovieSet(1128, poster, Enums.ContentType.Movie);
            Check("newest catalog survives capacity eviction", server.Targets.Count, 129);
            cached.GetImages_Movie_MovieSet(1000, poster, Enums.ContentType.Movie);
            Check("oldest catalog is fetched after exceeding 128 entries", server.Targets.Count, 130);
        }
    }

    static void VerifyArtworkRequests(bool baseline)
    {
        const string catalog = "{\"id\":42,\"posters\":[{\"file_path\":\"/poster.jpg\"}],\"backdrops\":[{\"file_path\":\"/fanart.jpg\"}]}";
        const string stills = "{\"id\":43,\"stills\":[{\"file_path\":\"/still1.jpg\"},{\"file_path\":\"/still2.jpg\"}]}";
        using (var server = new Server { Delay = 20 })
        {
            server.ArtworkBody = path =>
            {
                if (path.Contains("/episode/2/images?")) return stills;
                if (path.Contains("/season/"))
                {
                    int number = int.Parse(path.Split(new[] { "/season/" }, StringSplitOptions.None)[1].Split('?')[0]);
                    string images = path.Contains("append_to_response=images") ? ",\"images\":" + catalog : "";
                    return "{\"episodes\":[{\"season_number\":" + number +
                        ",\"episode_number\":2,\"still_path\":\"/still1.jpg\"}]" + images + "}";
                }
                if (!path.Contains("/tv/42?")) return null;
                string seasons = string.Join(",", Enumerable.Range(0, 13).Select(n => "{\"season_number\":" + n + "}"));
                return "{\"id\":42,\"seasons\":[" + seasons + "]" +
                    (path.Contains("append_to_response=images") ? ",\"images\":" + catalog : "") + "}";
            };
            var module = new TMDB_Image();
            var artwork = NewArtwork(server, 2000, 5000);
            SetArtworkSettings(module, "TV", artwork);
            artwork.CreateAPI(new TMDB_Image.AddonSettings { APIKey = "fixture" }).GetAwaiter().GetResult();
            TMDB_Image.ConfigModifier_TV = new Structures.ScrapeModifiers
                { MainPoster = true, MainFanart = true, SeasonPoster = true, EpisodePoster = true };
            var show = LookupShow();
            show.TVShow.UniqueIDs.TMDbId = 42;
            var season = new Database.DBElement(Enums.ContentType.TVSeason)
                { TVShow = show.TVShow, TVSeason = new EmberAPI.MediaContainers.SeasonDetails { Season = 6 } };
            var episode = new Database.DBElement(Enums.ContentType.TVEpisode)
                { TVShow = show.TVShow, TVEpisode = new EmberAPI.MediaContainers.EpisodeDetails { Season = 6, Episode = 2 } };

            var art = MeasureArtwork(module, server, season, new Structures.ScrapeModifiers { SeasonPoster = true },
                "Standalone season posters", baseline ? 14 : 1);
            Check("selected season poster URL", art.SeasonPosters.Single(x => x.Season == 6).URLThumb, "https://images.example/w185/poster.jpg");
            if (!baseline) Check("only the selected season is present", art.SeasonPosters.Count, 1);

            var seasonMods = new Structures.ScrapeModifiers { SeasonPoster = true, MainFanart = true };
            season.TVSeason.Season = 0;
            art = MeasureArtwork(module, server, season, seasonMods, "Specials posters and show fanart", baseline ? 14 : 2);
            Check("specials poster remains available", art.SeasonPosters.Any(x => x.Season == 0), true);
            Check("season show backdrop fallback", art.MainFanarts.Single().URLThumb, "https://images.example/w300/fanart.jpg");
            if (!baseline) Check("specials traversal only visits season zero", art.SeasonPosters.Single().Season, 0);

            season.TVSeason.Season = -1;
            art = MeasureArtwork(module, server, season, new Structures.ScrapeModifiers { MainPoster = true, SeasonPoster = true },
                "All Seasons poster fallback", baseline ? 14 : 1);
            Check("All Seasons still has show poster fallback", art.MainPosters.Single().URLThumb, "https://images.example/w185/poster.jpg");
            if (!baseline) Check("All Seasons did not traverse regular seasons", art.SeasonPosters.Count, 0);

            art = MeasureArtwork(module, server, episode, new Structures.ScrapeModifiers { MainFanart = true },
                "Standalone episode fanart only", baseline ? 2 : 1);
            Check("episode backdrop fallback", art.MainFanarts.Single().URLThumb, "https://images.example/w300/fanart.jpg");
            Check("fanart-only scrape adds no episode stills", art.EpisodePosters.Count, 0);
            art = MeasureArtwork(module, server, episode, new Structures.ScrapeModifiers { MainFanart = true, EpisodePoster = true },
                "Standalone episode stills and fanart", baseline ? 15 : 2);
            Check("episode still catalog retains both choices", art.EpisodePosters.Select(x => x.URLThumb).SequenceEqual(
                new[] { "https://images.example/w185/still1.jpg", "https://images.example/w185/still2.jpg" }), true);
            Check("combined episode scrape retains show fanart", art.MainFanarts.Count, 1);

            art = MeasureArtwork(module, server, show, new Structures.ScrapeModifiers { EpisodePoster = true },
                "Whole-show episode stills", 14);
            Check("whole-show stills keep every season in order", art.EpisodePosters.Select(x => x.Season).SequenceEqual(Enumerable.Range(0, 13)), true);
            Check("only append image catalogs when needed", server.Targets.Count(path => path.Contains("append_to_response=images")), baseline ? 14 : 0);
            if (baseline) return;

            season.TVSeason.Season = 6;
            server.ResponseStatus = path => path.Contains("/season/6?") ? "404 Not Found" : null;
            art = MeasureArtwork(module, server, season, seasonMods, "Missing selected season with show fanart", 2);
            Check("missing selected season leaves show fanart available", art.SeasonPosters.Count == 0 && art.MainFanarts.Count == 1, true);
            server.ResponseStatus = null;

            server.Clear();
            server.ResponseDelay = path => path.Contains("/season/6?") ? 1500 : 0;
            using (var cancel = new CancellationTokenSource())
            {
                var provider = (Interfaces.CancellableArtworkProvider)module;
                var scrape = Task.Run(() => provider.ScrapeArtwork(ref season, ref art, seasonMods, () => cancel.IsCancellationRequested));
                Check("selected season request is active", server.Started.Wait(1500), true);
                cancel.Cancel();
                Check("selected season cancellation propagates", scrape.GetAwaiter().GetResult().Cancelled, true);
                Check("cancellation prevents the later show request", server.Targets.Count, 1);
                Check("cancelled season publishes no artwork", art.SeasonPosters.Count + art.MainFanarts.Count, 0);
            }
        }
    }

    static EmberAPI.MediaContainers.SearchResultsContainer MeasureArtwork(TMDB_Image module, Server server, Database.DBElement item,
        Structures.ScrapeModifiers modifiers, string label, int expectedRequests)
    {
        server.Clear();
        var art = new EmberAPI.MediaContainers.SearchResultsContainer();
        var timer = Stopwatch.StartNew();
        module.Scraper_TV(ref item, ref art, modifiers);
        Check(label + " request count", server.Targets.Count, expectedRequests);
        Console.WriteLine("{0}: {1} requests in {2} ms.", label, server.Targets.Count, timer.ElapsedMilliseconds);
        return art;
    }

    static void VerifyArtwork()
    {
        const string Catalog = "{\"id\":42,\"posters\":[{\"file_path\":\"/poster.jpg\"}],\"backdrops\":[{\"file_path\":\"/fanart.jpg\"}]}";
        const string Stills = "{\"id\":43,\"stills\":[{\"file_path\":\"/still1.jpg\"},{\"file_path\":\"/still2.jpg\"}]}";
        var mods = new Structures.ScrapeModifiers { MainPoster = true, MainFanart = true, SeasonPoster = true, EpisodePoster = true };
        TMDB_Image.ConfigModifier_Movie = mods;
        TMDB_Image.ConfigModifier_TV = mods;
        using (var releaseConfiguration = new ManualResetEventSlim())
        using (var server = new Server())
        {
            server.ArtworkBody = path => path.Contains("/images?") ? Catalog :
                path.Contains("/movie/tt1234567?") ? Movie : null;
            var module = new TMDB_Image();
            server.ResponseDelay = path =>
            {
                if (path.Contains("/configuration?")) releaseConfiguration.Wait(2500);
                return 0;
            };
            var artwork = NewArtwork(server, 1200, 1000);
            SetArtworkSettings(module, "Movie", artwork);
            module.ScraperEnabled_Movie = true;
            Check("startup configuration is active", server.Started.Wait(2000), true);

            var movie = new Database.DBElement(Enums.ContentType.Movie) { Movie = new EmberAPI.MediaContainers.Movie(), IsOnline = true };
            movie.Movie.UniqueIDs.TMDbId = 42;
            var manager = new ModulesManager();
            manager.externalScrapersModules_Image_Movie.Add(new ModulesManager._externalScraperModuleClass_Image_Movie { ProcessorModule = module });
            var art = new EmberAPI.MediaContainers.SearchResultsContainer();
            using (var cancel = new CancellationTokenSource())
            {
                int waiting = 0;
                var scrape = Task.Run(() => manager.ScrapeImage_Movie(ref movie, ref art, mods, false, () =>
                {
                    Interlocked.Increment(ref waiting);
                    return cancel.IsCancellationRequested;
                }));
                Check("movie entered initialization wait", SpinWait.SpinUntil(() => Volatile.Read(ref waiting) >= 6, 750), true);
                var timer = Stopwatch.StartNew();
                cancel.Cancel();
                Check("initialization wait can be cancelled", scrape.GetAwaiter().GetResult(), true);
                Check("initialization cancellation returns promptly", timer.ElapsedMilliseconds < 350, true);
                Check("cancelled waiter sends no catalog request", server.Targets.Any(path => path.Contains("/images?")), false);
            }
            releaseConfiguration.Set();
            module.Scraper_Movie(ref movie, ref art, mods);
            Check("foreground scrape uses pending configuration", server.Targets.Count(path => path.Contains("/configuration?")), 1);
            Check("foreground scrape received both artwork categories", art.MainPosters.Count + art.MainFanarts.Count, 2);
            Check("movie poster survives initialization wait", art.MainPosters.Single().URLThumb, "https://images.example/w185/poster.jpg");
            Check("movie backdrop survives initialization wait", art.MainFanarts.Single().URLOriginal, "https://images.example/original/fanart.jpg");

            server.Clear();
            server.ResponseDelay = path => 2200;
            var elapsed = Stopwatch.StartNew();
            Check("catalog timeout leaves the chain running", manager.ScrapeImage_Movie(ref movie, ref art, mods, false, () => false), false);
            Check("stalled catalog hits its deadline", elapsed.ElapsedMilliseconds >= 1050 && elapsed.ElapsedMilliseconds < 1850, true);
            Console.WriteLine("1200 ms movie catalog deadline returned in {0} ms.", elapsed.ElapsedMilliseconds);

            server.Clear();
            using (var cancel = new CancellationTokenSource())
            {
                art = new EmberAPI.MediaContainers.SearchResultsContainer();
                var scrape = Task.Run(() => manager.ScrapeImage_Movie(ref movie, ref art, mods, false, () => cancel.IsCancellationRequested));
                Check("movie catalog request is active", server.Started.Wait(2000), true);
                elapsed.Restart();
                cancel.Cancel();
                Check("active movie cancellation reaches the coordinator", scrape.GetAwaiter().GetResult(), true);
                Check("active movie cancellation clears candidates", art.MainPosters.Count, 0);
                Check("active movie cancellation is prompt", elapsed.ElapsedMilliseconds < 350, true);
                Console.WriteLine("Active movie cancellation returned in {0} ms.", elapsed.ElapsedMilliseconds);
            }

            server.ResponseDelay = null;
            var metadata = new TMDB_Data();
            SetSettings(metadata, "_SpecialSettings_Movie");
            typeof(TMDB_Data).GetField("_TMDBAPI_Movie", Private).SetValue(metadata, Configured(server, 1200));
            var registration = new ModulesManager._externalScraperModuleClass_Data_Movie { ProcessorModule = metadata };
            var providers = ModulesManager.Instance.externalScrapersModules_Data_Movie;
            providers.Add(registration);
            try
            {
                movie.Movie.UniqueIDs.TMDbId = -1;
                movie.Movie.UniqueIDs.IMDbId = "tt1234567";
                module.Scraper_Movie(ref movie, ref art, mods);
                Check("artwork still resolves a missing movie ID through the metadata provider", movie.Movie.UniqueIDs.TMDbId, 42);
                Check("movie artwork follows the resolved ID", art.MainPosters.Count, 1);

                movie.Movie.UniqueIDs.TMDbId = -1;
                server.Clear();
                server.ResponseDelay = path => path.Contains("/movie/tt1234567?") ? 2200 : 0;
                using (var cancel = new CancellationTokenSource())
                {
                    var scrape = Task.Run(() => manager.ScrapeImage_Movie(ref movie, ref art, mods, false, () => cancel.IsCancellationRequested));
                    Check("movie IMDb lookup is active", server.Started.Wait(2000), true);
                    elapsed.Restart();
                    cancel.Cancel();
                    Check("movie IMDb lookup can be cancelled", scrape.GetAwaiter().GetResult(), true);
                    Check("movie ID lookup cancellation is prompt", elapsed.ElapsedMilliseconds < 350, true);
                    Check("cancelled lookup preserves the missing ID", movie.Movie.UniqueIDs.TMDbId, -1);
                    Check("cancelled lookup sends no catalog request", server.Targets.Any(path => path.Contains("/images?")), false);
                }
            }
            finally { providers.Remove(registration); }
        }

        using (var server = new Server())
        {
            server.ArtworkBody = path =>
            {
                if (path.Contains("/episode/2/images?")) return Stills;
                if (path.Contains("/season/"))
                {
                    int season = int.Parse(path.Split(new[] { "/season/" }, StringSplitOptions.None)[1].Split('?')[0]);
                    return "{\"images\":" + Catalog + ",\"episodes\":[{\"season_number\":" + season +
                        ",\"episode_number\":2,\"still_path\":\"/still1.jpg\"}]}";
                }
                if (path.Contains("/tv/42?"))
                    return "{\"id\":42,\"images\":" + Catalog + ",\"seasons\":[{\"season_number\":1},{\"season_number\":2},{\"season_number\":3}]}";
                return null;
            };
            var module = new TMDB_Image();
            SetArtworkSettings(module, "TV", NewArtwork(server, 1200, 400));
            module.ScraperEnabled_TV = true;
            var show = LookupShow();
            show.TVShow.UniqueIDs.TMDbId = 42;
            show.IsOnline = true;
            var art = new EmberAPI.MediaContainers.SearchResultsContainer();
            module.Scraper_TV(ref show, ref art, mods);
            Check("healthy traversal keeps all season posters", art.SeasonPosters.Select(x => x.Season).SequenceEqual(new[] { 1, 2, 3 }), true);
            Check("healthy traversal keeps all episode stills", art.EpisodePosters.Select(x => x.Season).SequenceEqual(new[] { 1, 2, 3 }), true);
            Check("healthy traversal keeps show posters and backdrops", art.MainPosters.Count + art.MainFanarts.Count, 2);
            var episode = new Database.DBElement(Enums.ContentType.TVEpisode)
            {
                TVShow = show.TVShow,
                TVEpisode = new EmberAPI.MediaContainers.EpisodeDetails { Season = 1, Episode = 2 }
            };
            module.Scraper_TV(ref episode, ref art, new Structures.ScrapeModifiers { EpisodePoster = true });
            Check("standalone episode retains every still", art.EpisodePosters.Count, 2);

            server.ResponseStatus = path => path.Contains("/season/2?") ? "404 Not Found" : null;
            module.Scraper_TV(ref show, ref art, mods);
            Check("a missing season leaves earlier and later artwork available", art.SeasonPosters.Select(x => x.Season).SequenceEqual(new[] { 1, 3 }), true);
            server.ResponseStatus = null;

            server.Clear();
            server.ResponseDelay = path => path.Contains("/season/2?") ? 2000 : 0;
            var timer = Stopwatch.StartNew();
            module.Scraper_TV(ref show, ref art, mods);
            Check("season deadline keeps already collected season and episode art", art.SeasonPosters.Single().Season + art.EpisodePosters.Single().Season, 2);
            Check("season deadline also keeps show artwork", art.MainPosters.Count + art.MainFanarts.Count, 2);
            Check("season traversal budget terminates before the individual deadline", timer.ElapsedMilliseconds < 1000, true);
            Check("budget prevents dispatch of later seasons", server.Targets.Any(path => path.Contains("/season/3?")), false);
            Console.WriteLine("400 ms season traversal budget returned in {0} ms.", timer.ElapsedMilliseconds);

            server.Clear();
            using (var cancel = new CancellationTokenSource())
            {
                var manager = new ModulesManager();
                manager.externalScrapersModules_Image_TV.Add(new ModulesManager._externalScraperModuleClass_Image_TV { ProcessorModule = module });
                art = new EmberAPI.MediaContainers.SearchResultsContainer();
                var scrape = Task.Run(() => manager.ScrapeImage_TV(ref show, ref art, mods, false, () => cancel.IsCancellationRequested));
                Check("second season request is active", SpinWait.SpinUntil(() => server.Targets.Any(path => path.Contains("/season/2?")), 1500), true);
                timer.Restart();
                cancel.Cancel();
                Check("active TV cancellation reaches the coordinator", scrape.GetAwaiter().GetResult(), true);
                Check("active TV cancellation discards partial candidates", art.MainPosters.Count + art.SeasonPosters.Count, 0);
                Check("active TV cancellation sends no later requests", server.Targets.Count, 3);
                Check("active TV cancellation is prompt", timer.ElapsedMilliseconds < 350, true);
                Console.WriteLine("Active season cancellation returned in {0} ms.", timer.ElapsedMilliseconds);
            }
        }
    }
#endif
    static TMDB_Data.SpecialSettings Settings()
    {
        return new TMDB_Data.SpecialSettings { APIKey = "fixture", FallBackEng = true, SearchDeviant = true };
    }
    static Scraper Configured(Server server, int timeout = 0)
    {
        Func<string, TMDbClient> create = key => LookupClient(typeof(Scraper), key, server);
        object[] args = timeout == 0 ? new object[] { create } : new object[] { create, TimeSpan.FromMilliseconds(timeout) };
        var scraper = (Scraper)Activator.CreateInstance(typeof(Scraper), Private, null, args, null);
        scraper.CreateAPI(Settings()).GetAwaiter().GetResult();
        Check("TMDb configured", scraper.IsClientCreated, true);
        return scraper;
    }
    static object[] Search(Scraper scraper, string name, params object[] args)
    {
        var result = typeof(Scraper).GetMethod(name, Private).Invoke(scraper, args);
        return ((IEnumerable)result.GetType().GetProperty("Matches").GetValue(result)).Cast<object>().ToArray();
    }
    static void Check(string label, object actual, object expected)
    {
        if (!Equals(actual, expected)) throw new Exception(label + ": expected [" + expected + "], got [" + actual + "]");
        assertions++;
    }

    sealed class Server : IDisposable
    {
        readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        readonly Thread accept;
        int activeEpisodeResponses;
        public volatile bool EpisodesOverlapped;
        public readonly ConcurrentQueue<string> Targets = new ConcurrentQueue<string>();
        public readonly ManualResetEventSlim Started = new ManualResetEventSlim();
        public int Delay;
        public Func<string, int> ResponseDelay;
        public Func<string, string> ResponseStatus;
        public Func<string, string> TvEpisodeBody;
        public Func<string, string> ArtworkBody;
        public Func<string, string> ForkyBody;
        public bool DeviantSearch { get; set; }
        public bool MissingEnglishShow;
        public string FindBody;
        public string Host { get { return "127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port; } }

        public Server()
        {
            listener.Start();
            accept = new Thread(Accept) { IsBackground = true };
            accept.Start();
        }
        public void Clear()
        {
            string ignored;
            while (Targets.TryDequeue(out ignored)) { }
            Started.Reset();
        }
        void Accept()
        {
            while (true)
            {
                TcpClient client;
                try { client = listener.AcceptTcpClient(); }
                catch (SocketException) { return; }
                ThreadPool.QueueUserWorkItem(_ => Reply(client));
            }
        }
        void Reply(TcpClient client)
        {
            try
            {
                using (client)
                using (var stream = client.GetStream())
                using (var reader = new StreamReader(stream, Encoding.ASCII))
                {
                    var target = (reader.ReadLine() ?? "").Split(' ').ElementAtOrDefault(1) ?? "";
                    for (string header = reader.ReadLine(); !String.IsNullOrEmpty(header); header = reader.ReadLine()) { }
                    Targets.Enqueue(target);
                    Started.Set();
                    bool episode = target.Contains("/episode/");
                    if (episode && Interlocked.Increment(ref activeEpisodeResponses) > 1) EpisodesOverlapped = true;
                    Thread.Sleep(ResponseDelay == null ? Delay : ResponseDelay(target));
                    if (episode) Interlocked.Decrement(ref activeEpisodeResponses);
                    var response = Body(target);
                    var bytes = Encoding.UTF8.GetBytes(response ?? "{}");
                    var status = ResponseStatus?.Invoke(target) ?? (response == null ? "404 Not Found" : "200 OK");
                    var headers = Encoding.ASCII.GetBytes("HTTP/1.1 " + status +
                        "\r\nContent-Type: application/json\r\nContent-Length: " + bytes.Length + "\r\nConnection: close\r\n\r\n");
                    stream.Write(headers, 0, headers.Length);
                    stream.Write(bytes, 0, bytes.Length);
                }
            }
            catch (IOException) { } // Cancellation closes the HTTP socket.
        }
        string Body(string path)
        {
            var artwork = ArtworkBody?.Invoke(path);
            if (artwork != null) return artwork;
            if (ForkyBody != null && (path.Contains("/tv/95268?") || path.Contains("/tv/323849?") || path.Contains("/find/")))
                return ForkyBody(path);
            if (TvEpisodeBody != null && path.Contains("/tv/4614")) return TvEpisodeBody(path);
            if (path.Contains("/configuration?")) return Config;
            if (path.Contains("/find/")) return FindBody;
            if (path.Contains("/search/movie?"))
            {
                if (DeviantSearch && !path.Contains("year=1993")) return "{\"results\":[],\"total_pages\":0,\"total_results\":0}";
                return "{\"results\":[{\"id\":42,\"title\":\"Fixture\",\"release_date\":\"1994-01-01\"}],\"total_pages\":" +
                    (DeviantSearch ? "2" : "1") + ",\"total_results\":1}";
            }
            if (path.Contains("/search/tv?"))
                return "{\"results\":[{\"id\":42,\"name\":\"Fixture\",\"first_air_date\":\"2020-01-01\"},{\"id\":44}],\"total_pages\":1,\"total_results\":2}";
            if (path.Contains("/movie/42?"))
                return path.Contains("language=en-US") ? Movie.TrimEnd('}') + "},\"videos\":{\"results\":[{\"site\":\"YouTube\",\"type\":\"Trailer\",\"key\":\"fixture-trailer\"}]}}" : Movie;
            if (path.Contains("/tv/42/season/1/episode/2?")) return Episode;
            if (path.Contains("/tv/42/season/1?"))
                return "{\"id\":50,\"season_number\":1,\"name\":\"Season one\",\"external_ids\":{\"tvdb_id\":913},\"episodes\":[{\"season_number\":1,\"episode_number\":2,\"air_date\":\"2020-02-03\"}]}";
            if (path.Contains("/tv/42?"))
            {
                if (path.Contains("append_to_response=images"))
                    return "{\"id\":42,\"images\":{\"posters\":[{\"file_path\":\"/fixture.jpg\",\"width\":600,\"height\":900}]}}";
                return MissingEnglishShow && path.Contains("language=en-US") ? null : Show;
            }
            return null;
        }
        public void Dispose()
        {
            listener.Stop();
            accept.Join();
        }
    }
}
