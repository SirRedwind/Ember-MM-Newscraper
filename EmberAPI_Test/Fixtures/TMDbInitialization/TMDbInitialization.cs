using System;
using System.IO;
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
        Console.WriteLine("Passed " + checks + " TMDb initialization assertions.");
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
