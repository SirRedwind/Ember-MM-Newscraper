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
using ScraperModule;
using Scraper = ScraperModule.OFDB.Scraper;
using Outcome = EmberAPI.ModulesManager.MetadataScrapeOutcome;

// Run with Release x86 dependencies and Translations in an isolated directory.
static class OFDbMetadata
{
    const string Id = "tt1234567";
    const string FilmPath = "/film/42,Fixture/";
    const string PlotPath = "/film/42,7,Fixture/plot/";
    const string Search = "[{\"category\":\"Titel\",\"url\":\"" + FilmPath + "\"}]";
    const string FullPlot = "<div class='col-sm-9 bodytext'><h5>Inhaltsangabe</h5>" +
        "<p class='flagline_author'>Contributor</p><h4>Ein Beginn ...</h4><p>... mit Umlaut &amp; Idee.<br>Weiter.</p>" +
        "<p>Ein Ende.</p><div class='review_meta'><p>Footer</p></div></div>";
    static readonly Structures.ScrapeOptions All = new Structures.ScrapeOptions
    {
        bMainTitle = true, bMainOriginalTitle = true, bMainGenres = true, bMainCertifications = true, bMainPlot = true
    };
    static int checks;

    static void Main(string[] args)
    {
        Check("x86 process", Environment.Is64BitProcess, false);
        if (args.Length > 0 && args[0] == "--live")
        {
            LiveSample();
            return;
        }
        WebRequest.DefaultWebProxy = null;
        ThreadPool.SetMinThreads(12, 12);
        VerifyFields();
        VerifyFailures();
        VerifyCancellationAndTimeout();
        Console.WriteLine("Passed " + checks + " OFDb metadata assertions.");
    }

    static void VerifyFields()
    {
        using (var server = new Server { Details = Film(certification: true) })
        {
            var result = server.Scraper().FetchMovie(Id, All, "de-DE", null);
            var movie = result.Result;
            Check("German title without display year", movie.Title, "Das Werk & uns");
            Check("original title decoded", movie.OriginalTitle, "L'œuvre");
            Check("scoped unique genres", string.Join(",", movie.Genres), "Drama,Krimi");
            Check("explicit film classification", string.Join(",", movie.Certifications), "Germany:16");
            Check("full plot includes split heading", movie.Plot.StartsWith("Ein Beginn mit Umlaut & Idee."), true);
            Check("full plot includes final paragraph", movie.Plot.EndsWith("Ein Ende."), true);
            Check("plot excludes author and footer", movie.Plot.Contains("Contributor") || movie.Plot.Contains("Footer"), false);
            Check("three requests with full plot", server.Requests, 3);
        }
        using (var server = new Server())
        {
            var movie = server.Scraper().FetchMovie(Id, All, "en-US", null).Result;
            Check("German title is language gated", movie.TitleSpecified, false);
            Check("German plot is language gated", movie.PlotSpecified, false);
            Check("original title survives language gating", movie.OriginalTitle, "L'œuvre");
            Check("release FSK is not mapped to film", movie.CertificationsSpecified, false);
            Check("non-German search and detail only", server.Requests, 2);
        }
        using (var server = new Server { Details = Film(plotLink: false, preview: "Eine kurze Geschichte.") })
        {
            Check("complete text on film page", server.Scraper().FetchMovie(Id, All, "de-DE", null).Result.Plot, "Eine kurze Geschichte.");
            Check("no full plot request without link", server.Requests, 2);
        }
        using (var server = new Server { Details = Film(plotLink: false) })
        {
            Check("truncated preview stays out of plot", server.Scraper().FetchMovie(Id, All, "de-DE", null).Result.PlotSpecified, false);
            Check("no extra request for truncated preview", server.Requests, 2);
        }
        using (var server = new Server())
        {
            var options = All;
            options.bMainPlot = false;
            var movie = server.Scraper().FetchMovie(Id, options, "de-DE", null).Result;
            Check("plot disabled", movie.PlotSpecified, false);
            Check("plot disabled saves request", server.Requests, 2);
            Check("irrelevant options skip completely", server.Scraper().FetchMovie(Id, new Structures.ScrapeOptions(), "de-DE", null).Result, null);
            Check("invalid IMDb ID skips completely", server.Scraper().FetchMovie("invalid", All, "de-DE", null).Result, null);
            Check("skips made no further requests", server.Requests, 2);
        }
    }

