extern alias TMDbData;
extern alias IMDbData;

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Serialization;
using EmberAPI;
using Newtonsoft.Json;
using ScraperModule;
using TMDbLib.Client;
using TraktNet;
using TraktNet.Requests.Handler;
using IMDB_Data = IMDbData::ScraperModule.IMDB_Data;
using TMDB_Data = TMDbData::ScraperModule.TMDB_Data;
using TMDbScraper = TMDbData::ScraperModule.Scraper;
using Movie = EmberAPI.MediaContainers.Movie;
using Rating = EmberAPI.MediaContainers.RatingDetails;
using Outcome = EmberAPI.ModulesManager.MetadataScrapeOutcome;

// Run against Release x86 assemblies in a disposable directory with Translations,
// Profiles/Default, and the application's assembly binding redirects.
// Reference the TMDb and IMDb provider assemblies with TMDbData and IMDbData aliases.
static class MovieMetadataPilot
{
    const string ImdbId = "tt1234567";
    const string ExistingTitle = "Existing title";
    static int checks;
    static readonly Structures.ScrapeOptions Fields = new Structures.ScrapeOptions
    {
        bMainTitle = true, bMainRating = true, bMainGenres = true
    };

    static void Main()
    {
        Check("x86 runtime", Environment.Is64BitProcess, false);
        Check("parallel disabled by default", Master.eSettings.MovieScraperParallel, false);
        VerifySettingsMigration();
        WebRequest.DefaultWebProxy = null;
        Master.eSettings.MovieScraperTitle = true;
        Master.eSettings.MovieScraperGenre = true;
        Master.eSettings.MovieScraperRating = true;
        ThreadPool.SetMinThreads(16, 16);

        Run("warm-up", false);
        var serial = Run("serial", false);
        var parallel = Run("parallel", true);
        Check("same merged metadata", parallel.Metadata, serial.Metadata);
        Check("successful fixture data", parallel.Metadata, "Fixture title|Thriller|8.2|tt1234567");
        Check("serial peak", serial.Peak, 1);
        Check("parallel peak", parallel.Peak, 2);
        Check("parallel saves time", parallel.Elapsed < serial.Elapsed, true);
        Check("one OMDb and two OFDb requests", parallel.Requests, 3);
        Check("same request count in serial", serial.Requests, parallel.Requests);
        Check("downstream observes applied OFDb title", parallel.DownstreamTitle, "Fixture title");
        Check("all requests use the same movie identity", parallel.CorrectId, true);

        var reverse = Run("reversed order", true, reverse: true, initialTitle: "Preferred earlier title");
        var reverseSerial = Run("reversed serial", false, reverse: true, initialTitle: "Preferred earlier title");
        Check("reverse order overlaps", reverse.Peak, 2);
        Check("first provider retains field priority", reverse.Metadata, "Preferred earlier title|Thriller|8.2|tt1234567");
        Check("reverse order merge equivalent", reverse.Metadata, reverseSerial.Metadata);
        Check("downstream still sees latest title", reverse.DownstreamTitle, "Fixture title");
        Check("title protection", Run("locked title", true, lockTitle: true).Metadata, ExistingTitle + "|Thriller|8.2|tt1234567");

        var lockedSerial = Run("serial with locked ratings", false, lockRatings: true);
        var lockedParallel = Run("parallel with locked ratings", true, lockRatings: true);
        Check("locked ratings keep the same merged metadata", lockedParallel.Metadata, lockedSerial.Metadata);
        Check("ratings lock keeps real requests concurrent", lockedParallel.Peak, 2);

        var omdbFailure = Run("OMDb HTTP failure", true, failOMDb: true);
        var ofdbFailure = Run("OFDb HTTP failure", true, failOFDb: true);
        Check("OFDb survives OMDb failure", omdbFailure.Metadata, "Fixture title|Thriller||tt1234567");
        Check("OMDb survives OFDb failure", ofdbFailure.Metadata, ExistingTitle + "||8.2|tt1234567");
        Check("OMDb failure matches serial", omdbFailure.Metadata, Run("serial OMDb failure", false, failOMDb: true).Metadata);
        Check("OFDb failure matches serial", ofdbFailure.Metadata, Run("serial OFDb failure", false, failOFDb: true).Metadata);
        Check("OFDb survives malformed OMDb JSON", Run("malformed OMDb JSON", true, malformedOMDb: true).Metadata, omdbFailure.Metadata);

        var cancelled = Run("cancel while both requests active", true, cancelOnOverlap: true);
        Check("cancellation occurred during overlap", cancelled.Peak, 2);
        Check("cancelled outcome", cancelled.Outcome, Outcome.Cancelled);
        Check("cancelled movie untouched", cancelled.Metadata, ExistingTitle + "|||tt1234567");
        Check("no OFDb follow-up after cancellation", cancelled.Requests, 2);
        Check("no downstream provider after cancellation", cancelled.DownstreamTitle, null);
        var preCancelled = Run("cancel before dispatch", true, preCancelled: true);
        Check("pre-cancelled outcome", preCancelled.Outcome, Outcome.Cancelled);
        Check("pre-cancelled skips requests", preCancelled.Requests, 0);

        var separated = Run("non-adjacent providers", true, separated: true);
        Check("non-adjacent stays serial", separated.Peak, 1);
        Check("non-adjacent merge equivalent", separated.Metadata, serial.Metadata);
        Check("missing identity skips both", Run("missing identity", true, hasId: false).Requests, 0);
        Check("search mode stays serial", Run("forced search", true, doSearch: true).Peak, 1);
        Check("missing cancellation callback uses serial chain", Run("legacy entry point", true, hasCancellation: false).Peak, 1);

        var identified = Run("identified by upstream provider", true, hasId: false, identify: true);
        Check("newly confirmed identity enables overlap", identified.Peak, 2);
        Check("new identity reaches both providers", identified.CorrectId, true);
        Check("upstream chain break prevents requests", Run("provider breaks chain", true, breakChain: true).Requests, 0);
        Check("unavailable OMDb falls back to OFDb", Run("OMDb client unavailable", true, omdbReady: false).Metadata,
            "Fixture title|Thriller||tt1234567");

        Console.WriteLine("Passed {0} assertions. Serial {1} ms, parallel {2} ms.", checks, serial.Elapsed, parallel.Elapsed);
        VerifyTMDbPair();
        VerifyFullProviderChain();
        VerifyStageTwo();
        Console.WriteLine("Passed {0} total assertions.", checks);
    }

