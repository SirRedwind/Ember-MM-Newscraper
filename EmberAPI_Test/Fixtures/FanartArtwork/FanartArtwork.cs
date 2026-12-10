using System;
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
using ScraperModule.FanartTVs;
using Results = EmberAPI.MediaContainers.SearchResultsContainer;

// Run beside Release x86 assemblies and Translations. --baseline uses the accepted pre-change DLLs.
static class FanartArtwork
{
    const string Poster = "https://assets.example/fanart/poster.jpg";
    const string Movie = "{\"name\":\"Fixture\",\"tmdb_id\":\"550\",\"movieposter\":[{\"url\":\"" + Poster + "\",\"lang\":\"en\",\"likes\":\"9\"}],\"hdmovieclearart\":[{\"url\":\"https://assets.example/fanart/hd-art.png\",\"lang\":\"en\",\"likes\":\"4\"}],\"movieart\":[{\"url\":\"https://assets.example/fanart/sd-art.png\",\"lang\":\"en\",\"likes\":\"2\"}]}";
    const string TV = "{\"name\":\"Fixture TV\",\"thetvdb_id\":\"121361\",\"tvposter\":[{\"url\":\"" + Poster + "\",\"lang\":\"en\",\"likes\":\"7\"}],\"seasonposter\":[{\"url\":\"" + Poster + "\",\"lang\":\"en\",\"likes\":\"3\",\"season\":\"all\"},{\"url\":\"" + Poster + "\",\"lang\":\"en\",\"likes\":\"3\",\"season\":\"1\"}],\"showbackground\":[{\"url\":\"https://assets.example/fanart/background.jpg\",\"lang\":\"00\",\"likes\":\"5\"}]}";
    const BindingFlags Internal = BindingFlags.Instance | BindingFlags.NonPublic;
    static int assertions;

    static void Main(string[] args)
    {
        WebRequest.DefaultWebProxy = null;
        Check("x86 runtime", !Environment.Is64BitProcess);
        if (args.Contains("--live"))
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var live = new Scraper(Settings(""));
            var options = new Structures.ScrapeModifiers { MainPoster = true };
            var movies = live.GetImages_Movie_MovieSet("550", options).MainPosters.Count;
            var shows = live.GetImages_TV(121361, options).MainPosters.Count;
            Check("movie artwork is available live", movies > 0);
            Check("TV artwork is available live", shows > 0);
            Console.WriteLine("Live FanartTV: {0} movie posters and {1} TV posters.", movies, shows);
            return;
        }
        bool baseline = args.Contains("--baseline");
        using (var server = new Server())
        using (var http = new HttpClient(new HttpClientHandler { UseProxy = false }))
        {
            Scraper scraper;
            if (baseline)
            {
                scraper = new Scraper(Settings(""));
                FanartTv.API.Server = server.Endpoint.AbsoluteUri;
                FanartTv.API.Key = "fixture";
                Check("legacy helper fails without a proxy object before sending HTTP",
                    scraper.GetImages_TV(121361, new Structures.ScrapeModifiers { MainPoster = true }).MainPosters.Count == 0 && server.Count == 0);
                // Supply a direct proxy object to exercise the rest of the legacy transport.
                WebRequest.DefaultWebProxy = new WebProxy();
                scraper.GetImages_TV(121361, new Structures.ScrapeModifiers());
                Check("legacy TV lookup sends a request when no artwork is requested", server.Count == 1);
            }
            else scraper = CreateScraper(Catalog(http, server.Endpoint), Settings(""));
            var warmup = new Structures.ScrapeModifiers { MainPoster = true };
            scraper.GetImages_Movie_MovieSet("551", warmup);
            scraper.GetImages_TV(121360, warmup);
            int alreadySent = server.Count;
            var timer = Stopwatch.StartNew();
            var poster = scraper.GetImages_Movie_MovieSet("550", new Structures.ScrapeModifiers { MainPoster = true }).MainPosters.Single();
            Check("movie poster preserves votes and preview URL", poster.Likes == 9 && poster.URLThumb == Poster.Replace("/fanart/", "/preview/"));
            var art = scraper.GetImages_Movie_MovieSet("550", new Structures.ScrapeModifiers { MainClearArt = true });
            Check("movie HD-only preference preserved", art.MainClearArts.Count == 1 && art.MainClearArts[0].URLOriginal.EndsWith("/hd-art.png"));
            Check("TV poster available", scraper.GetImages_TV(121361, new Structures.ScrapeModifiers { MainPoster = true }).MainPosters.Count == 1);
            var season = scraper.GetImages_TV(121361, new Structures.ScrapeModifiers { SeasonPoster = true });
            Check("selected and all-season posters retain their season IDs", season.SeasonPosters.Select(image => image.Season).SequenceEqual(new[] { -1, 1 }));
            Check("TV background available", scraper.GetImages_TV(121361, new Structures.ScrapeModifiers { MainFanart = true }).MainFanarts.Count == 1);
            int requests = server.Count - alreadySent;
            Check("request count across five projections", requests == (baseline ? 5 : 2));
            Console.WriteLine("Five movie and TV projections: {0} requests in {1} ms.", requests, timer.ElapsedMilliseconds);
        }

