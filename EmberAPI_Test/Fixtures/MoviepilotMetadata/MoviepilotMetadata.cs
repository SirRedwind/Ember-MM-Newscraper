using System;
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
using Scraper = ScraperModule.MoviepilotDE.Scraper;

// Run beside Release x86 dependencies and Translations, with an isolated profile.
static class MoviepilotMetadata
{
    const string ImdbId = "tt1234567";
    const string Title = "Léon & l'œuvre";
    static readonly Structures.ScrapeOptions All = new Structures.ScrapeOptions
    {
        bMainOutline = true, bMainPlot = true, bMainCertifications = true
    };
    static int checks;

    static void Main(string[] args)
    {
        Check("x86", Environment.Is64BitProcess, false);
        WebRequest.DefaultWebProxy = null;
        if (args.Length != 0 && args[0] == "--live") { Live(); return; }
        ThreadPool.SetMinThreads(12, 12);
        var log = new NLog.Targets.MemoryTarget("fixture");
        var configuration = new NLog.Config.LoggingConfiguration();
        configuration.AddRuleForAllLevels(log);
        NLog.LogManager.Configuration = configuration;
        using (var s = new Server())
        {
            var result = Fetch(s, Title);
            if (result.Result == null) throw new Exception("Fixture did not return metadata. " + string.Join(" | ", log.Logs));
            var m = result.Result;
            Check("outline decoded", m.Outline, "Ein kurzer & guter Auftakt.");
            Check("synopsis excludes editorial background", m.Plot, "Erster Teil mit einer Idee." + Environment.NewLine + Environment.NewLine + "Zweiter Teil.");
            Check("film FSK", string.Join(",", m.Certifications), "Germany:16");
            Check("one search and detail", s.Requests, 2);
            var encoded = s.FirstTarget.Split('?')[1].Split('&')[0].Substring(2);
            Check("reserved ampersand escaped", encoded.Contains("%26"), true);
            Check("query preserves Unicode and punctuation", Uri.UnescapeDataString(encoded), Title);
        }
        using (var s = new Server { Search = q => q.Contains("Der%20Film") ? Match() : Items() })
        {
            Check("localized fallback", Fetch(s, "Other title").Result.PlotSpecified, true);
            Check("one fallback search", s.Requests, 3);
        }
        using (var s = new Server { Search = q => Items() })
        {
            var r = Fetch(s, " der film ");
            Check("no match", r.Result, null);
            Check("no transport failure", r.RetrievalFailed, false);
            Check("normalized duplicate avoids fallback", s.Requests, 1);
        }
        using (var s = new Server { Search = q => Items(Item("70", "Der Film", "DE 1980")) })
        {
            Check("single wrong year rejected", Fetch(s).Result, null);
            Check("no detail request on wrong year", s.Requests, 1);
        }
        using (var s = new Server { Search = q => Items(Item("70", "Der Film", "DE 1980"), Item("42", "Der Film", "DE 1994")) })
        {
            Check("same-title remakes without year remain unresolved", Fetch(s, year: "").Result, null);
            Check("ambiguity avoids detail fan-out", s.Requests, 1);
        }
        using (var s = new Server { Details = Detail(imdbId: "tt7654321") })
            Check("IMDb mismatch rejects fields", Fetch(s).Result, null);
        using (var s = new Server { Search = q => Items(Item("42", "Der Film", "DE 1994", "https://invalid.example/movies/fixture")) })
        {
            Check("off-site link ignored", Fetch(s).Result, null);
            Check("no request to off-site link", s.Requests, 1);
        }
        using (var s = new Server { Details = Detail(rating: "") })
        {
            var m = Fetch(s).Result;
            Check("absent FSK preserves text", m.OutlineSpecified && m.PlotSpecified, true);
            Check("unrelated rating excluded", m.CertificationsSpecified, false);
            Check("no eligible metadata yields no result", Fetch(s, language: "en-US").Result, null);
        }
        using (var s = new Server())
        {
            var r = Fetch(s, language: "en-US").Result;
            Check("FSK allowed in other languages", r.CertificationsSpecified, true);
            Check("localized text gated", r.OutlineSpecified || r.PlotSpecified, false);
            var plot = new Structures.ScrapeOptions { bMainPlot = true };
            Check("nothing eligible avoids HTTP", s.Scraper().FetchMovie("", "Der Film", "1994", ImdbId, plot, "en", null).Result, null);
            var onlyPlot = s.Scraper().FetchMovie("", "Der Film", "1994", ImdbId, plot, "de", null).Result;
            Check("only requested fields returned", onlyPlot.PlotSpecified && !onlyPlot.OutlineSpecified && !onlyPlot.CertificationsSpecified, true);
            Check("field gating request count", s.Requests, 4);
        }
        using (var s = new Server { Details = "<html>Search shell</html>" })
            Check("unexpected markup reports retrieval failure", Fetch(s).RetrievalFailed, true);
        using (var s = new Server { Details = Detail(id: "99") })
            Check("different detail record reports retrieval failure", Fetch(s).RetrievalFailed, true);
        using (var s = new Server { Search = q => "{malformed" })
        {
            Check("malformed JSON reports retrieval failure", Fetch(s, Title).RetrievalFailed, true);
            Check("retrieval failure skips second search", s.Requests, 1);
        }
        using (var s = new Server { FailSearch = true })
            Check("HTTP 503 reports retrieval failure", Fetch(s).RetrievalFailed, true);
        SkippedRetrieval(log);
        Deadlines();
        Console.WriteLine("Passed " + checks + " MoviepilotDE loopback assertions.");
    }