    static void VerifyStageTwo()
    {
        NLog.LogManager.Configuration = new NLog.Config.LoggingConfiguration();
        const string truncated = "Uma pessoa encontra uma carta antiga...";
        const string continued = "Uma pessoa encontra uma carta antiga e decide procurar a familia.";
        Check("verified merge defaults off", new Settings().MovieScraperApplyVerifiedMerge, false);
        var legacy = StageTwo(false);
        Check("opt-out preserves priority title", legacy.Title, "English title");
        Check("opt-out preserves truncated plot", legacy.Plot, truncated);
        var active = StageTwo(true);
        Check("verified Brazilian title replaces verified English", active.Title, "Titulo brasileiro");
        Check("completed plot must continue the same text", active.Plot, continued);
        Check("same verified locale preserves provider priority", active.Tagline, "Primeira frase");
        Check("Stage 2 preserves rating sources and replacement rules",
            string.Join(",", active.Ratings.Items.Select(r => r.Type + ":" + r.Votes)),
            string.Join(",", legacy.Ratings.Items.Select(r => r.Type + ":" + r.Votes)));
        Check("Stage 2 preserves identity", active.UniqueIDs.IMDbId, ImdbId);
        Check("unknown legacy language stays on legacy path", StageTwo(true, unknown: true).Title, legacy.Title);
        Check("a longer unrelated plot does not replace the legacy plot", StageTwo(true, unrelated: true).Plot, truncated);
        Check("locked title stays in library", StageTwo(true, locked: true).Title, ExistingTitle);
        Check("identity conflict disables Stage 2", StageTwo(true, conflict: true).Title, legacy.Title);
        Check("provider error keeps legacy text", StageTwo(true, failed: true).Plot, truncated);
        Check("no stored identity keeps legacy title", StageTwo(true, unidentified: true).Title, legacy.Title);
        var reversed = StageTwo(true, reverseCompletion: true);
        Check("reversed completion preserves Stage 2 metadata", MovieSignature(reversed), MovieSignature(active));
        Check("reversed completion preserves the priority tagline", reversed.Tagline, active.Tagline);

        Movie StageTwo(bool enabled, bool unknown = false, bool unrelated = false, bool locked = false, bool conflict = false,
            bool failed = false, bool unidentified = false, bool reverseCompletion = false)
        {
            Master.eSettings = new Settings
            {
                MovieScraperApplyVerifiedMerge = enabled, MovieScraperTitle = true, MovieScraperPlot = true,
                MovieScraperTagline = true, MovieScraperRating = true, MovieLockTitle = locked,
                MovieScraperParallel = reverseCompletion
            };
            var first = new Movie { Title = "English title", Plot = truncated, Tagline = "Primeira frase" };
            first.UniqueIDs.IMDbId = ImdbId;
            first.ScrapedFieldLanguages = new Dictionary<string, string>
            {
                { "Title", unknown ? "unknown" : "returned:en-US" }, { "Plot", "returned:pt-BR" }, { "Tagline", "returned:pt-BR" }
            };
            first.Ratings.Add(new Rating { Type = "imdb", Max = 10, Value = 7, Votes = 11 });
            var second = new Movie
            {
                Title = "Titulo brasileiro", Plot = unrelated ? "Uma historia completamente diferente e muito mais longa." : continued,
                Tagline = "Segunda frase"
            };
            second.UniqueIDs.IMDbId = conflict ? "tt7654321" : ImdbId;
            second.ScrapedFieldLanguages = new Dictionary<string, string>
            {
                { "Title", "returned:pt-BR" }, { "Plot", "returned:pt-BR" }, { "Tagline", "returned:pt-BR" }
            };
            second.Ratings.Add(new Rating { Type = "imdb", Max = 10, Value = 8, Votes = 12 });
            second.Ratings.Add(new Rating { Type = "trakt", Max = 10, Value = 6, Votes = 13 });
            var manager = new ModulesManager();
            var completion = new System.Collections.Concurrent.ConcurrentQueue<int>();
            Add(manager, new PreparedProbe(() =>
            {
                if (reverseCompletion) Thread.Sleep(100);
                completion.Enqueue(1);
                return new Interfaces.ModuleResult_Data_Movie { Result = first };
            }));
            Add(manager, new PreparedProbe(() =>
            {
                completion.Enqueue(2);
                return new Interfaces.ModuleResult_Data_Movie { Result = second };
            }));
            if (failed) Add(manager, new Probe(item => new Interfaces.ModuleResult_Data_Movie { RetrievalFailed = true }));
            var movie = KnownMovie();
            movie.Language = "pt-BR";
            if (unidentified)
            {
                movie.Movie.UniqueIDs.IMDbId = "";
                movie.Movie.UniqueIDs.TMDbId = -1;
            }
            var fields = Fields;
            fields.bMainPlot = true;
            fields.bMainTagline = true;
            var result = Fetch(manager, movie, fields);
            if (reverseCompletion) Check("second provider really completed first", completion.First(), 2);
            return result;
        }
    }

