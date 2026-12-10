using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using System.Xml.Serialization;
using EmberAPI;
using NLog;
using NLog.Config;
using NLog.Targets;
using ScraperModule;
using Outcome = EmberAPI.ModulesManager.MetadataScrapeOutcome;

// Run beside the isolated Release x86 assemblies and Translations.
static class OMDbMetadata
{
    const string Key = "fixture-key";
    const string Id = "tt12345678";
    const string Rated = "{\"Response\":\"True\",\"imdbID\":\"" + Id + "\",\"imdbRating\":\"8.2\",\"imdbVotes\":\"1,234\",\"Metascore\":\"74\",\"Ratings\":[{\"Source\":\"Rotten Tomatoes\",\"Value\":\"91%\"}]}";
    static readonly Structures.ScrapeOptions Ratings = new Structures.ScrapeOptions { bMainRating = true };
    static int assertions;

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 2 && (args[0] == "--profile-baseline" || args[0] == "--profile-live"))
        {
            try { VerifyProfile(args[1], args[0] == "--profile-live"); return 0; }
            catch (Exception ex)
            {
                Console.Error.WriteLine("OMDb profile verification failed ({0}).", ex.GetType().Name);
                return 1;
            }
        }

        if (args.Length == 2 && args[0] == "--live")
        {
            try { VerifyLive(args[1]); return 0; }
            catch (Exception ex)
            {
                Console.Error.WriteLine("OMDb live verification failed ({0}).", ex.GetType().Name);
                return 1;
            }
        }

        Check("x86 fixture", !Environment.Is64BitProcess);
        var log = CaptureLogs();
        CheckMaskedKeyFields();

        var handler = new Transport();
        using (var http = new HttpClient(handler))
        {
            var module = Configured(CreateScraper(http, 2000), Settings(Key));
            Check("disabled ratings return no result", Movie(module, options: new Structures.ScrapeOptions()).Result == null);
            Check("invalid IMDb identity returns no result", Movie(module, id: "ttabcdefg").Result == null);
            Check("no eligible request sent", handler.Count == 0);
            Check("trace explains disabled ratings", log.Logs.Any(message => message.Contains("[Movie] Skip: ratings not requested")));
            Check("trace explains invalid IMDb identity", log.Logs.Any(message => message.Contains("[Movie] Skip: IMDb ID missing or invalid")));

            var movie = Movie(module);
            Check("all three movie ratings returned", movie.Result.Ratings.Items.Count == 3);
            Check("IMDb decimal rating and vote count", movie.Result.Ratings.Items.Any(r => r.Type == "imdb" && r.Value == 8.2 && r.Votes == 1234));
            Check("Metacritic rating and scale", movie.Result.Ratings.Items.Any(r => r.Type == "metacritic" && r.Value == 74 && r.Max == 100));
            Check("Rotten Tomatoes rating and scale", movie.Result.Ratings.Items.Any(r => r.Type == "tomatometerallcritics" && r.Value == 91 && r.Max == 100));
            Check("one HTTPS request for all ratings", handler.Count == 1 && handler.UsedHttps);
            Check("TV routes through the same ratings parser", TV(module).Result.Ratings.Items.Count == 3);

            handler.Body = "{\"Response\":\"False\",\"Error\":\"Movie not found!\"}";
            movie = Movie(module);
            Check("not found is an ordinary miss", movie.Result == null && !movie.RetrievalFailed);
            handler.Body = "{\"Response\":\"False\",\"Error\":\"Request limit reached!\"}";
            Check("quota response is a failure", Movie(module).RetrievalFailed);
            handler.Body = Rated.Replace(Id, "tt12345679");
            Check("ratings for a different IMDb ID are rejected", Movie(module).RetrievalFailed);
            handler.Body = Rated.Replace("8.2", "N/A").Replace("74", "N/A").Replace("91%", "91% invalid");
            movie = Movie(module);
            Check("unavailable and malformed ratings are skipped", movie.Result == null && !movie.RetrievalFailed);
            handler.Body = "{";
            Check("malformed TV response is a failure", TV(module).RetrievalFailed);
            handler.Status = HttpStatusCode.Unauthorized;
            Check("authentication HTTP failure is contained", Movie(module).RetrievalFailed);
            handler.Error = new HttpRequestException("Request included " + Key);
            Check("transport failure is contained", TV(module).RetrievalFailed);
            Check("failure logs omit the key", !log.Logs.Any(message => message.Contains(Key)));
        }

        var delayed = new Transport { Stall = true };
        using (var http = new HttpClient(delayed))
        {
            var module = Configured(CreateScraper(http, 250), Settings(Key));
            var timer = Stopwatch.StartNew();
            var movie = Movie(module);
            Check("deadline cancels transport and reports failure", movie.RetrievalFailed && !movie.Cancelled && delayed.TransportCancelled);
            Check("deadline completes promptly", timer.ElapsedMilliseconds < 1500);
            Console.WriteLine("Stalled request deadline: {0} ms.", timer.ElapsedMilliseconds);
        }
        var active = new Transport { Stall = true };
        using (var http = new HttpClient(active))
        using (var cancel = new CancellationTokenSource())
        {
            var module = Configured(CreateScraper(http, 4000), Settings(Key));
            var task = Task.Run(() => TV(module, () => cancel.IsCancellationRequested));
            Check("TV request started", active.Started.Wait(2000));
            var timer = Stopwatch.StartNew();
            cancel.Cancel();
            var tv = task.GetAwaiter().GetResult();
            Check("TV cancellation reaches transport", tv.Cancelled && !tv.RetrievalFailed && active.TransportCancelled);
            Check("TV cancellation completes promptly", timer.ElapsedMilliseconds < 1000);
            Check("pre-cancelled movie never dispatches", Movie(module, cancellation: () => true).Cancelled && active.Count == 1);
            Console.WriteLine("Active cancellation: {0} ms.", timer.ElapsedMilliseconds);
        }
        Console.WriteLine("Passed {0} focused OMDb assertions.", assertions);
        return 0;
    }

    static void VerifyLive(string profileFile)
    {
        var key = XDocument.Load(profileFile).Root.Elements().First(node =>
            (string)node.Attribute("Section") == "scraper.Data.OMDb" &&
            (string)node.Attribute("Name") == "APIKey" && (string)node.Attribute("Content") == "Movie").Value;
        if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException();
        var module = Configured(new Scraper(), Settings(key));
        var timer = Stopwatch.StartNew();
        var movie = Movie(module, id: "tt0111161");
        Check("live movie IMDb rating", movie.Result != null && movie.Result.Ratings.Items.Any(r => r.Type == "imdb"));
        Console.WriteLine("Live movie: {0} rating sources in {1} ms.", movie.Result.Ratings.Items.Count, timer.ElapsedMilliseconds);
        timer.Restart();
        var tv = TV(module, id: "tt0944947");
        Check("live TV IMDb rating", tv.Result != null && tv.Result.Ratings.Items.Any(r => r.Type == "imdb"));
        Console.WriteLine("Live TV show using the configured movie key in memory: {0} rating sources in {1} ms.", tv.Result.Ratings.Items.Count, timer.ElapsedMilliseconds);
    }

    static void VerifyProfile(string profilePath, bool live)
    {
        var log = CaptureLogs();
        const string section = "scraper.Data.OMDb";
        using (var stream = File.OpenRead(Path.Combine(profilePath, "Settings.xml")))
            Master.eSettings = (Settings)new XmlSerializer(typeof(Settings)).Deserialize(stream);
        using (var stream = File.OpenRead(Path.Combine(profilePath, "AdvancedSettings.xml")))
            AdvancedSettings.AdvancedSettings = (clsXMLAdvancedSettings)new XmlSerializer(typeof(clsXMLAdvancedSettings)).Deserialize(stream);
        AdvancedSettings.AdvancedSettings.Setting.RemoveAll(setting => setting.Section != section);
        Functions.CreateDefaultOptions();

        var movieConfig = Master.eSettings.EmberModules.Single(module => module.AssemblyName == section && module.ContentType == Enums.ContentType.Movie);
        var tvConfig = Master.eSettings.EmberModules.Single(module => module.AssemblyName == section && module.ContentType == Enums.ContentType.TV);
        Check("profile enables OMDb movies and disables OMDb TV", movieConfig.ModuleEnabled && !tvConfig.ModuleEnabled);
        Check("global movie and TV rating fields are enabled", Master.DefaultOptions_Movie.bMainRating && Master.DefaultOptions_TV.bMainRating);
        var movieKey = AdvancedSettings.GetSetting("APIKey", "", section, Enums.ContentType.Movie);
        var tvKey = AdvancedSettings.GetSetting("APIKey", "", section, Enums.ContentType.TV);
        Check("profile has a movie key and an empty TV key slot", !string.IsNullOrWhiteSpace(movieKey) && string.IsNullOrWhiteSpace(tvKey));

        var handler = new Transport();
        using (var http = new HttpClient(handler))
        {
            var provider = new OMDb_Data();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(OMDb_Data).GetField("_OMDbAPI_Movie", flags).SetValue(provider, CreateScraper(http, 1000));
            typeof(OMDb_Data).GetField("_OMDbAPI_TV", flags).SetValue(provider, CreateScraper(http, 1000));
            var manager = ProfileManager(provider, movieConfig.ModuleEnabled, tvConfig.ModuleEnabled);
            Check("module loaded movie sources as disabled", !OMDb_Data.ConfigScrapeOptions_Movie.bMainRating);
            Check("module loaded TV sources as disabled", !OMDb_Data.ConfigScrapeOptions_TV.bMainRating);
            Check("movie chain skips disabled sources", ProfileMovie(manager) == Outcome.NoResult);
            Check("TV chain excludes disabled provider", ProfileTV(manager) == Outcome.NoResult);
            Check("production settings trigger zero requests", handler.Count == 0);
            Check("movie coordinator invoked OMDb", log.Logs.Any(message => message.Contains("[ScrapeData_Movie] [Using] OMDb_Data")));
            Check("TV coordinator did not invoke OMDb", !log.Logs.Any(message => message.Contains("[ScrapeData_TVShow] [Using] OMDb_Data")));
        }
        Console.WriteLine("Production settings reproduced in memory: movie enabled, no movie rating sources selected; TV disabled, no TV key. Zero OMDb requests.");
        if (!live) return;
        Check("movie profile trace explains skip", log.Logs.Any(message => message.Contains("[Movie] Skip: no OMDb rating sources selected")));
        Check("TV load trace explains exclusion", log.Logs.Any(message => message.Contains("[TV] Skip: provider disabled in profile")));

        var settings = AdvancedSettings.AdvancedSettings.Setting;
        settings.Single(entry => entry.Name == "IMDb" && entry.Content == Enums.ContentType.Movie).Value = "True";
        settings.Single(entry => entry.Name == "IMDb" && entry.Content == Enums.ContentType.TVShow).Value = "True";
        var liveManager = ProfileManager(new OMDb_Data(), true, true);
        Check("enabled TV without a key is a skip", ProfileTV(liveManager) == Outcome.NoResult);
        Check("TV trace explains missing key", log.Logs.Any(message => message.Contains("[TVShow] Skip: API key missing")));
        settings.Single(entry => entry.Name == "APIKey" && entry.Content == Enums.ContentType.TV).Value = movieKey;
        liveManager = ProfileManager(new OMDb_Data(), true, true);
        var timer = Stopwatch.StartNew();
        Check("enabled movie retrieves and merges IMDb ratings", ProfileMovie(liveManager, requireRating: true) == Outcome.Success);
        Console.WriteLine("Movie with IMDb source enabled in memory: live rating merged in {0} ms.", timer.ElapsedMilliseconds);
        timer.Restart();
        Check("enabled TV retrieves and merges IMDb ratings", ProfileTV(liveManager, requireRating: true) == Outcome.Success);
        Console.WriteLine("TV enabled with the movie key reused in memory: live rating merged in {0} ms.", timer.ElapsedMilliseconds);
        Check("profile diagnostics omit the production key", !log.Logs.Any(message => message.Contains(movieKey)));
        Console.WriteLine("Passed {0} OMDb profile assertions.", assertions);
    }

    static MemoryTarget CaptureLogs()
    {
        var log = new MemoryTarget { Layout = "${message}${exception:format=tostring}" };
        var config = new LoggingConfiguration();
        config.AddRule(LogLevel.Trace, LogLevel.Fatal, log);
        LogManager.Configuration = config;
        return log;
    }

    static void CheckMaskedKeyFields()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        foreach (var suffix in new[] { "Movie", "TV" })
        {
            var type = typeof(OMDb_Data).Assembly.GetType("ScraperModule.frmSettingsHolder_" + suffix, true);
            using (var form = (System.Windows.Forms.Form)Activator.CreateInstance(type, true))
            {
                var keyBox = (System.Windows.Forms.TextBox)type.GetProperty("txtApiKey", flags).GetValue(form);
                Check(suffix + " key field is masked", keyBox.UseSystemPasswordChar);
            }
        }
    }

    static ModulesManager ProfileManager(OMDb_Data provider, bool movieEnabled, bool tvEnabled)
    {
        provider.Init_Movie("scraper.Data.OMDb");
        provider.Init_TV("scraper.Data.OMDb");
        provider.ScraperEnabled_Movie = movieEnabled;
        provider.ScraperEnabled_TV = tvEnabled;
        var manager = new ModulesManager();
        manager.externalScrapersModules_Data_Movie.Add(new ModulesManager._externalScraperModuleClass_Data_Movie { ProcessorModule = provider });
        manager.externalScrapersModules_Data_TV.Add(new ModulesManager._externalScraperModuleClass_Data_TV { ProcessorModule = provider });
        return manager;
    }

    static Outcome ProfileMovie(ModulesManager manager, bool requireRating = false)
    {
        var item = new Database.DBElement(Enums.ContentType.Movie) { IsOnline = true, Movie = new EmberAPI.MediaContainers.Movie { Title = "Fixture" } };
        item.Movie.UniqueIDs.IMDbId = "tt0111161";
        var modifiers = new Structures.ScrapeModifiers { MainNFO = true };
        var outcome = manager.ScrapeData_MovieWithOutcome(ref item, ref modifiers, Enums.ScrapeType.SingleScrape, Master.DefaultOptions_Movie, false, true, () => false);
        if (requireRating) Check("movie merged IMDb rating", item.Movie.Ratings.Items.Any(rating => rating.Type == "imdb" && rating.Value > 0));
        return outcome;
    }

    static Outcome ProfileTV(ModulesManager manager, bool requireRating = false)
    {
        var item = new Database.DBElement(Enums.ContentType.TVShow) { IsOnline = true, TVShow = new EmberAPI.MediaContainers.TVShow { Title = "Fixture" } };
        item.TVShow.UniqueIDs.IMDbId = "tt0944947";
        var modifiers = new Structures.ScrapeModifiers { MainNFO = true };
        var outcome = manager.ScrapeData_TVShowWithOutcome(ref item, ref modifiers, Enums.ScrapeType.SingleScrape, Master.DefaultOptions_TV, false, () => false);
        if (requireRating) Check("TV merged IMDb rating", item.TVShow.Ratings.Items.Any(rating => rating.Type == "imdb" && rating.Value > 0));
        return outcome;
    }

    static OMDb_Data.SpecialSettings Settings(string key)
    {
        return new OMDb_Data.SpecialSettings { APIKey = key, IMDb = true, Metascore = true, Tomatometer = true };
    }

    static Scraper CreateScraper(HttpClient http, int timeoutMs)
    {
        return (Scraper)Activator.CreateInstance(typeof(Scraper), BindingFlags.Instance | BindingFlags.NonPublic, null,
            new object[] { http, TimeSpan.FromMilliseconds(timeoutMs) }, null);
    }

    static OMDb_Data Configured(Scraper scraper, OMDb_Data.SpecialSettings settings)
    {
        scraper.CreateAPI(settings);
        var module = new OMDb_Data();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(OMDb_Data).GetField("_OMDbAPI_Movie", flags).SetValue(module, scraper);
        typeof(OMDb_Data).GetField("_OMDbAPI_TV", flags).SetValue(module, scraper);
        OMDb_Data.ConfigScrapeOptions_Movie = OMDb_Data.ConfigScrapeOptions_TV = Ratings;
        return module;
    }

    static Interfaces.ModuleResult_Data_Movie Movie(OMDb_Data module, string id = Id, Structures.ScrapeOptions? options = null, Func<bool> cancellation = null)
    {
        var movie = new Database.DBElement(Enums.ContentType.Movie) { Movie = new EmberAPI.MediaContainers.Movie() };
        movie.Movie.UniqueIDs.IMDbId = id;
        var mode = Enums.ScrapeType.SingleScrape;
        var modifiers = new Structures.ScrapeModifiers { MainNFO = true };
        var fields = options ?? Ratings;
        return ((Interfaces.CancellableMovieMetadataProvider)module).ScrapeMovie(ref movie, ref modifiers, ref mode, ref fields, cancellation);
    }

    static Interfaces.ModuleResult_Data_TVShow TV(OMDb_Data module, Func<bool> cancellation = null, string id = Id)
    {
        var show = new Database.DBElement(Enums.ContentType.TVShow) { TVShow = new EmberAPI.MediaContainers.TVShow() };
        show.TVShow.UniqueIDs.IMDbId = id;
        var mode = Enums.ScrapeType.SingleScrape;
        var modifiers = new Structures.ScrapeModifiers { MainNFO = true };
        var fields = Ratings;
        return ((Interfaces.CancellableTVMetadataProvider)module).ScrapeTVShow(ref show, ref modifiers, ref mode, ref fields, cancellation);
    }

    static void Check(string label, bool condition)
    {
        if (!condition) throw new InvalidOperationException(label);
        assertions++;
    }

    sealed class Transport : HttpMessageHandler
    {
        public string Body = Rated;
        public HttpStatusCode Status = HttpStatusCode.OK;
        public Exception Error;
        public bool Stall;
        public bool UsedHttps;
        public bool TransportCancelled;
        public int Count;
        public readonly ManualResetEventSlim Started = new ManualResetEventSlim();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Count++;
            UsedHttps = request.RequestUri.Scheme == Uri.UriSchemeHttps && request.RequestUri.Host == "www.omdbapi.com";
            Started.Set();
            if (Error != null) throw Error;
            if (Stall)
            {
                try { await Task.Delay(Timeout.Infinite, token).ConfigureAwait(false); }
                catch (OperationCanceledException) { TransportCancelled = true; throw; }
            }
            return new HttpResponseMessage(Status) { Content = new StringContent(Body) };
        }
    }
}
