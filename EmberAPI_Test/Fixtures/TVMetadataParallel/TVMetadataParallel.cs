using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using EmberAPI;
using EmberAPI.MediaContainers;
using ScraperModule;
using TraktNet;
using TraktNet.Requests.Handler;
using Item = EmberAPI.Database.DBElement;
using Outcome = EmberAPI.ModulesManager.MetadataScrapeOutcome;
using Result = EmberAPI.Interfaces.ModuleResult_Data_TVShow;

static class TVMetadataParallel
{
    const string Imdb = "tt1234567";
    const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    static int checks;

    [STAThread] static void Main()
    {
        Check(!Environment.Is64BitProcess, "x86 fixture");
        var serializer = new System.Xml.Serialization.XmlSerializer(typeof(Settings));
        using (var reader = new StringReader("<Settings />"))
        {
            var settings = (Settings)serializer.Deserialize(reader);
            Check(!settings.TVScraperParallel && !settings.TVShowScraperMergePreview && !settings.TVShowScraperApplyVerifiedMerge,
                "existing profile defaults off");
        }
        using (var reader = new StringReader("<Settings><TVShowScraperMergePreview>true</TVShowScraperMergePreview><TVShowScraperApplyVerifiedMerge>true</TVShowScraperApplyVerifiedMerge></Settings>"))
            Check(((Settings)serializer.Deserialize(reader)).TVShowScraperApplyVerifiedMerge, "Stage 2 has its own setting");
        using (var writer = new StringWriter())
        {
            serializer.Serialize(writer, new Settings { TVScraperParallel = true, TVShowScraperMergePreview = true });
            using (var reader = new StringReader(writer.ToString()))
            {
                var settings = (Settings)serializer.Deserialize(reader);
                Check(settings.TVScraperParallel && settings.TVShowScraperMergePreview, "both opt-ins round trip");
            }
        }

        Run(false); // Warm the CLR while each measured run still gets fresh provider clients and caches.
        var serial = Run(false);
        var parallel = Run(true);
        Check(serial.Outcome == Outcome.Success && parallel.Outcome == Outcome.Success, "both modes succeeded");
        Check(serial.Requests.SequenceEqual(new[] { "omdb", "lookup", "trakt" }), "serial order and count");
        Check(parallel.Requests.OrderBy(p => p).SequenceEqual(serial.Requests.OrderBy(p => p)), "parallel makes each request once");
        Check(serial.Completions[0] == "omdb" && parallel.Completions[0] == "trakt", "completion order really reversed");
        Check(serial.Peak == 1 && parallel.Peak == 2, "observed bounded overlap");
        Check(serial.Metadata == parallel.Metadata, "same saved-field inputs in either order");
        Check(parallel.Metadata.Contains("imdb:8.6:10:321:True,trakt:7.4:10:214:False"), "unlocked ratings updated with votes, scale, order and default");
        Console.WriteLine("Cold controlled transports: serial {0} ms, parallel {1} ms, three requests each.", serial.Elapsed, parallel.Elapsed);

        var locked = Run(true, locked: true);
        Check(locked.Outcome == Outcome.Success && locked.Peak == 2, "locks keep normal retrieval");
        Check(locked.Metadata.Contains("imdb:1:10:2:False,trakt:33:100:4:True"), "locked ratings preserved including default");
        var failed = Run(true, failed: true);
        Check(failed.Outcome == Outcome.Success && failed.Requests.Length == 3, "one failure preserves the other result without retry");
        Check(failed.Metadata.Contains("trakt:7.4:10:214") && failed.Metadata.Contains("imdb:1:10:2"), "successful sibling and old failed-source data survive");
        var cancelled = Run(true, cancel: true);
        Check(cancelled.Outcome == Outcome.Cancelled && cancelled.CancelledRequests == 2, "cancellation reached both transports and drained them");
        Check(cancelled.Metadata.Contains("imdb:1:10:2:False,trakt:33:100:4:True"), "cancelled results were not merged");
        Check(Run(true, barrier: true).Peak == 1, "provider between candidates forces serial fallback");
        Check(Run(true, stop: true).Requests.Length == 0, "a serial chain stop prevents later dispatch");
        Check(Run(true, identified: false).Peak == 1, "missing confirmed IMDb ID forces serial fallback");
        Check(Run(true, identifyFirst: true).Peak == 2, "identity from a serial predecessor is available after it completes");
        Check(Run(true, withEpisodes: true).Peak == 1, "whole-show episode request stays serial");
        Check(Run(true, withSeasons: true).Peak == 1, "whole-show season request stays serial");
        Check(Run(true, personal: true).Peak == 1, "mixed personal request stays serial");
        Check(Run(true, noCancellation: true).Peak == 1, "call without cancellation stays serial");
        Check(Run(true, failPreparation: true).Peak == 1, "failed preparation falls back to serial");
        Check(Run(true, search: true).Requests.Length == 0, "interactive identification does not dispatch a batch");
        VerifySnapshots();
        VerifyPreview(serial.Metadata);
        Console.WriteLine("{0} assertions passed.", checks);
    }

