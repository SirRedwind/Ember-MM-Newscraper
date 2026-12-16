using System;
using System.Collections.Concurrent;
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
using ScraperModule;
using TMDbLib.Client;
using TMDbLib.Utilities.Serializer;
using Result = EmberAPI.Interfaces.ModuleResult_Data_Movie;

// Run beside isolated Release x86 dependencies and Translations.
static class TMDbInitialization
{
    const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
    const string ConfigError = "Call GetConfig() or SetConfig() first";
    static readonly Structures.ScrapeOptions Fields = new Structures.ScrapeOptions { bMainActors = true, bMainTitle = true, bMainPlot = true };
    static int checks;

    static void Main(string[] args)
    {
        Check("x86 process", Environment.Is64BitProcess, false);
        WebRequest.DefaultWebProxy = null;
        ThreadPool.SetMinThreads(8, 8);
        TMDB_Data.ConfigScrapeOptions_Movie = Fields;
        if (args.Length > 0 && args[0] == "legacy")
        {
            ReproduceLegacy();
            Console.WriteLine("Reproduced the production exception before the pilot (" + checks + " assertions).");
            return;
        }

        VerifyReadiness();
        VerifyUnavailable();
        VerifyParallelTV();
        Console.WriteLine("Passed " + checks + " TMDb initialization assertions.");
    }

    static void VerifyParallelTV()
    {
        using (var server = new Loopback(false))
        {
            server.ReleaseConfig.Set();
            var module = new TMDB_Data();
            typeof(TMDB_Data).GetField("_SpecialSettings_TV", PrivateInstance).SetValue(module,
                new TMDB_Data.SpecialSettings { APIKey = "fixture", FallBackEng = true });
            var scraper = Activator.CreateInstance(typeof(Scraper), PrivateInstance, null,
                new object[] { new Func<string, TMDbClient>(server.NewClient) }, null);
            typeof(TMDB_Data).GetField("_TMDBAPI_TV", PrivateInstance).SetValue(module, scraper);
            var fields = new Structures.ScrapeOptions { bMainTitle = true, bMainPlot = true, bMainRating = true };
            TMDB_Data.ConfigScrapeOptions_TV = fields;
            module.ScraperEnabled_TV = true;
            var item = NewShow(42, "es-ES");
            var capability = (Interfaces.TVShowMetadataByConfirmedId)module;
            var es = capability.PrepareConfirmedTVShowFetch(item.TVShow.UniqueIDs, "es-ES", fields, () => false);
            var pt = capability.PrepareConfirmedTVShowFetch(item.TVShow.UniqueIDs, "pt-BR", fields, () => false);
            item.TVShow.UniqueIDs.TMDbId = 999;
            var requests = new[] { Task.Run(es), Task.Run(pt) };
            Task.WaitAll(requests);
            Check("Spanish request keeps its title and falls back for the empty plot", requests[0].Result.Result.Title + "|" + requests[0].Result.Result.Plot, "Titulo ES|English overview");
            Check("Brazilian request keeps its own locale", requests[1].Result.Result.Title + "|" + requests[1].Result.Result.Plot, "Titulo BR|Resumo BR");
            Check("parallel locales use one configuration", server.ConfigRequests, 1);
            Check("two locale requests plus one English fallback", server.TVRequests.Count, 3);
            Check("preview disabled skips translation requests", server.TVRequests.All(path => !path.Contains("translations")), true);
            Master.eSettings.TVShowScraperMergePreview = true;
            var ids = NewShow(42, "es-ES").TVShow.UniqueIDs;
            var annotated = capability.PrepareConfirmedTVShowFetch(ids, "es-ES", fields, () => false)().Result;
            Check("Spanish title uses returned translation evidence", annotated.ScrapedFieldLanguages["Title"], "returned:es-ES");
            Check("plot identifies the actual English fallback", annotated.ScrapedFieldLanguages["Plot"], "returned:en-US");
            var ambiguous = capability.PrepareConfirmedTVShowFetch(ids, "pt-BR", fields, () => false)().Result;
            Check("shared title stays unknown", ambiguous.ScrapedFieldLanguages["Title"], "unknown");
            Check("Brazilian plot retains its verified locale", ambiguous.ScrapedFieldLanguages["Plot"], "returned:pt-BR");
            Master.eSettings.TVShowScraperMergePreview = false;
            Master.eSettings.TVShowScraperApplyVerifiedMerge = true;
            var applyOnly = capability.PrepareConfirmedTVShowFetch(ids, "es-ES", fields, () => false)().Result;
            Check("Stage 2 independently gets language evidence", applyOnly.ScrapedFieldLanguages["Title"], "returned:es-ES");
            Master.eSettings.TVShowScraperApplyVerifiedMerge = false;

            var serial = RunTV(module, server, fields, false, 42);
            var parallel = RunTV(module, server, fields, true, 42);
            Check("serial and parallel metadata equivalence", parallel.Signature, serial.Signature);
            Check("overlap only with opt-in", serial.Overlap + "/" + parallel.Overlap, "False/True");
            Check("Spanish detail and English fallback preserve request count", serial.Requests.Length + "/" + parallel.Requests.Length, "2/2");
            Check("field locks preserve stored text and ratings", RunTV(module, server, fields, true, 42, locked: true).Signature,
                "Stored|Stored plot|1|42");
            var recovered = RunTV(module, server, fields, true, 99);
            Check("recovery runs after the ratings batch drains", recovered.RecoveredDuringRatings, false);
            Check("only one request for obsolete ID", recovered.Requests.Count(p => p.Contains("/tv/99?")), 1);
            Check("replacement ID reaches the following provider", recovered.DownstreamId, 42);
            Check("recovery result matches the original serial path", recovered.Signature, serial.Signature);
            var cancelled = RunTV(module, server, fields, true, 42, cancel: true);
            Check("cancellation keeps prior metadata and skips following provider", cancelled.Signature + "/" + cancelled.DownstreamId, "Stored|Stored plot|1|42/0");
            Check("cancelled request closes its transport", server.StallClosed.Wait(1500), true);
            Console.WriteLine("TMDb controlled show retrieval: serial {0} ms, parallel {1} ms, two requests each.", serial.Elapsed, parallel.Elapsed);
        }
    }