    static void VerifyFailures()
    {
        using (var server = new Server { Lookup = "[]" })
        {
            var result = server.Scraper().FetchMovie(Id, All, "de-DE", null);
            Check("empty lookup is a no-match", result.Result, null);
            Check("no match keeps retrieval status clear", result.RetrievalFailed, false);
            Check("no match avoids film request", server.Requests, 1);
        }
        using (var server = new Server { Lookup = "<h1>Homepage</h1>" })
        {
            Check("unexpected homepage is a retrieval failure", server.Scraper().FetchMovie(Id, All, "de-DE", null).RetrievalFailed, true);
        }
        using (var server = new Server { Details = Film().Replace(Id, "tt7654321") })
        {
            var result = server.Scraper().FetchMovie(Id, All, "de-DE", null);
            Check("wrong identity rejects metadata", result.Result, null);
            Check("wrong identity reports failure", result.RetrievalFailed, true);
            Check("wrong identity avoids plot lookup", server.Requests, 2);
        }
        using (var server = new Server { FailPlot = true })
        {
            var result = server.Scraper().FetchMovie(Id, All, "de-DE", null);
            Check("optional plot HTTP error retains title", result.Result.Title, "Das Werk & uns");
            Check("optional plot HTTP error retains genres", result.Result.Genres.Count, 2);
            Check("failed plot stays empty", result.Result.PlotSpecified, false);
            Check("successful core metadata keeps result usable", result.RetrievalFailed, false);
            var onlyPlot = new Structures.ScrapeOptions { bMainPlot = true };
            Check("failed plot-only request reports failure", server.Scraper().FetchMovie(Id, onlyPlot, "de-DE", null).RetrievalFailed, true);
        }
    }