    static void VerifyPreview(string baseline)
    {
        var serial = Run(false, preview: true);
        var parallel = Run(true, preview: true);
        Check(serial.Metadata == baseline && parallel.Metadata == baseline, "preview changes no merged metadata");
        Check(serial.Preview.Length > 0 && serial.Preview.SequenceEqual(parallel.Preview) && parallel.Completions[0] == "trakt",
            "actual coordinator emits identical diagnostics after reversed completion");
        Check(Run(true, preview: true, withEpisodes: true).Preview.Length == 0, "whole-show episode path skips the preview");
        Check(Run(true, preview: true, withSeasons: true).Preview.Length == 0, "season path skips the preview");

        Master.eSettings = new Settings { TVShowScraperMergePreview = true, TVLockShowTagline = true,
            TVScraperRatingDefaultType = "imdb" };
        var item = new Item(Enums.ContentType.TVShow) { TVShow = new TVShow { Title = "Library title", Tagline = "Stored tagline" } };
        item.Seasons.Add(new Item(Enums.ContentType.TVSeason) { TVSeason = new SeasonDetails { Season = -1 } });
        item.TVShow.UniqueIDs.TMDbId = 42;
        item.TVShow.Ratings.Items.Add(new RatingDetails { Type = "default", Value = 2, Max = 10, Votes = 2 });
        var first = new TVShow { Title = "English title", Plot = "Uma pessoa encontra carta...", Tagline = "Provider tagline" };
        first.UniqueIDs.TMDbId = 42;
        first.ScrapedFieldLanguages = new Dictionary<string, string> { {"Title", "returned:en-US"}, {"Plot", "returned:pt-BR"} };
        first.Ratings.Add(new RatingDetails { Type = "imdb", Value = 7.3, Max = 10, Votes = 24 });
        var second = new TVShow { Title = "Titulo brasileiro", Plot = "Uma pessoa encontra carta e procura a familia.", Tagline = "Outro texto" };
        second.UniqueIDs.TMDbId = 42;
        second.ScrapedFieldLanguages = new Dictionary<string, string> { {"Title", "returned:pt-BR"}, {"Plot", "returned:pt-BR"} };
        second.Ratings.Add(new RatingDetails { Type = "imdb", Value = 8, Max = 10, Votes = 10 });
        var fields = new Structures.ScrapeOptions { bMainTitle = true, bMainPlot = true, bMainTagline = true, bMainRating = true };
        var sources = new List<(string, int, TVShow)> { ("ProviderB", 2, second), ("ProviderA", 1, first) };
        var type = typeof(NFO).Assembly.GetType("EmberAPI.TVShowMergePreview");
        var capture = type.GetMethod("TryCapture", BindingFlags.Static | BindingFlags.NonPublic);
        var conflicted = (TVShow)second.CloneDeep();
        conflicted.UniqueIDs.TMDbId = 99;
        var conflict = capture.Invoke(null, new object[] { item.TVShow, "pt-BR", fields,
            new List<(string, int, TVShow)> { ("ProviderA", 1, first), ("ProviderB", 2, conflicted) } });
        var conflictItem = (Item)item.CloneDeep();
        var conflictMerged = NFO.MergeDataScraperResults_TV(conflictItem, new List<TVShow> { first, conflicted }, Enums.ScrapeType.SingleScrape, fields, false).TVShow;
        var conflictDetails = (string[])type.GetMethod("Describe", PrivateInstance).Invoke(conflict, new object[] { conflictMerged });
        Check(conflictDetails.Any(line => line.Contains("field=id.tmdb;") && line.Contains("reason=id-conflict; comparison=different")), "conflicting ID proposal retains the stored identity");
        Check(conflictDetails.Any(line => line.Contains("field=Title;") && line.Contains("reason=identity-uncertain; comparison=same")), "conflict suppresses text proposals");
        var preview = capture.Invoke(null, new object[] { item.TVShow, "pt-BR", fields, sources });
        var merged = NFO.MergeDataScraperResults_TV(item, new List<TVShow> { first, second }, Enums.ScrapeType.SingleScrape, fields, false).TVShow;
        var details = (string[])type.GetMethod("Describe", PrivateInstance).Invoke(preview, new object[] { merged });
        Check(details.Any(line => line.Contains("field=Title;") && line.Contains("legacy=ProviderA@1; proposed=ProviderB@2; reason=language; comparison=different")), "verified locale proposal differs from legacy priority");
        Check(details.Any(line => line.Contains("field=Plot;") && line.Contains("reason=completeness")), "truncation is logged as completeness evidence");
        Check(details.Any(line => line.Contains("field=Tagline; lock=True") && line.Contains("reason=locked; comparison=same")), "field lock records a matching decision");
        Check(details.Any(line => line.Contains("field=rating.default;") && line.Contains("legacy-default=imdb; proposed-default=imdb")), "effective rating default is compared separately");
        Check(details.Any(line => line.Contains("field=rating.source.default;") && line.Contains("comparison=legacy-rating-artifact;")), "legacy rating aliases have a separate decision");
        Check(details.Any(line => line.Contains("field=rating.imdb;") && line.Contains("legacy=ProviderB@2; proposed=ProviderA@1")), "same-source ratings distinguish legacy and proposed priority");
        Check(merged.Title == "English title" && merged.Tagline == "Stored tagline" && merged.UniqueIDs.TMDbId == 42, "diagnostic proposals leave existing values alone");
        Check(details.All(line => !line.Contains("English title") && !line.Contains("Titulo brasileiro")), "preview logs no raw field text");
        var xml = new System.Xml.Serialization.XmlSerializer(typeof(TVShow));
        using (var writer = new StringWriter())
        {
            xml.Serialize(writer, second);
            Check(!writer.ToString().Contains("ScrapedFieldLanguages") && !writer.ToString().Contains("returned:"), "language evidence is excluded from NFO serialization");
        }
    }