    static void VerifyFullProviderChain()
    {
        var imdbRoute = new LocalIMDbRoute();
        Check("installed the in-process IMDb fixture route", WebRequest.RegisterPrefix("https://www.imdb.com/", imdbRoute), true);
        var serial = FullChain(imdbRoute, false, false, false);
        var parallel = FullChain(imdbRoute, true, false, false);
        var reversed = FullChain(imdbRoute, true, true, false);
        Check("all providers agree with the serial merge", parallel.Metadata, serial.Metadata);
        Check("reversed completion produces identical metadata", reversed.Metadata, serial.Metadata);
        Check("merge preview traces are captured", serial.Preview.Length > 0, true);
        Check("serial and parallel preview decisions agree", serial.Preview.SequenceEqual(parallel.Preview), true);
        Check("reversed provider completion leaves preview decisions stable", serial.Preview.SequenceEqual(reversed.Preview), true);
        Check("serial request order", serial.FirstCompleted, "OMDb");
        Check("TMDb can finish first even when configured second", parallel.FirstCompleted, "TMDb");
        Check("OMDb can finish first with the same settings", reversed.FirstCompleted, "OMDb");
        Check("all providers use the same request count", parallel.Requests, serial.Requests);
        Check("reversed completion uses the same request count", reversed.Requests, serial.Requests);
        Check("all-enabled parallel run overlaps requests", parallel.Peak, 2);
        Check("all-enabled fixture improves elapsed time", parallel.Elapsed < serial.Elapsed, true);

        var serialFailure = FullChain(imdbRoute, false, false, true);
        var parallelFailure = FullChain(imdbRoute, true, false, true);
        Check("parallel failures keep the serial merge", parallelFailure.Metadata, serialFailure.Metadata);
        Check("parallel failures do not duplicate requests", parallelFailure.Requests, serialFailure.Requests);
        Check("later Trakt ratings survive upstream errors", parallelFailure.Metadata.Contains("trakt:7.4:214"), true);
        var disabled = FullChain(imdbRoute, true, false, false, preview: false);
        Check("disabled preview does not emit diagnostics", disabled.Preview.Length, 0);
        Check("preview toggle preserves all-provider result", disabled.Metadata, parallel.Metadata);
        Console.WriteLine("All six providers: serial {0} ms, parallel {1} ms, {2} requests each.",
            serial.Elapsed, parallel.Elapsed, parallel.Requests);
    }

