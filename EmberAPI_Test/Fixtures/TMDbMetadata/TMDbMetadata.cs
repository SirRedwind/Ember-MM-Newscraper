using System;
using System.Collections;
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

    static void Main(string[] args)
    {
        WebRequest.DefaultWebProxy = null;
        ThreadPool.SetMinThreads(12, 12);
        Check("x86", Environment.Is64BitProcess, false);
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
    }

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
            var artwork = new clsAPITMDB();
            var artworkClient = LookupClient(typeof(clsAPITMDB), "fixture", server);
            artworkClient.GetConfigAsync().GetAwaiter().GetResult();
            typeof(clsAPITMDB).GetField("_client", Private).SetValue(artwork, artworkClient);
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
            typeof(TMDB_Image).GetField("_TMDBAPI_TV", Private).SetValue(imageModule, artwork);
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

#if !BASELINE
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
            Check("season omits unused credits", server.Targets.Single().Contains("credits"), false);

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
        public readonly ConcurrentQueue<string> Targets = new ConcurrentQueue<string>();
        public readonly ManualResetEventSlim Started = new ManualResetEventSlim();
        public int Delay;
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
                    Thread.Sleep(Delay);
                    var response = Body(target);
                    var bytes = Encoding.UTF8.GetBytes(response ?? "{}");
                    var headers = Encoding.ASCII.GetBytes("HTTP/1.1 " + (response == null ? "404 Not Found" : "200 OK") +
                        "\r\nContent-Type: application/json\r\nContent-Length: " + bytes.Length + "\r\nConnection: close\r\n\r\n");
                    stream.Write(headers, 0, headers.Length);
                    stream.Write(bytes, 0, bytes.Length);
                }
            }
            catch (IOException) { } // Cancellation closes the HTTP socket.
        }
        string Body(string path)
        {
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