    static Interfaces.ModuleResult_Data_Movie Fetch(Server s, string original = "", string year = "1994", string language = "de-DE")
    {
        return s.Scraper().FetchMovie(original, "Der Film", year, ImdbId, All, language, null);
    }

    static void SkippedRetrieval(NLog.Targets.MemoryTarget log)
    {
        using (var s = new Server())
        {
            var scraper = s.Scraper();
            var textOnly = new Structures.ScrapeOptions { bMainPlot = true, bMainOutline = true };
            log.Logs.Clear();
            var result = scraper.FetchMovie("", "Der Film", "1994", ImdbId, textOnly, "en-US", null);
            Check("production field and locale combination skips cleanly",
                result.Result == null && !result.RetrievalFailed && !result.Cancelled, true);
            Check("production skip reports the locale and disabled field",
                log.Logs.Any(line => line.Contains("en-US excludes German text and certifications are disabled")), true);
            Check("production combination opens no HTTP request", s.Requests, 0);

            log.Logs.Clear();
            scraper.FetchMovie("", "Der Film", "1994", ImdbId, new Structures.ScrapeOptions(), "de-DE", null);
            Check("disabled fields diagnostic", log.Logs.Any(line => line.Contains("No Moviepilot fields enabled")), true);
            log.Logs.Clear();
            scraper.FetchMovie("", " ", "1994", ImdbId, textOnly, "de-DE", null);
            Check("missing title diagnostic", log.Logs.Any(line => line.Contains("No movie title available")), true);
            Check("all preconditions skip HTTP", s.Requests, 0);

            var german = scraper.FetchMovie("", "Der Film", "1994", ImdbId, textOnly, "de-DE", null).Result;
            Check("German language allows the same plot and outline fields",
                german.PlotSpecified && german.OutlineSpecified && !german.CertificationsSpecified, true);
            var english = scraper.FetchMovie("", "Der Film", "1994", ImdbId, All, "en-US", null).Result;
            Check("certifications alone make the English record eligible",
                english.CertificationsSpecified && !english.PlotSpecified && !english.OutlineSpecified, true);
            Check("each eligible movie uses two requests", s.Requests, 4);
        }
        using (var s = new Server { Search = q => Items() })
        {
            log.Logs.Clear();
            Fetch(s);
            Check("no-match diagnostic", log.Logs.Any(line => line.Contains("Search found no unambiguous film match")), true);
            Check("no-match lookup skips details", s.Requests, 1);
        }
    }