    static void VerifySnapshots()
    {
        using (var transport = new Transport())
        {
            var ids = new UniqueidContainer(Enums.ContentType.TVShow) { IMDbId = Imdb, TVDbId = 123 };
            var options = new Structures.ScrapeOptions { bMainRating = true };
            Interfaces.TVShowPublicRatingsByConfirmedIds omdb = OMDb(transport);
            Interfaces.TVShowPublicRatingsByConfirmedIds trakt = Trakt(transport);
            var fetchOMDb = omdb.PrepareTVShowRatingsFetch(ids, options, () => false);
            var fetchTrakt = trakt.PrepareTVShowRatingsFetch(ids, options, () => false);
            Check(transport.Requests.IsEmpty, "preparation performs no requests");
            ids.IMDbId = "tt7654321";
            ids.TVDbId = 456;
            OMDb_Data.ConfigScrapeOptions_TV = default;
            Addon.ConfigScrapeOptions_TV = default;
            Check(fetchOMDb().Result.RatingsSpecified && fetchTrakt().Result.RatingsSpecified, "prepared inputs survive changes to IDs and provider settings");
            Check(transport.Uris.Any(uri => uri.Query.Contains("i=" + Imdb)) &&
                  transport.Uris.Any(uri => uri.AbsolutePath == "/search/tvdb/123"), "workers use the captured IDs");
        }
    }

