using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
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
using TMDbLib.Client;
using TMDbLib.Objects.Movies;

static class TMDbTrailer
{
    const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const string Config = "{\"images\":{\"base_url\":\"https://example.test/\",\"secure_base_url\":\"https://example.test/\"},\"change_keys\":[]}";
    static Type trailer, settings;
    static int assertions;

    [STAThread]
    static void Main(string[] args)
    {
        ThreadPool.SetMinThreads(12, 12);
        var modules = Path.Combine(Path.GetFullPath(args[0]), "Modules");
        trailer = Assembly.LoadFrom(Path.Combine(modules, "scraper.image.tmdb", "scraper.Trailer.TMDB.dll"))
            .GetType("ScraperModule.clsAPITMDB", true);
        settings = trailer.Assembly.GetType("ScraperModule.TMDB_Trailer+AddonSettings", true);
        Check(!Environment.Is64BitProcess, "x86 process");
        if (args.Contains("--live")) Live();
        else if (args.Contains("--baseline")) Benchmarks(modules, true);
        else
        {
            Benchmarks(modules, false);
            Regressions();
        }
        Console.WriteLine("Passed {0} assertions.", assertions);
    }

    static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException(label);
        assertions++;
    }

    static object Settings(string key, bool fallback)
    {
        var config = Activator.CreateInstance(settings);
        settings.GetField("APIKey", Instance).SetValue(config, key);
        settings.GetField("FallBackEng", Instance).SetValue(config, fallback);
        return config;
    }

    static object Construct(Type type, Func<string, TMDbClient> factory, int timeout = 2500)
    {
        return Activator.CreateInstance(type, Instance, null, new object[] { factory, TimeSpan.FromMilliseconds(timeout) }, null);
    }

    static string[] Catalog(object provider, int id, string language, object config, Func<bool> cancelled = null, string imdb = null)
    {
        object[] args = { id, imdb, language, config, cancelled };
        var catalog = (IEnumerable)Call(provider, "GetCatalog", args);
        if (imdb != null && catalog != null) Check((int)args[0] == 42, "IMDb response recovered numeric ID");
        return catalog?.Cast<object>().Select(video =>
            string.Join(":", new[] { "Site", "Key", "Language", "Type" }.Select(name => (string)video.GetType().GetField(name).GetValue(video)))).ToArray();
    }

    static object Call(object provider, string name, params object[] args)
    {
        try { return provider.GetType().GetMethod(name, Instance).Invoke(provider, args); }
        catch (TargetInvocationException ex)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
            throw;
        }
    }

    static void Measure(Server server, string label, int count, Action body)
    {
        server.Clear();
        var elapsed = Stopwatch.StartNew();
        body();
        Console.WriteLine("{0}: {1} requests, {2} ms", label, server.Targets.Count, elapsed.ElapsedMilliseconds);
        Check(server.Targets.Count == count, label + " request count");
    }

    static void Benchmarks(string modules, bool baseline)
    {
        using (var server = new Server())
        {
            TMDbClient Factory(string key) => new TMDbClient(key, false, server.Host);
            server.Delay = 85;
            server.Response = target => Reply(target, "Vimeo");
            var config = Settings("benchmark", true);
            var provider = baseline ? Activator.CreateInstance(trailer) : Construct(trailer, Factory);
            var legacy = baseline ? Factory("benchmark") : null;
            var english = baseline ? Factory("benchmark") : null;
            Measure(server, "Trailer initialization", baseline ? 2 : 0, () =>
            {
                if (!baseline) return;
                // The old CreateAPI hardcodes the public host. Redirect its same two config calls to loopback.
                legacy.GetConfigAsync().GetAwaiter().GetResult();
                english.GetConfigAsync().GetAwaiter().GetResult();
                english.DefaultLanguage = "en-US";
                trailer.GetField("_client", Instance).SetValue(provider, legacy);
                trailer.GetField("_clientE", Instance).SetValue(provider, english);
                trailer.GetField("_addonSettings", Instance).SetValue(provider, config);
            });
            void Retrieve(int id, string language, int candidates)
            {
                if (baseline)
                {
                    legacy.DefaultLanguage = language;
                    var result = (IList)Call(provider, "GetTrailers", id);
                    Check(result.Count == 0, "old provider skips non-YouTube videos");
                }
                else Check(Catalog(provider, id, language, config).Length == candidates, "catalog count");
            }
            Measure(server, "Cold localized", 1, () => Retrieve(43, "fr-FR", 3));
            Measure(server, "Warm localized", baseline ? 1 : 0, () => Retrieve(43, "fr-FR", 3));
            Measure(server, "Cold localized with English fallback", 2, () => Retrieve(44, "de-DE", 3));
            Measure(server, "Warm localized with English fallback", baseline ? 2 : 0, () => Retrieve(44, "de-DE", 3));
            Measure(server, "Empty English with fallback enabled", baseline ? 2 : 1, () => Retrieve(45, "en-US", 0));

            var assembly = Assembly.LoadFrom(Path.Combine(modules, "scraper.data.tmdb", "scraper.Data.TMDB.dll"));
            var metadata = Construct(assembly.GetType("ScraperModule.Scraper", true), Factory);
            var metadataSettings = Activator.CreateInstance(assembly.GetType("ScraperModule.TMDB_Data+SpecialSettings", true));
            metadataSettings.GetType().GetField("APIKey", Instance).SetValue(metadataSettings, "benchmark");
            ((Task)Call(metadata, "CreateAPI", metadataSettings)).GetAwaiter().GetResult();
            metadata.GetType().GetProperty("DefaultLanguage").SetValue(metadata, "fr-FR");
            var options = new Structures.ScrapeOptions { bMainTrailer = true };
            Measure(server, "Metadata with videos", 1, () => Call(metadata, "GetInfo_Movie", "46", options, false));
            Measure(server, "Trailer after compatible metadata", baseline ? 1 : 0, () => Retrieve(46, "fr-FR", 3));
            Measure(server, "Trailer in another language", 1, () => Retrieve(46, "es-ES", 3));

            var fallbackMovie = baseline ? 44 : 50;
            server.Response = target => Reply(target.Replace("/movie/50?", "/movie/44?"), "YouTube")
                .Replace("\"id\":44", "\"id\":" + fallbackMovie);
            metadataSettings.GetType().GetField("FallBackEng", Instance).SetValue(metadataSettings, true);
            ((Task)Call(metadata, "CreateAPI", metadataSettings)).GetAwaiter().GetResult();
            metadata.GetType().GetProperty("DefaultLanguage").SetValue(metadata, "de-DE");
            Measure(server, "Metadata with English video fallback", 2, () =>
            {
                var movie = (EmberAPI.MediaContainers.Movie)Call(metadata, "GetInfo_Movie", fallbackMovie.ToString(), options, false);
                Check(movie.Trailer.EndsWith("=second", StringComparison.Ordinal), "metadata still chooses the first actual trailer");
            });
            if (!baseline)
                Measure(server, "Trailer after metadata English fallback", 0, () =>
                    Check(Catalog(provider, fallbackMovie, "de-DE", config).Length == 3, "full fallback catalog shared"));
        }
    }

    static void Regressions()
    {
        using (var server = new Server())
        {
            TMDbClient Factory(string key) => new TMDbClient(key, false, server.Host);
            var provider = Construct(trailer, Factory, 380);
            var config = Settings("regression", true);
            server.Response = target => Reply(target, "YouTube");

            Measure(server, "IMDb-only catalog", 1, () =>
            {
                var result = Catalog(provider, -1, "fr-FR", config, imdb: "tt1234567");
                Check(result.SequenceEqual(new[] { "YouTube:first:fr:Teaser", "YouTube:second:fr:Trailer", "Vimeo:third:fr:Clip" }),
                      "exact catalog order, language and type, including entries outside YouTube");
                Check(server.Targets.Single().Contains("/movie/tt1234567?"), "IMDb uses the movie endpoint");
            });
            Measure(server, "IMDb result reused by TMDb ID", 0, () => Catalog(provider, 42, "FR-fr", config));
            Measure(server, "Different key isolated", 1, () => Catalog(provider, 42, "fr-FR", Settings("another-key", true)));

            Measure(server, "Fallback disabled", 1, () =>
                Check(Catalog(provider, 44, "de-DE", Settings("no-fallback", false)).Length == 0, "disabled setting preserves empty result"));
            Measure(server, "Fallback enabled with cached localized miss", 1, () =>
                Check(Catalog(provider, 44, "de-DE", Settings("no-fallback", true))[0] == "YouTube:first:en:Teaser", "English result and language"));
            Measure(server, "Fallback disabled again", 0, () =>
                Check(Catalog(provider, 44, "de-DE", Settings("no-fallback", false)).Length == 0, "warm English never overrides disabled setting"));
            Measure(server, "Regional English language fallback", 2, () =>
                Check(Catalog(provider, 44, "en-GB", config)[0] == "YouTube:first:en:Teaser", "distinct regional request falls back"));
            Measure(server, "Unspecified language defaults to English", 1, () =>
                Check(Catalog(provider, 45, "", config).Length == 0 && server.Targets.Single().Contains("language=en-US"),
                      "empty default-language catalog does not cause duplicate fallback"));

            server.Stall = target => target.Contains("/movie/47?") && target.Contains("language=de-DE");
            Measure(server, "Stalled localized body, then English", 2, () =>
                Check(Catalog(provider, 47, "de-DE", config).Length == 3, "deadline allows English fallback"));
            Check(server.Closed.Wait(1000), "deadline physically closed the stalled response");
            server.Stall = null;
            Measure(server, "Timed-out catalog remains retryable", 1, () => Catalog(provider, 47, "de-DE", config));

            server.Stall = target => target.Contains("/movie/48?");
            Measure(server, "Worker cancelled during body", 1, () =>
            {
                using (var cancelled = new CancellationTokenSource())
                {
                    var pending = Task.Run(() => Catalog(provider, 48, "de-DE", config, () => cancelled.IsCancellationRequested));
                    Check(server.BodyStarted.Wait(1500), "response body stalled on the network");
                    var elapsed = Stopwatch.StartNew();
                    cancelled.Cancel();
                    try { pending.GetAwaiter().GetResult(); throw new InvalidOperationException("expected cancellation"); }
                    catch (OperationCanceledException) { assertions++; }
                    Check(server.Closed.Wait(1000) && elapsed.ElapsedMilliseconds < 350, "cancellation actively closed socket before deadline");
                }
            });
            server.Stall = null;
            Measure(server, "Cancelled catalog remains retryable", 1, () => Catalog(provider, 48, "de-DE", config));
            Measure(server, "Malformed catalog retry", 2, () =>
            {
                server.Response = target => "{\"id\":49,\"videos\":{}}";
                var disabled = Settings("malformed", false);
                Check(Catalog(provider, 49, "en-US", disabled) == null, "missing results remain unavailable");
                server.Response = target => Reply(target, "YouTube");
                Check(Catalog(provider, 49, "en-US", disabled).Length == 3, "missing results can recover");
            });

            var cache = typeof(Structures).Assembly.GetType("EmberAPI.TMDbTrailerCatalog", true);
            var entries = (IDictionary)cache.GetField("Catalogs", BindingFlags.NonPublic | BindingFlags.Static).GetValue(null);
            var empty = Array.CreateInstance(cache.GetNestedType("Video"), 0);
            var store = cache.GetMethod("Store");
            var read = cache.GetMethod("Read");
            for (int id = 1000; id <= 1128; id++) store.Invoke(null, new object[] { "capacity", id, "en-US", empty });
            Check(entries.Count == 128, "cache is bounded");
            Check(read.Invoke(null, new object[] { "capacity", 1000, "en-US" }) == null, "oldest cache entry evicted");
            object latest = new ValueTuple<string, int, string>("capacity", 1128, "en-us");
            var entry = entries[latest];
            var expire = entry.GetType();
            var videos = expire.GetField("Item2").GetValue(entry);
            entries[latest] = Activator.CreateInstance(expire, DateTime.UtcNow.AddSeconds(-1), videos);
            Check(read.Invoke(null, new object[] { "capacity", 1128, "en-US" }) == null, "expired entry is unavailable");
            Measure(server, "Expired catalog fetched again", 1, () => Catalog(provider, 1128, "en-US", Settings("capacity", false)));

            server.Response = target => Reply(target, "Vimeo");
            var module = (Interfaces.ScraperModule_Trailer_Movie)Activator.CreateInstance(
                trailer.Assembly.GetType("ScraperModule.TMDB_Trailer", true));
            module.GetType().GetField("_TMDBAPI", Instance).SetValue(module, provider);
            module.GetType().GetField("_SpecialSettings", Instance).SetValue(module, Settings("dispatch", true));
            module.ScraperEnabled = true;
            var manager = new ModulesManager();
            manager.externalScrapersModules_Trailer_Movie.Add(new ModulesManager._externalScraperModuleClass_Trailer_Movie { ProcessorModule = module });
            var movie = new Database.DBElement(Enums.ContentType.Movie) { Language = "fr-FR", Movie = new EmberAPI.MediaContainers.Movie() };
            movie.Movie.UniqueIDs.IMDbId = "tt1234567";
            var trailers = new List<EmberAPI.MediaContainers.MediaFile>();
            Measure(server, "Coordinator resolves IMDb-only movie", 1, () =>
            {
                Check(!manager.ScrapeTrailer_Movie(ref movie, Enums.ModifierType.MainTrailer, ref trailers, () => false), "scrape completed");
                Check(movie.Movie.UniqueIDs.TMDbId == 42 && trailers.Count == 0, "normal path assigns ID and filters Vimeo");
            });
            // Catalog retrieval must succeed without opening either YouTube watch page.
            {
                movie.Movie.UniqueIDs.TMDbId = 51;
                server.Response = target => Reply(target, "YouTube")
                    .Replace("\"key\":\"first\"", "\"key\":\"AbCdEfGhI_1\",\"name\":\"First title\"")
                    .Replace("\"key\":\"second\"", "\"key\":\"abcdefghij2\",\"name\":\"Second title\"");
                Measure(server, "TMDb candidate discovery", 1, () =>
                {
                    Check(!manager.ScrapeTrailer_Movie(ref movie, Enums.ModifierType.MainTrailer, ref trailers, () => false), "catalog completes");
                    Check(trailers.Select(file => file.Title).SequenceEqual(new[] { "First title", "Second title" }), "both YouTube candidates keep TMDb titles and order");
                    Check(trailers.All(file => file.UrlForNfoSpecified && !file.StreamsSpecified), "TMDb is independent of YouTube access");
                });
                trailers.Clear();
                server.Response = target => Reply(target, "Vimeo");
            }
            movie.Movie.UniqueIDs.TMDbId = 48;
            server.Stall = target => target.Contains("/movie/48?");
            Measure(server, "Coordinator cancels in-flight TMDb request", 1, () =>
            {
                using (var cancelled = new CancellationTokenSource())
                {
                    var pending = Task.Run(() => manager.ScrapeTrailer_Movie(ref movie, Enums.ModifierType.MainTrailer, ref trailers,
                        () => cancelled.IsCancellationRequested));
                    Check(server.BodyStarted.Wait(1500), "coordinator reached stalled response");
                    cancelled.Cancel();
                    Check(pending.GetAwaiter().GetResult(), "coordinator reports cancellation");
                    Check(server.Closed.Wait(1000) && trailers.Count == 0, "coordinator closes transfer and discards results");
                }
            });
        }
    }

    static void Live()
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls11 | SecurityProtocolType.Tls12;
        string key = Environment.GetEnvironmentVariable("EMBER_TMDB_TRAILER_TEST_KEY");
        Check(!string.IsNullOrWhiteSpace(key), "live key provided");
        var legacy = new TMDbClient(key);
        var elapsed = Stopwatch.StartNew();
        legacy.GetConfigAsync().GetAwaiter().GetResult();
        Console.WriteLine("Live legacy initialization: 1 request, {0} ms", elapsed.ElapsedMilliseconds);
        var provider = Activator.CreateInstance(trailer);
        var config = Settings(key, false);
        foreach (var item in new[] { Tuple.Create(550, "en-US"), Tuple.Create(157336, "fr-FR"), Tuple.Create(550, "is-IS"), Tuple.Create(603, "") })
        {
            legacy.DefaultLanguage = item.Item2;
            elapsed.Restart();
            var old = legacy.GetMovieAsync(item.Item1, MovieMethods.Videos).GetAwaiter().GetResult();
            var oldTime = elapsed.ElapsedMilliseconds;
            string[] baseline = old.Videos.Results.Select(v => string.Join(":", v.Site, v.Key, v.Iso_639_1, v.Type)).ToArray();
            elapsed.Restart();
            var cold = Catalog(provider, item.Item1, item.Item2, config);
            var coldTime = elapsed.ElapsedMilliseconds;
            elapsed.Restart();
            var warm = Catalog(provider, item.Item1, item.Item2, config);
            Check(baseline.SequenceEqual(cold) && cold.SequenceEqual(warm), "live catalog parity in order");
            Console.WriteLine("Live {0} {1}: {2} videos. Old/cold/warm: 1/1/0 requests, {3}/{4}/{5} ms",
                              item.Item1, item.Item2.Length == 0 ? "(default)" : item.Item2, cold.Length, oldTime, coldTime, elapsed.ElapsedMilliseconds);
        }
        var localized = Catalog(provider, 157336, "is-IS", config);
        Check(localized.Length == 0, "live localized catalog is empty");
        var fallback = Catalog(provider, 157336, "is-IS", Settings(key, true));
        Check(fallback.Length > 0 && fallback.SequenceEqual(Catalog(provider, 157336, "en-US", config)), "live English fallback keeps candidate order");
        Console.WriteLine("Live Icelandic to English fallback: {0} ordered videos", fallback.Length);
    }

    static string Reply(string target, string site)
    {
        if (target.Contains("/configuration?")) return Config;
        var movie = target.Split('?')[0].Split('/').Last();
        int id = movie.StartsWith("tt") ? 42 : int.Parse(movie);
        bool english = target.Contains("language=en-US");
        bool empty = id == 45 || id == 44 && !english;
        string lang = english ? "en" : "fr";
        string Video(string provider, string key, string type) =>
            "{\"site\":\"" + provider + "\",\"key\":\"" + key + "\",\"iso_639_1\":\"" + lang + "\",\"type\":\"" + type + "\"}";
        var videos = empty ? "" : string.Join(",", Video(site, "first", "Teaser"), Video(site, "second", "Trailer"), Video("Vimeo", "third", "Clip"));
        return "{\"id\":" + id + ",\"imdb_id\":\"tt1234567\",\"videos\":{\"results\":[" + videos + "]}}";
    }

    sealed class Server : IDisposable
    {
        readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        readonly Thread accept;
        public readonly ConcurrentQueue<string> Targets = new ConcurrentQueue<string>();
        public readonly ManualResetEventSlim BodyStarted = new ManualResetEventSlim();
        public readonly ManualResetEventSlim Closed = new ManualResetEventSlim();
        public int Delay;
        public volatile Func<string, bool> Stall;
        public volatile Func<string, string> Response;
        public string Host => "127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port;

        public Server()
        {
            listener.Start();
            accept = new Thread(Accept) { IsBackground = true };
            accept.Start();
        }

        public void Clear()
        {
            while (Targets.TryDequeue(out _)) { }
            BodyStarted.Reset();
            Closed.Reset();
        }

        void Accept()
        {
            while (true)
            {
                TcpClient client;
                try { client = listener.AcceptTcpClient(); }
                catch (SocketException) { return; }
                ThreadPool.QueueUserWorkItem(_ => Serve(client));
            }
        }

        void Serve(TcpClient client)
        {
            bool stalled = false;
            try
            {
                using (client)
                using (var stream = client.GetStream())
                using (var request = new StreamReader(stream, Encoding.ASCII))
                {
                    string target = request.ReadLine().Split(' ')[1];
                    for (var line = request.ReadLine(); !string.IsNullOrEmpty(line); line = request.ReadLine()) { }
                    Targets.Enqueue(target);
                    Thread.Sleep(Delay);
                    var body = Encoding.UTF8.GetBytes(Response(target));
                    var header = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: " +
                        body.Length + "\r\nConnection: close\r\n\r\n");
                    stream.Write(header, 0, header.Length);
                    stalled = Stall?.Invoke(target) == true;
                    stream.Write(body, 0, stalled ? 1 : body.Length);
                    if (stalled)
                    {
                        BodyStarted.Set();
                        if (stream.ReadByte() == -1) Closed.Set();
                    }
                }
            }
            catch (IOException) { if (stalled) Closed.Set(); }
        }

        public void Dispose()
        {
            listener.Stop();
            accept.Join();
        }
    }
}