    static void Deadlines()
    {
        using (var s = new Server { SearchDelay = 150, DetailBodyDelay = 1800 })
        {
            var timer = Stopwatch.StartNew();
            var r = s.Scraper(400).FetchMovie("", "Der Film", "1994", ImdbId, All, "de", null);
            var ms = timer.ElapsedMilliseconds;
            Check("timeout is a retrieval failure", r.RetrievalFailed && !r.Cancelled, true);
            Check("shared deadline covers stalled detail body", ms < 1100, true);
            Check("detail request began after search", s.Requests, 2);
            Console.WriteLine("Stalled response stopped in " + ms + " ms (400 ms total budget).");
        }
        using (var s = new Server { SearchDelay = 1800 })
        using (var cancellation = new CancellationTokenSource())
        {
            var provider = new MoviepilotDE_Data { ScraperEnabled = true };
            typeof(MoviepilotDE_Data).GetField("_scraper", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(provider, s.Scraper());
            var manager = new ModulesManager();
            manager.externalScrapersModules_Data_Movie.Add(new ModulesManager._externalScraperModuleClass_Data_Movie { ProcessorModule = provider });
            var movie = new Database.DBElement(Enums.ContentType.Movie)
            {
                IsOnline = true, Language = "de-DE", Movie = new EmberAPI.MediaContainers.Movie { Title = "Der Film", Year = "1994", Plot = "Existing" }
            };
            var modifiers = new Structures.ScrapeModifiers { MainNFO = true };
            var pending = Task.Run(() => manager.ScrapeData_MovieWithOutcome(ref movie, ref modifiers, Enums.ScrapeType.SingleScrape,
                All, false, true, () => cancellation.IsCancellationRequested));
            Check("serial HTTP began", s.Started.Wait(3500), true);
            var timer = Stopwatch.StartNew();
            cancellation.Cancel();
            Check("serial coordinator sees cancellation", pending.GetAwaiter().GetResult(), ModulesManager.MetadataScrapeOutcome.Cancelled);
            var ms = timer.ElapsedMilliseconds;
            Check("in-flight HTTP aborted", ms < 1100, true);
            Check("existing metadata retained", movie.Movie.Plot, "Existing");
            Check("no request after cancellation", s.Requests, 1);
            Console.WriteLine("Serial cancellation returned in " + ms + " ms.");
        }
    }

    static string Items(params object[] items) { return JsonConvert.SerializeObject(new { items, pages_count = 1 }); }
    static object Item(string id, string title, string meta, string path = "/movies/fixture")
    {
        return new { id, title, meta, path, item_class = "Movie" };
    }
    static string Match()
    {
        return Items(Item("10", "Der Film", "DE 2010"), Item("11", "Fast Der Film", "DE 1994"),
            Item("42", "Der Film", Title + " | DE 1994 | von Einem Regisseur"));
    }
    static string Detail(string id = "42", string imdbId = ImdbId, string rating = "/filme/beste/fsk-16")
    {
        var details = new
        {
            id, imdbId, type = "movie", teaser = "<p>Ein kurzer &amp; guter Auftakt.</p>",
            description = "<p><strong>Handlung von Der Film</strong><br>Erster Teil mit <a>einer Idee</a>.</p>" +
                "<p>Zweiter Teil.</p><h4>Hintergrund &amp; Infos</h4><p>Editorial background.</p>",
            tagGroups = new[] { new { title = "Altersfreigabe", content = new[] { new { href = rating }, new { href = "/fsk-18" } } } }
        };
        return "<script type='application/json' id='__NEXT_DATA__'>" +
            JsonConvert.SerializeObject(new { props = new { initialProps = new { pageProps = details } } }) + "</script>";
    }

    static void Live()
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls11 | SecurityProtocolType.Tls12;
        var log = new NLog.Targets.MemoryTarget("fixture");
        var configuration = new NLog.Config.LoggingConfiguration();
        configuration.AddRuleForAllLevels(log);
        NLog.LogManager.Configuration = configuration;
        var scraper = new Scraper();
        foreach (var sample in new[]
        {
            new[] { "Pulp Fiction", "Pulp Fiction", "1994", "tt0110912", "Germany:16" },
            new[] { "The Shawshank Redemption", "Die Verurteilten", "1994", "tt0111161", "Germany:12" },
            new[] { "Léon", "Léon - Der Profi", "1994", "tt0110413", "" }
        })
        {
            log.Logs.Clear();
            var timer = Stopwatch.StartNew();
            var r = scraper.FetchMovie(sample[0], sample[1], sample[2], sample[3], All, "de-DE", null);
            foreach (var line in log.Logs) Console.WriteLine(line);
            Check(sample[1] + " result", r.Result != null, true);
            var movie = r.Result;
            Check(sample[1] + " outline", movie.OutlineSpecified, true);
            Check(sample[1] + " synopsis", movie.PlotSpecified, true);
            Check(sample[1] + " certification", movie.CertificationsSpecified, true);
            if (sample[4].Length > 0) Check(sample[1] + " expected FSK", string.Join(",", movie.Certifications), sample[4]);
            Check(sample[1] + " two requests", log.Logs.Count(line => line.Contains("request elapsed=")), 2);
            Console.WriteLine("{0}: {1} ms, outline {2} chars, synopsis {3} chars, {4}",
                sample[1], timer.ElapsedMilliseconds, movie.Outline.Length, movie.Plot.Length, string.Join(",", movie.Certifications));
        }
        Console.WriteLine("Passed " + checks + " MoviepilotDE live assertions.");
    }