    static Database.DBElement NewShow(int id, string language)
    {
        var item = new Database.DBElement(Enums.ContentType.TVShow) { IsOnline = true, Language = language,
            TVShow = new EmberAPI.MediaContainers.TVShow { Title = "Stored", Plot = "Stored plot" } };
        item.TVShow.UniqueIDs.IMDbId = "tt1234567";
        item.TVShow.UniqueIDs.TVDbId = 123;
        item.TVShow.UniqueIDs.TMDbId = id;
        item.TVShow.Ratings.Items.Add(new EmberAPI.MediaContainers.RatingDetails { Type = "imdb", Value = 1, Max = 10, Votes = 2, IsDefault = true });
        item.Seasons.Add(new Database.DBElement(Enums.ContentType.TVSeason) { TVSeason = new EmberAPI.MediaContainers.SeasonDetails { Season = -1 } });
        return item;
    }

    static (string Signature, bool Overlap, bool RecoveredDuringRatings, int DownstreamId, string[] Requests, long Elapsed)
        RunTV(TMDB_Data module, Loopback server, Structures.ScrapeOptions fields, bool parallel, int showId, bool locked = false, bool cancel = false)
    {
        Master.eSettings = new Settings { TVScraperParallel = parallel, TVLockShowTitle = locked, TVLockShowPlot = locked,
            TVLockShowRating = locked, TVScraperRatingDefaultType = "imdb" };
        server.TVDelay = 125;
        server.StallTV = cancel;
        int downstreamId = 0;
        var start = server.TVRequests.Count;
        var manager = new ModulesManager();
        var ratings = new RatingsProbe(server);
        foreach (var provider in new Interfaces.ScraperModule_Data_TV[] { ratings, module, new TVProbe(id => downstreamId = id) })
            manager.externalScrapersModules_Data_TV.Add(new ModulesManager._externalScraperModuleClass_Data_TV
                { ProcessorModule = provider, ModuleOrder = manager.externalScrapersModules_Data_TV.Count });
        var item = NewShow(showId, "es-ES");
        var modifiers = new Structures.ScrapeModifiers { MainNFO = true };
        var elapsed = Stopwatch.StartNew();
        var outcome = manager.ScrapeData_TVShowWithOutcome(ref item, ref modifiers, Enums.ScrapeType.SingleField,
            fields, false, () => cancel && server.StallStarted.IsSet);
        Check("expected coordinator outcome", outcome, cancel ? ModulesManager.MetadataScrapeOutcome.Cancelled : ModulesManager.MetadataScrapeOutcome.Success);
        return (item.TVShow.Title + "|" + item.TVShow.Plot + "|" + item.TVShow.Ratings.Items.Single(r => r.Type == "imdb").Value + "|" + item.TVShow.UniqueIDs.TMDbId,
            ratings.Overlap, ratings.RecoveredDuringRatings, downstreamId, server.TVRequests.Skip(start).ToArray(), elapsed.ElapsedMilliseconds);
    }