    static RunResult FullChain(LocalIMDbRoute route, bool parallel, bool reverse, bool fail, bool preview = true)
    {
        using (var server = new Loopback(fail, false, false, false, null) { FullChain = true, ReverseMovieCompletion = reverse, FailMoviepilot = fail })
        using (var omdbHttp = new HttpClient(new LoopbackOMDb(server.Port)))
        using (var traktHttp = new LoopbackTrakt(server.Port))
        {
            route.Port = server.Port;
            Master.eSettings.MovieScraperParallel = parallel;
            Master.eSettings.MovieScraperMergePreview = preview;
            var previewLog = new NLog.Targets.MemoryTarget { Layout = "$" + "{message}" };
            var logging = new NLog.Config.LoggingConfiguration();
            logging.AddRuleForAllLevels(previewLog, "*MovieMergePreview");
            NLog.LogManager.Configuration = logging;
            Master.eSettings.ProxyPort = server.Port;
            var fields = Fields;
            fields.bMainOriginalTitle = true;
            fields.bMainPlot = true;
            fields.bMainCollectionID = true;
            TMDB_Data.ConfigScrapeOptions_Movie = fields;
            var omdb = CreateOMDb(omdbHttp, true);
            var tmdb = CreateTMDb(server);
            var imdb = new IMDB_Data { ScraperEnabled_Movie = true };
            var moviepilot = new MoviepilotDE_Data { ScraperEnabled = true };
            GetField(moviepilot, "_scraper").SetValue(moviepilot, Activator.CreateInstance(typeof(ScraperModule.MoviepilotDE.Scraper),
                BindingFlags.Instance | BindingFlags.NonPublic, null,
                new object[] { new Uri("http://127.0.0.1:" + server.Port + "/"), TimeSpan.FromSeconds(5) }, null));
            var trakt = new Addon { ScraperEnabled_Movie = true };
            var traktApi = GetField(trakt, "_TraktAPI_Movie").GetValue(trakt);
            var publicClient = new TraktClient(new string('a', 64), traktHttp);
            traktApi.GetType().GetMethod("ConfigureClients", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(traktApi, new object[] { new Addon.AddonSettings { APIAccessToken = "", APIRefreshToken = "" }, publicClient, publicClient });
            Addon.ConfigScrapeOptions_Movie = new Structures.ScrapeOptions { bMainRating = true };
            var manager = new ModulesManager();
            foreach (var provider in new Interfaces.ScraperModule_Data_Movie[] { omdb, tmdb, imdb, moviepilot, CreateOFDb(server), trakt })
            {
                Check(provider.ModuleName + " is enabled", provider.ScraperEnabled, true);
                Add(manager, provider);
            }
            var item = KnownMovie();
            item.Movie.Year = "2026";
            var timer = Stopwatch.StartNew();
            var result = Fetch(manager, item, fields);
            var elapsed = timer.ElapsedMilliseconds;
            if (server.Error != null) throw new Exception("Full-chain loopback failed", server.Error);
            foreach (var name in new[] { "OMDb", "TMDb", "IMDb", "MoviepilotDE", "OFDb", "Trakt" })
                Check(name + " was contacted", server.ProviderRequests.Contains(name), true);
            Check("one initial OMDb fetch", server.ProviderRequests.Count(name => name == "OMDb"), 1);
            Check("one TMDb details and one collection", server.ProviderRequests.Count(name => name == "TMDb"), 2);
            Check("one OFDb identification", server.OFDbLookupIds.Count, 1);
            Check("one Trakt lookup and one ratings request", server.ProviderRequests.Count(name => name == "Trakt"), 2);
            Check("one Moviepilot search with details only on success", server.ProviderRequests.Count(name => name == "MoviepilotDE"), fail ? 1 : 2);
            Check("MoviepilotDE was reached after the IMDb barrier", server.ProviderRequests.IndexOf("IMDb") < server.ProviderRequests.IndexOf("MoviepilotDE"), true);
            return new RunResult
            {
                Metadata = MovieSignature(result), Requests = server.Requests, Peak = server.Peak, Elapsed = elapsed,
                FirstCompleted = server.CompletionOrder.First(),
                Preview = previewLog.Logs.Where(line => line.StartsWith("[Movie Merge Preview] field=", StringComparison.Ordinal)).ToArray()
            };
        }
    }

    static OMDb_Data CreateOMDb(HttpClient http, bool ready)
    {
        var module = new OMDb_Data { ScraperEnabled_Movie = true };
        OMDb_Data.ConfigScrapeOptions_Movie = new Structures.ScrapeOptions { bMainRating = true };
        if (!ready) return module;
        var scraper = (Scraper)Activator.CreateInstance(typeof(Scraper), BindingFlags.Instance | BindingFlags.NonPublic,
            null, new object[] { http, TimeSpan.FromSeconds(5) }, null);
        scraper.CreateAPI(new OMDb_Data.SpecialSettings { APIKey = "fixture", IMDb = true, Tomatometer = true });
        GetField(module, "_OMDbAPI_Movie").SetValue(module, scraper);
        return module;
    }

    static void VerifyTMDbPair()
    {
        var fields = Fields;
        fields.bMainCollectionID = true;
        fields.bMainPlot = true;
        TMDB_Data.ConfigScrapeOptions_Movie = fields;
        Master.eSettings.MovieScraperParallel = false;
        Master.eSettings.MovieLockRating = false;
        Master.eSettings.MovieScraperPlot = true;
        Master.eSettings.MovieScraperCollectionID = true;

        using (var server = new Loopback(false, false, false, false, null))
        {
            var tmdb = CreateTMDb(server);
            var ofdb = CreateOFDb(server);
            Master.eSettings.ProxyPort = server.Port;
            var manager = new ModulesManager();
            Add(manager, ofdb);
            Add(manager, tmdb);
            Fetch(manager, KnownMovie(), fields);
            server.ResetCounts();

            var elapsed = Stopwatch.StartNew();
            var serial = Fetch(manager, KnownMovie(), fields);
            var serialTime = elapsed.ElapsedMilliseconds;
            Check("TMDb/OFDb disabled stays serial", server.Peak, 1);
            Check("serial TMDb, collection and OFDb request count", server.Requests, 4);
            Check("OFDb first supplies title", serial.Title, "Fixture title");
            server.ResetCounts();

            Master.eSettings.MovieScraperParallel = true;
            elapsed.Restart();
            var parallel = Fetch(manager, KnownMovie(), fields);
            var parallelTime = elapsed.ElapsedMilliseconds;
            Check("TMDb/OFDb overlap", server.Peak, 2);
            Check("parallel keeps request count", server.Requests, 4);
            Check("parallel is faster", parallelTime < serialTime, true);
            Check("TMDb/OFDb metadata equivalent", MovieSignature(parallel), MovieSignature(serial));
            Console.WriteLine("TMDb/OFDb serial {0} ms, parallel {1} ms, four requests in each mode.", serialTime, parallelTime);

            server.ResetCounts();
            var reverse = new ModulesManager();
            Add(reverse, tmdb);
            Add(reverse, ofdb);
            Check("TMDb first supplies title", Fetch(reverse, KnownMovie(), fields).Title, "TMDb de-DE");
            Check("TMDb identity is applied before later IMDb readers run", server.Peak, 1);
            server.ResetCounts();
            var ordered = new ModulesManager();
            Add(ordered, ofdb);
            Add(ordered, new Probe(movie => default(Interfaces.ModuleResult_Data_Movie)));
            Add(ordered, tmdb);
            Check("separated pair preserves metadata", MovieSignature(Fetch(ordered, KnownMovie(), fields)), MovieSignature(serial));
            Check("separated TMDb/OFDb stays serial", server.Peak, 1);
            server.ResetCounts();
            Master.eSettings.MovieLockTitle = true;
            Master.eSettings.MovieLockRating = true;
            var locked = KnownMovie();
            locked.Movie.Ratings.Add(new Rating { Type = "themoviedb", Value = 2, Votes = 17, Max = 10 });
            var lockedResult = Fetch(manager, locked, fields);
            Check("new pair preserves title lock", lockedResult.Title, ExistingTitle);
            Check("new pair preserves rating and votes", lockedResult.Ratings.Items.Single().Value == 2 &&
                lockedResult.Ratings.Items.Single().Votes == 17, true);
            Master.eSettings.MovieLockTitle = false;
            Master.eSettings.MovieLockRating = false;

            server.ResetCounts();
            var onlyImdb = KnownMovie();
            onlyImdb.Movie.UniqueIDs.TMDbId = -1;
            Fetch(manager, onlyImdb, fields);
            Check("IMDb-only identity stays serial", server.Peak, 1);
            server.ResetCounts();
            var onlyTMDb = KnownMovie();
            onlyTMDb.Movie.UniqueIDs.IMDbId = "";
            Fetch(manager, onlyTMDb, fields);
            Check("TMDb-only identity stays serial", server.Peak, 1);

            server.ResetCounts();
            server.MovieImdbId = "tt7654321";
            var revised = Fetch(reverse, KnownMovie(), fields);
            Check("TMDb's corrected ID is kept", revised.UniqueIDs.IMDbId, "tt7654321");
            Check("OFDb only looks up the corrected ID", server.OFDbLookupIds.Single(), "tt7654321");
            server.MovieImdbId = ImdbId;

            server.ResetCounts();
            var provider = (Interfaces.MovieMetadataByTMDbId)tmdb;
            var german = provider.PrepareMovieFetch(42, "de-DE", fields, null);
            var french = provider.PrepareMovieFetch(42, "fr-FR", fields, null);
            var local = Task.WhenAll(Task.Run(german), Task.Run(french)).GetAwaiter().GetResult();
            Check("one client keeps separate movie languages", local[0].Result.Title + "|" + local[1].Result.Title, "TMDb de-DE|TMDb fr-FR");
            Check("collection language follows each movie", local[0].Result.Sets.Items.Single().Title + "|" + local[1].Result.Sets.Items.Single().Title,
                "Collection de-DE|Collection fr-FR");
            Check("isolated language requests actually overlap", server.Peak, 2);

            server.ResetCounts();
            var proxyOnly = CreateOFDb(server, "http://fixture.invalid/");
            var captured = ((Interfaces.MovieMetadataByIMDbId)proxyOnly).PrepareMovieFetch(ImdbId, "de-DE", fields, null);
            Master.eSettings.ProxyPort = 1;
            Check("prepared OFDb retains the captured proxy", captured().Result.Title, "Fixture title");
            Check("captured proxy serves both OFDb requests", server.Requests, 2);
            Master.eSettings.ProxyPort = server.Port;
        }

        using (var cancel = new CancellationTokenSource())
        using (var server = new Loopback(false, false, false, false, cancel))
        {
            var manager = new ModulesManager();
            Add(manager, CreateOFDb(server));
            Add(manager, CreateTMDb(server));
            Master.eSettings.ProxyPort = server.Port;
            var item = KnownMovie();
            var modifiers = new Structures.ScrapeModifiers { MainNFO = true };
            var outcome = manager.ScrapeData_MovieWithOutcome(ref item, ref modifiers, Enums.ScrapeType.AllAuto, fields, false, true,
                () => cancel.IsCancellationRequested);
            Check("TMDb/OFDb cancellation propagates", outcome, Outcome.Cancelled);
            Check("TMDb/OFDb cancellation discards both results", item.Movie.Title, ExistingTitle);
            Check("cancelled pair skips follow-ups", server.Requests, 2);
        }

        using (var server = new Loopback(false, false, false, false, null))
        {
            var manager = new ModulesManager();
            Add(manager, CreateOFDb(server));
            Add(manager, CreateTMDb(server, 140));
            Master.eSettings.ProxyPort = server.Port;
            Check("OFDb still supplies metadata after TMDb deadline", Fetch(manager, KnownMovie(), fields).Title, "Fixture title");
        }

        using (var started = new ManualResetEventSlim())
        using (var release = new ManualResetEventSlim())
        using (var cancellation = new CancellationTokenSource())
        using (var server = new Loopback(false, false, false, false, null))
        {
            server.PairStarted = started;
            server.ReleaseRequests = release;
            var tmdb = CreateTMDb(server);
            var ofdb = CreateOFDb(server);
            var first = new ModulesManager();
            var second = new ModulesManager();
            Add(first, ofdb);
            Add(first, tmdb);
            Add(second, ofdb);
            Add(second, tmdb);
            Master.eSettings.ProxyPort = server.Port;
            var running = Task.Run(() => Fetch(first, KnownMovie(), fields));
            try
            {
                Check("first pair occupies both slots", started.Wait(3000), true);
                var queued = Task.Run(() =>
                {
                    var item = KnownMovie();
                    var modifiers = new Structures.ScrapeModifiers { MainNFO = true };
                    return second.ScrapeData_MovieWithOutcome(ref item, ref modifiers, Enums.ScrapeType.AllAuto, fields, false, true,
                        () => cancellation.IsCancellationRequested);
                });
                Check("second pair waits for capacity", queued.Wait(150), false);
                Check("waiting pair has not started HTTP", server.Requests, 2);
                cancellation.Cancel();
                Check("queued pair cancels while the slots are occupied", queued.Wait(1000), true);
                Check("queued pair reports cancellation", queued.Result, Outcome.Cancelled);
                Check("queued pair starts no HTTP after cancellation", server.Requests, 2);
            }
            finally
            {
                release.Set();
                running.GetAwaiter().GetResult();
            }
            Check("process-wide paired traffic stays within two requests", server.Peak, 2);
        }
    }

    static void VerifySettingsMigration()
    {
        var serializer = new XmlSerializer(typeof(Settings));
        foreach (var name in new[] { "MovieScraperParallelOMDbOFDb", "MovieScraperParallelTMDbOFDb" })
        {
            using (var xml = new StringReader("<Settings><" + name + ">true</" + name + "></Settings>"))
                Check("legacy opt-in migrates: " + name, ((Settings)serializer.Deserialize(xml)).MovieScraperParallel, true);
            using (var xml = new StringReader("<Settings><MovieScraperParallel>false</MovieScraperParallel><" + name + ">true</" + name + "></Settings>"))
                Check("explicit global opt-out wins: " + name, ((Settings)serializer.Deserialize(xml)).MovieScraperParallel, false);
        }
    }

    static TMDB_Data CreateTMDb(Loopback server, int timeoutMs = 5000)
    {
        var module = new TMDB_Data();
        var scraper = Activator.CreateInstance(typeof(TMDbScraper), BindingFlags.Instance | BindingFlags.NonPublic, null,
            new object[] { new Func<string, TMDbClient>(key => new TMDbClient(key, false, "127.0.0.1:" + server.Port)),
                TimeSpan.FromMilliseconds(timeoutMs) }, null);
        GetField(module, "_TMDBAPI_Movie").SetValue(module, scraper);
        GetField(module, "_SpecialSettings_Movie").SetValue(module, new TMDB_Data.SpecialSettings { APIKey = "fixture" });
        module.ScraperEnabled_Movie = true;
        return module;
    }

    static OFDB_Data CreateOFDb(Loopback server, string address = null)
    {
        var module = new OFDB_Data { ScraperEnabled = true };
        var scraper = Activator.CreateInstance(typeof(ScraperModule.OFDB.Scraper), BindingFlags.Instance | BindingFlags.NonPublic, null,
            new object[] { new Uri(address ?? "http://127.0.0.1:" + server.Port + "/"), TimeSpan.FromSeconds(5) }, null);
        GetField(module, "_scraper").SetValue(module, scraper);
        return module;
    }

    static Database.DBElement KnownMovie()
    {
        var item = new Database.DBElement(Enums.ContentType.Movie)
        {
            IsOnline = true, Language = "de-DE", Movie = new Movie { Title = ExistingTitle }
        };
        item.Movie.UniqueIDs.IMDbId = ImdbId;
        item.Movie.UniqueIDs.TMDbId = 42;
        return item;
    }

    static Movie Fetch(ModulesManager manager, Database.DBElement item, Structures.ScrapeOptions fields)
    {
        var modifiers = new Structures.ScrapeModifiers { MainNFO = true };
        var outcome = manager.ScrapeData_MovieWithOutcome(ref item, ref modifiers, Enums.ScrapeType.AllAuto, fields, false, true, () => false);
        Check("metadata succeeds", outcome, Outcome.Success);
        return item.Movie;
    }

    static string MovieSignature(Movie movie) => string.Join("|", movie.Title, movie.Plot, movie.UniqueIDs.IMDbId, movie.UniqueIDs.TMDbId,
        string.Join(",", movie.Genres), string.Join(",", movie.Ratings.Items.Select(r => r.Type + ":" + r.Value + ":" + r.Votes)),
        string.Join(",", movie.Sets.Items.Select(s => s.Title)));

    static RunResult Run(string label, bool enabled, bool reverse = false, bool failOMDb = false, bool failOFDb = false,
        bool cancelOnOverlap = false, bool preCancelled = false, bool separated = false, bool hasId = true, bool identify = false,
        bool doSearch = false, bool hasCancellation = true, bool breakChain = false, string initialTitle = null,
        bool lockTitle = false, bool omdbReady = true, bool malformedOMDb = false, bool lockRatings = false)
    {
        using (var cancellation = new CancellationTokenSource())
        using (var server = new Loopback(failOMDb, failOFDb, malformedOMDb, reverse, cancelOnOverlap ? cancellation : null))
        using (var http = new HttpClient(new LoopbackOMDb(server.Port)))
        {
            if (preCancelled) cancellation.Cancel();
            Master.eSettings.MovieScraperParallel = enabled;
            Master.eSettings.MovieLockTitle = lockTitle;
            Master.eSettings.MovieLockRating = lockRatings;
            Master.eSettings.ProxyURI = "127.0.0.1";
            Master.eSettings.ProxyPort = server.Port;

            var omdb = CreateOMDb(http, omdbReady);

            var ofdb = new OFDB_Data { ScraperEnabled = true };
            var ofdbScraper = Activator.CreateInstance(typeof(ScraperModule.OFDB.Scraper), BindingFlags.Instance | BindingFlags.NonPublic,
                null, new object[] { new Uri("http://127.0.0.1:" + server.Port + "/"), TimeSpan.FromSeconds(5) }, null);
            GetField(ofdb, "_scraper").SetValue(ofdb, ofdbScraper);
            var manager = new ModulesManager();
            string downstreamTitle = null;
            if (identify || initialTitle != null || breakChain)
                Add(manager, new Probe(movie =>
                {
                    var result = new Movie { Title = initialTitle ?? "" };
                    if (identify) result.UniqueIDs.IMDbId = ImdbId;
                    return new Interfaces.ModuleResult_Data_Movie { Result = result, breakChain = breakChain };
                }));
            Add(manager, reverse ? (Interfaces.ScraperModule_Data_Movie)ofdb : omdb);
            if (separated) Add(manager, new Probe(movie => default(Interfaces.ModuleResult_Data_Movie)));
            Add(manager, reverse ? (Interfaces.ScraperModule_Data_Movie)omdb : ofdb);
            Add(manager, new Probe(movie =>
            {
                downstreamTitle = movie.Movie.Title;
                return default(Interfaces.ModuleResult_Data_Movie);
            }));

            var element = new Database.DBElement(Enums.ContentType.Movie)
            {
                IsOnline = true, Language = "de-DE", Movie = new Movie { Title = ExistingTitle }
            };
            if (hasId) element.Movie.UniqueIDs.IMDbId = ImdbId;
            Rating[] originalRatings = null;
            if (lockRatings)
            {
                originalRatings = new[]
                {
                    new Rating { Type = "default", Value = 7.5, Votes = 30, Max = 10 },
                    new Rating { Type = "imdb", Value = 6.5, Votes = 42, Max = 10, IsDefault = true }
                };
                element.Movie.Ratings.Items.AddRange(originalRatings);
            }
            var modifiers = new Structures.ScrapeModifiers { MainNFO = true, DoSearch = doSearch };
            var stopwatch = Stopwatch.StartNew();
            var outcome = manager.ScrapeData_MovieWithOutcome(ref element, ref modifiers, Enums.ScrapeType.AllAuto, Fields, false, true,
                hasCancellation ? new Func<bool>(() => cancellation.IsCancellationRequested) : null);
            stopwatch.Stop();
            if (server.Error != null) throw new Exception("Loopback request failed", server.Error);
            if (!cancelOnOverlap && !preCancelled && (hasId || identify) && !breakChain)
                Check(label + " succeeds", outcome, Outcome.Success);
            var movieResult = element.Movie;
            var ratings = movieResult.Ratings.Items;
            if (lockRatings)
            {
                Check(label + " preserves all entries", ratings.SequenceEqual(originalRatings), true);
                Check(label + " preserves IMDb value, votes and default",
                    ratings.Any(r => r.Type == "imdb" && r.Value == 6.5 && r.Votes == 42 && r.IsDefault), true);
            }
            var metadata = string.Join("|", movieResult.Title, string.Join(",", movieResult.Genres),
                ratings.Count == 0 ? "" : ratings[0].Value.ToString(System.Globalization.CultureInfo.InvariantCulture), movieResult.UniqueIDs.IMDbId);
            Console.WriteLine("{0}: {1} ms, {2} HTTP requests, peak {3}", label, stopwatch.ElapsedMilliseconds, server.Requests, server.Peak);
            return new RunResult
            {
                Metadata = metadata, DownstreamTitle = downstreamTitle, Outcome = outcome, Elapsed = stopwatch.ElapsedMilliseconds,
                Requests = server.Requests, Peak = server.Peak, CorrectId = server.CorrectId
            };
        }
    }

    static FieldInfo GetField(object target, string name)
    {
        return target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
    }

    static void Add(ModulesManager manager, Interfaces.ScraperModule_Data_Movie provider)
    {
        manager.externalScrapersModules_Data_Movie.Add(new ModulesManager._externalScraperModuleClass_Data_Movie
        {
            ProcessorModule = provider, ModuleOrder = manager.externalScrapersModules_Data_Movie.Count
        });
    }

    static void Check(string label, object actual, object expected)
    {
        if (!Equals(actual, expected)) throw new Exception(label + ": expected [" + expected + "], got [" + actual + "]");
        Interlocked.Increment(ref checks);
    }

    sealed class RunResult
    {
        public string Metadata, DownstreamTitle, FirstCompleted;
        public string[] Preview;
        public Outcome Outcome;
        public long Elapsed;
        public int Requests, Peak;
        public bool CorrectId;
    }

    sealed class LocalIMDbRoute : IWebRequestCreate
    {
        public int Port;
        public WebRequest Create(Uri uri) => WebRequest.CreateHttp("http://127.0.0.1:" + Port + uri.PathAndQuery);
    }

    sealed class LoopbackTrakt : DelegatingHandler, IHttpClientProvider
    {
        readonly int port;
        readonly HttpClient client;
        public LoopbackTrakt(int port) : base(new HttpClientHandler { UseProxy = false })
        {
            this.port = port;
            client = new HttpClient(this);
        }
        public HttpClient GetHttpClient() => client;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            request.RequestUri = new Uri("http://127.0.0.1:" + port + "/trakt" + request.RequestUri.PathAndQuery);
            return base.SendAsync(request, token);
        }
    }

