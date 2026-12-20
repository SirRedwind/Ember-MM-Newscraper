using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using EmberAPI;
using NLog;
using NLog.Config;
using NLog.Targets;
using ScraperModule;

static class StageB
{
    const string Legacy = "<h3 itemprop='name'>Legacy title</h3><ul class='ipl-inline-list titlereference-overview-season-episode-numbers'><li>Season 2</li><li>Episode 3</li></ul><section class='titlereference-section-overview'><div>Legacy outline</div><div>Legacy episode...</div></section><table><tr class='ipl-zebra-list__item'><td class='ipl-zebra-list__label'>Plot Summary</td><td><p>Legacy plot</p></td></tr></table>";
    static string Summary = "<ul id='plot-summaries-content'><li><p>Legacy summary</p></li></ul>";
    static int checks;
    static int requests;
    static string reference;
    static int referenceStatus = 200;
    static int summaryStatus = 200;
    static bool challenge;
    static string retryAfter;
    static DateTimeOffset now = new DateTimeOffset(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
    static bool baselineMode;
    static TcpListener listener;
    static readonly Structures.ScrapeOptions Movie = new Structures.ScrapeOptions { bMainPlot = true, bMainOutline = true, bMainOriginalTitle = true };
    static readonly Structures.ScrapeOptions Show = new Structures.ScrapeOptions { bMainPlot = true, bMainOriginalTitle = true };
    static Structures.ScrapeOptions Episode = new Structures.ScrapeOptions { bEpisodePlot = true };
    static Scraper Scraper;
    static readonly MemoryTarget Log = new MemoryTarget("fixture") { Layout = "${message}" };

    static Scraper CreateScraper(string language = "en-US", bool fullSearch = false)
    {
        var settings = new IMDB_Data.SpecialSettings { PrefLanguage = language, SearchPartialTitles = fullSearch,
            SearchPopularTitles = fullSearch, SearchTvTitles = fullSearch, SearchVideoTitles = fullSearch, SearchShortTitles = fullSearch };
        string baseUrl = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port;
        object[] args = baselineMode ? new object[] { settings, baseUrl } : new object[] { settings, baseUrl, (Func<DateTimeOffset>)(() => now) };
        return (Scraper)Activator.CreateInstance(typeof(Scraper), BindingFlags.Instance | BindingFlags.NonPublic,
            null, args, null);
    }

    static void Check(string label, object actual, object expected)
    {
        if (!Equals(actual, expected)) throw new Exception(label + ": expected [" + expected + "] got [" + actual + "]");
        checks++;
    }

    static string Script(string json) { return "<script type='application/json' id='__NEXT_DATA__'>" + json + "</script>"; }
    static string Data(string fields) { return Script("{\"props\":{\"pageProps\":{\"mainColumnData\":{" + fields + "}}}}"); }
    static EmberAPI.MediaContainers.Movie ReadMovie() { return Scraper.GetMovieInfo("tt1234567", false, Movie); }
    static void Serve()
    {
        while (true)
        {
            TcpClient client;
            try { client = listener.AcceptTcpClient(); }
            catch (SocketException) { return; }
            catch (InvalidOperationException) { return; }
            using (client)
            using (var stream = client.GetStream())
            using (var reader = new StreamReader(stream, Encoding.ASCII))
            {
                var request = reader.ReadLine() ?? "";
                for (string header = reader.ReadLine(); !String.IsNullOrEmpty(header); header = reader.ReadLine()) { }
                bool summary = request.Contains("/plotsummary ");
                var body = summary ? Summary : reference;
                int status = summary ? summaryStatus : referenceStatus;
                Interlocked.Increment(ref requests);
                if (status == 0) continue; // Close without sending an HTTP response.
                var bytes = Encoding.UTF8.GetBytes(body);
                string waf = status == 202 && challenge ? "x-amzn-waf-action: challenge\r\n" : "";
                string retry = string.IsNullOrEmpty(retryAfter) ? "" : "Retry-After: " + retryAfter + "\r\n";
                var headers = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + " " + (HttpStatusCode)status +
                    "\r\n" + waf + retry + "Content-Type: text/html; charset=utf-8\r\nContent-Length: " +
                    bytes.Length + "\r\nConnection: close\r\n\r\n");
                stream.Write(headers, 0, headers.Length);
                stream.Write(bytes, 0, bytes.Length);
            }
        }
    }