    class TVProbe : Interfaces.ScraperModule_Data_TV
    {
        readonly Action<int> observe;
        public TVProbe(Action<int> observe) { this.observe = observe; }
        public string ModuleName => GetType().Name;
        public string ModuleVersion => "1";
        public bool ScraperEnabled { get; set; } = true;
        public virtual Interfaces.ModuleResult_Data_TVShow Scraper_TVShow(ref Database.DBElement item, ref Structures.ScrapeModifiers mod,
            ref Enums.ScrapeType type, ref Structures.ScrapeOptions fields) { observe(item.TVShow.UniqueIDs.TMDbId); return default; }
        public Interfaces.ModuleResult_Data_TVEpisode Scraper_TVEpisode(ref Database.DBElement item, Structures.ScrapeOptions fields) => default;
        public Interfaces.ModuleResult_Data_TVSeason Scraper_TVSeason(ref Database.DBElement item, Structures.ScrapeOptions fields) => default;
        public event Interfaces.ScraperModule_Data_TV.ModuleSettingsChangedEventHandler ModuleSettingsChanged { add { } remove { } }
        public event Interfaces.ScraperModule_Data_TV.ScraperEventEventHandler ScraperEvent { add { } remove { } }
        public event Interfaces.ScraperModule_Data_TV.ScraperSetupChangedEventHandler ScraperSetupChanged { add { } remove { } }
        public event Interfaces.ScraperModule_Data_TV.SetupNeedsRestartEventHandler SetupNeedsRestart { add { } remove { } }
        public void Init(string assemblyName) { }
        public void ScraperOrderChanged() { }
        public Containers.SettingsPanel InjectSetupScraper() => null;
        public void SaveSetupScraper(bool dispose) { }
    }

    sealed class RatingsProbe : TVProbe, Interfaces.TVShowPublicRatingsByConfirmedIds
    {
        readonly Loopback server;
        public bool Overlap, RecoveredDuringRatings;
        public RatingsProbe(Loopback server) : base(_ => { }) { this.server = server; }
        public override Interfaces.ModuleResult_Data_TVShow Scraper_TVShow(ref Database.DBElement item, ref Structures.ScrapeModifiers mod,
            ref Enums.ScrapeType type, ref Structures.ScrapeOptions fields) => Fetch(() => false);
        public Func<Interfaces.ModuleResult_Data_TVShow> PrepareTVShowRatingsFetch(EmberAPI.MediaContainers.UniqueidContainer ids,
            Structures.ScrapeOptions options, Func<bool> cancellationPending) => () => Fetch(cancellationPending);
        Interfaces.ModuleResult_Data_TVShow Fetch(Func<bool> cancel)
        {
            var start = server.TVRequests.Count;
            var timer = Stopwatch.StartNew();
            while (timer.ElapsedMilliseconds < 370)
            {
                if (cancel()) return new Interfaces.ModuleResult_Data_TVShow { Cancelled = true };
                Thread.Sleep(10);
            }
            var during = server.TVRequests.Skip(start).ToArray();
            Overlap = during.Length > 0;
            RecoveredDuringRatings = during.Any(p => p.Contains("/find/"));
            var show = new EmberAPI.MediaContainers.TVShow();
            show.Ratings.Add(new EmberAPI.MediaContainers.RatingDetails { Type = "imdb", Value = 8, Max = 10, Votes = 42 });
            return new Interfaces.ModuleResult_Data_TVShow { Result = show };
        }
    }