    static void VerifyCancellationAndTimeout()
    {
        using (var server = new Server { LookupBodyDelay = 1500 })
        {
            var timer = Stopwatch.StartNew();
            var result = server.Scraper(350).FetchMovie(Id, All, "de-DE", null);
            Check("stalled lookup reports deadline", result.RetrievalFailed, true);
            Check("timeout is not a user cancellation", result.Cancelled, false);
            Check("deadline bounds stalled response", timer.ElapsedMilliseconds < 1100, true);
            Check("timeout starts no film request", server.Requests, 1);
            Console.WriteLine("Stalled response body stopped in " + timer.ElapsedMilliseconds + " ms (350 ms fixture budget).");
        }
        using (var server = new Server { PlotDelay = 1600, LookupDelay = 100, DetailsDelay = 100 })
        {
            var timer = Stopwatch.StartNew();
            var result = server.Scraper(650).FetchMovie(Id, All, "de-DE", null);
            Check("overall deadline retains metadata after slow plot", result.Result.Title, "Das Werk & uns");
            Check("overall deadline leaves plot empty", result.Result.PlotSpecified, false);
            Check("deadline shared by lookup details and plot", timer.ElapsedMilliseconds < 1300, true);
            Check("optional plot request was attempted", server.Requests, 3);
            Console.WriteLine("Slow plot preserved film metadata in " + timer.ElapsedMilliseconds + " ms (650 ms fixture budget).");
        }
        using (var server = new Server { LookupDelay = 2000 })
        using (var cancellation = new CancellationTokenSource())
        {
            var provider = new OFDB_Data { ScraperEnabled = true };
            typeof(OFDB_Data).GetField("_scraper", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(provider, server.Scraper());
            Master.eSettings.MovieScraperParallelOMDbOFDb = false;
            var manager = new ModulesManager();
            manager.externalScrapersModules_Data_Movie.Add(new ModulesManager._externalScraperModuleClass_Data_Movie { ProcessorModule = provider });
            var movie = new Database.DBElement(Enums.ContentType.Movie)
            {
                IsOnline = true, Language = "de-DE", Movie = new EmberAPI.MediaContainers.Movie { Title = "Existing" }
            };
            movie.Movie.UniqueIDs.IMDbId = Id;
            var modifiers = new Structures.ScrapeModifiers { MainNFO = true };
            var pending = Task.Run(() => manager.ScrapeData_MovieWithOutcome(ref movie, ref modifiers, Enums.ScrapeType.SingleScrape,
                All, false, true, () => cancellation.IsCancellationRequested));
            Check("serial lookup began", server.RequestStarted.Wait(3500), true);
            var timer = Stopwatch.StartNew();
            cancellation.Cancel();
            Check("serial coordinator sees provider cancellation", pending.GetAwaiter().GetResult(), Outcome.Cancelled);
            Check("cancellation aborts in-flight HTTP", timer.ElapsedMilliseconds < 1100, true);
            Check("cancelled scrape leaves original metadata", movie.Movie.Title, "Existing");
            Check("no subsequent request after cancellation", server.Requests, 1);
            Console.WriteLine("Serial cancellation returned in " + timer.ElapsedMilliseconds + " ms.");
        }
    }

    static string Film(bool certification = false, bool plotLink = true, string preview = "Ein Beginn …")
    {
        return "<h1 itemprop='name'>Das Werk &amp; uns (2026)</h1><p><span itemprop='description'>" + preview + "</span>" +
            (plotLink ? "<a href='" + PlotPath + "'>Weiterlesen</a>" : "") + "</p>" +
            "<span itemprop='genre'>Navigation</span><div id='div_Details'><h5>Details zum Eintrag" +
            "<a href='http://www.imdb.com/title/" + Id + "/'>IMDB</a></h5>" +
            "<span itemprop='genre'>Drama</span><span itemprop='genre'>drama</span><span itemprop='genre'>Krimi</span>" +
            "<dl><dt><b>Originaltitel:</b></dt><dd>L&#39;&#339;uvre</dd>" +
            (certification ? "<dt>Freigabe:</dt><dd>FSK 16</dd>" : "") + "</dl></div><p>DVD, Freigabe: FSK 18</p>";
    }

    static void LiveSample()
    {
        // Match Ember's application startup when launching this standalone fixture.
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls11 | SecurityProtocolType.Tls12;
        var log = new NLog.Targets.MemoryTarget("fixture") { Layout = "${message}" };
        var configuration = new NLog.Config.LoggingConfiguration();
        configuration.AddRuleForAllLevels(log);
        NLog.LogManager.Configuration = configuration;
        var scraper = new Scraper();
        foreach (var id in new[] { "tt0337563", "tt0110912", "tt0101026" })
        {
            log.Logs.Clear();
            var timer = Stopwatch.StartNew();
            var result = scraper.FetchMovie(id, All, "de-DE", null);
            var movie = result.Result;
            foreach (var message in log.Logs) Console.WriteLine(message);
            if (movie == null) throw new Exception("Live sample unavailable for " + id + ", failed=" + result.RetrievalFailed);
            Check(id + " title", movie.TitleSpecified, true);
            Check(id + " original title", movie.OriginalTitleSpecified, true);
            Check(id + " genres", movie.GenresSpecified, true);
            Check(id + " plot", movie.PlotSpecified, true);
            Console.WriteLine("{0}: {1} ms, {2} / {3}, {4} genre(s), {5} plot characters, {6} film-level certification(s)",
                id, timer.ElapsedMilliseconds, movie.Title, movie.OriginalTitle, movie.Genres.Count, movie.Plot.Length, movie.Certifications.Count);
        }
        Console.WriteLine("Passed " + checks + " live OFDb assertions.");
    }

    static void Check(string label, object actual, object expected)
    {
        if (!Equals(actual, expected)) throw new Exception(label + ": expected [" + expected + "] got [" + actual + "]");
        checks++;
    }

    sealed class Server : IDisposable
    {
        readonly TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
        readonly Thread accept;
        public readonly ManualResetEventSlim RequestStarted = new ManualResetEventSlim();
        public volatile int Requests;
        public string Lookup = Search, Details = Film();
        public bool FailPlot;
        public int LookupDelay, LookupBodyDelay, DetailsDelay, PlotDelay;

        public Server()
        {
            listener.Start();
            accept = new Thread(Accept) { IsBackground = true };
            accept.Start();
        }

        public Scraper Scraper(int budgetMs = 5000)
        {
            var baseUri = new Uri("http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + "/");
            return (Scraper)Activator.CreateInstance(typeof(Scraper), BindingFlags.Instance | BindingFlags.NonPublic, null,
                new object[] { baseUri, TimeSpan.FromMilliseconds(budgetMs) }, null);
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
                    var request = reader.ReadLine() ?? "";
                    for (string header = reader.ReadLine(); !string.IsNullOrEmpty(header); header = reader.ReadLine()) { }
                    Interlocked.Increment(ref Requests);
                    RequestStarted.Set();
                    bool search = request.Contains("/quicksearch.php?term=" + Id);
                    bool plot = request.Contains(PlotPath);
                    bool details = request.Contains(FilmPath);
                    Thread.Sleep(search ? LookupDelay : plot ? PlotDelay : DetailsDelay);
                    var body = search ? Lookup : plot ? FullPlot : details ? Details : "";
                    string status = plot && FailPlot ? "503 Unavailable" : search || plot || details ? "200 OK" : "404 Not Found";
                    var bytes = Encoding.UTF8.GetBytes(body);
                    var headers = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: " +
                        (search ? "application/json" : "text/html") + "; charset=utf-8\r\nContent-Length: " +
                        bytes.Length + "\r\nConnection: close\r\n\r\n");
                    stream.Write(headers, 0, headers.Length);
                    if (search && LookupBodyDelay > 0) Thread.Sleep(LookupBodyDelay);
                    stream.Write(bytes, 0, bytes.Length);
                }
            }
            catch (IOException) { } // A cancelled or timed-out request closes the socket.
        }

        public void Dispose()
        {
            listener.Stop();
            accept.Join();
        }
    }
}