    static void Main(string[] args)
    {
        Check("x86 runtime", Environment.Is64BitProcess, false);
        baselineMode = Array.IndexOf(args, "--backoff-baseline") >= 0;
        listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        WebRequest.DefaultWebProxy = null;
        var config = new LoggingConfiguration();
        config.AddRuleForAllLevels(Log);
        LogManager.Configuration = config;
        Scraper = CreateScraper();
        var defaultScraper = new Scraper(new IMDB_Data.SpecialSettings());
        Check("production endpoint starts on HTTPS", typeof(Scraper).GetField("_baseUrl",
            BindingFlags.Instance | BindingFlags.NonPublic).GetValue(defaultScraper), "https://www.imdb.com");
        var server = new Thread(Serve) { IsBackground = true };
        server.Start();
        try
        {
            if (baselineMode || Array.IndexOf(args, "--backoff") >= 0)
            {
                VerifyBackoff();
                Console.WriteLine("Passed " + checks + " IMDb request backoff assertions.");
                return;
            }
            const string plot = "\"plot\":{\"plotText\":{\"plainText\":\"  Café &amp; tea < literal  \"}}";
            const string outline = "\"outlines\":{\"edges\":[null,2,{}, {\"node\":{\"plotText\":{\"plaidHtml\":\"&nbsp;\"}}},{\"node\":{\"plotText\":{\"plaidHtml\":\"Know what this is about?\"}}},{\"node\":{\"plotText\":{\"plaidHtml\":\"<p>Café <i>&amp;</i> tea<br>Line &lt;2&gt;</p><p>Next</p>\"}}},{\"node\":{\"plotText\":{\"plaidHtml\":\"Later outline\"}}}]}";
            reference = Legacy + Data(plot + "," + outline);
            var movie = ReadMovie();
            Check("JSON movie plot", movie.Plot, "Café & tea < literal");
            Check("JSON first usable movie outline", movie.Outline, "Café & tea\r\nLine <2>\r\nNext");
            Check("legacy original title", movie.OriginalTitle, "Legacy title");
            var show = Scraper.GetTVShowInfo("tt1234567", new Structures.ScrapeModifiers(), Show, false);
            Check("JSON show plot", show.Plot, movie.Plot);
            var episode = Scraper.GetTVEpisodeInfo("tt1234567", ref Episode);
            Check("JSON episode plot", episode.Plot, movie.Plot);
            Check("episode identity", episode.Season + "/" + episode.Episode, "2/3");
            Check("one request per JSON call", requests, 3);
            var disabled = Scraper.GetMovieInfo("tt1234567", false, new Structures.ScrapeOptions());
            Check("options gate plot", disabled.PlotSpecified, false);
            Check("options gate outline", disabled.OutlineSpecified, false);
            var localized = CreateScraper("fr-FR").GetMovieInfo("tt1234567", false, Movie);
            Check("language gate plot", localized.PlotSpecified, false);
            Check("language gate outline", localized.OutlineSpecified, false);
            reference = Legacy + Data(plot);
            movie = ReadMovie();
            Check("partial JSON plot", movie.Plot, "Café & tea < literal");
            Check("partial JSON legacy outline", movie.Outline, "Legacy outline");
            reference = Legacy + Data(outline);
            movie = ReadMovie();
            Check("partial JSON legacy plot", movie.Plot, "Legacy plot");
            Check("partial JSON outline", movie.Outline, "Café & tea\r\nLine <2>\r\nNext");

            var invalid = new [] { "", Script(""), Script("{broken"), Script("null"), Script("[]"),
                Script("{\"props\":[] }"), Data("\"plot\":[],\"outlines\":{\"edges\":{}}"),
                Data("\"plot\":{\"plotText\":{\"plainText\":42}}"),
                Data("\"plot\":{\"plotText\":{\"plainText\":\" Know what this is about? \"}}"),
                Data("\"plot\":{\"plotText\":{\"plainText\":\"It looks like we don't have any plot summaries for this title yet.\"}}") };
            for (int i = 0; i < invalid.Length; i++)
            {
                reference = Legacy + invalid[i];
                movie = ReadMovie();
                Check("legacy plot " + i, movie.Plot, "Legacy plot");
                Check("legacy outline " + i, movie.Outline, "Legacy outline");
            }
            episode = Scraper.GetTVEpisodeInfo("tt1234567", ref Episode);
            Check("legacy episode excerpt", episode.Plot, "Legacy episode...");
            reference = Script("{broken");
            int before = requests;
            movie = ReadMovie();
            Check("legacy plotsummary", movie.Plot, "Legacy summary");
            Check("fallback request count", requests - before, 2);
            episode = Scraper.GetTVEpisodeInfo("tt1234567", ref Episode);
            Check("legacy episode identity gate", episode, null);
            reference = Legacy.Replace("Legacy episode...</div>", "Legacy episode...<a>See more</a></div>");
            Summary = "<p>Legacy episode continued &amp; finished.</p>";
            episode = Scraper.GetTVEpisodeInfo("tt1234567", ref Episode);
            Check("legacy episode prefix match", episode.Plot, "Legacy episode continued & finished.");
            reference = Script("{broken");
            Summary = "<ul id='plot-summaries-content'><li><p>Legacy summary</p></li></ul>";
            show = Scraper.GetTVShowInfo("tt1234567", new Structures.ScrapeModifiers(), Show, false);
            Check("legacy show summary", show.Plot, "Legacy summary");
            Summary = "<div>No summary</div>";
            movie = ReadMovie();
            Check("missing plot remains unspecified", movie.PlotSpecified, false);
            Check("missing outline remains unspecified", movie.OutlineSpecified, false);
            Check("usable HTTP page with no plot is a parse outcome", Log.Logs[Log.Logs.Count - 1].Contains("No matching text"), true);

            CheckReferenceFailure(202, "", true, "HTTP 202 WAF challenge");
            CheckReferenceFailure(202, Legacy, false, "HTTP 202");
            CheckReferenceFailure(403, Legacy, false, "HTTP 403");
            CheckReferenceFailure(404, Legacy, false, "HTTP 404");
            CheckReferenceFailure(429, Legacy, false, "HTTP 429");
            CheckReferenceFailure(503, Legacy, false, "HTTP 503");
            CheckReferenceFailure(200, "", false, "HTTP 200 empty document");
            CheckReferenceFailure(200, " \r\n ", false, "HTTP 200 empty document");
            CheckReferenceFailure(0, "", false, null);

            referenceStatus = 202;
            challenge = true;
            Check("failed TV reference has no result", Scraper.GetTVShowInfo("tt1234567", new Structures.ScrapeModifiers(), Show, false), null);
            Check("failed episode reference has no result", Scraper.GetTVEpisodeInfo("tt1234567", ref Episode), null);
            Check("failed episode listing has no result", Scraper.GetTVEpisodeInfo("tt1234567", 2, 3, ref Episode), null);

            var search = typeof(Scraper).GetMethod("SearchTVShow", BindingFlags.Instance | BindingFlags.NonPublic);
            var retrievalFailed = typeof(Scraper).GetProperty("RetrievalFailed", BindingFlags.Instance | BindingFlags.NonPublic);
            var searchResult = (SearchResults_TVShow)search.Invoke(Scraper, new object[] { "Fixture Show" });
            Check("failed search sends no matches", searchResult.Matches.Count, 0);
            Check("failed search is distinguishable from no match", retrievalFailed.GetValue(Scraper), true);

            referenceStatus = 200;
            reference = "<h3 itemprop='name'>Recovered title</h3>";
            now = now.AddMinutes(10);
            searchResult = (SearchResults_TVShow)search.Invoke(Scraper, new object[] { "Fixture Show" });
            Check("successful search can have no matches", searchResult.Matches.Count, 0);
            Check("successful search clears previous search failure", retrievalFailed.GetValue(Scraper), false);
            summaryStatus = 503;
            Log.Logs.Clear();
            movie = ReadMovie();
            Check("failed summary preserves available reference data", movie.OriginalTitle, "Recovered title");
            Check("failed summary leaves plot unspecified", movie.PlotSpecified, false);
            Check("failed summary is a transport diagnostic", Log.Logs[Log.Logs.Count - 1].Contains("HTTP 503"), true);
            Check("failed summary does not claim no matching text", string.Join("\n", Log.Logs).Contains("No matching text"), false);
            Console.WriteLine("Passed " + checks + " assertions using x86 scraper and loopback HTTP.");
        }
        finally { listener.Stop(); }
    }