    static void ReproduceLegacy()
    {
        using (var server = new Loopback(true))
        {
            var module = new TMDB_Data();
            var scraper = (Scraper)typeof(TMDB_Data).GetField("_TMDBAPI_Movie", PrivateInstance).GetValue(module);
            var client = server.NewClient("");
            // Recreate the checkpoint's publication state while GetConfigAsync is in flight.
            typeof(Scraper).GetField("_client", PrivateInstance).SetValue(scraper, client);
            var pending = client.GetConfigAsync();
            Check("config has started", server.ConfigEntered.Wait(3000), true);
            Check("checkpoint exposes the unfinished client", scraper.IsClientCreated, true);
            Check("movie metadata fails before configuration", ScrapeException(module), ConfigError);
            server.ReleaseConfig.Set();
            try { pending.GetAwaiter().GetResult(); }
            catch (Exception) { }
            Check("failed config leaves the client unconfigured", client.HasConfig, false);
            Check("the next movie still fails after config failure", ScrapeException(module), ConfigError);
            Check("both movie-detail requests completed", server.MovieRequests, 2);
        }
    }

    static string ScrapeException(TMDB_Data module)
    {
        try { Scrape(module); }
        catch (InvalidOperationException ex) { return ex.Message; }
        throw new Exception("Expected TMDb config exception.");
    }

    static void VerifyReadiness()
    {
        Master.eSettings.MovieScraperMergePreview = true;
        using (var server = new Loopback(false))
        {
            var module = CreateModule(server, "fixture", true);
            Check("config starts on enable", server.ConfigEntered.Wait(3000), true);
            var scrape = Task.Run(() => Scrape(module));
            Check("scrape waits for configuration", scrape.Wait(150), false);
            Check("movie requests are gated", server.MovieRequests, 0);
            server.ReleaseConfig.Set();
            var result = scrape.GetAwaiter().GetResult();
            Check("known movie returns a result", result.Result.Title, "Fixture title");
            Check("actor artwork uses configured image URL", result.Result.Actors[0].URLOriginal, "https://images.example/original/actor.jpg");
            Check("English client can fetch fallback plot", result.Result.Plot, "Fallback plot");
            Check("title matches German translation payload", result.Result.ScrapedFieldLanguages["Title"], "returned:de-DE");
            Check("English fallback plot matches English translation payload", result.Result.ScrapedFieldLanguages["Plot"], "returned:en-US");
            Check("one config request covers both clients", server.ConfigRequests, 1);
            Check("both preferred and English details fetched", server.MovieRequests, 2);
            Check("no retrieval failure", result.RetrievalFailed, false);
            Check("next lookup reuses configuration", Scrape(module).Result.Title, "Fixture title");
            Check("config acquired only once", server.ConfigRequests, 1);
            var spanish = Scrape(module, "es-ES").Result;
            Check("Spanish title is verified", spanish.ScrapedFieldLanguages["Title"], "returned:es-ES");
            Check("English plot from Spanish response is identified", spanish.ScrapedFieldLanguages["Plot"], "returned:en-US");
            var brazilian = Scrape(module, "pt-BR").Result;
            Check("Brazilian title is verified", brazilian.ScrapedFieldLanguages["Title"], "returned:pt-BR");
            Check("ambiguous translations stay unknown", brazilian.ScrapedFieldLanguages["Plot"], "unknown");
            var invariant = Scrape(module, "it-IT").Result;
            Check("original-language title with one catalog translation stays unknown", invariant.ScrapedFieldLanguages["Title"], "unknown");
            var shared = Scrape(module, "fr-FR").Result;
            Check("title shared across two languages with different case and spacing stays unknown", shared.ScrapedFieldLanguages["Title"], "unknown");
            Check("preview uses existing detail requests", server.MovieRequests, 8);
            Check("translation evidence is appended to each request", server.TranslatedRequests, 8);
            Master.eSettings.MovieScraperMergePreview = false;
            Check("disabled preview has no language sidecar", Scrape(module, "es-ES").Result.ScrapedFieldLanguages, null);
            Check("disabled preview requests no translations", server.TranslatedRequests, 8);
            Master.eSettings.MovieScraperApplyVerifiedMerge = true;
            Check("Stage 2 gets evidence with preview disabled", Scrape(module, "pt-BR").Result.ScrapedFieldLanguages["Title"], "returned:pt-BR");
            Master.eSettings.MovieScraperApplyVerifiedMerge = false;
        }
        Master.eSettings.MovieScraperMergePreview = false;
    }