    static RunResult Run(bool parallel, bool locked = false, bool failed = false, bool cancel = false, bool barrier = false,
                         bool stop = false, bool identified = true, bool identifyFirst = false, bool withEpisodes = false,
                         bool withSeasons = false, bool personal = false, bool noCancellation = false,
                         bool failPreparation = false, bool search = false, bool preview = false)
    {
        Master.eSettings = new Settings { TVScraperParallel = parallel, TVLockShowRating = locked, TVScraperRatingDefaultType = "imdb",
            TVShowScraperMergePreview = preview };
        var log = new NLog.Config.LoggingConfiguration();
        var messages = new NLog.Targets.MemoryTarget { Layout = "$" + "{message}" };
        log.AddRuleForAllLevels(messages, "*TVShowMergePreview");
        NLog.LogManager.Configuration = log;
        using (var transport = new Transport { FailOMDb = failed, Hold = cancel })
        {
            var manager = new ModulesManager();
            if (stop || identifyFirst) Add(manager, new Barrier(item =>
            {
                if (stop) return new Result { breakChain = true };
                Check(transport.Requests.IsEmpty, "identification runs before either fetch");
                var show = new TVShow();
                show.UniqueIDs.IMDbId = Imdb;
                return new Result { Result = show };
            }));
            Add(manager, OMDb(transport));
            Func<Item, Result> boundary = item =>
            {
                Check(transport.Completions.SequenceEqual(new[] { "omdb" }), "serial barrier waits for earlier provider");
                return new Result();
            };
            if (barrier) Add(manager, new Barrier(boundary));
            if (failPreparation) Add(manager, new FailedPreparation(boundary));
            Add(manager, Trakt(transport));
            var showItem = new Item(Enums.ContentType.TVShow) { IsOnline = true, ShowPath = ".", TVShow = new TVShow { Title = "Fixture Show", Plot = "Existing plot" } };
            showItem.Seasons.Add(new Item(Enums.ContentType.TVSeason) { TVSeason = new SeasonDetails { Season = -1 } });
            if (identified && !identifyFirst) showItem.TVShow.UniqueIDs.IMDbId = Imdb;
            showItem.TVShow.UniqueIDs.TVDbId = 123;
            showItem.TVShow.Ratings.Items.Add(new RatingDetails { Type = "imdb", Value = 1, Max = 10, Votes = 2 });
            showItem.TVShow.Ratings.Items.Add(new RatingDetails { Type = "trakt", Value = 33, Max = 100, Votes = 4, IsDefault = true });
            var modifiers = new Structures.ScrapeModifiers { MainNFO = true, withEpisodes = withEpisodes, withSeasons = withSeasons, DoSearch = search };
            var fields = new Structures.ScrapeOptions { bMainRating = true, bMainUserRating = personal, bEpisodeRating = withEpisodes };
            var watch = Stopwatch.StartNew();
            Func<bool> cancellation = noCancellation ? null : (Func<bool>)(() => cancel && (transport.Peak == 2 || watch.ElapsedMilliseconds > 2500));
            var outcome = manager.ScrapeData_TVShowWithOutcome(ref showItem, ref modifiers, Enums.ScrapeType.SingleField, fields, false, cancellation);
            var tv = showItem.TVShow;
            Check(tv.Title == "Fixture Show" && tv.Plot == "Existing plot" && tv.UniqueIDs.TVDbId == 123, "protected unrelated data preserved");
            return new RunResult
            {
                Outcome = outcome, Peak = transport.Peak, Requests = transport.Requests.ToArray(), Completions = transport.Completions.ToArray(),
                Preview = messages.Logs.ToArray(),
                CancelledRequests = transport.Cancelled, Elapsed = watch.ElapsedMilliseconds,
                Metadata = tv.UniqueIDs.IMDbId + "|" + tv.Title + "|" + tv.Plot + "|" + string.Join(",", tv.Ratings.Items.Select(r =>
                    FormattableString.Invariant($"{r.Type}:{r.Value}:{r.Max}:{r.Votes}:{r.IsDefault}")))
            };
        }
    }

    static OMDb_Data OMDb(Transport transport)
    {
        var module = new OMDb_Data { ScraperEnabled_TV = true };
        OMDb_Data.ConfigScrapeOptions_TV = new Structures.ScrapeOptions { bMainRating = true };
        var scraper = (Scraper)Activator.CreateInstance(typeof(Scraper), PrivateInstance, null,
            new object[] { transport.GetHttpClient(), TimeSpan.FromSeconds(3) }, null);
        scraper.CreateAPI(new OMDb_Data.SpecialSettings { APIKey = "fixture", IMDb = true });
        typeof(OMDb_Data).GetField("_OMDbAPI_TV", PrivateInstance).SetValue(module, scraper);
        return module;
    }

    static Addon Trakt(Transport transport)
    {
        var module = new Addon { ScraperEnabled_TV = true };
        Addon.ConfigScrapeOptions_TV = new Structures.ScrapeOptions { bMainRating = true, bEpisodeRating = true };
        var api = typeof(Addon).GetField("_TraktAPI_TV", PrivateInstance).GetValue(module);
        var client = new TraktClient(new string('a', 64), transport);
        api.GetType().GetMethod("ConfigureClients", PrivateInstance).Invoke(api, new object[]
            { new Addon.AddonSettings { APIAccessToken = "", APIRefreshToken = "" }, client, client });
        return module;
    }

    static void Add(ModulesManager manager, Interfaces.ScraperModule_Data_TV provider) =>
        manager.externalScrapersModules_Data_TV.Add(new ModulesManager._externalScraperModuleClass_Data_TV
            { ProcessorModule = provider, ModuleOrder = manager.externalScrapersModules_Data_TV.Count });