    static void Check(string label, object actual, object expected)
    {
        if (!Equals(actual, expected)) throw new Exception(label + ": expected [" + expected + "], got [" + actual + "]");
        checks++;
    }

    sealed class Server : IDisposable
    {
        readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        readonly Thread accept;
        public readonly ManualResetEventSlim Started = new ManualResetEventSlim();
        public volatile int Requests;
        public string FirstTarget, Details = Detail();
        public Func<string, string> Search = q => Match();
        public int SearchDelay, DetailBodyDelay;
        public bool FailSearch;

        public Server()
        {
            listener.Start();
            accept = new Thread(Accept) { IsBackground = true };
            accept.Start();
        }
        public Scraper Scraper(int ms = 5000)
        {
            var uri = new Uri("http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/");
            return (Scraper)Activator.CreateInstance(typeof(Scraper), BindingFlags.Instance | BindingFlags.NonPublic, null,
                new object[] { uri, TimeSpan.FromMilliseconds(ms) }, null);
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
            try
            {
                using (client)
                using (var stream = client.GetStream())
                using (var reader = new StreamReader(stream, Encoding.ASCII))
                {
                    var target = (reader.ReadLine() ?? "").Split(' ').ElementAtOrDefault(1) ?? "";
                    for (string header = reader.ReadLine(); !string.IsNullOrEmpty(header); header = reader.ReadLine()) { }
                    if (Interlocked.Increment(ref Requests) == 1) FirstTarget = target;
                    Started.Set();
                    bool search = target.StartsWith("/api/search_module?");
                    if (search) Thread.Sleep(SearchDelay);
                    var body = Encoding.UTF8.GetBytes(search ? Search(target) : Details);
                    string status = search && FailSearch ? "503 Unavailable" : "200 OK";
                    var headers = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: " +
                        (search ? "application/json" : "text/html") + "; charset=utf-8\r\nContent-Length: " +
                        body.Length + "\r\nConnection: close\r\n\r\n");
                    stream.Write(headers, 0, headers.Length);
                    if (!search && DetailBodyDelay > 0) Thread.Sleep(DetailBodyDelay);
                    stream.Write(body, 0, body.Length);
                }
            }
            catch (IOException) { } // Expected when a cancelled request closes its socket.
        }
        public void Dispose()
        {
            listener.Stop();
            accept.Join();
        }
    }
}