    static void CheckReferenceFailure(int status, string body, bool waf, string diagnosis)
    {
        now = now.AddMinutes(10);
        referenceStatus = status;
        reference = body;
        challenge = waf;
        Log.Logs.Clear();
        int before = requests;
        Check("failed reference has no movie result", ReadMovie(), null);
        if (status != 0) Check("failed reference has no fallback request", requests - before, 1);
        Check("failed reference produces one diagnostic", Log.Logs.Count, 1);
        Check("failed reference is classified as retrieval failure", Log.Logs[0].Contains("Retrieval failed"), true);
        if (diagnosis != null) Check("specific retrieval diagnosis", Log.Logs[0].EndsWith(diagnosis), true);
    }

    static void VerifyBackoff()
    {
        var failed = typeof(Scraper).GetProperty("RetrievalFailed", BindingFlags.Instance | BindingFlags.NonPublic);
        var searchMovie = typeof(Scraper).GetMethod("SearchMovie", BindingFlags.Instance | BindingFlags.NonPublic);
        var searchTV = typeof(Scraper).GetMethod("SearchTVShow", BindingFlags.Instance | BindingFlags.NonPublic);
        referenceStatus = 202;
        reference = "";
        challenge = true;
        int before = requests;
        Check("first challenge returns no movie", ReadMovie(), null);
        Check("first challenge makes one request", requests - before, 1);
        Check("first challenge classified as retrieval failure", failed.GetValue(Scraper), true);

        var tv = CreateScraper();
        before = requests;
        Check("TV provider returns no result during challenge", tv.GetTVShowInfo("tt7654321", new Structures.ScrapeModifiers(), Show, false), null);
        Check("same origin across scraper instances", requests - before, baselineMode ? 1 : 0);
        Check("deferred TV attempt still classified as failure", failed.GetValue(tv), true);
        var tvSearch = (SearchResults_TVShow)searchTV.Invoke(CreateScraper(), new object[] { "Fixture Show" });
        Check("challenge does not fabricate matching shows", tvSearch.Matches.Count, 0);

        now = now.AddMinutes(6);
        before = requests;
        var movieSearch = (SearchResults_Movie)searchMovie.Invoke(CreateScraper(fullSearch: true), new object[] { "Fixture Movie", "2020" });
        Check("challenged search has no matches", movieSearch.ExactMatches.Count, 0);
        Check("challenged search request count", requests - before, baselineMode ? 7 : 1);
        Console.WriteLine("IMDb challenge followed by movie search: {0} request(s).", requests - before);
        if (baselineMode) return;

        now = now.AddMinutes(4);
        referenceStatus = 200;
        challenge = false;
        reference = Legacy;
        before = requests;
        Check("challenge cooldown remains active before expiry", CreateScraper().GetMovieInfo("tt1234567", false, Movie), null);
        Check("cooldown never sends a probe early", requests - before, 0);
        now = now.AddMinutes(1);
        var recovered = CreateScraper();
        Check("ordinary request resumes after expiry", recovered.GetMovieInfo("tt1234567", false, Movie).Plot, "Legacy plot");
        Check("recovery is not marked as failed", failed.GetValue(recovered), false);

        before = requests;
        var successfulSearch = (SearchResults_Movie)searchMovie.Invoke(CreateScraper(fullSearch: true), new object[] { "Fixture Movie", "2020" });
        Check("successful search removes unused warm-up request", requests - before, 6);
        Check("successful empty search remains empty", successfulSearch.ExactMatches.Count, 0);

        referenceStatus = 202;
        before = requests;
        Check("plain 202 still classified as failed", CreateScraper().GetMovieInfo("tt1234567", false, Movie), null);
        Check("plain 202 does not trigger WAF cooldown", CreateScraper().GetMovieInfo("tt1234567", false, Movie), null);
        Check("both ordinary HTTP 202 requests sent", requests - before, 2);

        referenceStatus = 429;
        retryAfter = "120";
        before = requests;
        Check("rate limit request fails", CreateScraper().GetMovieInfo("tt1234567", false, Movie), null);
        now = now.AddSeconds(119);
        Check("retry-after seconds respected", CreateScraper().GetMovieInfo("tt1234567", false, Movie), null);
        Check("rate limit prevents further request", requests - before, 1);
        now = now.AddSeconds(1);
        referenceStatus = 200;
        retryAfter = null;
        Check("retry after delay succeeds", CreateScraper().GetMovieInfo("tt1234567", false, Movie).Plot, "Legacy plot");

        referenceStatus = 429;
        retryAfter = now.AddMinutes(3).ToString("R");
        before = requests;
        Check("rate limit with HTTP-date fails", CreateScraper().GetMovieInfo("tt1234567", false, Movie), null);
        now = now.AddMinutes(2);
        Check("HTTP-date retry delay respected", CreateScraper().GetMovieInfo("tt1234567", false, Movie), null);
        Check("no request before HTTP-date", requests - before, 1);
        now = now.AddMinutes(1);
        referenceStatus = 200;
        retryAfter = null;
        Check("request allowed at HTTP-date", CreateScraper().GetMovieInfo("tt1234567", false, Movie).Plot, "Legacy plot");

        referenceStatus = 429;
        retryAfter = "invalid";
        before = requests;
        Check("rate limit with invalid header fails", CreateScraper().GetMovieInfo("tt1234567", false, Movie), null);
        now = now.AddSeconds(59);
        Check("default rate limit pause respected", CreateScraper().GetMovieInfo("tt1234567", false, Movie), null);
        Check("default rate limit prevents further requests", requests - before, 1);
        now = now.AddSeconds(1);
        referenceStatus = 200;
        retryAfter = null;
        Check("default rate limit eventually retries", CreateScraper().GetMovieInfo("tt1234567", false, Movie).Plot, "Legacy plot");

        referenceStatus = 503;
        Check("transient server failure returns no result", CreateScraper().GetMovieInfo("tt1234567", false, Movie), null);
        referenceStatus = 200;
        Check("ordinary transient failure does not establish long pause", CreateScraper().GetMovieInfo("tt1234567", false, Movie).Plot, "Legacy plot");
    }
}