    static void VerifyUnavailable()
    {
        using (var server = new Loopback(true))
        {
            server.ReleaseConfig.Set();
            var module = CreateModule(server, "fixture", false);
            var result = Scrape(module);
            Check("config failure is retrieval failure", result.RetrievalFailed, true);
            Check("config failure is quiet cancellation-wise", result.Cancelled, false);
            Check("config failure has no metadata", result.Result, null);
            Check("config failure blocks requests", server.MovieRequests, 0);
            Check("subsequent item remains safe", Scrape(module).RetrievalFailed, true);
            Check("failed config is not repeated for each item", server.ConfigRequests, 1);
            var scraper = typeof(TMDB_Data).GetField("_TMDBAPI_Movie", PrivateInstance).GetValue(module);
            typeof(Scraper).GetField("_retryConfigurationAfterUtc", PrivateInstance).SetValue(scraper, DateTime.UtcNow.AddSeconds(-1));
            Check("config can retry after the cooldown", Scrape(module).RetrievalFailed, true);
            Check("cooldown permitted one retry", server.ConfigRequests, 2);
            server.FailConfig = false;
            module.ScraperEnabled_Movie = false;
            module.ScraperEnabled_Movie = true;
            Check("re-enable retries and recovers", Scrape(module).Result.Title, "Fixture title");
            Check("re-enable retries without waiting for the cooldown", server.ConfigRequests, 3);
        }

        using (var server = new Loopback(false))
        {
            var module = CreateModule(server, "", false);
            Check("missing key is a retrieval failure", Scrape(module).RetrievalFailed, true);
            Check("missing key makes no config request", server.ConfigRequests, 0);
            Check("missing key makes no movie request", server.MovieRequests, 0);
        }
    }

    static TMDB_Data CreateModule(Loopback server, string key, bool english)
    {
        var module = new TMDB_Data();
        var settings = new TMDB_Data.SpecialSettings { APIKey = key, FallBackEng = english };
        typeof(TMDB_Data).GetField("_SpecialSettings_Movie", PrivateInstance).SetValue(module, settings);
        var scraper = Activator.CreateInstance(typeof(Scraper), PrivateInstance, null,
            new object[] { new Func<string, TMDbClient>(server.NewClient) }, null);
        typeof(TMDB_Data).GetField("_TMDBAPI_Movie", PrivateInstance).SetValue(module, scraper);
        module.ScraperEnabled_Movie = true;
        return module;
    }