    // The real OMDb client still sends HTTP. Redirect its requests to the fixture.
    sealed class LoopbackOMDb : DelegatingHandler
    {
        readonly int port;
        public LoopbackOMDb(int port) : base(new HttpClientHandler { UseProxy = false }) { this.port = port; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.RequestUri = new Uri("http://127.0.0.1:" + port + "/omdb" + request.RequestUri.Query);
            return base.SendAsync(request, cancellationToken);
        }
    }

    sealed class Loopback : IDisposable
    {
        readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        readonly Thread accept;
        readonly object sync = new object();
        readonly List<Thread> handlers = new List<Thread>();
        readonly bool failOMDb, failOFDb, malformedOMDb, reverse;
        readonly CancellationTokenSource cancellation;
        public int Port { get { return ((IPEndPoint)listener.LocalEndpoint).Port; } }
        public volatile int Active, Peak, Requests;
        public volatile bool CorrectId = true;
        public volatile Exception Error;
        public string MovieImdbId = ImdbId;
        public readonly List<string> OFDbLookupIds = new List<string>();
        public ManualResetEventSlim PairStarted, ReleaseRequests;
        public readonly List<string> ProviderRequests = new List<string>();
        public readonly List<string> CompletionOrder = new List<string>();
        public bool FullChain, ReverseMovieCompletion, FailMoviepilot;

