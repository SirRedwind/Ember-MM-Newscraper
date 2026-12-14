using System;
using System.Collections.Concurrent;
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
using TraktNet;
using TraktNet.Requests.Handler;

static class TraktReliability
{
    const string SearchMovie = "[{\"type\":\"movie\",\"movie\":{\"title\":\"Movie\",\"ids\":{\"trakt\":21,\"imdb\":\"tt1234567\"}}}]";
    const string SearchShow = "[{\"type\":\"show\",\"show\":{\"title\":\"Show\",\"ids\":{\"trakt\":33,\"tvdb\":123}}}]";
    const string Episode = "{\"season\":2,\"number\":5,\"ids\":{\"trakt\":45,\"tvdb\":678},\"rating\":8.2,\"votes\":106}";
    const string SearchEpisode = "[{\"type\":\"episode\",\"episode\":" + Episode + ",\"show\":{\"ids\":{\"trakt\":33}}}]";
    const string Ratings = "{\"rating\":7.4,\"votes\":214}";
    const string MovieUserRating = "{\"rating\":9,\"type\":\"movie\",\"movie\":{\"ids\":{\"trakt\":21}}}";
    const string EpisodeUserRating = "{\"rating\":9,\"type\":\"episode\",\"show\":{\"ids\":{\"trakt\":33}},\"episode\":" + Episode + "}";
    const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    static int assertions;

    static void Check(string description, bool condition)
    {
        if (!condition) throw new Exception(description);
        assertions++;
    }

    sealed class Transport : HttpMessageHandler, IHttpClientProvider
    {
        readonly HttpClient client;
        public readonly ConcurrentQueue<string> Paths = new ConcurrentQueue<string>();
        public readonly ConcurrentQueue<string> OAuth = new ConcurrentQueue<string>();
        public readonly ConcurrentQueue<Uri> Destinations = new ConcurrentQueue<Uri>();
        public readonly ManualResetEventSlim StallStarted = new ManualResetEventSlim();
        public readonly ManualResetEventSlim StallCancelled = new ManualResetEventSlim();
        public Func<HttpRequestMessage, HttpResponseMessage> Override;
        public Func<string, bool> Stall;
        public int DelayMs;

        public Transport() { client = new HttpClient(this); }
        public HttpClient GetHttpClient() { return client; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            string path = request.RequestUri.PathAndQuery;
            Paths.Enqueue(path);
            Destinations.Enqueue(request.RequestUri);
            OAuth.Enqueue(request.Headers.Authorization?.Parameter ?? "");
            if (DelayMs > 0) await Task.Delay(DelayMs, token);
            if (Stall?.Invoke(path) == true)
            {
                StallStarted.Set();
                try { await Task.Delay(Timeout.Infinite, token); }
                finally { if (token.IsCancellationRequested) StallCancelled.Set(); }
            }
            var overridden = Override?.Invoke(request);
            if (overridden != null) return overridden;
            path = request.RequestUri.AbsolutePath.TrimEnd('/');
            if (path == "/search/imdb/tt1234567") return Json(SearchMovie);
            if (path == "/search/tvdb/123") return Json(SearchShow);
            if (path == "/search/tvdb/678") return Json(SearchEpisode);
            if (path == "/shows/33/seasons/2/episodes/5") return Json(Episode);
            if (path == "/movies/21/ratings" || path == "/shows/33/ratings") return Json(Ratings);
            if (path == "/sync/ratings/movies") return Json("[" + MovieUserRating + "]");
            if (path == "/sync/ratings/episodes") return Json("[" + EpisodeUserRating + "]");
            if (path == "/sync/ratings/shows") return Json("[]");
            if (path == "/oauth/device/code")
                return Json("{\"device_code\":\"fixture-device\",\"user_code\":\"ABCD1234\",\"verification_url\":\"https://auth.trakt.tv/activate\",\"interval\":1,\"expires_in\":60}");
            if (path == "/oauth/token" || path == "/oauth/device/token")
                return Json("{\"access_token\":\"new-access\",\"refresh_token\":\"new-refresh\",\"token_type\":\"bearer\",\"scope\":\"public\",\"created_at\":" +
                    DateTimeOffset.UtcNow.ToUnixTimeSeconds() + ",\"expires_in\":3600}");
            return Json("{}", HttpStatusCode.NotFound);
        }
    }

    static HttpResponseMessage Json(string payload, HttpStatusCode status = HttpStatusCode.OK)
    {
        return new HttpResponseMessage(status) { Content = new StringContent(payload, Encoding.UTF8, "application/json") };
    }

    static Addon Module(Transport transport, bool authorized = false, bool expired = false, int requestMs = 1200, int traversalMs = 3000,
                        int cacheMs = -1)
    {
        var module = new Addon();
        var settings = new Addon.AddonSettings();
        if (authorized)
        {
            settings.APIAccessToken = "old-access";
            settings.APIRefreshToken = "old-refresh";
            settings.APICreated = DateTimeOffset.UtcNow.AddHours(expired ? -4 : -1).ToUnixTimeSeconds().ToString();
            settings.APIExpiresInSeconds = "7200";
        }
        else
        {
            settings.APIAccessToken = "";
            settings.APIRefreshToken = "";
        }
        foreach (string field in new[] { "_TraktAPI_Movie", "_TraktAPI_TV" })
        {
            var args = new List<object> { TimeSpan.FromMilliseconds(requestMs), TimeSpan.FromMilliseconds(traversalMs) };
            if (cacheMs >= 0) args.Add(TimeSpan.FromMilliseconds(cacheMs));
            var api = (clsAPITrakt)Activator.CreateInstance(typeof(clsAPITrakt), PrivateInstance, null, args.ToArray(), null);
            var provider = ManagedTransport(transport, requestMs);
            var publicClient = new TraktClient(new string('a', 64), provider);
            var userClient = new TraktClient(new string('a', 64), new string('b', 64), provider);
            typeof(clsAPITrakt).GetMethod("ConfigureClients", PrivateInstance).Invoke(api, new object[] { settings, publicClient, userClient });
            typeof(Addon).GetField(field, PrivateInstance).SetValue(module, api);
        }
        Addon.ConfigScrapeOptions_Movie = new Structures.ScrapeOptions { bMainRating = true, bMainUserRating = true };
        Addon.ConfigScrapeOptions_TV = new Structures.ScrapeOptions { bMainRating = true, bMainUserRating = true, bEpisodeRating = true, bEpisodeUserRating = true };
        return module;
    }

    static IHttpClientProvider ManagedTransport(HttpMessageHandler handler, int requestMs = 1200)
    {
        var type = typeof(Addon).Assembly.GetType("ScraperModule.TraktHttpClientProvider");
        return (IHttpClientProvider)Activator.CreateInstance(type, PrivateInstance, null,
            new object[] { TimeSpan.FromMilliseconds(requestMs), handler }, null);
    }