    static void Check(bool expected, string label)
    {
        if (!expected) throw new InvalidOperationException(label);
        checks++;
    }

    sealed class RunResult
    {
        public Outcome Outcome;
        public string Metadata;
        public string[] Requests, Completions, Preview;
        public int Peak, CancelledRequests;
        public long Elapsed;
    }

    sealed class Transport : HttpMessageHandler, IHttpClientProvider
    {
        readonly HttpClient client;
        int active;
        public int Peak, Cancelled;
        public bool FailOMDb, Hold;
        public readonly ConcurrentQueue<string> Requests = new ConcurrentQueue<string>();
        public readonly ConcurrentQueue<string> Completions = new ConcurrentQueue<string>();
        public readonly ConcurrentQueue<Uri> Uris = new ConcurrentQueue<Uri>();
        public Transport() { client = new HttpClient(this); }
        public HttpClient GetHttpClient() => client;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var requestUri = request.RequestUri;
            Uris.Enqueue(requestUri);
            var kind = requestUri.Host.Contains("omdb") ? "omdb" : requestUri.AbsolutePath.StartsWith("/search/") ? "lookup" : "trakt";
            Requests.Enqueue(kind);
            var count = Interlocked.Increment(ref active);
            int observed;
            do { observed = Volatile.Read(ref Peak); }
            while (count > observed && Interlocked.CompareExchange(ref Peak, count, observed) != observed);
            try
            {
                await Task.Delay(Hold ? Timeout.Infinite : kind == "omdb" ? 330 : 70, token).ConfigureAwait(false);
                if (kind != "lookup") Completions.Enqueue(kind);
                if (kind == "omdb" && FailOMDb) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                var json = kind == "omdb" ? "{\"imdbID\":\"tt1234567\",\"imdbRating\":\"8.6\",\"imdbVotes\":\"321\",\"Response\":\"True\"}" :
                    kind == "lookup" ? "[{\"type\":\"show\",\"show\":{\"title\":\"Fixture Show\",\"ids\":{\"trakt\":33,\"tvdb\":123}}}]" :
                    "{\"rating\":7.4,\"votes\":214}";
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
            }
            catch (OperationCanceledException)
            {
                Interlocked.Increment(ref Cancelled);
                throw;
            }
            finally { Interlocked.Decrement(ref active); }
        }
    }

    class Barrier : Interfaces.ScraperModule_Data_TV
    {
        readonly Func<Item, Result> fetch;
        public Barrier(Func<Item, Result> fetch) { this.fetch = fetch; }
        public string ModuleName => "Serial probe";
        public string ModuleVersion => "1";
        public bool ScraperEnabled { get; set; } = true;
        public Result Scraper_TVShow(ref Item item, ref Structures.ScrapeModifiers modifiers, ref Enums.ScrapeType type,
            ref Structures.ScrapeOptions options) => fetch(item);
        public Interfaces.ModuleResult_Data_TVSeason Scraper_TVSeason(ref Item item, Structures.ScrapeOptions options) => default;
        public Interfaces.ModuleResult_Data_TVEpisode Scraper_TVEpisode(ref Item item, Structures.ScrapeOptions options) => default;
        public event Interfaces.ScraperModule_Data_TV.ModuleSettingsChangedEventHandler ModuleSettingsChanged { add { } remove { } }
        public event Interfaces.ScraperModule_Data_TV.ScraperEventEventHandler ScraperEvent { add { } remove { } }
        public event Interfaces.ScraperModule_Data_TV.ScraperSetupChangedEventHandler ScraperSetupChanged { add { } remove { } }
        public event Interfaces.ScraperModule_Data_TV.SetupNeedsRestartEventHandler SetupNeedsRestart { add { } remove { } }
        public void ScraperOrderChanged() { }
        public void Init(string assemblyName) { }
        public Containers.SettingsPanel InjectSetupScraper() => null;
        public void SaveSetupScraper(bool dispose) { }
    }

    sealed class FailedPreparation : Barrier, Interfaces.TVShowPublicRatingsByConfirmedIds
    {
        public FailedPreparation(Func<Item, Result> fetch) : base(fetch) { }
        public Func<Result> PrepareTVShowRatingsFetch(UniqueidContainer ids, Structures.ScrapeOptions options, Func<bool> cancellationPending) =>
            throw new InvalidOperationException("Fixture preparation failure");
    }
}