        public void ResetCounts()
        {
            if (Error != null) throw new Exception("Loopback request failed", Error);
            Check("requests drained before next comparison", Active, 0);
            Requests = 0;
            Peak = 0;
            OFDbLookupIds.Clear();
        }

        public Loopback(bool failOMDb, bool failOFDb, bool malformedOMDb, bool reverse, CancellationTokenSource cancellation)
        {
            this.failOMDb = failOMDb;
            this.failOFDb = failOFDb;
            this.malformedOMDb = malformedOMDb;
            this.reverse = reverse;
            this.cancellation = cancellation;
            listener.Start();
            accept = new Thread(Accept) { IsBackground = true };
            accept.Start();
        }

        void Accept()
        {
            while (true)
            {
                TcpClient client;
                try { client = listener.AcceptTcpClient(); }
                catch (SocketException) { return; }
                var handler = new Thread(() => Respond(client)) { IsBackground = true };
                handlers.Add(handler);
                handler.Start();
            }
        }

        void Respond(TcpClient client)
        {
            try
            {
                using (client)
                using (var stream = client.GetStream())
                using (var reader = new StreamReader(stream, Encoding.ASCII))
                {
                    var request = reader.ReadLine() ?? "";
                    for (string header = reader.ReadLine(); !string.IsNullOrEmpty(header); header = reader.ReadLine()) { }
                    bool omdb = request.Contains("/omdb?");
                    bool search = request.Contains("/quicksearch.php?");
                    bool config = request.Contains("/configuration?");
                    bool tmdb = request.Contains("/movie/");
                    bool collection = request.Contains("/collection/");
                    bool revised = request.Contains("tt7654321") || request.Contains("/film/43,Fixture/");
                    bool imdb = request.Contains("/title/");
                    bool moviepilotSearch = request.Contains("/api/search_module?");
                    bool moviepilotDetail = request.Contains("/movies/moviepilot-fixture");
                    bool trakt = request.Contains("/trakt/");
                    if (config)
                    {
                        Reply(stream, "{\"images\":{\"base_url\":\"https://images.example/\"}}", "application/json", false);
                        return;
                    }
                    if ((omdb || search) && !request.Contains(ImdbId)) CorrectId = false;
                    if (!omdb && !search && !tmdb && !collection && !imdb && !moviepilotSearch && !moviepilotDetail && !trakt &&
                        !request.Contains("/film/42,Fixture/") && !revised)
                        throw new Exception("Unexpected request path");
                    var provider = omdb ? "OMDb" : tmdb || collection ? "TMDb" : imdb ? "IMDb" :
                        moviepilotSearch || moviepilotDetail ? "MoviepilotDE" : trakt ? "Trakt" : "OFDb";

                    lock (sync)
                    {
                        Requests++;
                        ProviderRequests.Add(provider);
                        Active++;
                        Peak = Math.Max(Active, Peak);
                        if (search) OFDbLookupIds.Add(revised ? "tt7654321" : ImdbId);
                        if (Active == 2) PairStarted?.Set();
                        if (Active == 2 && cancellation != null) cancellation.Cancel();
                    }
                    ReleaseRequests?.Wait(5000);
                    int delay = omdb ? (reverse ? 600 : 350) : tmdb ? 350 : 200;
                    if (FullChain && omdb) delay = ReverseMovieCompletion ? 120 : 420;
                    if (FullChain && (tmdb || collection)) delay = ReverseMovieCompletion ? 280 : 90;
                    Thread.Sleep(delay);
                    var failed = omdb ? failOMDb : provider == "OFDb" ? failOFDb : provider == "MoviepilotDE" && FailMoviepilot;
                    var language = request.Contains("language=fr-FR") ? "fr-FR" : request.Contains("language=de-DE") ? "de-DE" : "en-US";
                    var body = failed ? "" : tmdb ?
                        "{\"id\":42,\"imdb_id\":\"" + MovieImdbId + "\",\"title\":\"TMDb " + language
                        + "\",\"overview\":\"TMDb plot\",\"vote_average\":7.5,\"vote_count\":123,\"belongs_to_collection\":{\"id\":9}}"
                        : collection ? "{\"id\":9,\"name\":\"Collection " + language + "\",\"overview\":\"Collection plot\"}"
                        : imdb ? "<h3 itemprop='name'>IMDb fixture</h3><section class='titlereference-section-overview'><div>IMDb outline</div></section>"
                        : moviepilotSearch ? MoviepilotSearchResult(request)
                        : moviepilotDetail ? "<script id='__NEXT_DATA__'>{\"props\":{\"initialProps\":{\"pageProps\":{\"type\":\"movie\",\"id\":\"42\",\"imdbId\":\"tt1234567\",\"description\":\"<p>Moviepilot plot.</p>\"}}}}</script>"
                        : trakt ? (request.Contains("/ratings") ? "{\"rating\":7.4,\"votes\":214}" :
                            "[{\"type\":\"movie\",\"movie\":{\"title\":\"Fixture\",\"ids\":{\"trakt\":21,\"imdb\":\"tt1234567\"}}}]")
                        : omdb
                        ? (malformedOMDb ? "{" : "{\"Title\":\"Fixture\",\"imdbID\":\"" + ImdbId + "\",\"imdbRating\":\"8.2\",\"imdbVotes\":\"1,000\",\"Ratings\":null,\"Response\":\"True\"}")
                        : search ? "[{\"category\":\"Titel\",\"url\":\"/film/" + (revised ? "43" : "42") + ",Fixture/\"}]"
                        : "<h1 itemprop=\"name\">Fixture title (2026)</h1><div id=\"div_Details\">"
                            + "<h5><a href=\"https://www.imdb.com/title/" + (revised ? "tt7654321" : ImdbId) + "/\">IMDb</a></h5>"
                            + "<span itemprop=\"genre\">Thriller</span></div>";
                    lock (sync)
                    {
                        Active--;
                        CompletionOrder.Add(provider);
                        Reply(stream, body, omdb || search || tmdb || collection || moviepilotSearch || trakt ? "application/json" : "text/html", failed);
                    }
                }
            }
            catch (IOException) { }
            catch (Exception ex) { Error = ex; }
        }