    static Result Scrape(TMDB_Data module, string language = "de-DE")
    {
        var movie = new Database.DBElement(Enums.ContentType.Movie)
        {
            Language = language,
            Movie = new EmberAPI.MediaContainers.Movie()
        };
        movie.Movie.UniqueIDs.TMDbId = 42;
        var modifiers = new Structures.ScrapeModifiers { MainNFO = true };
        var type = Enums.ScrapeType.AllAuto;
        var options = Fields;
        return module.Scraper_Movie(ref movie, ref modifiers, ref type, ref options);
    }

    static void Check(string label, object actual, object expected)
    {
        if (!Equals(actual, expected)) throw new Exception(label + ": expected [" + expected + "], got [" + actual + "]");
        checks++;
    }

    sealed class Loopback : IDisposable
    {
        const string Config = @"{""images"":{""base_url"":""https://images.example/"",""secure_base_url"":""https://images.example/""}}";
        readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        readonly Thread accept;
        public readonly ManualResetEventSlim ConfigEntered = new ManualResetEventSlim();
        public readonly ManualResetEventSlim ReleaseConfig = new ManualResetEventSlim();
        public int MovieRequests, ConfigRequests, TranslatedRequests;
        public volatile bool FailConfig;
        public volatile bool StallTV;
        public int TVDelay;
        public readonly ConcurrentQueue<string> TVRequests = new ConcurrentQueue<string>();
        public readonly ManualResetEventSlim StallStarted = new ManualResetEventSlim();
        public readonly ManualResetEventSlim StallClosed = new ManualResetEventSlim();

        public Loopback(bool failConfig)
        {
            FailConfig = failConfig;
            listener.Start();
            accept = new Thread(Accept) { IsBackground = true };
            accept.Start();
        }