    sealed class LoopbackTransport : HttpMessageHandler
    {
        readonly HttpMessageInvoker client;
        readonly Uri address;
        public LoopbackTransport(Uri address)
        {
            this.address = address;
            var type = typeof(Addon).Assembly.GetType("ScraperModule.TraktHttpClientProvider+TraktNativeTransport");
            client = new HttpMessageInvoker((HttpMessageHandler)Activator.CreateInstance(type, true));
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            // Change only the destination so the shipped wire transport can run against loopback.
            var wireRequest = new HttpRequestMessage(request.Method, new Uri(address, request.RequestUri.PathAndQuery));
            foreach (var header in request.Headers) wireRequest.Headers.TryAddWithoutValidation(header.Key, header.Value);
            wireRequest.Content = request.Content;
            return client.SendAsync(wireRequest, token);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) client.Dispose();
            base.Dispose(disposing);
        }
    }

    sealed class CountingTransport : HttpMessageHandler
    {
        readonly HttpMessageInvoker transport;
        public int Count { get; private set; }

        public CountingTransport()
        {
            var type = typeof(Addon).Assembly.GetType("ScraperModule.TraktHttpClientProvider+TraktNativeTransport");
            transport = new HttpMessageInvoker((HttpMessageHandler)Activator.CreateInstance(type, true));
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Count++;
            return transport.SendAsync(request, token);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) transport.Dispose();
            base.Dispose(disposing);
        }
    }

    static void Compatibility()
    {
        var ports = new TcpListener(IPAddress.Loopback, 0);
        ports.Start();
        try
        {
            var address = new Uri("http://127.0.0.1:" + ((IPEndPoint)ports.LocalEndpoint).Port);
            var socket = Task.Run(async () =>
            {
                using (var peer = await ports.AcceptTcpClientAsync())
                using (var wire = peer.GetStream())
                using (var reader = new StreamReader(wire))
                {
                    var lines = new List<string>();
                    for (string line; !string.IsNullOrEmpty(line = await reader.ReadLineAsync());) lines.Add(line);
                    var body = Encoding.UTF8.GetBytes(SearchMovie);
                    var response = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: " +
                        body.Length + "\r\nConnection: close\r\n\r\n");
                    await wire.WriteAsync(response, 0, response.Length);
                    await wire.WriteAsync(body, 0, body.Length);
                    return lines;
                }
            });
            using (var handler = new LoopbackTransport(address))
            {
                var sdk = new TraktClient(new string('a', 64), ManagedTransport(handler));
                var result = sdk.Search.GetIdLookupResultsAsync(TraktNet.Enums.TraktSearchIdType.ImDB, "tt1234567",
                    TraktNet.Enums.TraktSearchResultType.Movie).GetAwaiter().GetResult();
                var headers = socket.GetAwaiter().GetResult();
                Check("wire request has the public search path", headers[0].StartsWith("GET /search/imdb/tt1234567"));
                Check("wire request has real app User-Agent", headers.Any(line => line.StartsWith("User-Agent: EmberMediaManager/", StringComparison.OrdinalIgnoreCase)));
                Check("wire request has the required JSON content type", headers.Any(line => line.Equals("Content-Type: application/json", StringComparison.OrdinalIgnoreCase)));
                Check("wire request has the SDK key/version and no OAuth",
                    headers.Any(line => line.StartsWith("trakt-api-key: ", StringComparison.OrdinalIgnoreCase)) &&
                    headers.Any(line => line.Equals("trakt-api-version: 2", StringComparison.OrdinalIgnoreCase)) &&
                    !headers.Any(line => line.StartsWith("Authorization:", StringComparison.OrdinalIgnoreCase)));
                Check("wire response parses through the pinned SDK", result.Count() == 1);
            }
        }
        finally { ports.Stop(); }

        var stalled = new TcpListener(IPAddress.Loopback, 0);
        stalled.Start();
        try
        {
            var address = new Uri("http://127.0.0.1:" + ((IPEndPoint)stalled.LocalEndpoint).Port);
            using (var sent = new ManualResetEventSlim())
            using (var cancel = new CancellationTokenSource())
            using (var handler = new LoopbackTransport(address))
            {
                var server = Task.Run(async () =>
                {
                    using (var peer = await stalled.AcceptTcpClientAsync())
                    using (var wire = peer.GetStream())
                    using (var reader = new StreamReader(wire))
                    {
                        while (!string.IsNullOrEmpty(await reader.ReadLineAsync())) { }
                        var part = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: 999\r\n\r\n[");
                        await wire.WriteAsync(part, 0, part.Length);
                        sent.Set();
                        wire.ReadTimeout = 2000;
                        try { return wire.ReadByte() == -1; }
                        catch (IOException ex) when (ex.InnerException is SocketException error && error.SocketErrorCode == SocketError.ConnectionReset)
                        { return true; }
                    }
                });
                var sdk = new TraktClient(new string('a', 64), ManagedTransport(handler, 4000));
                var call = sdk.Search.GetIdLookupResultsAsync(TraktNet.Enums.TraktSearchIdType.ImDB, "tt1234567",
                    TraktNet.Enums.TraktSearchResultType.Movie, cancellationToken: cancel.Token);
                Check("the real HTTP response has begun", sent.Wait(1500));
                var timer = Stopwatch.StartNew();
                cancel.Cancel();
                try { call.GetAwaiter().GetResult(); throw new Exception("Cancellation failed"); }
                catch (OperationCanceledException) { Check("active cancellation ends the stalled GET promptly", timer.ElapsedMilliseconds < 700); }
                Check("active cancellation closes the real HTTP connection", server.GetAwaiter().GetResult());
            }
        }
        finally { stalled.Stop(); }

        using (var transport = new Transport())
        {
            var sdk = new TraktClient(new string('a', 64), new string('b', 64), ManagedTransport(transport));
            var device = sdk.Authentication.GenerateDeviceAsync().GetAwaiter().GetResult().Value;
            Check("device verification URL and user code come from Trakt", device.VerificationUrl == "https://auth.trakt.tv/activate" && device.UserCode == "ABCD1234");
            using (var timeout = new CancellationTokenSource(4500))
            {
                var granted = sdk.Authentication.PollForAuthorizationAsync(device, timeout.Token).GetAwaiter().GetResult().Value;
                Check("device token exchange accepts the issued authorization", granted.IsValid);
            }
            Check("device code and token requests use the official auth host", transport.Destinations.Count == 2 &&
                transport.Destinations.All(uri => uri.Host == "auth.trakt.tv"));
        }
        using (var transport = new Transport())
        {
            transport.Override = _ => Json("<html>Forbidden</html>", HttpStatusCode.Forbidden);
            var result = ScrapeMovie(Module(transport), new Structures.ScrapeOptions { bMainRating = true });
            Check("403 preserves provider fallback and is never retried", result.RetrievalFailed && result.Result == null &&
                transport.Destinations.Single().Host == "api.trakt.tv");
        }
    }

    static Database.DBElement Movie()
    {
        var item = new Database.DBElement(Enums.ContentType.Movie) { Movie = new EmberAPI.MediaContainers.Movie() };
        item.Movie.UniqueIDs.IMDbId = "tt1234567";
        return item;
    }

    static Interfaces.ModuleResult_Data_Movie ScrapeMovie(Addon addon, Structures.ScrapeOptions options, Func<bool> cancelled = null, Database.DBElement movie = null)
    {
        var item = movie ?? Movie();
        var modifiers = new Structures.ScrapeModifiers { MainNFO = true };
        var scrapeType = default(Enums.ScrapeType);
        return addon.ScrapeMovie(ref item, ref modifiers, ref scrapeType, ref options, cancelled);
    }

    static Database.DBElement TV(Enums.ContentType kind, Enums.EpisodeOrdering ordering, int season, int number, bool withEpisodeId)
    {
        var item = new Database.DBElement(kind) { Ordering = ordering, TVShow = new EmberAPI.MediaContainers.TVShow() };
        item.TVShow.UniqueIDs.TVDbId = 123;
        if (kind == Enums.ContentType.TVEpisode)
        {
            item.Filename = "fixture-episode.mkv";
            item.TVEpisode = new EmberAPI.MediaContainers.EpisodeDetails();
            item.TVEpisode.Season = season;
            item.TVEpisode.Episode = number;
            if (withEpisodeId) item.TVEpisode.UniqueIDs.TVDbId = 678;
        }
        return item;
    }

    static Interfaces.ModuleResult_Data_TVShow ScrapeShow(Addon addon, Database.DBElement item, Structures.ScrapeOptions options, bool withEpisodes)
    {
        var modifiers = new Structures.ScrapeModifiers { MainNFO = true, EpisodeNFO = withEpisodes, withEpisodes = withEpisodes };
        var scrapeType = default(Enums.ScrapeType);
        return addon.ScrapeTVShow(ref item, ref modifiers, ref scrapeType, ref options, null);
    }

    static void Authentication()
    {
        var both = new Structures.ScrapeOptions { bMainRating = true, bMainUserRating = true };
        using (var transport = new Transport())
        {
            var result = ScrapeMovie(Module(transport), both);
            Check("public movie succeeds without OAuth", result.Result?.Ratings.Items.Single().Votes == 214);
            Check("public traffic has no OAuth header or sync request", transport.Paths.Count == 2 && transport.OAuth.All(string.IsNullOrEmpty));
        }
        using (var transport = new Transport())
        {
            var module = Module(transport, authorized: true, expired: true);
            var api = (clsAPITrakt)typeof(Addon).GetField("_TraktAPI_Movie", PrivateInstance).GetValue(module);
            Check("stored creation timestamp and duration are restored", api.Created < DateTime.UtcNow.AddHours(-3.9) && api.ExpiresInSeconds == 7200);
            int saved = 0;
            api.NewTokenCreated += () => saved++;
            var result = ScrapeMovie(module, both);
            Check("expired token refreshes before first private request", transport.Paths.ToArray()[2].StartsWith("/oauth/token"));
            Check("refresh alone uses the auth host", transport.Destinations.ToArray()[2].Host == "auth.trakt.tv" &&
                transport.Destinations.Where((_, index) => index != 2).All(uri => uri.Host == "api.trakt.tv"));
            Check("refresh publishes replacement token once", saved == 1 && api.RefreshToken == "new-refresh");
            Check("expired token still yields both ratings", result.Result?.UserRating == 9 && result.Result.RatingsSpecified);
        }
        using (var transport = new Transport())
        {
            transport.Override = request => request.RequestUri.AbsolutePath == "/sync/ratings/movies" && request.Headers.Authorization?.Parameter == "old-access"
                ? Json("{}", HttpStatusCode.Unauthorized) : null;
            var result = ScrapeMovie(Module(transport, authorized: true), both);
            Check("one refresh after a rejected token", transport.Paths.Count(path => path.StartsWith("/oauth/token")) == 1);
            Check("one retry succeeds on refreshed token", transport.Paths.Count(path => path.StartsWith("/sync/ratings/movies")) == 2 && result.Result?.UserRating == 9);
            Check("public calls stay unsigned while authorized", transport.OAuth.Take(2).All(string.IsNullOrEmpty));
        }
        using (var transport = new Transport())
        {
            transport.Override = request => request.RequestUri.AbsolutePath == "/sync/ratings/movies" ? Json("{}", HttpStatusCode.Unauthorized) : null;
            var result = ScrapeMovie(Module(transport, authorized: true), both);
            Check("a second rejection never triggers another refresh", transport.Paths.Count(path => path.StartsWith("/oauth/token")) == 1);
            Check("rejected personal rating preserves public rating", result.Result?.RatingsSpecified == true && !result.Result.UserRatingSpecified);
        }
        using (var transport = new Transport())
        {
            transport.Override = request => request.RequestUri.AbsolutePath == "/sync/ratings/movies" ? Json("{}", HttpStatusCode.ServiceUnavailable) : null;
            var result = ScrapeMovie(Module(transport, authorized: true), both);
            Check("non-auth failure preserves public and does not refresh", result.Result?.RatingsSpecified == true &&
                !result.Result.UserRatingSpecified && !transport.Paths.Any(path => path.StartsWith("/oauth/token")));
        }
        using (var transport = new Transport())
        {
            transport.Override = request => request.RequestUri.AbsolutePath == "/sync/ratings/movies"
                ? MovieRatingPage(request.RequestUri.Query.Contains("page=2")) : null;
            var result = ScrapeMovie(Module(transport, authorized: true), both);
            Check("personal ratings on a later page are included", result.Result?.UserRating == 9 &&
                transport.Paths.Count(path => path.StartsWith("/sync/ratings/movies")) == 2);
        }
        using (var transport = new Transport { Stall = path => path.StartsWith("/oauth/token") })
        {
            var result = ScrapeMovie(Module(transport, authorized: true, expired: true, requestMs: 300), both);
            Check("refresh deadline actively cancels transport", transport.StallCancelled.IsSet);
            Check("refresh timeout leaves public rating available", result.Result?.RatingsSpecified == true && !result.Result.UserRatingSpecified);
        }
    }

    static void PersonalRatingBadRequests()
    {
        var prior = NLog.LogManager.Configuration;
        var config = new NLog.Config.LoggingConfiguration();
        var log = new NLog.Targets.MemoryTarget { Layout = "${message}" };
        config.AddRule(NLog.LogLevel.Trace, NLog.LogLevel.Error, log);
        NLog.LogManager.Configuration = config;
        var both = new Structures.ScrapeOptions { bMainRating = true, bMainUserRating = true };
        try
        {
            using (var transport = new Transport())
            {
                transport.Override = request => request.RequestUri.AbsolutePath == "/oauth/token"
                    ? Json("{\"error\":\"invalid_grant\",\"error_description\":\"session not found\",\"test\":\"private-payload\"}", HttpStatusCode.BadRequest)
                    : null;
                var module = Module(transport, authorized: true, expired: true);
                var movie = ScrapeMovie(module, both);
                var show = ScrapeShow(module, TV(Enums.ContentType.TVShow, Enums.EpisodeOrdering.Standard, 0, 0, false), both, false);
                Check("a rejected Movie and TV grant preserves both public ratings", movie.Result?.RatingsSpecified == true &&
                    show.Result?.RatingsSpecified == true && !movie.Result.UserRatingSpecified && !show.Result.UserRatingSpecified);
                ScrapeMovie(module, both);
                Check("invalid grants stop refresh attempts on subsequent scrapes", transport.Paths.Count(path => path.StartsWith("/oauth/token")) == 2 &&
                    !transport.Paths.Any(path => path.StartsWith("/sync/ratings")));
                Check("logs distinguish rejected grant and successful movie and show public ratings",
                    log.Logs.Count(line => line.Contains("invalid_grant")) == 2 &&
                    log.Logs.Any(line => line.Contains("public movie rating retrieved")) &&
                    log.Logs.Any(line => line.Contains("public show rating retrieved")));
                Check("OAuth diagnostic omits response body and credentials", !log.Logs.Any(line =>
                    line.Contains("private-payload") || line.Contains("old-refresh") || line.Contains("session not found")));
            }
            using (var transport = new Transport())
            {
                transport.Override = request => request.RequestUri.AbsolutePath == "/oauth/token"
                    ? Json("{\"error\":\"invalid_request\"}", HttpStatusCode.BadRequest) : null;
                var module = Module(transport, authorized: true, expired: true);
                Check("a generic refresh 400 preserves the public rating", ScrapeMovie(module, both).Result?.RatingsSpecified == true);
                transport.Override = null;
                Check("a generic refresh 400 leaves the existing grant retryable", ScrapeMovie(module, both).Result?.UserRating == 9 &&
                    transport.Paths.Count(path => path.StartsWith("/oauth/token")) == 2);
                Check("a generic refresh 400 is logged at OAuth stage",
                    log.Logs.Any(line => line.IndexOf("OAuth refresh for movie personal ratings failed (HTTP 400)", StringComparison.OrdinalIgnoreCase) >= 0));
            }
            using (var transport = new Transport())
            {
                transport.Override = request => request.RequestUri.AbsolutePath == "/sync/ratings/movies"
                    ? Json("{\"error\":\"invalid_request\"}", HttpStatusCode.BadRequest) : null;
                var module = Module(transport, authorized: true);
                Check("personal endpoint 400 preserves public rating and does not refresh",
                    ScrapeMovie(module, both).Result?.RatingsSpecified == true &&
                    !transport.Paths.Any(path => path.StartsWith("/oauth/token")));
                Check("personal endpoint 400 is logged at ratings stage",
                    log.Logs.Any(line => line.IndexOf("movie personal ratings read failed (HTTP 400)", StringComparison.OrdinalIgnoreCase) >= 0));
            }
        }
        finally { NLog.LogManager.Configuration = prior; }
    }

    static HttpResponseMessage MovieRatingPage(bool secondPage)
    {
        var response = Json(secondPage ? "[" + MovieUserRating + "]" : "[" + MovieUserRating.Replace("21", "22") + "]");
        response.Headers.Add("X-Pagination-Page", secondPage ? "2" : "1");
        response.Headers.Add("X-Pagination-Limit", "1");
        response.Headers.Add("X-Pagination-Page-Count", "2");
        response.Headers.Add("X-Pagination-Item-Count", "2");
        return response;
    }

    static void Episodes()
    {
        var options = new Structures.ScrapeOptions { bEpisodeRating = true, bEpisodeUserRating = true };
        foreach (var ordering in new[] { Enums.EpisodeOrdering.Standard, Enums.EpisodeOrdering.DVD, Enums.EpisodeOrdering.Absolute })
        {
            using (var transport = new Transport())
            {
                var module = Module(transport, authorized: true);
                int season = ordering == Enums.EpisodeOrdering.Standard ? 2 : ordering == Enums.EpisodeOrdering.DVD ? 3 : 1;
                int number = ordering == Enums.EpisodeOrdering.Standard ? 5 : ordering == Enums.EpisodeOrdering.DVD ? 7 : 19;
                var item = TV(Enums.ContentType.TVEpisode, ordering, season, number, ordering != Enums.EpisodeOrdering.Standard);
                var result = module.ScrapeTVEpisode(ref item, options, null).Result;
                Check(ordering + " standalone matches the remote aired identity", result?.Season == 2 && result.Episode == 5 && result.UserRating == 9);
                Check(ordering + " standalone preserves vote count", result.Ratings.Items.Single().Votes == 106);
                NFO.MergeDataScraperResults_TVEpisode_Single(ref item, new List<EmberAPI.MediaContainers.EpisodeDetails> { result }, options);
                Check(ordering + " metadata merge keeps library coordinates and applies ratings", item.TVEpisode.Season == season &&
                    item.TVEpisode.Episode == number && item.TVEpisode.UserRating == 9 && item.TVEpisode.RatingsSpecified);
                var show = TV(Enums.ContentType.TVShow, ordering, 0, 0, false);
                show.Episodes.Add(item);
                var bulk = ScrapeShow(module, show, options, true).Result.KnownEpisodes.Single();
                Check(ordering + " show traversal uses matching aired coordinates", bulk.Season == 2 && bulk.Episode == 5 && bulk.UserRating == 9);
                if (ordering == Enums.EpisodeOrdering.DVD) Check("DVD projection keeps local coordinates", bulk.SeasonDVD == 3 && bulk.EpisodeDVD == 7);
                if (ordering == Enums.EpisodeOrdering.Absolute) Check("absolute projection keeps local number", bulk.EpisodeAbsolute == 19);
            }
        }
        using (var transport = new Transport())
        {
            var module = Module(transport);
            var item = TV(Enums.ContentType.TVEpisode, Enums.EpisodeOrdering.DVD, 3, 7, false);
            Check("DVD without a known episode ID has no rating", module.ScrapeTVEpisode(ref item, options, null).Result == null &&
                !transport.Paths.Any(path => path.Contains("/episodes/")));
            item = TV(Enums.ContentType.TVEpisode, Enums.EpisodeOrdering.DVD, 3, 7, true);
            transport.Override = request => request.RequestUri.AbsolutePath == "/search/tvdb/678" ? Json(SearchEpisode.Replace("\"trakt\":33", "\"trakt\":99")) : null;
            Check("episode from a different parent is rejected", module.ScrapeTVEpisode(ref item, options, null).Result == null);
            transport.Override = request => request.RequestUri.AbsolutePath == "/shows/33/seasons/2/episodes/5" ? Json(Episode.Replace("678", "777")) : null;
            Check("provider ID mismatch is rejected even when coordinates match", module.ScrapeTVEpisode(ref item, options, null).Result == null);
            transport.Override = request => request.RequestUri.AbsolutePath == "/shows/33/seasons/2/episodes/5" ? Json(Episode.Replace("45", "46")) : null;
            Check("different Trakt episode ID on the verified route is rejected", module.ScrapeTVEpisode(ref item, options, null).Result == null);
        }
    }

    static void Cancellation()
    {
        var publicMovie = new Structures.ScrapeOptions { bMainRating = true };
        using (var transport = new Transport())
        {
            var module = Module(transport);
            var item = TV(Enums.ContentType.TVEpisode, Enums.EpisodeOrdering.Standard, 2, 5, true);
            var season = TV(Enums.ContentType.TVSeason, Enums.EpisodeOrdering.Standard, 2, 0, false);
            ScrapeMovie(module, new Structures.ScrapeOptions());
            module.ScrapeTVEpisode(ref item, new Structures.ScrapeOptions(), null);
            module.ScrapeTVSeason(ref season, new Structures.ScrapeOptions { bMainRating = true }, null);
            ScrapeShow(module, TV(Enums.ContentType.TVShow, Enums.EpisodeOrdering.Standard, 0, 0, false),
                new Structures.ScrapeOptions { bEpisodeRating = true }, false);
            Check("no supported fields means no lookup or request", transport.Paths.IsEmpty);
        }
        using (var transport = new Transport { Stall = path => path.Contains("/ratings") })
        {
            var result = ScrapeMovie(Module(transport, requestMs: 300), publicMovie);
            Check("request deadline is a recoverable provider failure", result.RetrievalFailed && !result.Cancelled && result.Result == null);
            Check("request deadline reaches the HTTP transport", transport.StallCancelled.IsSet);
        }
        using (var transport = new Transport { Stall = path => path.StartsWith("/search/") })
        using (var cancel = new CancellationTokenSource())
        {
            var module = Module(transport, requestMs: 3000);
            var pending = Task.Run(() => ScrapeMovie(module, publicMovie, () => cancel.IsCancellationRequested));
            Check("lookup reached the transport", transport.StallStarted.Wait(1200));
            var elapsed = Stopwatch.StartNew();
            cancel.Cancel();
            var result = pending.GetAwaiter().GetResult();
            Check("active cancellation reaches the transport and provider outcome", result.Cancelled && !result.RetrievalFailed &&
                transport.StallCancelled.IsSet && elapsed.ElapsedMilliseconds < 700);
            Check("user cancellation stops subsequent requests", transport.Paths.Count == 1);
        }
        using (var transport = new Transport { Stall = path => path.Contains("/episodes/6") })
        {
            var module = Module(transport, requestMs: 2000, traversalMs: 450);
            var show = TV(Enums.ContentType.TVShow, Enums.EpisodeOrdering.Standard, 0, 0, false);
            for (int number = 5; number <= 7; number++) show.Episodes.Add(TV(Enums.ContentType.TVEpisode, show.Ordering, 2, number, false));
            var result = ScrapeShow(module, show, new Structures.ScrapeOptions { bMainRating = true, bEpisodeRating = true }, true);
            Check("traversal deadline preserves the show and completed episodes", result.Result?.RatingsSpecified == true && result.Result.KnownEpisodes.Count == 1);
            Check("traversal cancels in-flight retrieval and stops later episodes", transport.StallCancelled.IsSet &&
                !transport.Paths.Any(path => path.Contains("/episodes/7")));
        }
        using (var transport = new Transport { Stall = path => path.StartsWith("/sync/ratings/episodes") })
        {
            var module = Module(transport, authorized: true, requestMs: 2000, traversalMs: 450);
            var show = TV(Enums.ContentType.TVShow, Enums.EpisodeOrdering.Standard, 0, 0, false);
            show.Episodes.Add(TV(Enums.ContentType.TVEpisode, show.Ordering, 2, 5, false));
            var result = ScrapeShow(module, show, new Structures.ScrapeOptions { bEpisodeRating = true, bEpisodeUserRating = true }, true);
            Check("bulk personal ratings cannot consume the public episode budget",
                transport.StallCancelled.IsSet && result.Result?.KnownEpisodes.Single().RatingsSpecified == true);
        }
    }

    static string BatchedEpisode(int season, int number)
    {
        return "{\"season\":" + season + ",\"number\":" + number + ",\"ids\":{\"trakt\":" + (100 * season + number) +
            ",\"tvdb\":" + (1000 * season + number) + "},\"rating\":8.2,\"votes\":" + (100 + number) + "}";
    }

    static HttpResponseMessage BatchResponse(HttpRequestMessage request)
    {
        var parts = request.RequestUri.AbsolutePath.Trim('/').Split('/');
        if (parts.Length < 4 || parts[0] != "shows" || parts[1] != "33" || parts[2] != "seasons" ||
            !int.TryParse(parts[3], out int season)) return null;
        if (parts.Length == 4) return Json("[" + string.Join(",", Enumerable.Range(1, 3).Select(number => BatchedEpisode(season, number))) + "]");
        if (parts.Length == 6 && parts[4] == "episodes" && int.TryParse(parts[5], out int episode))
            return Json(BatchedEpisode(season, episode));
        return null;
    }

    static Database.DBElement BatchedShow()
    {
        var show = TV(Enums.ContentType.TVShow, Enums.EpisodeOrdering.Standard, 0, 0, false);
        foreach (int season in new[] { 1, 2 })
            for (int number = 1; number <= 3; number++)
                show.Episodes.Add(TV(Enums.ContentType.TVEpisode, show.Ordering, season, number, false));
        return show;
    }

    static void ComparePerformance(bool baseline)
    {
        using (var transport = new Transport { Override = BatchResponse, DelayMs = 40 })
        {
            var module = Module(transport);
            var options = new Structures.ScrapeOptions { bMainRating = true, bEpisodeRating = true };
            var show = BatchedShow();
            var timer = Stopwatch.StartNew();
            var cold = ScrapeShow(module, show, options, true).Result;
            int coldRequests = transport.Paths.Count;
            long coldMs = timer.ElapsedMilliseconds;
            Check("cold whole-show requests", coldRequests == (baseline ? 8 : 4));
            Check("ratings and votes survive batching", cold.KnownEpisodes.Count == 6 && cold.KnownEpisodes.All(item =>
                item.Ratings.Items.Single().Value == 8.2 && item.Ratings.Items.Single().Votes == 100 + item.Episode));

            timer.Restart();
            var warm = ScrapeShow(module, show, options, true).Result;
            int warmRequests = transport.Paths.Count - coldRequests;
            long warmMs = timer.ElapsedMilliseconds;
            Check("repeat show requests", warmRequests == (baseline ? 8 : 0) && warm.KnownEpisodes.Count == 6);

            timer.Restart();
            var item = show.Episodes[5];
            var episode = module.ScrapeTVEpisode(ref item, options, null).Result;
            int episodeRequests = transport.Paths.Count - coldRequests - warmRequests;
            Check("standalone reuse of parent and season", episodeRequests == (baseline ? 2 : 0) && episode.Ratings.Items.Single().Votes == 103);
            Console.WriteLine("{0} | cold show {1} GETs / {2} ms | repeat {3} GETs / {4} ms | standalone {5} GETs / {6} ms",
                baseline ? "Checkpoint 22" : "Optimized", coldRequests, coldMs, warmRequests, warmMs, episodeRequests, timer.ElapsedMilliseconds);
        }
    }

    static void CacheAndBatching()
    {
        var cacheType = typeof(Addon).Assembly.GetType("ScraperModule.TraktCache`2").MakeGenericType(typeof(int), typeof(string));
        var cache = Activator.CreateInstance(cacheType, PrivateInstance, null, new object[] { 2, TimeSpan.FromMinutes(2) }, null);
        var store = cacheType.GetMethod("Store", PrivateInstance);
        var tryGet = cacheType.GetMethod("TryGet", PrivateInstance);
        for (int id = 1; id <= 3; id++)
        {
            store.Invoke(cache, new object[] { id, id.ToString() });
            Thread.Sleep(20);
        }
        Check("bounded cache evicts its oldest entry when full", !(bool)tryGet.Invoke(cache, new object[] { 1, null }) &&
            (bool)tryGet.Invoke(cache, new object[] { 2, null }) && (bool)tryGet.Invoke(cache, new object[] { 3, null }));

        var publicOptions = new Structures.ScrapeOptions { bMainRating = true, bEpisodeRating = true };
        using (var transport = new Transport { Override = BatchResponse })
        {
            var module = Module(transport, cacheMs: 800);
            var show = BatchedShow();
            ScrapeShow(module, show, publicOptions, true);
            var warm = ScrapeShow(module, show, publicOptions, true).Result;
            Check("positive cache expires without touching warm output", transport.Paths.Count == 4 && warm.KnownEpisodes.Count == 6);
            warm.KnownEpisodes[0].Ratings.Items.Clear();
            Check("scraped model mutations cannot corrupt cached ratings", ScrapeShow(module, show, publicOptions, true).Result.KnownEpisodes[0].RatingsSpecified);
            Thread.Sleep(950);
            ScrapeShow(module, show, publicOptions, true);
            Check("expired mappings, ratings and seasons are fetched again", transport.Paths.Count == 8);
        }
        using (var transport = new Transport())
        {
            int seasonReads = 0;
            transport.Override = request =>
            {
                if (request.RequestUri.AbsolutePath != "/shows/33/seasons/2") return BatchResponse(request);
                seasonReads++;
                return seasonReads == 1 ? Json("[" + BatchedEpisode(2, 1).Replace(",\"votes\":101", "") + "," +
                    BatchedEpisode(2, 2).Replace("2002", "9999") + "," + BatchedEpisode(2, 3) + "]") : BatchResponse(request);
            };
            var module = Module(transport);
            var show = BatchedShow();
            show.Episodes[4].TVEpisode.UniqueIDs.TVDbId = 2002;
            var episodes = ScrapeShow(module, show, publicOptions, true).Result.KnownEpisodes;
            Check("invalid catalog rating or identity falls back to individual episodes",
                episodes.Count == 6 && transport.Paths.Count(path => path.Contains("/seasons/2/episodes/")) == 2);
            ScrapeShow(module, show, publicOptions, true);
            Check("a malformed season stays retryable", seasonReads == 2);
        }
        using (var transport = new Transport())
        {
            transport.Override = request => request.RequestUri.AbsolutePath == "/shows/33/seasons/2"
                ? Json("{}", HttpStatusCode.ServiceUnavailable) : BatchResponse(request);
            var module = Module(transport);
            var result = ScrapeShow(module, BatchedShow(), publicOptions, true).Result;
            Check("failed batch falls back once per episode without reattempting season",
                result.KnownEpisodes.Count == 6 && transport.Paths.Count(path => path.StartsWith("/shows/33/seasons/2?")) == 1 &&
                transport.Paths.Count(path => path.Contains("/seasons/2/episodes/")) == 3);
        }
        using (var transport = new Transport { Override = BatchResponse, Stall = path => path.StartsWith("/shows/33/seasons/2?") })
        {
            var result = ScrapeShow(Module(transport, traversalMs: 450), BatchedShow(), publicOptions, true).Result;
            Check("season download shares the traversal deadline and preserves completed ratings",
                result.KnownEpisodes.Count == 3 && transport.StallCancelled.IsSet && !transport.Paths.Any(path => path.Contains("/seasons/2/episodes/")));
        }
        using (var transport = new Transport())
        {
            const string movieRatingsPath = "/sync/ratings/movies";
            transport.Override = request => request.RequestUri.AbsolutePath == movieRatingsPath &&
                request.Headers.Authorization?.Parameter == "account-two" ? Json("[" + MovieUserRating.Replace("\"rating\":9", "\"rating\":6") + "]") : null;
            var module = Module(transport, authorized: true, cacheMs: 1200);
            var options = new Structures.ScrapeOptions { bMainRating = true, bMainUserRating = true };
            Check("first authorization receives its own rating", ScrapeMovie(module, options).Result?.UserRating == 9);
            Check("same authorization reuses its personal collection", ScrapeMovie(module, options).Result?.UserRating == 9 &&
                transport.Paths.Count(path => path.StartsWith(movieRatingsPath)) == 1);

            var api = (clsAPITrakt)typeof(Addon).GetField("_TraktAPI_Movie", PrivateInstance).GetValue(module);
            var user = (TraktClient)typeof(clsAPITrakt).GetField("_userClient", PrivateInstance).GetValue(api);
            user.Authorization = TraktNet.Objects.Authentication.TraktAuthorization.CreateWith(DateTime.UtcNow, 3600, "account-two", "account-two-refresh");
            Check("different authorization fetches its own collection while retaining public rating",
                ScrapeMovie(module, options).Result?.UserRating == 6 && transport.Paths.Count(path => path.StartsWith(movieRatingsPath)) == 2 &&
                transport.Paths.Count(path => path.StartsWith("/movies/21/ratings")) == 1);
            var cancelled = ScrapeMovie(module, options, () => true);
            Check("warm cache still observes worker cancellation", cancelled.Cancelled && cancelled.Result == null);
            Thread.Sleep(1350);
            Check("personal ratings expire within the same authorization", ScrapeMovie(module, options).Result?.UserRating == 6 &&
                transport.Paths.Count(path => path.StartsWith(movieRatingsPath)) == 3);
        }
        foreach (var order in new[] { Enums.EpisodeOrdering.DVD, Enums.EpisodeOrdering.Absolute })
        {
            using (var transport = new Transport())
            {
                string second = Episode.Replace("\"number\":5", "\"number\":6").Replace("45", "46").Replace("678", "679");
                transport.Override = request =>
                {
                    switch (request.RequestUri.AbsolutePath)
                    {
                        case "/search/tvdb/679": return Json(SearchEpisode.Replace(Episode, second));
                        case "/shows/33/seasons/2": return Json("[" + Episode + "," + second + "]");
                        default: return null;
                    }
                };
                var show = TV(Enums.ContentType.TVShow, order, 0, 0, false);
                show.Episodes.Add(TV(Enums.ContentType.TVEpisode, order, 1, 19, true));
                var otherEpisode = TV(Enums.ContentType.TVEpisode, order, 1, 20, true);
                otherEpisode.TVEpisode.UniqueIDs.TVDbId = 679;
                show.Episodes.Add(otherEpisode);
                var module = Module(transport);
                var options = new Structures.ScrapeOptions { bEpisodeRating = true };
                var result = ScrapeShow(module, show, options, true).Result.KnownEpisodes;
                Check(order + " batch verifies canonical episode numbers with one season request",
                    result.Select(episode => episode.Episode).SequenceEqual(new[] { 5, 6 }) && transport.Paths.Count == 4 &&
                    transport.Paths.Count(path => path.StartsWith("/shows/33/seasons/2?")) == 1);
                Check(order + " batch keeps original library coordinates", result.All(episode => episode.Season == 2 && episode.RatingsSpecified) &&
                    (order == Enums.EpisodeOrdering.DVD ?
                        result.Select(episode => episode.EpisodeDVD).SequenceEqual(new[] { 19d, 20d }) :
                        result.Select(episode => episode.EpisodeAbsolute).SequenceEqual(new[] { 19, 20 })));
                ScrapeShow(module, show, options, true);
                Check(order + " batch reuses only verified episode mappings", transport.Paths.Count == 4);
            }
        }
    }

    static void LivePerformance()
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var module = new Addon();
        module.Init_TV("scraper.Data.Trakttv");
        var options = new Structures.ScrapeOptions { bMainRating = true, bEpisodeRating = true };
        Addon.ConfigScrapeOptions_TV = options;
        module.ScraperEnabled_TV = true;
        var api = (clsAPITrakt)typeof(Addon).GetField("_TraktAPI_TV", PrivateInstance).GetValue(module);
        var existing = (TraktClient)typeof(clsAPITrakt).GetField("_publicClient", PrivateInstance).GetValue(api);
        using (var transport = new CountingTransport())
        {
            var provider = ManagedTransport(transport, 8000);
            var client = new TraktClient(existing.ClientId, provider);
            typeof(clsAPITrakt).GetMethod("ConfigureClients", PrivateInstance).Invoke(api, new object[] {
                new Addon.AddonSettings { APIAccessToken = "", APIRefreshToken = "" },
                client, new TraktClient(existing.ClientId, provider)
            });
            var show = BatchedShow();
            show.TVShow.UniqueIDs.TVDbId = 80379;
            foreach (var item in show.Episodes) item.TVShow.UniqueIDs.TVDbId = 80379;
            var timer = Stopwatch.StartNew();
            for (int pass = 0; pass < 2; pass++)
            {
                int before = transport.Count;
                timer.Restart();
                var result = ScrapeShow(module, show, options, true).Result;
                Check("all six public episode ratings present", result?.RatingsSpecified == true && result.KnownEpisodes.Count == 6);
                Console.WriteLine("{0} | {1} GETs | {2} ms | {3}", pass == 0 ? "cold" : "repeat",
                    transport.Count - before, timer.ElapsedMilliseconds, string.Join(" ", result.KnownEpisodes.Select(item =>
                        item.Ratings.Items.Single().Value + "/" + item.Ratings.Items.Single().Votes)));
            }
            int previous = transport.Count;
            timer.Restart();
            var standalone = show.Episodes[0];
            var episode = module.ScrapeTVEpisode(ref standalone, options, null).Result;
            Check("standalone live rating present", episode?.RatingsSpecified == true);
            Console.WriteLine("standalone | {0} GETs | {1} ms | {2}/{3}", transport.Count - previous, timer.ElapsedMilliseconds,
                episode.Ratings.Items.Single().Value, episode.Ratings.Items.Single().Votes);
        }
    }

    static void MissingEpisodeScope(bool baseline)
    {
        int[] seasonSizes = { 301, 10, 10, 10, 10, 10, 10, 7, 6 };
        using (var transport = new Transport())
        {
            transport.Override = request =>
            {
                var parts = request.RequestUri.AbsolutePath.Trim('/').Split('/');
                if (parts.Length < 4 || parts[0] != "shows" || parts[1] != "33" || parts[2] != "seasons" ||
                    !int.TryParse(parts[3], out int season) || season < 0 || season >= seasonSizes.Length) return null;
                Func<int, string> episodeJson = number => "{\"season\":" + season + ",\"number\":" + number +
                    ",\"ids\":{\"trakt\":" + (10000 + 1000 * season + number) + "},\"rating\":8.2,\"votes\":" + (100 + number) + "}";
                if (parts.Length == 4)
                    return Json("[" + string.Join(",", Enumerable.Range(1, seasonSizes[season]).Select(episodeJson)) + "]");
                if (parts.Length == 6 && parts[4] == "episodes" && int.TryParse(parts[5], out int requested) &&
                    requested >= 1 && requested <= seasonSizes[season]) return Json(episodeJson(requested));
                return null;
            };
            var module = Module(transport, cacheMs: 1200);
            var options = new Structures.ScrapeOptions { bEpisodeRating = true };
            var ordering = Enums.EpisodeOrdering.Standard;
            var show = TV(Enums.ContentType.TVShow, ordering, 0, 0, false);
            for (int season = 1; season < seasonSizes.Length; season++)
                for (int number = 1; number <= seasonSizes[season]; number++)
                    show.Episodes.Add(TV(Enums.ContentType.TVEpisode, ordering, season, number, false));

            var cold = ScrapeShow(module, show, options, true).Result;
            int coldRequests = transport.Paths.Count;
            Check("cold scrape has 73 rated local episodes", cold.KnownEpisodes.Count == 73 && coldRequests == 9);
            var warm = ScrapeShow(module, show, options, true).Result;
            Check("warm scrape has 73 rated local episodes and makes zero requests",
                warm.KnownEpisodes.Count == 73 && transport.Paths.Count == coldRequests);

            // A later load of the library includes missing specials persisted by the show metadata merge.
            for (int number = 1; number <= 303; number++)
            {
                var placeholder = TV(Enums.ContentType.TVEpisode, ordering, 0, number, false);
                placeholder.Filename = "";
                show.Episodes.Add(placeholder);
            }
            Thread.Sleep(1350);
            var renewed = ScrapeShow(module, show, options, true).Result;
            Check("third scrape reproduces the expected result count", renewed.KnownEpisodes.Count == (baseline ? 374 : 73));
            var local = renewed.KnownEpisodes.Where(episode => episode.Season > 0).ToArray();
            Check("local identity, ratings and votes are stable across expiry", local.Length == 73 &&
                cold.KnownEpisodes.Zip(local, (before, after) => before.Season == after.Season && before.Episode == after.Episode &&
                    before.Ratings.Items.Single().Value == after.Ratings.Items.Single().Value &&
                    before.Ratings.Items.Single().Votes == after.Ratings.Items.Single().Votes).All(equal => equal));
            Check("expiry refetches local season catalogs", transport.Paths.Count(path => path.StartsWith("/shows/33/seasons/1?")) == 2);
            Check("missing specials are queried only on the unfixed build",
                transport.Paths.Any(path => path.StartsWith("/shows/33/seasons/0?")) == baseline);
            Check("Trakt did not mutate the library episode list", show.Episodes.Count == 376);
            if (!baseline)
            {
                int before = transport.Paths.Count;
                var missingOnly = TV(Enums.ContentType.TVShow, ordering, 0, 0, false);
                missingOnly.Episodes.Add(show.Episodes.Last());
                Check("episode-only scrape with no local files makes no requests",
                    ScrapeShow(module, missingOnly, options, true).Result == null && transport.Paths.Count == before);
                missingOnly.Episodes.Add(TV(Enums.ContentType.TVEpisode, ordering, 0, 1, false));
                var special = ScrapeShow(module, missingOnly, options, true).Result.KnownEpisodes.Single();
                Check("a file-backed special retains its rating and identity", special.Season == 0 && special.Episode == 1 &&
                    special.Ratings.Items.Single().Votes == 101 && transport.Paths.Count == before + 1);
            }
            Console.WriteLine("Episode scope fixture: cold {0}, warm {1}, expired with missing specials {2}.",
                cold.KnownEpisodes.Count, warm.KnownEpisodes.Count, renewed.KnownEpisodes.Count);
        }
    }

    static void Live(string mode)
    {
        var config = new NLog.Config.LoggingConfiguration();
        config.AddRule(NLog.LogLevel.Trace, NLog.LogLevel.Error, new NLog.Targets.ConsoleTarget { Layout = "${message}" }, "*Trakt*");
        NLog.LogManager.Configuration = config;
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var module = new Addon();
        module.Init_Movie("scraper.Data.Trakttv");
        module.Init_TV("scraper.Data.Trakttv");
        Addon.ConfigScrapeOptions_Movie = new Structures.ScrapeOptions { bMainRating = true };
        Addon.ConfigScrapeOptions_TV = new Structures.ScrapeOptions { bMainRating = true, bEpisodeRating = true };
        module.ScraperEnabled_Movie = true;
        module.ScraperEnabled_TV = true;
        var episode = TV(Enums.ContentType.TVEpisode, Enums.EpisodeOrdering.Standard, 1, 1, false);
        episode.TVShow.UniqueIDs.TVDbId = 80379;
        if (mode == "--live-episode")
        {
            var result = module.ScrapeTVEpisode(ref episode, Addon.ConfigScrapeOptions_TV, null);
            bool accepted = result.Result?.RatingsSpecified == true;
            Console.WriteLine("Live public Trakt episode rating accepted: {0}.", accepted);
            if (!accepted) Environment.ExitCode = 2;
            return;
        }
        var movie = Movie();
        movie.Movie.UniqueIDs.IMDbId = "tt0133093";
        var movieResult = ScrapeMovie(module, Addon.ConfigScrapeOptions_Movie, movie: movie);
        var show = TV(Enums.ContentType.TVShow, Enums.EpisodeOrdering.Standard, 0, 0, false);
        show.TVShow.UniqueIDs.TVDbId = 80379;
        var showResult = ScrapeShow(module, show, Addon.ConfigScrapeOptions_TV, false);
        if (mode == "--live-access")
        {
            bool movieAccepted = movieResult.Result?.RatingsSpecified == true;
            bool tvAccepted = showResult.Result?.RatingsSpecified == true;
            Console.WriteLine("Public registration check. Movie accepted: {0}. TV accepted: {1}.", movieAccepted, tvAccepted);
            if (!movieAccepted || !tvAccepted) Environment.ExitCode = 2;
            return;
        }
        var episodeResult = module.ScrapeTVEpisode(ref episode, Addon.ConfigScrapeOptions_TV, null);
        Console.WriteLine("Live public Trakt ratings. Movie {0}, show {1}, episode {2}.",
            movieResult.Result?.RatingsSpecified == true, showResult.Result?.RatingsSpecified == true, episodeResult.Result?.RatingsSpecified == true);
        if (movieResult.Result?.RatingsSpecified != true || showResult.Result?.RatingsSpecified != true || episodeResult.Result?.RatingsSpecified != true)
            Environment.ExitCode = 2;
    }

    [STAThread]
    static void Main(string[] args)
    {
        Check("x86 fixture", !Environment.Is64BitProcess);
        var live = args.FirstOrDefault(arg => arg == "--live" || arg == "--live-access" || arg == "--live-episode");
        if (live != null) { Live(live); return; }
        if (args.Contains("--performance-baseline")) { ComparePerformance(true); return; }
        if (args.Contains("--missing-episodes-baseline")) { MissingEpisodeScope(true); return; }
        if (args.Contains("--live-performance")) { LivePerformance(); return; }
        Compatibility();
        Authentication();
        PersonalRatingBadRequests();
        Episodes();
        Cancellation();
        ComparePerformance(false);
        CacheAndBatching();
        MissingEpisodeScope(false);
        Console.WriteLine("Passed {0} Trakt reliability assertions.", assertions);
    }
}