        static void Reply(NetworkStream stream, string body, string type, bool failed)
        {
            var bytes = Encoding.UTF8.GetBytes(body);
            var headers = Encoding.ASCII.GetBytes("HTTP/1.1 " + (failed ? "503 Service Unavailable" : "200 OK") +
                "\r\nContent-Type: " + type + "\r\nContent-Length: " + bytes.Length + "\r\nConnection: close\r\n\r\n");
            stream.Write(headers, 0, headers.Length);
            stream.Write(bytes, 0, bytes.Length);
        }

        static string MoviepilotSearchResult(string request)
        {
            var target = request.Split(' ')[1];
            var query = target.Substring(target.IndexOf("?q=", StringComparison.Ordinal) + 3).Split('&')[0];
            var title = Uri.UnescapeDataString(query.Replace("+", " "));
            return JsonConvert.SerializeObject(new
            {
                items = new[] { new { id = "42", title, meta = "DE 2026", path = "/movies/moviepilot-fixture", item_class = "Movie" } },
                pages_count = 1
            });
        }

        public void Dispose()
        {
            listener.Stop();
            accept.Join();
            foreach (var handler in handlers) handler.Join();
        }
    }

    sealed class PreparedProbe : Probe, Interfaces.MovieMetadataByIMDbId
    {
        readonly Func<Interfaces.ModuleResult_Data_Movie> read;
        public PreparedProbe(Func<Interfaces.ModuleResult_Data_Movie> read) : base(item => read()) { this.read = read; }
        public Func<Interfaces.ModuleResult_Data_Movie> PrepareMovieFetch(string imdbId, string language,
            Structures.ScrapeOptions options, Func<bool> cancellationPending) => read;
    }

