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

// Run beside Release x86 assemblies and Translations in an isolated working directory.
// --projections-only compares the catalog projection against checkpoint 54 without running live calls.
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
            var tv = live.GetImages_TV(121361, new Structures.ScrapeModifiers { MainPoster = true, SeasonPoster = true });
            var shows = tv.MainPosters.Count;
            Check("movie artwork is available live", movies > 0);
            Check("TV artwork is available live", shows > 0);
            Check("season artwork is available live", tv.SeasonPosters.Count > 0);
            Console.WriteLine("Live FanartTV: {0} movie posters, {1} TV posters and {2} season posters.", movies, shows, tv.SeasonPosters.Count);
            return;
        }
        VerifyCompleteCatalogProjection();
        if (args.Contains("--projections-only"))
        {
            Console.WriteLine("Passed {0} complete catalog projection assertions.", assertions);
            return;
        }
        Check("compiled scraper has no FanartTv assembly reference", !typeof(Scraper).Assembly.GetReferencedAssemblies().Any(name => name.Name.Equals("FanartTv", StringComparison.OrdinalIgnoreCase)));
        Master.SettingsPath = Directory.CreateDirectory(Path.Combine(Directory.GetCurrentDirectory(), "Profiles", "Default")).FullName;
        Master.eSettings = new Settings();
        AdvancedSettings.Start();
        using (var server = new Server())
        using (var http = new HttpClient(new HttpClientHandler { UseProxy = false }))
        {
            var scraper = CreateScraper(Catalog(http, server.Endpoint), Settings(""));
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
            Check("request count across five projections", requests == 2);
            Console.WriteLine("Five movie and TV projections: {0} requests in {1} ms.", requests, timer.ElapsedMilliseconds);
        }

        VerifyModuleDispatch();
        VerifyCacheAndFailures();
        VerifyCancellation(false);
        VerifyCancellation(true);
        Console.WriteLine("Passed {0} FanartTV artwork assertions.", assertions);
    }

    static string Entry(string name, string extra = "", string lang = "en") =>
        "{\"id\":\"1\",\"url\":\"https://assets.example/fanart/" + name + ".jpg\",\"lang\":\"" + lang + "\",\"likes\":\"7\",\"copyright\":\"Unknown\"" + extra + "}";

    static string Category(string name, params string[] entries) => "\"" + name + "\":[" + string.Join(",", entries) + "]";

    static readonly string CompleteMovie = "{\"tmdb_id\":\"550\",\"imdb_id\":\"tt0137523\"," +
        string.Join(",", new[] { "moviebanner", "hdmovieclearart", "movieart", "hdmovielogo", "movielogo", "moviebackground", "moviethumb", "movieposter" }
            .Select(name => Category(name, Entry(name)))) + "," + Category("moviedisc", Entry("disc", ",\"disc\":\"2\",\"disc_type\":\"bluray\"")) + "}";

    static readonly string CompleteTV = "{\"thetvdb_id\":\"121361\"," +
        string.Join(",", new[] { "tvbanner", "characterart", "hdclearart", "clearart", "hdtvlogo", "clearlogo", "showbackground", "tvthumb", "tvposter" }
            .Select(name => Category(name, Entry(name, lang: name == "showbackground" ? "00" : "en")))) + "," +
        string.Join(",", new[] { "seasonbanner", "seasonthumb", "seasonposter" }.Select(name => Category(name,
            Entry(name + "-all", ",\"season\":\"all\""), Entry(name + "-special", ",\"season\":\"0\""), Entry(name + "-two", ",\"season\":\"2\"")))) + "}";

    static void CheckImage(string label, EmberAPI.MediaContainers.Image image, string name, string width, string height, string lang = "en")
    {
        Check(label + " metadata", image.URLOriginal == "https://assets.example/fanart/" + name + ".jpg" &&
            image.URLThumb == image.URLOriginal.Replace("/fanart/", "/preview/") && image.Width == width && image.Height == height &&
            image.Likes == 7 && image.ShortLang == lang && image.Scraper == "Fanart.tv");
    }

    static void VerifyCompleteCatalogProjection()
    {
        var transport = new Transport { Body = CompleteMovie };
        using (var http = new HttpClient(transport))
        {
            var catalog = Catalog(http);
            var scraper = CreateScraper(catalog, new FanartTV_Image.SpecialSettings());
            var movies = new Structures.ScrapeModifiers { MainBanner = true, MainClearArt = true, MainClearLogo = true,
                MainDiscArt = true, MainFanart = true, MainLandscape = true, MainPoster = true };
            var result = scraper.GetImages_Movie_MovieSet("550", movies);
            CheckImage("movie banner", result.MainBanners.Single(), "moviebanner", "1000", "185");
            Check("movie SD and HD clearart", result.MainClearArts.Count == 2);
            CheckImage("movie HD clearart", result.MainClearArts[0], "hdmovieclearart", "1000", "562");
            CheckImage("movie SD clearart", result.MainClearArts[1], "movieart", "500", "281");
            Check("movie SD and HD logos", result.MainClearLogos.Count == 2);
            CheckImage("movie HD logo", result.MainClearLogos[0], "hdmovielogo", "800", "310");
            CheckImage("movie SD logo", result.MainClearLogos[1], "movielogo", "400", "155");
            var disc = result.MainDiscArts.Single();
            CheckImage("movie disc", disc, "disc", "1000", "1000");
            Check("movie disc number and type", disc.Disc == 2 && disc.DiscType == "BluRay");
            CheckImage("movie background", result.MainFanarts.Single(), "moviebackground", "1920", "1080");
            CheckImage("movie landscape", result.MainLandscapes.Single(), "moviethumb", "1000", "562");
            CheckImage("movie poster", result.MainPosters.Single(), "movieposter", "1000", "1426");
            var hd = CreateScraper(catalog, new FanartTV_Image.SpecialSettings { ClearArtOnlyHD = true, ClearLogoOnlyHD = true });
            result = hd.GetImages_Movie_MovieSet("550", movies);
            Check("movie HD policies and cached catalog", result.MainClearArts.Count == 1 && result.MainClearLogos.Count == 1 && transport.Count == 1);
            result = scraper.GetImages_Movie_MovieSet(" TT0137523 ", new Structures.ScrapeModifiers { MainKeyart = true, MainExtrathumbs = true });
            Check("IMDb movie keyart and extrathumb projection only", result.MainPosters.Count == 1 && result.MainFanarts.Count == 1 && result.MainBanners.Count == 0 && transport.LastPath.EndsWith("/movies/tt0137523"));
            // The movie-set endpoint uses the identical catalog and projection by its TMDb collection ID.
            CheckImage("collection poster", scraper.GetImages_Movie_MovieSet("123", new Structures.ScrapeModifiers { MainPoster = true }).MainPosters.Single(), "movieposter", "1000", "1426");

            transport.Body = CompleteTV;
            var shows = new Structures.ScrapeModifiers { MainBanner = true, MainCharacterArt = true, MainClearArt = true,
                MainClearLogo = true, MainFanart = true, MainLandscape = true, MainPoster = true, SeasonBanner = true, SeasonLandscape = true, SeasonPoster = true };
            result = scraper.GetImages_TV(121361, shows);
            CheckImage("TV banner", result.MainBanners.Single(), "tvbanner", "1000", "185");
            CheckImage("TV character art", result.MainCharacterArts.Single(), "characterart", "512", "512");
            Check("TV SD and HD clearart", result.MainClearArts.Count == 2);
            CheckImage("TV HD clearart", result.MainClearArts[0], "hdclearart", "1000", "562");
            CheckImage("TV SD clearart", result.MainClearArts[1], "clearart", "500", "281");
            Check("TV SD and HD logos", result.MainClearLogos.Count == 2);
            CheckImage("TV HD logo", result.MainClearLogos[0], "hdtvlogo", "800", "310");
            CheckImage("TV SD logo", result.MainClearLogos[1], "clearlogo", "400", "155");
            CheckImage("TV neutral background", result.MainFanarts.Single(), "showbackground", "1920", "1080", "00");
            CheckImage("TV landscape", result.MainLandscapes.Single(), "tvthumb", "500", "281");
            CheckImage("TV poster", result.MainPosters.Single(), "tvposter", "1000", "1426");
            Check("TV banner type", result.MainBanners.Single().TVBannerType == Enums.TVBannerType.Any && result.MainPosters.Single().TVBannerType == Enums.TVBannerType.Any);
            Check("season banner order and IDs", result.SeasonBanners.Select(i => i.Season).SequenceEqual(new[] { -1, 0, 2 }));
            Check("season landscape order and IDs", result.SeasonLandscapes.Select(i => i.Season).SequenceEqual(new[] { -1, 0, 2 }));
            Check("season poster order and IDs", result.SeasonPosters.Select(i => i.Season).SequenceEqual(new[] { -1, 0, 2 }));
            CheckImage("season banner", result.SeasonBanners[2], "seasonbanner-two", "1000", "185");
            CheckImage("season landscape", result.SeasonLandscapes[2], "seasonthumb-two", "500", "281");
            CheckImage("season poster", result.SeasonPosters[2], "seasonposter-two", "1000", "1426");
            result = hd.GetImages_TV(121361, shows);
            Check("TV HD policies", result.MainClearArts.Count == 1 && result.MainClearLogos.Count == 1 && transport.Count == 4);
            transport.Body = "{\"imdb_id\":\"tt0137523\",\"movieposter\":null}";
            Check("optional null artwork list", scraper.GetImages_Movie_MovieSet("321", movies).MainPosters.Count == 0);
        }
    }

    static void VerifyModuleDispatch()
    {
        var transport = new Transport { Body = CompleteMovie };
        using (var http = new HttpClient(transport))
        {
            var catalog = Catalog(http);
            var module = (FanartTV_Image)typeof(FanartTV_Image).GetConstructors(Internal).Single().Invoke(new[] { catalog });
            module.Init_MovieSet("scraper.Image.FanartTV");
            module.Init_TV("scraper.Image.FanartTV");
            var collection = new Database.DBElement(Enums.ContentType.MovieSet) { MovieSet = new EmberAPI.MediaContainers.Movieset() };
            collection.MovieSet.UniqueIDs.TMDbId = 123;
            var result = new Results();
            module.Scraper_MovieSet(ref collection, ref result, new Structures.ScrapeModifiers { MainPoster = true });
            Check("movie-set module uses injected movie catalog", result.MainPosters.Count == 1 && transport.LastPath.EndsWith("/movies/123"));

            transport.Body = CompleteTV;
            var season = new Database.DBElement(Enums.ContentType.TVSeason) { TVShow = new EmberAPI.MediaContainers.TVShow(), TVSeason = new EmberAPI.MediaContainers.SeasonDetails() };
            season.TVShow.UniqueIDs.TVDbId = 121361;
            result = new Results();
            module.Scraper_TV(ref season, ref result, new Structures.ScrapeModifiers { SeasonPoster = true });
            Check("standalone season module uses confirmed show catalog", result.SeasonPosters.Select(i => i.Season).SequenceEqual(new[] { -1, 0, 2 }) && transport.LastPath.EndsWith("/tv/121361"));
        }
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
        public string LastPath;
        public bool CleanHttps;
        public bool Stall;
        public bool Cancelled;
        public readonly ManualResetEventSlim Started = new ManualResetEventSlim();
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Count++;
            LastPath = request.RequestUri.AbsolutePath;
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