        if (!baseline)
        {
            VerifyCacheAndFailures();
            VerifyCancellation(false);
            VerifyCancellation(true);
        }
        Console.WriteLine("Passed {0} FanartTV artwork assertions.", assertions);
    }

    static void VerifyCacheAndFailures()
    {
        var transport = new Transport();
        using (var http = new HttpClient(transport))
        {
            var catalog = Catalog(http);
            var scraper = CreateScraper(catalog, Settings("alpha"));
            var poster = new Structures.ScrapeModifiers { MainPoster = true };
            Check("no supported artwork produces no request", scraper.GetImages_TV(121361, new Structures.ScrapeModifiers()).MainPosters.Count == 0 && transport.Count == 0);
            var first = scraper.GetImages_TV(121361, poster);
            first.MainPosters.Clear();
            Check("cached response is projected into fresh mutable candidates", scraper.GetImages_TV(121361, poster).MainPosters.Count == 1 && transport.Count == 1);
            Check("credentials travel in headers without a query string", transport.LastAudience == "alpha" && transport.CleanHttps);
            Check("another personal key uses a separate catalog", CreateScraper(catalog, Settings("beta")).GetImages_TV(121361, poster).MainPosters.Count == 1 &&
                transport.Count == 2 && transport.LastAudience == "beta");

            transport.Status = HttpStatusCode.ServiceUnavailable;
            Check("HTTP failure yields empty artwork", scraper.GetImages_TV(121362, poster).MainPosters.Count == 0);
            transport.Status = HttpStatusCode.OK;
            Check("HTTP failure is not cached", scraper.GetImages_TV(121362, poster).MainPosters.Count == 1);
            transport.Body = "{";
            Check("malformed response yields empty artwork", scraper.GetImages_TV(121363, poster).MainPosters.Count == 0);
            transport.Body = TV;
            Check("malformed response is not cached", scraper.GetImages_TV(121363, poster).MainPosters.Count == 1);
            transport.Body = "{}";
            Check("empty legacy catalog yields no artwork", scraper.GetImages_TV(121364, poster).MainPosters.Count == 0);
            transport.Body = TV;
            Check("empty catalog is not cached", scraper.GetImages_TV(121364, poster).MainPosters.Count == 1);

            var expired = CreateScraper(Catalog(http, lifetime: TimeSpan.Zero), Settings("alpha"));
            int previous = transport.Count;
            expired.GetImages_TV(121361, poster);
            expired.GetImages_TV(121361, poster);
            Check("expired catalogs are refreshed", transport.Count == previous + 2);
        }

        var delayed = new Transport { Stall = true };
        using (var http = new HttpClient(delayed))
        {
            var scraper = CreateScraper(Catalog(http, timeout: 250), Settings(""));
            var poster = new Structures.ScrapeModifiers { MainPoster = true };
            var timer = Stopwatch.StartNew();
            Check("a stalled catalog reaches the deadline and returns empty", scraper.GetImages_TV(121361, poster).MainPosters.Count == 0 && delayed.Cancelled);
            Check("deadline ends within fixture tolerance", timer.ElapsedMilliseconds < 1200);
            Console.WriteLine("250 ms fixture deadline returned in {0} ms.", timer.ElapsedMilliseconds);
            delayed.Stall = false;
            Check("a timed-out catalog can be retried", scraper.GetImages_TV(121361, poster).MainPosters.Count == 1);
        }
    }

    static void VerifyCancellation(bool television)
    {
        var transport = new Transport { Stall = true, Body = television ? TV : Movie };
        using (var http = new HttpClient(transport))
        using (var cancel = new CancellationTokenSource())
        {
            var catalog = Catalog(http);
            var constructor = typeof(FanartTV_Image).GetConstructors(Internal).Single();
            var module = (FanartTV_Image)constructor.Invoke(new[] { catalog });
            var manager = new ModulesManager();
            Database.DBElement item;
            if (television)
            {
                module.Init_TV("scraper.Image.FanartTV");
                module.ScraperEnabled_TV = true;
                manager.externalScrapersModules_Image_TV.Add(new ModulesManager._externalScraperModuleClass_Image_TV { ProcessorModule = module });
                item = new Database.DBElement(Enums.ContentType.TVShow) { IsOnline = true, TVShow = new EmberAPI.MediaContainers.TVShow { Title = "Fixture" } };
                item.TVShow.UniqueIDs.TVDbId = 121361;
            }
            else
            {
                module.Init_Movie("scraper.Image.FanartTV");
                module.ScraperEnabled_Movie = true;
                manager.externalScrapersModules_Image_Movie.Add(new ModulesManager._externalScraperModuleClass_Image_Movie { ProcessorModule = module });
                item = new Database.DBElement(Enums.ContentType.Movie) { IsOnline = true, Movie = new EmberAPI.MediaContainers.Movie() };
                item.Movie.UniqueIDs.TMDbId = 550;
            }
            var mods = new Structures.ScrapeModifiers { MainPoster = true };
            var images = new Results();
            Func<bool> scrape = () => television
                ? manager.ScrapeImage_TV(ref item, ref images, mods, false, () => cancel.IsCancellationRequested)
                : manager.ScrapeImage_Movie(ref item, ref images, mods, false, () => cancel.IsCancellationRequested);
            var pending = Task.Run(scrape);
            Check("coordinator dispatches FanartTV", transport.Started.Wait(2000));
            var timer = Stopwatch.StartNew();
            cancel.Cancel();
            Check("coordinator reports cancellation", pending.GetAwaiter().GetResult());
            Check("cancellation reached HTTP and discarded candidates", transport.Cancelled && images.MainPosters.Count == 0);
            Check("cancellation did not wait for the deadline", timer.ElapsedMilliseconds < 1000);
            Console.WriteLine("Active {0} cancellation returned in {1} ms.", television ? "TV" : "movie", timer.ElapsedMilliseconds);
            Check("pre-cancelled coordinator sends no request", scrape() && transport.Count == 1);
        }
    }

    static FanartTV_Image.SpecialSettings Settings(string key)
    {
        return new FanartTV_Image.SpecialSettings { ApiKey = key, ClearArtOnlyHD = true };
    }

    static object Catalog(HttpClient http, Uri endpoint = null, int timeout = 2000, TimeSpan? lifetime = null)
    {
        var type = typeof(Scraper).Assembly.GetType("ScraperModule.FanartTVs.FanartCatalogClient", true);
        return Activator.CreateInstance(type, Internal, null,
            new object[] { http, endpoint ?? new Uri("https://fixture.example/v3/"), TimeSpan.FromMilliseconds(timeout), lifetime ?? TimeSpan.FromMinutes(5) }, null);
    }

    static Scraper CreateScraper(object catalog, FanartTV_Image.SpecialSettings settings)
    {
        return (Scraper)Activator.CreateInstance(typeof(Scraper), Internal, null, new[] { (object)settings, catalog, null }, null);
    }

    static void Check(string label, bool condition)
    {
        if (!condition) throw new InvalidOperationException(label);
        assertions++;
    }

    sealed class Transport : HttpMessageHandler
    {
        public HttpStatusCode Status = HttpStatusCode.OK;
        public string Body = TV;
        public int Count;
        public string LastAudience;
        public bool CleanHttps;
        public bool Stall;
        public bool Cancelled;
        public readonly ManualResetEventSlim Started = new ManualResetEventSlim();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Count++;
            LastAudience = request.Headers.Contains("client-key") ? request.Headers.GetValues("client-key").Single() : null;
            CleanHttps = request.RequestUri.Scheme == "https" && request.RequestUri.Query.Length == 0 && request.Headers.Contains("api-key");
            Started.Set();
            if (Stall)
            {
                try { await Task.Delay(Timeout.Infinite, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { Cancelled = true; throw; }
            }
            return new HttpResponseMessage(Status) { Content = new StringContent(Body) };
        }
    }

    sealed class Server : IDisposable
    {
        readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        readonly Thread worker;
        public int Count;
        public Uri Endpoint { get { return new Uri("http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/v3/"); } }

        public Server()
        {
            listener.Start();
            worker = new Thread(Serve) { IsBackground = true };
            worker.Start();
        }

        void Serve()
        {
            while (true)
            {
                TcpClient client;
                try { client = listener.AcceptTcpClient(); }
                catch (SocketException) { return; }
                using (client)
                using (var stream = client.GetStream())
                using (var reader = new StreamReader(stream, Encoding.ASCII))
                {
                    var request = reader.ReadLine() ?? "";
                    for (string line = reader.ReadLine(); !string.IsNullOrEmpty(line); line = reader.ReadLine()) { }
                    Interlocked.Increment(ref Count);
                    Thread.Sleep(50);
                    var body = Encoding.UTF8.GetBytes(request.Contains("/movies/") ? Movie : TV);
                    var headers = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: " + body.Length + "\r\nConnection: close\r\n\r\n");
                    stream.Write(headers, 0, headers.Length);
                    stream.Write(body, 0, body.Length);
                }
            }
        }

        public void Dispose()
        {
            listener.Stop();
            worker.Join();
        }
    }
}