    class Probe : Interfaces.ScraperModule_Data_Movie
    {
        readonly Func<Database.DBElement, Interfaces.ModuleResult_Data_Movie> fetch;
        public Probe(Func<Database.DBElement, Interfaces.ModuleResult_Data_Movie> fetch) { this.fetch = fetch; }
        public Interfaces.ModuleResult_Data_Movie Scraper_Movie(ref Database.DBElement movie, ref Structures.ScrapeModifiers modifiers,
            ref Enums.ScrapeType type, ref Structures.ScrapeOptions options) { return fetch(movie); }
        public string ModuleName { get { return "Fixture probe"; } }
        public string ModuleVersion { get { return "1"; } }
        public bool ScraperEnabled { get; set; } = true;
        public event Interfaces.ScraperModule_Data_Movie.ModuleSettingsChangedEventHandler ModuleSettingsChanged { add { } remove { } }
        public event Interfaces.ScraperModule_Data_Movie.ScraperEventEventHandler ScraperEvent { add { } remove { } }
        public event Interfaces.ScraperModule_Data_Movie.ScraperSetupChangedEventHandler ScraperSetupChanged { add { } remove { } }
        public event Interfaces.ScraperModule_Data_Movie.SetupNeedsRestartEventHandler SetupNeedsRestart { add { } remove { } }
        public void ScraperOrderChanged() { }
        public Interfaces.ModuleResult GetMovieStudio(ref Database.DBElement movie, ref List<string> studios) { return default(Interfaces.ModuleResult); }
        public Interfaces.ModuleResult GetTMDbIdByIMDbId(string imdbId, ref int tmdbId) { return default(Interfaces.ModuleResult); }
        public void Init(string assemblyName) { }
        public Containers.SettingsPanel InjectSetupScraper() { return null; }
        public void SaveSetupScraper(bool dispose) { }
    }
}
