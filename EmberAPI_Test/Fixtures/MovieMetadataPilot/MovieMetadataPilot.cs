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
using EmberAPI;
using ScraperModule;
using Movie = EmberAPI.MediaContainers.Movie;
using Rating = EmberAPI.MediaContainers.RatingDetails;
using Outcome = EmberAPI.ModulesManager.MetadataScrapeOutcome;

// Run against Release x86 assemblies in a disposable directory with Translations,
// Profiles/Default, and the application's assembly binding redirects.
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
        Check("disabled by default", Master.eSettings.MovieScraperParallelOMDbOFDb, false);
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
    }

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
            Master.eSettings.MovieScraperParallelOMDbOFDb = enabled;
            Master.eSettings.MovieLockTitle = lockTitle;
            Master.eSettings.MovieLockRating = lockRatings;
            Master.eSettings.ProxyURI = "127.0.0.1";
            Master.eSettings.ProxyPort = server.Port;

            var omdb = new OMDb_Data { ScraperEnabled_Movie = true };
            OMDb_Data.ConfigScrapeOptions_Movie = new Structures.ScrapeOptions { bMainRating = true };
            if (omdbReady)
            {
                var omdbScraper = (Scraper)Activator.CreateInstance(typeof(Scraper), BindingFlags.Instance | BindingFlags.NonPublic,
                    null, new object[] { http, TimeSpan.FromSeconds(5) }, null);
                omdbScraper.CreateAPI(new OMDb_Data.SpecialSettings { APIKey = "fixture", IMDb = true, Tomatometer = true });
                GetField(omdb, "_OMDbAPI_Movie").SetValue(omdb, omdbScraper);
            }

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
        checks++;
    }

    sealed class RunResult
    {
        public string Metadata, DownstreamTitle;
        public Outcome Outcome;
        public long Elapsed;
        public int Requests, Peak;
        public bool CorrectId;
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
                    if ((omdb || search) && !request.Contains(ImdbId)) CorrectId = false;
                    if (!omdb && !search && !request.Contains("/film/42,Fixture/")) throw new Exception("Unexpected request path");

                    lock (sync)
                    {
                        Requests++;
                        Active++;
                        Peak = Math.Max(Active, Peak);
                        if (Active == 2 && cancellation != null) cancellation.Cancel();
                    }
                    Thread.Sleep(omdb ? (reverse ? 600 : 350) : 200);
                    var failed = omdb ? failOMDb : failOFDb;
                    var body = failed ? "" : omdb
                        ? (malformedOMDb ? "{" : "{\"Title\":\"Fixture\",\"imdbID\":\"" + ImdbId + "\",\"imdbRating\":\"8.2\",\"imdbVotes\":\"1,000\",\"Ratings\":null,\"Response\":\"True\"}")
                        : search ? "[{\"category\":\"Titel\",\"url\":\"/film/42,Fixture/\"}]"
                        : "<h1 itemprop=\"name\">Fixture title (2026)</h1><div id=\"div_Details\">"
                            + "<h5><a href=\"https://www.imdb.com/title/" + ImdbId + "/\">IMDb</a></h5>"
                            + "<span itemprop=\"genre\">Thriller</span></div>";
                    var bytes = Encoding.UTF8.GetBytes(body);
                    var headers = Encoding.ASCII.GetBytes("HTTP/1.1 " + (failed ? "503 Service Unavailable" : "200 OK") +
                        "\r\nContent-Type: " + (omdb || search ? "application/json" : "text/html") +
                        "\r\nContent-Length: " + bytes.Length + "\r\nConnection: close\r\n\r\n");
                    lock (sync)
                    {
                        Active--;
                        stream.Write(headers, 0, headers.Length);
                        stream.Write(bytes, 0, bytes.Length);
                    }
                }
            }
            catch (IOException) when (cancellation != null && cancellation.IsCancellationRequested) { }
            catch (Exception ex) { Error = ex; }
        }

        public void Dispose()
        {
            listener.Stop();
            accept.Join();
            foreach (var handler in handlers) handler.Join();
        }
    }

    sealed class Probe : Interfaces.ScraperModule_Data_Movie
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