        public TMDbClient NewClient(string key)
        {
            var serializer = (ITMDbSerializer)Activator.CreateInstance(typeof(Scraper).Assembly.GetType("ScraperModule.MoviePreviewSerializer", true), true);
            return new TMDbClient("fixture", false, "127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port, serializer: serializer);
        }

        void Accept()
        {
            while (true)
            {
                TcpClient client;
                try { client = listener.AcceptTcpClient(); }
                catch (SocketException) { return; }
                ThreadPool.QueueUserWorkItem(_ => Respond(client));
            }
        }

        void Respond(TcpClient client)
        {
            using (client)
            using (var stream = client.GetStream())
            using (var reader = new StreamReader(stream, Encoding.ASCII))
            {
                var request = reader.ReadLine() ?? "";
                for (string header = reader.ReadLine(); !string.IsNullOrEmpty(header); header = reader.ReadLine()) { }
                string body;
                string status = "200 OK";
                if (request.Contains("/configuration?"))
                {
                    Interlocked.Increment(ref ConfigRequests);
                    ConfigEntered.Set();
                    if (!ReleaseConfig.Wait(8000)) status = "500 Internal Server Error";
                    if (FailConfig) status = "401 Unauthorized";
                    body = status == "200 OK" ? Config : @"{""status_code"":7,""status_message"":""Fixture rejected configuration""}";
                }
                else if (request.Contains("/movie/42?"))
                {
                    Interlocked.Increment(ref MovieRequests);
                    bool spanish = request.Contains("language=es-ES"), brazilian = request.Contains("language=pt-BR");
                    bool invariant = request.Contains("language=it-IT"), shared = request.Contains("language=fr-FR");
                    var title = invariant ? "Alone in the Dark" : shared ? "Common Title" : spanish ? "Titulo espanol" : brazilian ? "Titulo brasileiro" : "Fixture title";
                    var original = invariant ? "Alone in the Dark" : "Original fixture title";
                    var overview = spanish || invariant || shared || request.Contains("language=en-US") ? "Fallback plot" : brazilian ? "Shared plot" : "";
                    var evidence = "";
                    if (request.Contains("translations"))
                    {
                        Interlocked.Increment(ref TranslatedRequests);
                        evidence = ",\"translations\":{\"id\":42,\"translations\":[" +
                            "{\"iso_639_1\":\"de\",\"iso_3166_1\":\"DE\",\"data\":{\"title\":\"Fixture title\"}}," +
                            "{\"iso_639_1\":\"en\",\"iso_3166_1\":\"US\",\"data\":{\"overview\":\"Fallback plot\"}}," +
                            "{\"iso_639_1\":\"es\",\"iso_3166_1\":\"ES\",\"data\":{\"title\":\"Titulo espanol\",\"overview\":\"Shared plot\"}}," +
                            "{\"iso_639_1\":\"pt\",\"iso_3166_1\":\"BR\",\"data\":{\"title\":\"Titulo brasileiro\",\"overview\":\"Shared plot\"}}," +
                            "{\"iso_639_1\":\"de\",\"iso_3166_1\":\"AT\",\"data\":{\"title\":\"Alone in the Dark\"}}," +
                            "{\"iso_639_1\":\"fr\",\"iso_3166_1\":\"FR\",\"data\":{\"title\":\"Common Title\"}}," +
                            "{\"iso_639_1\":\"en\",\"iso_3166_1\":\"GB\",\"data\":{\"title\":\"common  TITLE\"}}]}";
                    }
                    body = "{\"id\":42,\"imdb_id\":\"tt1234567\",\"title\":\"" + title + "\",\"original_title\":\"" + original + "\",\"overview\":\"" + overview +
                        "\",\"credits\":{\"cast\":[{\"id\":1,\"name\":\"Actor\",\"character\":\"Role\",\"profile_path\":\"/actor.jpg\"}]}" + evidence + "}";
                }
                else if (request.Contains("/tv/") || request.Contains("/find/"))
                {
                    TVRequests.Enqueue(request);
                    if (StallTV)
                    {
                        stream.ReadTimeout = 2500;
                        StallStarted.Set();
                        try { if (stream.ReadByte() == -1) StallClosed.Set(); }
                        catch (IOException ex) when ((ex.InnerException as SocketException)?.SocketErrorCode == SocketError.ConnectionReset) { StallClosed.Set(); }
                        return;
                    }
                    Thread.Sleep(TVDelay);
                    if (request.Contains("/tv/99?")) { status = "404 Not Found"; body = "{}"; }
                    else if (request.Contains("/find/")) body = "{\"tv_results\":[{\"id\":42}]}";
                    else
                    {
                        var locale = request.Contains("es-ES") ? "ES" : request.Contains("pt-BR") ? "BR" : "EN";
                        var plot = locale == "ES" ? "" : locale == "BR" ? "Resumo BR" : "English overview";
                        var translations = request.Contains("translations") ? ",\"translations\":{\"translations\":[" +
                            "{\"iso_639_1\":\"es\",\"iso_3166_1\":\"ES\",\"data\":{\"name\":\"Titulo ES\"}}," +
                            "{\"iso_639_1\":\"en\",\"iso_3166_1\":\"US\",\"data\":{\"name\":\"Titulo BR\",\"overview\":\"English overview\"}}," +
                            "{\"iso_639_1\":\"pt\",\"iso_3166_1\":\"BR\",\"data\":{\"name\":\"Titulo BR\",\"overview\":\"Resumo BR\"}}]}" : "";
                        body = "{\"id\":42,\"original_name\":\"Original show title\",\"name\":\"Titulo " + locale + "\",\"overview\":\"" + plot +
                            "\",\"external_ids\":{\"imdb_id\":\"tt1234567\",\"tvdb_id\":123}" + translations + "}";
                    }
                }
                else
                {
                    status = "404 Not Found";
                    body = "{}";
                }
                var bytes = Encoding.UTF8.GetBytes(body);
                var headers = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: application/json\r\nContent-Length: " +
                    bytes.Length + "\r\nConnection: close\r\n\r\n");
                stream.Write(headers, 0, headers.Length);
                stream.Write(bytes, 0, bytes.Length);
            }
        }

        public void Dispose()
        {
            ReleaseConfig.Set();
            listener.Stop();
            accept.Join();
        }
    }
}
